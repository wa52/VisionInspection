using ByteTrack.Matching;
using OpenCvSharp;

namespace VisionInspection.Detection.Football;

// Bounded tracklet stitching, not a replacement for ByteTrack or a neural ReID model.
internal sealed class FootballTrackContinuity
{
    private sealed class Memory
    {
        public required FootballTrack Last;
        public Scalar? Color;
        public long Frame;
        public double Vx, Vy;
        public int? ByteId;
        public bool Confirmed;
        public float[]? Embedding;
        public readonly JerseyVotes Jersey = new();
    }

    private readonly List<Memory> _memory = [];
    private List<FootballTrack> _last = [];
    private string _stream = "";
    private long _frame = -1;
    private Size _size;
    private int _nextId;
    private readonly Dictionary<int, (JerseyVotes Votes, long Frame)> _numberTracklets = [];
    public int RecoveredCount { get; private set; }
    public int ReassociatedCount { get; private set; }
    public int AppearanceRecoveredCount { get; private set; }

    public void Reset()
    {
        _memory.Clear(); _last = []; _stream = ""; _frame = -1; _nextId = 0; RecoveredCount = 0; ReassociatedCount = 0; AppearanceRecoveredCount = 0;
        _numberTracklets.Clear();
    }

    public List<FootballTrack> Update(Mat image, IReadOnlyList<YoloDetection> raw, IReadOnlyList<FootballTrack> tracked,
        string stream, long frame, double high, double low, int maxGap, CameraTransform? cameraMotion = null,
        IdentityEvidence?[]? evidence = null, int reidGap = 75)
    {
        if (stream != _stream || frame < _frame || image.Size() != _size) Reset();
        if (frame == _frame) return [.. _last];
        _stream = stream; _size = image.Size(); _frame = frame; RecoveredCount = 0; ReassociatedCount = 0;
        AppearanceRecoveredCount = 0;
        _memory.RemoveAll(m => frame - m.Frame > (evidence != null && m.Embedding != null ? Math.Max(maxGap, reidGap) : maxGap));
        if (cameraMotion is { } h) foreach (var m in _memory)
        {
            m.Last = h.Apply(m.Last);
            (m.Vx, m.Vy) = (h.A * m.Vx + h.B * m.Vy, h.C * m.Vx + h.D * m.Vy);
        }
        var observations = raw.Where(d => d.Conf >= low).Select(d => new FootballTrack
        {
            ClassName = d.Class, Confidence = d.Conf, Cx = d.Cx, Cy = d.Cy, Width = d.W, Height = d.H
        }).ToArray();
        if (evidence != null && evidence.Length != observations.Length) throw new ArgumentException("身份特征和观测数量不一致。");
        var colors = observations.Select(t => ShirtColor.SampleLab(image, t,
            excludeGreen: !t.ClassName.Equals("goalkeeper", StringComparison.OrdinalIgnoreCase) && t.ClassName != "守门员")).ToArray();
        // Attach Kalman outputs to one current observation each. Only raw boxes are published.
        var costs = new double[observations.Length, tracked.Count];
        for (var i = 0; i < observations.Length; i++) for (var j = 0; j < tracked.Count; j++)
            costs[i, j] = SameClass(observations[i], tracked[j]) ? 1 - Iou(observations[i], tracked[j]) : 10;
        var byteIds = observations.Length > 0 && tracked.Count > 0 ? Lapjv.Solve(costs, .85).Item1 : Enumerable.Repeat(-1, observations.Length).ToArray();
        foreach (var key in _numberTracklets.Where(p => frame - p.Value.Frame > reidGap).Select(p => p.Key).ToArray()) _numberTracklets.Remove(key);
        if (evidence != null) for (var i = 0; i < observations.Length; i++)
        {
            if (byteIds[i] < 0 || evidence[i] == null) continue;
            var id = tracked[byteIds[i]].Id;
            var votes = _numberTracklets.GetValueOrDefault(id).Votes ?? new JerseyVotes();
            votes.Add(evidence[i]); _numberTracklets[id] = (votes, frame);
            evidence[i] = evidence[i]! with { ConfirmedNumber = votes.Confirmed };
        }
        var assigned = new Memory?[observations.Length];
        var used = new HashSet<Memory>();
        for (var i = 0; i < observations.Length; i++)
        {
            if (byteIds[i] < 0) continue;
            var id = tracked[byteIds[i]].Id;
            var existing = _memory.FirstOrDefault(m => m.ByteId == id);
            if (existing != null && !used.Contains(existing) && Cost(existing, observations[i], colors[i], frame, primary: true) < 1
                && (evidence?[i]?.Embedding is not { } feature || existing.Embedding == null || Cosine(existing.Embedding, feature) < .45)
                && !(existing.Jersey.Confirmed is { } oldNumber && evidence?[i]?.ConfirmedNumber is { } newNumber && oldNumber != newNumber))
            { assigned[i] = existing; used.Add(existing); }
        }
        if (evidence == null || !evidence.Any(e => e?.Embedding != null)) CorrectCrossingAliases(assigned, observations, colors, frame);

        var pending = Enumerable.Range(0, observations.Length).Where(i => assigned[i] == null).ToArray();
        var available = _memory.Where(m => !used.Contains(m) && frame - m.Frame <= Math.Min(8, maxGap)).ToArray();
        var recoveryCosts = new double[pending.Length, available.Length];
        for (var i = 0; i < pending.Length; i++) for (var j = 0; j < available.Length; j++)
            recoveryCosts[i, j] = evidence?[pending[i]]?.Embedding != null && available[j].Embedding != null
                ? 10 : Cost(available[j], observations[pending[i]], colors[pending[i]], frame, primary: false);
        if (pending.Length > 0 && available.Length > 0)
        {
            var matches = Lapjv.Solve(recoveryCosts, .85).Item1;
            for (var i = 0; i < matches.Length; i++)
            {
                var j = matches[i]; if (j < 0) continue;
                var cost = recoveryCosts[i, j];
                // Both sides must have a distinct best match: same-kit crowds must not be forcibly merged.
                if (Enumerable.Range(0, available.Length).Any(k => k != j && recoveryCosts[i, k] < cost + .15)
                    || Enumerable.Range(0, pending.Length).Any(k => k != i && recoveryCosts[k, j] < cost + .15)) continue;
                assigned[pending[i]] = available[j]; used.Add(available[j]); RecoveredCount++;
            }
        }

        // Second-stage appearance recovery uses only unmatched observations and inactive identities.
        // Require a distinctive best match on both sides; identical kits are not unique identities.
        if (evidence != null)
        {
            var pendingAppearance = Enumerable.Range(0, observations.Length).Where(i => assigned[i] == null && evidence[i]?.Embedding != null).ToArray();
            var candidates = _memory.Where(m => !used.Contains(m) && m.Embedding != null && frame - m.Frame <= reidGap).ToArray();
            var appearanceCosts = new double[pendingAppearance.Length, candidates.Length];
            for (var i = 0; i < pendingAppearance.Length; i++) for (var j = 0; j < candidates.Length; j++)
            {
                appearanceCosts[i, j] = AppearanceCost(candidates[j], observations[pendingAppearance[i]], colors[pendingAppearance[i]], evidence[pendingAppearance[i]]!, frame);
            }
            if (pendingAppearance.Length > 0 && candidates.Length > 0)
            {
                var matches = FootballRecoveryMatcher.Match(appearanceCosts, .25, .08);
                for (var i = 0; i < matches.Length; i++)
                {
                    var j = matches[i]; if (j < 0) continue;
                    var cost = appearanceCosts[i, j];
                    if (Enumerable.Range(0, candidates.Length).Any(k => k != j && appearanceCosts[i, k] < cost + .08)
                        || Enumerable.Range(0, pendingAppearance.Length).Any(k => k != i && appearanceCosts[k, j] < cost + .08)) continue;
                    assigned[pendingAppearance[i]] = candidates[j]; used.Add(candidates[j]); AppearanceRecoveredCount++;
                }
            }
        }

        var output = new List<FootballTrack>();
        for (var i = 0; i < observations.Length; i++)
        {
            var t = observations[i]; var memory = assigned[i];
            if (memory == null)
            {
                if (t.Confidence < high) continue;
                memory = new() { Last = t with { Id = ++_nextId }, Frame = frame, Color = colors[i] };
                _memory.Add(memory);
            }
            else
            {
                var dt = frame - memory.Frame;
                memory.Vx = .6 * ((t.Cx - memory.Last.Cx) / dt) + .4 * memory.Vx;
                memory.Vy = .6 * ((t.Cy - memory.Last.Cy) / dt) + .4 * memory.Vy;
                memory.Frame = frame;
                if (colors[i] is Scalar color) memory.Color = memory.Color is Scalar previous
                    ? new Scalar(previous.Val0 * .8 + color.Val0 * .2, previous.Val1 * .8 + color.Val1 * .2, previous.Val2 * .8 + color.Val2 * .2) : color;
            }
            if (byteIds[i] >= 0)
            {
                var byteId = tracked[byteIds[i]].Id;
                // A rejected/switching ByteTrack ID must not remain an alias on two identities.
                foreach (var other in _memory.Where(m => m != memory && m.ByteId == byteId)) other.ByteId = null;
                memory.ByteId = byteId; memory.Confirmed = true;
            }
            if (evidence?[i] is { } identity)
            {
                if (identity.Embedding is { } vector)
                {
                    var blended = memory.Embedding == null ? vector.ToArray() : vector.Select((v, k) => .2f * v + .8f * memory.Embedding[k]).ToArray();
                    var norm = Math.Sqrt(blended.Sum(v => (double)v * v));
                    if (norm > 1e-8) memory.Embedding = blended.Select(v => (float)(v / norm)).ToArray();
                }
                memory.Jersey.Add(identity);
            }
            memory.Last = t with { Id = memory.Last.Id, Role = memory.Confirmed ? "unassigned" : "person_observed", JerseyNumber = memory.Jersey.Confirmed };
            output.Add(memory.Last);
        }
        // Bound memory even on adversarial input streams with many new candidates per frame.
        if (_memory.Count > 4096) _memory.RemoveRange(0, _memory.Count - 4096);
        _last = output;
        return [.. output];
    }

