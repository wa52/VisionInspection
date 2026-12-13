using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenCvSharp;

namespace VisionInspection.Detection.Football;

public sealed record CameraObservation(string Camera, int LocalId, string Role, string Team,
    double X, double Y, double Confidence)
{
    public double? BodyX { get; init; }
    public double? BodyY { get; init; }
    [JsonIgnore] public float[]? Appearance { get; init; }
}
public sealed record GlobalFootballTarget(int Id, string Role, string Team, double X, double Y,
    double Z, CameraObservation[] Members);
public sealed record FootballFusionResult(GlobalFootballTarget[] Targets, CameraObservation[] Unresolved);

/// <summary>Original-orientation pinhole cameras. Input images must already match calibration orientation.</summary>
public sealed class FootballCameraCalibration
{
    public double[,] Projection { get; }
    public double[] Center { get; }
    private readonly double[,] _rotation;
    private readonly double _fx, _fy, _cx, _cy;
    public FootballCameraCalibration(JsonElement json)
    {
        Center = json.GetProperty("position_meters").EnumerateArray().Select(x => x.GetDouble()).ToArray();
        var r = json.GetProperty("rotation_matrix").EnumerateArray().Select(x => x.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
        if (Center.Length != 3 || r.Length != 3 || r.Any(x => x.Length != 3)) throw new InvalidDataException("相机矩阵尺寸无效。");
        _rotation = new double[3, 3];
        for (var i = 0; i < 3; i++) for (var j = 0; j < 3; j++) _rotation[i, j] = r[i][j];
        var pp = json.GetProperty("principal_point").EnumerateArray().Select(x => x.GetDouble()).ToArray();
        if (pp.Length != 2) throw new InvalidDataException("相机主点尺寸无效。");
        _fx = json.GetProperty("x_focal_length").GetDouble(); _fy = json.GetProperty("y_focal_length").GetDouble();
        _cx = pp[0]; _cy = pp[1];
        if (!Center.Concat(r.SelectMany(x => x)).Concat(pp).Append(_fx).Append(_fy).All(double.IsFinite)
            || _fx <= 0 || _fy <= 0) throw new InvalidDataException("相机参数无效。");
        foreach (var key in new[] { "radial_distortion", "tangential_distortion", "thin_prism_distortion" })
            if (json.TryGetProperty(key, out var d) && d.EnumerateArray().Any(v => v.GetDouble() != 0))
                throw new InvalidDataException("当前融合要求已校正畸变的图像和标定。");
        for (var i = 0; i < 3; i++) for (var j = 0; j < 3; j++)
            if (Math.Abs(Enumerable.Range(0, 3).Sum(k => r[i][k] * r[j][k]) - (i == j ? 1 : 0)) > 1e-5)
                throw new InvalidDataException("相机旋转矩阵不正交。");
        var determinant = r[0][0] * (r[1][1] * r[2][2] - r[1][2] * r[2][1])
            - r[0][1] * (r[1][0] * r[2][2] - r[1][2] * r[2][0]) + r[0][2] * (r[1][0] * r[2][1] - r[1][1] * r[2][0]);
        if (Math.Abs(determinant - 1) > 1e-5) throw new InvalidDataException("相机旋转不能包含镜像变换。");
        Projection = new double[3, 4];
        for (var j = 0; j < 4; j++)
        {
            double R(int i) => j == 3 ? -Enumerable.Range(0, 3).Sum(k => r[i][k] * Center[k]) : r[i][j];
            Projection[0, j] = _fx * R(0) + _cx * R(2);
            Projection[1, j] = _fy * R(1) + _cy * R(2);
            Projection[2, j] = R(2);
        }
    }
    public (double X, double Y)? Ground(double x, double y)
    {
        var ray = new[] { (x - _cx) / _fx, (y - _cy) / _fy, 1 };
        var direction = Enumerable.Range(0, 3).Select(i => Enumerable.Range(0, 3).Sum(j => _rotation[j, i] * ray[j])).ToArray();
        if (Math.Abs(direction[2]) < 1e-8) return null;
        var distance = -Center[2] / direction[2];
        return distance > 0 ? (Center[0] + distance * direction[0], Center[1] + distance * direction[1]) : null;
    }
    public (double X, double Y)? Project(double x, double y, double z)
    {
        var p = new[] { x, y, z, 1 };
        var q = Enumerable.Range(0, 3).Select(i => Enumerable.Range(0, 4).Sum(j => Projection[i, j] * p[j])).ToArray();
        return q[2] > 1e-8 ? (q[0] / q[2], q[1] / q[2]) : null;
    }
    public static (double X, double Y, double Z)? Triangulate(FootballCameraCalibration a, FootballCameraCalibration b,
        CameraObservation left, CameraObservation right, double maxError)
    {
        if (Enumerable.Range(0, 3).Sum(i => Math.Pow(a.Center[i] - b.Center[i], 2)) < .01) return null;
        using var pa = new Mat(3, 4, MatType.CV_64FC1); using var pb = new Mat(3, 4, MatType.CV_64FC1);
        for (var i = 0; i < 3; i++) for (var j = 0; j < 4; j++) { pa.Set(i, j, a.Projection[i, j]); pb.Set(i, j, b.Projection[i, j]); }
        using var x1 = new Mat(2, 1, MatType.CV_64FC1); using var x2 = new Mat(2, 1, MatType.CV_64FC1);
        x1.Set(0, 0, left.X); x1.Set(1, 0, left.Y); x2.Set(0, 0, right.X); x2.Set(1, 0, right.Y);
        using var homogeneous = new Mat(); Cv2.TriangulatePoints(pa, pb, x1, x2, homogeneous);
        var w = homogeneous.At<double>(3, 0); if (Math.Abs(w) < 1e-9) return null;
        var x = homogeneous.At<double>(0, 0) / w; var y = homogeneous.At<double>(1, 0) / w; var z = homogeneous.At<double>(2, 0) / w;
        if (!double.IsFinite(x + y + z) || Math.Abs(x) > 60 || Math.Abs(y) > 45 || z > 1 || z < -35) return null;
        foreach (var (camera, observation) in new[] { (a, left), (b, right) })
        {
            var projected = camera.Project(x, y, z);
            if (projected == null || double.Hypot(projected.Value.X - observation.X, projected.Value.Y - observation.Y) > maxError) return null;
        }
        return (x, y, z);
    }
}

/// <summary>Conservative, complete-link cross-view association; no roster-size or ball-count cap.</summary>
public sealed class FootballMultiCameraFusion
{
    private sealed record Candidate(CameraObservation[] Members, double X, double Y, double Z);
    private sealed class IdentityMemory(double time, GlobalFootballTarget target)
    {
        public double Time = time;
        public GlobalFootballTarget Target = target;
        private readonly Dictionary<string, List<(double Time, float[] Feature)>> _gallery = new();
        public IEnumerable<float[]> Features => _gallery.Values.SelectMany(g => g.Select(v => v.Feature))
            .Concat(Target.Members.Where(m => m.Appearance != null).Select(m => m.Appearance!));
        public float[][] FeaturesFor(string camera, bool historical)
        {
            var current = Target.Members.Where(m => m.Appearance != null).ToArray();
            if (!historical && current.Length > 0)
            {
                var view = current.Where(m => m.Camera == camera).ToArray();
                return (view.Length > 0 ? view : current).Select(m => m.Appearance!).ToArray();
            }
            var sameView = (_gallery.TryGetValue(camera, out var gallery) ? gallery.Select(v => v.Feature) : Enumerable.Empty<float[]>())
                .Concat(Target.Members.Where(m => m.Camera == camera && m.Appearance != null).Select(m => m.Appearance!)).ToArray();
            return sameView.Length > 0 ? sameView : Features.ToArray();
        }
        private void Add(string camera, float[] feature, double seen, double now)
        {
            if (now - seen > 5) return;
            if (!_gallery.TryGetValue(camera, out var gallery)) _gallery[camera] = gallery = new();
            gallery.RemoveAll(v => now - v.Time > 5);
            var similar = gallery.FindIndex(v => FootballTrackContinuity.Cosine(v.Feature, feature) < .02);
            if (similar >= 0) gallery[similar] = (Math.Max(seen, gallery[similar].Time), gallery[similar].Feature);
            else gallery.Add((seen, feature));
            while (gallery.Count > 2) gallery.RemoveAt(gallery.Select((v, i) => (v.Time, i)).MinBy(v => v.Time).i);
        }
        public void Merge(IdentityMemory other, double now)
        { foreach (var camera in other._gallery) foreach (var feature in camera.Value) Add(camera.Key, feature.Feature, feature.Time, now); }
        public void Update(GlobalFootballTarget current, double now)
        {
            Time = now; Target = current;
            foreach (var gallery in _gallery.Values) gallery.RemoveAll(v => now - v.Time > 5);
            foreach (var member in current.Members.Where(m => m.Appearance != null && m.Confidence >= .5))
                Add(member.Camera, member.Appearance!, now, now);
        }
    }
    private int _nextId = 1;
    private double _time = -1;
    private string _session = "";
    private readonly Dictionary<int, IdentityMemory> _memory = new();
    private readonly Dictionary<(string Camera, string Role, int Id), (int GlobalId, double Time)> _localHistory = new();
    private readonly Dictionary<(string Camera, int Id), (double Time, double X, double Y)> _ballMotion = new();
    public Dictionary<int, int> IdentityAliases { get; } = new();
    public List<CameraObservation> SuspectedMarkObservations { get; } = new();
    public int RecentSeparationRejections { get; private set; }
    public void Reset() { _memory.Clear(); _localHistory.Clear(); _ballMotion.Clear(); IdentityAliases.Clear(); SuspectedMarkObservations.Clear(); RecentSeparationRejections = 0; _nextId = 1; _time = -1; _session = ""; }
    public FootballFusionResult Update(string session, double seconds, IReadOnlyList<CameraObservation> input,
        IReadOnlyDictionary<string, FootballCameraCalibration> cameras, double radius = 1.2, double ambiguity = .25, double ballError = 8,
        bool guardFieldMarks = true, double pitchLength = 105, double penaltyDistance = 11)
    {
        if (string.IsNullOrWhiteSpace(session) || !double.IsFinite(seconds) || seconds < 0 || !double.IsFinite(radius) || radius <= 0
            || !double.IsFinite(ambiguity) || ambiguity < 0 || !double.IsFinite(ballError) || ballError <= 0 || input.Count > 1000
            || !double.IsFinite(pitchLength) || pitchLength is < 60 or > 120 || !double.IsFinite(penaltyDistance) || penaltyDistance <= 0 || penaltyDistance >= pitchLength / 2)
            throw new InvalidDataException("多机位会话、时间或关联参数无效。");
        if (input.Any(o => !cameras.ContainsKey(o.Camera) || o.LocalId < 0 || !double.IsFinite(o.X + o.Y + o.Confidence)
            || o.BodyX is { } bx && !double.IsFinite(bx) || o.BodyY is { } by && !double.IsFinite(by)
            || o.Appearance is { } vector && (vector.Length is < 1 or > 1024 || vector.Any(v => !float.IsFinite(v)) || vector.Sum(v => (double)v * v) < 1e-12)
            || o.Confidence is < 0 or > 1 || o.Role is not ("player" or "referee" or "ball" or "unassigned"))
            || input.GroupBy(o => (o.Camera, o.Role, o.LocalId)).Any(g => g.Count() != 1)
            || input.Where(o => o.Appearance != null).Select(o => o.Appearance!.Length).Distinct().Count() > 1)
            throw new InvalidDataException("多机位观测无效或同机位目标编号重复。");
        if (_session != session || seconds < _time) Reset();
        _session = session; _time = seconds;
        IdentityAliases.Clear();
        SuspectedMarkObservations.Clear();
        RecentSeparationRejections = 0;
        foreach (var id in _memory.Where(x => seconds - x.Value.Time > 5).Select(x => x.Key).ToArray()) _memory.Remove(id);
        foreach (var key in _localHistory.Where(x => seconds - x.Value.Time > 5 || !_memory.ContainsKey(x.Value.GlobalId)).Select(x => x.Key).ToArray()) _localHistory.Remove(key);
        foreach (var key in _ballMotion.Where(x => seconds - x.Value.Time > 1).Select(x => x.Key).ToArray()) _ballMotion.Remove(key);
        var unresolved = new List<CameraObservation>(); var candidates = new List<Candidate>();
        var groundPoints = new Dictionary<CameraObservation, (double X, double Y)>();
        unresolved.AddRange(input.Where(o => o.Role == "unassigned"));
        foreach (var o in input.Where(o => o.Role is "player" or "referee"))
        {
            var p = cameras[o.Camera].Ground(o.X, o.Y);
            if (p == null || Math.Abs(p.Value.X) > 60 || Math.Abs(p.Value.Y) > 45) unresolved.Add(o);
            else { groundPoints[o] = p.Value; candidates.Add(new([o], p.Value.X, p.Value.Y, 0)); }
        }
        var priorCache = new Dictionary<Candidate, int[]>();
        int[] PriorIds(Candidate c)
        {
            if (priorCache.TryGetValue(c, out var ids)) return ids;
            return priorCache[c] = c.Members.Select(o => _localHistory.GetValueOrDefault((o.Camera, o.Role, o.LocalId)).GlobalId).Where(id => id != 0).Distinct().ToArray();
        }
        double FeatureDistance(CameraObservation a, CameraObservation b) => a.Appearance != null && b.Appearance != null
            ? FootballTrackContinuity.Cosine(a.Appearance, b.Appearance) : .3;
        var separationCache = new Dictionary<(int, int), bool>();
        bool RecentlyDistinct(Candidate a, Candidate b)
        {
            foreach (var leftId in PriorIds(a)) foreach (var rightId in PriorIds(b))
            {
                if (leftId == rightId) continue;
                var key = (Math.Min(leftId, rightId), Math.Max(leftId, rightId));
                if (!separationCache.TryGetValue(key, out var distinct))
                {
                    distinct = false;
                    if (_memory.TryGetValue(leftId, out var left) && _memory.TryGetValue(rightId, out var right)
                        && Math.Abs(left.Time - right.Time) < 1e-6 && seconds - left.Time <= .12)
                    {
                        // Short-lived same-view separation, allowing projection noise and two players closing at 10 m/s each.
                        var allowance = radius + 20 * (seconds - left.Time);
                        distinct = left.Target.Members.Any(x => x.Confidence >= .5 && right.Target.Members.Any(y => {
                            if (y.Camera != x.Camera || y.LocalId == x.LocalId || y.Confidence < .5) return false;
                            var p = cameras[x.Camera].Ground(x.X, x.Y); var q = cameras[y.Camera].Ground(y.X, y.Y);
                            return p != null && q != null && double.Hypot(p.Value.X - q.Value.X, p.Value.Y - q.Value.Y) > allowance;
                        }));
                    }
                    separationCache[key] = distinct;
                    if (distinct) RecentSeparationRejections++;
                }
                if (distinct) return true;
            }
            return false;
        }
        var bodyMatches = new Dictionary<(CameraObservation, CameraObservation), bool>();
        bool BodyMatch(CameraObservation a, CameraObservation b)
        {
            if (a.BodyX == null || a.BodyY == null || b.BodyX == null || b.BodyY == null || Math.Min(a.Confidence, b.Confidence) < .4) return false;
            if (bodyMatches.TryGetValue((a, b), out var cached)) return cached;
            var point = FootballCameraCalibration.Triangulate(cameras[a.Camera], cameras[b.Camera],
                a with { X = a.BodyX.Value, Y = a.BodyY.Value }, b with { X = b.BodyX.Value, Y = b.BodyY.Value }, ballError);
            var valid = point is { Z: >= -2.2 and <= -.3 } && new[] { a, b }.All(o =>
                double.Hypot(point.Value.X - groundPoints[o].X, point.Value.Y - groundPoints[o].Y) <= 2.5);
            bodyMatches[(a, b)] = bodyMatches[(b, a)] = valid; return valid;
        }
        // Merge only mutual, unambiguous nearest clusters, preserving one observation per camera.
        bool Compatible(Candidate a, Candidate b) => a.Members[0].Role == b.Members[0].Role
            && !a.Members.Select(o => o.Camera).Intersect(b.Members.Select(o => o.Camera)).Any()
            && a.Members.Concat(b.Members).Where(o => o.Team is "A" or "B").Select(o => o.Team).Distinct().Count() <= 1
            && a.Members.All(x => b.Members.All(y => {
                var p = groundPoints[x]; var q = groundPoints[y];
                var distance = double.Hypot(p.X - q.X, p.Y - q.Y);
                var appearance = FeatureDistance(x, y);
                return appearance <= .6 && (distance <= radius || distance <= 2.5 && PriorIds(a).Intersect(PriorIds(b)).Any()
                    || distance <= 3.5 && (BodyMatch(x, y) || appearance <= .15));
            })) && !RecentlyDistinct(a, b);
        double Distance(Candidate a, Candidate b) => double.Hypot(a.X - b.X, a.Y - b.Y)
            + radius * a.Members.SelectMany(x => b.Members.Select(y => FeatureDistance(x, y))).Average()
            - (PriorIds(a).Intersect(PriorIds(b)).Any() ? radius : 0);
        int Best(int i)
        {
            var options = Enumerable.Range(0, candidates.Count).Where(j => j != i && Compatible(candidates[i], candidates[j]))
                .OrderBy(j => Distance(candidates[i], candidates[j])).ToArray();
            if (options.Length == 0) return -1;
            if (options.Skip(1).Any(j => !Compatible(candidates[options[0]], candidates[j])
                && Distance(candidates[i], candidates[j]) - Distance(candidates[i], candidates[options[0]]) < ambiguity)) return -1;
            return options[0];
        }
        while (true)
        {
            var changed = false;
            for (var i = 0; i < candidates.Count; i++)
            {
                var j = Best(i); if (j < 0 || Best(j) != i) continue;
                var members = candidates[i].Members.Concat(candidates[j].Members).ToArray();
                var ground = members.Select(o => groundPoints[o]).ToArray();
                var merged = new Candidate(members, ground.Average(p => p.X), ground.Average(p => p.Y), 0);
                candidates.RemoveAt(Math.Max(i, j)); candidates.RemoveAt(Math.Min(i, j)); candidates.Add(merged); changed = true; break;
            }
            if (!changed) break;
        }
        // Residual close cross-view alternatives are ambiguous, not separate confirmed players.
        var ambiguous = candidates.Where(a => candidates.Any(b => !ReferenceEquals(a, b) && Compatible(a, b))).ToArray();
        foreach (var a in ambiguous) { unresolved.AddRange(a.Members); candidates.Remove(a); }
        var balls = input.Where(o => o.Role == "ball").ToArray();
        var pairs = new List<Candidate>();
        for (var i = 0; i < balls.Length; i++) for (var j = i + 1; j < balls.Length; j++)
        {
            if (balls[i].Camera == balls[j].Camera) continue;
            var p = FootballCameraCalibration.Triangulate(cameras[balls[i].Camera], cameras[balls[j].Camera], balls[i], balls[j], ballError);
            if (p != null) pairs.Add(new([balls[i], balls[j]], p.Value.X, p.Value.Y, p.Value.Z));
        }
        // Consistent multi-view groups are allowed; conflicting alternatives stay unresolved.
        var used = new HashSet<CameraObservation>(); var remaining = pairs.ToList();
        while (remaining.Count > 0)
        {
            var group = new List<Candidate> { remaining[0] }; remaining.RemoveAt(0);
            while (true)
            {
                var adjacent = remaining.Where(p => group.Any(g => g.Members.Intersect(p.Members).Any())).ToArray();
                if (adjacent.Length == 0) break;
                group.AddRange(adjacent); foreach (var p in adjacent) remaining.Remove(p);
            }
            var members = group.SelectMany(p => p.Members).Distinct().ToArray();
            if (members.GroupBy(o => o.Camera).Any(g => g.Count() > 1)
                || group.Any(a => group.Any(b => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2) + Math.Pow(a.Z - b.Z, 2)) > 1))) continue;
            var ball = new Candidate(members, group.Average(p => p.X), group.Average(p => p.Y), group.Average(p => p.Z));
            var movingEvidence = members.Any(o => _ballMotion.TryGetValue((o.Camera, o.LocalId), out var previous)
                && seconds > previous.Time && seconds - previous.Time <= .5
                && double.Hypot(ball.X - previous.X, ball.Y - previous.Y) >= .5
                && double.Hypot(ball.X - previous.X, ball.Y - previous.Y) <= 40 * (seconds - previous.Time));
            foreach (var o in members) _ballMotion[(o.Camera, o.LocalId)] = (seconds, ball.X, ball.Y);
            var nearPenaltyMark = Math.Abs(Math.Abs(ball.X) - (pitchLength / 2 - penaltyDistance)) <= .8
                && Math.Abs(ball.Y) <= .8 && Math.Abs(ball.Z) <= .3;
            // Quarantine, not a permanent exclusion mask: a real moving ball can regain confirmation.
            if (guardFieldMarks && nearPenaltyMark && !movingEvidence) SuspectedMarkObservations.AddRange(members);
            else candidates.Add(ball);
            foreach (var o in members) used.Add(o);
        }
        unresolved.AddRange(balls.Where(o => !used.Contains(o)));
        unresolved.AddRange(SuspectedMarkObservations);
        var targets = new List<GlobalFootballTarget>(); var assigned = new HashSet<int>();
        // Reserve visible continuing identities before unmatched observations can claim them.
        foreach (var c in candidates.OrderByDescending(c => PriorIds(c).Length > 0)
            .ThenByDescending(c => c.Members.Length))
        {
            var role = c.Members[0].Role; var team = c.Members.FirstOrDefault(o => o.Team is "A" or "B")?.Team ?? "Unknown";
            var currentAppearances = c.Members.Where(o => o.Appearance != null).ToArray();
            var appearanceCosts = new Dictionary<int, double>();
            var options = _memory.Values.Where(v => !assigned.Contains(v.Target.Id) && v.Target.Role == role
                && (team == "Unknown" || v.Target.Team == "Unknown" || team == v.Target.Team)
                && double.Hypot(c.X - v.Target.X, c.Y - v.Target.Y) <= (role == "ball" ? 30 : 10) * (seconds - v.Time) + radius)
                .OrderBy(v => double.Hypot(c.X - v.Target.X, c.Y - v.Target.Y)).ToArray();
            options = options.Where(v => AppearanceCost(v) is > 2 or <= .6).ToArray();
            var priorIds = PriorIds(c).ToHashSet();
            var continuing = options.Where(v => priorIds.Contains(v.Target.Id)).ToArray();
            double AppearanceCost(IdentityMemory old)
            {
                if (currentAppearances.Length == 0) return 10;
                if (appearanceCosts.TryGetValue(old.Target.Id, out var cached)) return cached;
                var distances = currentAppearances.Select(o => {
                    var previous = old.FeaturesFor(o.Camera, seconds - old.Time > .5);
                    return previous.Length == 0 ? 10 : previous.Min(p => FootballTrackContinuity.Cosine(o.Appearance!, p));
                }).ToArray();
                var cost = distances.All(d => d > 2) ? 10 : distances.Where(d => d <= 2).Average();
                appearanceCosts[old.Target.Id] = cost; return cost;
            }
            var appearanceMatches = options.Where(v => role == "player" && double.Hypot(c.X - v.Target.X, c.Y - v.Target.Y) <= 8)
                .Select(v => (v.Target.Id, Cost: AppearanceCost(v))).Where(v => v.Cost <= .2).OrderBy(v => v.Cost).ToArray();
            var appearanceId = appearanceMatches.Length > 0 && (appearanceMatches.Length == 1 || appearanceMatches[1].Cost - appearanceMatches[0].Cost >= .05)
                ? appearanceMatches[0].Id : 0;
            var id = continuing.Length > 0 ? continuing.Min(v => v.Target.Id)
                : appearanceId != 0 ? appearanceId : options.Length == 1 && seconds - options[0].Time <= .5 ? options[0].Target.Id : _nextId++;
            var target = new GlobalFootballTarget(id, role, team, c.X, c.Y, c.Z, c.Members);
            var memory = _memory.GetValueOrDefault(id) ?? new IdentityMemory(seconds, target);
            // Reconcile already-confirmed cross-view clusters, without allocating a third identity.
            foreach (var previous in continuing.Where(v => v.Target.Id != id))
            {
                IdentityAliases[previous.Target.Id] = id;
                memory.Merge(previous, seconds);
                _memory.Remove(previous.Target.Id);
                foreach (var key in _localHistory.Where(p => p.Value.GlobalId == previous.Target.Id).Select(p => p.Key).ToArray())
                    _localHistory[key] = (id, _localHistory[key].Time);
                priorCache.Clear();
            }
            memory.Update(target, seconds);
            assigned.Add(id); targets.Add(target); _memory[id] = memory;
            foreach (var o in c.Members) _localHistory[(o.Camera, o.Role, o.LocalId)] = (id, seconds);
        }
        return new(targets.ToArray(), unresolved.ToArray());
    }
}
