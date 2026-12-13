using ByteTrack;

namespace VisionInspection.Detection.Tracking;

/// <summary>ByteTrack owns motion/association; this layer owns confirmation and once-only crossing state.</summary>
public sealed class WorkpieceTracker
{
    private sealed class State
    {
        public int Hits;
        public long LastFrame;
        public bool Confirmed, Armed, Pending, Submitted;
        public (double X, double Y) ArmPoint;
        public readonly Queue<(double X, double Y)> Trail = new();
    }
    private readonly Dictionary<int, ByteTracker> _trackers = new();
    private readonly Dictionary<int, State> _states = new();
    private readonly TrackingOptions _options;
    private long _frame;
    public WorkpieceTracker(TrackingOptions options) => _options = options;

    public IReadOnlyList<TrackedObject> Update(IReadOnlyList<YoloDetection> detections, int width, int height)
    {
        _frame++;
        foreach (var cls in detections.Select(d => d.ClassIndex).Distinct())
            if (!_trackers.ContainsKey(cls)) _trackers[cls] = new ByteTracker(new ByteTrackerConfig
            { TrackThresh = 0f, TrackBuffer = _options.LostFrames, MatchThresh = .8f }, frameRate: 30);
        var output = new List<TrackedObject>();
        foreach (var (cls, tracker) in _trackers)
        {
            var boxes = detections.Where(d => d.ClassIndex == cls).Select(d =>
                new ByteTrack.Detection(d.Cx - d.W / 2, d.Cy - d.H / 2, d.Cx + d.W / 2, d.Cy + d.H / 2, d.Conf)).ToList();
            foreach (var track in tracker.Update(boxes))
            {
                var b = track.Tlbr;
                var x = (b[0] + b[2]) / (2 * width);
                var y = (b[1] + b[3]) / (2 * height);
                if (!_states.TryGetValue(track.TrackId, out var state)) _states[track.TrackId] = state = new();
                state.Hits = state.LastFrame == _frame - 1 ? state.Hits + 1 : 1;
                state.LastFrame = _frame;
                state.Trail.Enqueue((x, y));
                while (state.Trail.Count > 30) state.Trail.Dequeue();
                state.Confirmed |= state.Hits >= _options.ConfirmFrames;
                var confirmed = state.Confirmed;
                var side = SignedDistance(x, y) * (_options.Reverse ? -1 : 1);
                if (confirmed && !state.Submitted)
                {
                    if (side > _options.Hysteresis)
                    {
                        state.Armed = true;
                        state.ArmPoint = (x, y);
                    }
                    else if (side < -_options.Hysteresis && state.Armed && CrossesSegment(state.ArmPoint, (x, y)))
                        state.Pending = true;
                }
                output.Add(new(track.TrackId, cls, x, y, (b[2] - b[0]) / width, (b[3] - b[1]) / height,
                    track.Score, confirmed, state.Armed, state.Pending, state.Submitted, state.Trail.Select(p => new TrackPoint(p.X, p.Y)).ToArray()));
            }
        }
        foreach (var id in _states.Where(s => _frame - s.Value.LastFrame > _options.LostFrames + 2).Select(s => s.Key).ToArray())
            _states.Remove(id);
        return output;
    }

    public void Accept(IEnumerable<int> ids)
    {
        foreach (var id in ids)
            if (_states.TryGetValue(id, out var s)) { s.Submitted = true; s.Pending = false; }
    }

    private double SignedDistance(double x, double y)
    {
        var l = _options.Line;
        return ((l.X2 - l.X1) * (y - l.Y1) - (l.Y2 - l.Y1) * (x - l.X1))
            / Math.Sqrt(Math.Pow(l.X2 - l.X1, 2) + Math.Pow(l.Y2 - l.Y1, 2));
    }

    private bool CrossesSegment((double X, double Y) a, (double X, double Y) b)
    {
        var d1 = SignedDistance(a.X, a.Y);
        var d2 = SignedDistance(b.X, b.Y);
        var t = d1 / (d1 - d2);
        var x = a.X + t * (b.X - a.X);
        var y = a.Y + t * (b.Y - a.Y);
        var l = _options.Line;
        var dx = l.X2 - l.X1; var dy = l.Y2 - l.Y1;
        var projection = ((x - l.X1) * dx + (y - l.Y1) * dy) / (dx * dx + dy * dy);
        return t >= 0 && t <= 1 && projection >= 0 && projection <= 1;
    }
}