    private static double AppearanceCost(Memory m, FootballTrack t, Scalar? color, IdentityEvidence evidence, long frame)
    {
        if (!SameClass(m.Last, t) || m.Embedding == null || evidence.Embedding == null || m.Color == null || color == null) return 10;
        if (m.Jersey.Confirmed is { } oldNumber && evidence.ConfirmedNumber is { } newNumber && oldNumber != newNumber) return 10;
        var gap = frame - m.Frame;
        if (gap <= 0 || Math.Max(t.Height / m.Last.Height, m.Last.Height / t.Height) > 1.8) return 10;
        var radius = m.Last.Height * Math.Min(5, 1 + gap * .15);
        var distance = Math.Sqrt(Math.Pow(t.Cx - m.Last.Cx - m.Vx * Math.Min(gap, 8), 2) + Math.Pow(t.Cy - m.Last.Cy - m.Vy * Math.Min(gap, 8), 2));
        if (distance > radius || Math.Sqrt(Math.Pow(m.Color.Value.Val1 - color.Value.Val1, 2) + Math.Pow(m.Color.Value.Val2 - color.Value.Val2, 2)) > 35) return 10;
        // A single OCR guess never provides positive identity evidence; confirmed number stays tracklet-local.
        return Math.Max(0, Cosine(m.Embedding, evidence.Embedding) + .025 * distance / Math.Max(1, radius)
            - (m.Jersey.Confirmed != null && m.Jersey.Confirmed == evidence.ConfirmedNumber ? .02 : 0));
    }
    internal static double Cosine(float[] a, float[] b)
    {
        if (a.Length != b.Length || a.Length == 0 || a.Any(v => !float.IsFinite(v)) || b.Any(v => !float.IsFinite(v))) return 10;
        var aa = Math.Sqrt(a.Sum(v => (double)v * v)); var bb = Math.Sqrt(b.Sum(v => (double)v * v));
        return aa < 1e-8 || bb < 1e-8 ? 10 : Math.Clamp(1 - a.Select((v, i) => (double)v * b[i]).Sum() / aa / bb, 0, 2);
    }

    private void CorrectCrossingAliases(Memory?[] assigned, FootballTrack[] observations, Scalar?[] colors, long frame)
    {
        var primary = Enumerable.Range(0, assigned.Length).Where(i => assigned[i] != null).ToArray();
        var participants = new HashSet<int>();
        for (var i = 0; i < primary.Length; i++) for (var j = i + 1; j < primary.Length; j++)
            if (Crossing(assigned[primary[i]]!, assigned[primary[j]]!, frame))
            { participants.Add(primary[i]); participants.Add(primary[j]); }
        if (participants.Count == 0) return;
        var rows = primary.Where(participants.Contains).ToArray();
        var memories = rows.Select(i => assigned[i]!).ToArray();
        var costs = new double[rows.Length, rows.Length];
        for (var i = 0; i < rows.Length; i++) for (var j = 0; j < rows.Length; j++)
            costs[i, j] = i == j ? Cost(memories[j], observations[rows[i]], colors[rows[i]], frame, primary: true)
                : Crossing(memories[i], memories[j], frame) ? Cost(memories[j], observations[rows[i]], colors[rows[i]], frame, primary: false) : 10;
        var allowed = (double[,])costs.Clone();
        var alternatives = false;
        for (var i = 0; i < rows.Length; i++) for (var j = 0; j < rows.Length; j++)
        {
            if (i == j) continue;
            var cost = costs[i, j];
            if (cost >= .85 || cost + .15 >= costs[i, i]
                || Enumerable.Range(0, rows.Length).Any(k => k != j && costs[i, k] < cost + .15)
                || Enumerable.Range(0, rows.Length).Any(k => k != i && costs[k, j] < cost + .15)) allowed[i, j] = 10;
            else alternatives = true;
        }
        if (!alternatives) return;
        // Keep every old assignment available. Only an unambiguous, lower-cost permutation may replace aliases.
        var matches = Lapjv.Solve(allowed, 1).Item1;
        if (matches.Any(j => j < 0)) return;
        for (var i = 0; i < rows.Length; i++)
        {
            assigned[rows[i]] = memories[matches[i]];
            if (matches[i] != i) ReassociatedCount++;
        }
    }

    private static bool Crossing(Memory a, Memory b, long frame)
    {
        var dot = a.Vx * b.Vx + a.Vy * b.Vy;
        if (dot >= 0 || !SameClass(a.Last, b.Last) || frame - a.Frame > 8 || frame - b.Frame > 8 || Math.Abs(a.Frame - b.Frame) > 1) return false;
        var speedA = Math.Sqrt(a.Vx * a.Vx + a.Vy * a.Vy); var speedB = Math.Sqrt(b.Vx * b.Vx + b.Vy * b.Vy);
        return speedA > Math.Max(.5, a.Last.Height * .04) && speedB > Math.Max(.5, b.Last.Height * .04)
            && dot < -.25 * speedA * speedB && Iou(a.Last, b.Last) >= .15;
    }

    private static double Cost(Memory m, FootballTrack t, Scalar? color, long frame, bool primary)
    {
        if (!SameClass(m.Last, t)) return 10;
        var gap = frame - m.Frame;
        var scale = Math.Max(t.Height / m.Last.Height, m.Last.Height / t.Height);
        if (scale > 1.8) return 10;
        var radius = Math.Max(12, m.Last.Height * (.65 + Math.Min(gap, 8) * .12));
        var distance = Math.Sqrt(Math.Pow(t.Cx - m.Last.Cx - m.Vx * gap, 2) + Math.Pow(t.Cy - m.Last.Cy - m.Vy * gap, 2));
        if (distance > radius) return 10;
        // Torso crops alternate between sunlit fabric and shaded folds. Chroma is more stable than lightness.
        var colorDistance = m.Color is Scalar a && color is Scalar b
            ? Math.Sqrt(Math.Pow((a.Val0 - b.Val0) * .25, 2) + Math.Pow(a.Val1 - b.Val1, 2) + Math.Pow(a.Val2 - b.Val2, 2)) : (double?)null;
        if ((!primary && colorDistance == null) || colorDistance > (primary ? 60 : 42)) return 10;
        return .6 * distance / radius + .25 * (colorDistance ?? 0) / 42 + .15 * Math.Log(scale) / Math.Log(1.8);
    }

    private static bool SameClass(FootballTrack a, FootballTrack b) => a.ClassName.Equals(b.ClassName, StringComparison.OrdinalIgnoreCase);
    private static double Iou(FootballTrack a, FootballTrack b)
    {
        var w = Math.Max(0, Math.Min(a.Cx + a.Width / 2, b.Cx + b.Width / 2) - Math.Max(a.Cx - a.Width / 2, b.Cx - b.Width / 2));
        var h = Math.Max(0, Math.Min(a.Cy + a.Height / 2, b.Cy + b.Height / 2) - Math.Max(a.Cy - a.Height / 2, b.Cy - b.Height / 2));
        return w * h / Math.Max(1, a.Width * a.Height + b.Width * b.Height - w * h);
    }
}
