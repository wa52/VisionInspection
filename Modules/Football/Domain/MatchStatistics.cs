namespace VisionInspection.Detection.Football;

public sealed record MatchSnapshot(double ASeconds, double BSeconds, double UnknownSeconds, double InactiveSeconds, int AAttacks, int BAttacks,
    int ADangerous, int BDangerous, string Possession, int CandidateEvents, Dictionary<string, int> Confirmed)
{
    public double APercent => ASeconds + BSeconds > 0 ? ASeconds * 100 / (ASeconds + BSeconds) : 0;
    public double BPercent => ASeconds + BSeconds > 0 ? BSeconds * 100 / (ASeconds + BSeconds) : 0;
}

public sealed class MatchStatistics
{
    private string _stream = "", _owner = "Unknown", _candidate = "Unknown", _previousKnown = "Unknown";
    private double? _lastSeconds;
    private double _candidateSince, _lastKnown, _a, _b, _unknown, _inactive;
    private bool _wasLive = true;
    private bool _attack, _danger;
    private readonly int[] _attacks = new int[2], _dangerous = new int[2];
    public void Reset()
    {
        _stream = ""; _owner = _candidate = _previousKnown = "Unknown"; _lastSeconds = null;
        _candidateSince = _lastKnown = _a = _b = _unknown = _inactive = 0; _attack = _danger = false; _wasLive = true;
        Array.Clear(_attacks); Array.Clear(_dangerous);
    }

    public MatchSnapshot Update(string stream, double seconds, IReadOnlyList<FootballTrack> tracks, FootballRules rules,
        IReadOnlyList<MatchEvent> events, bool live = true, string? imagePossession = null)
    {
        if (string.IsNullOrWhiteSpace(stream) || !double.IsFinite(seconds) || seconds < 0) throw new ArgumentException("需要有效视频流编号和时间戳");
        if (_stream != stream || _lastSeconds > seconds) Reset();
        _stream = stream;
        if (_lastSeconds == seconds) return Snapshot(seconds, events);
        var dt = _lastSeconds.HasValue ? seconds - _lastSeconds.Value : 0;
        var raw = "Unknown";
        if (imagePossession != null && imagePossession is not ("A" or "B" or "Unknown")) throw new ArgumentException("画面球权归属无效");
        FootballTrack? ball = null;
        var balls = tracks.Where(t => FootballData.IsBall(t.ClassName) && t.FieldX.HasValue && t.FieldY.HasValue).ToArray();
        if (live && balls.Length == 1)
        {
            ball = balls[0];
            if (ball.FieldX >= 0 && ball.FieldX <= rules.Length && ball.FieldY >= 0 && ball.FieldY <= rules.Width)
            {
                double Distance(string team) => tracks.Where(t => t.Team == team && FootballData.IsPlayer(t.ClassName) && t.FieldX.HasValue && t.FieldY.HasValue)
                    .Select(t => Math.Sqrt(Math.Pow(t.FieldX!.Value - ball.FieldX!.Value, 2) + Math.Pow(t.FieldY!.Value - ball.FieldY!.Value, 2)))
                    .DefaultIfEmpty(double.PositiveInfinity).Min();
                var a = Distance("A"); var b = Distance("B");
                if (Math.Min(a, b) <= rules.PossessionRadius && Math.Abs(a - b) >= rules.AmbiguityDistance) raw = a < b ? "A" : "B";
            }
        }
        if (imagePossession != null) raw = live ? imagePossession : "Unknown";
        if (dt > rules.MaxFrameGap) { _candidate = "Unknown"; _owner = _previousKnown = "Unknown"; _attack = _danger = false; }
        if (raw != _candidate) { _candidate = raw; _candidateSince = seconds; }
        var now = raw != "Unknown" && seconds - _candidateSince + 1e-9 >= rules.ConfirmSeconds ? raw : "Unknown";
        if (_lastSeconds.HasValue)
        {
            if (!live || !_wasLive) _inactive += dt;
            else if (dt <= rules.MaxFrameGap && now == _owner && now == "A") _a += dt;
            else if (dt <= rules.MaxFrameGap && now == _owner && now == "B") _b += dt;
            else _unknown += dt;
        }
        if (!live || (now == "Unknown" && seconds - _lastKnown > rules.UnknownTimeout))
        { _previousKnown = "Unknown"; _attack = _danger = false; }
        if (now != "Unknown" && ball != null && imagePossession == null)
        {
            if (now != _previousKnown) { _attack = _danger = false; _previousKnown = now; }
            _lastKnown = seconds;
            var progress = (now == "A") == rules.APositive ? ball.FieldX!.Value : rules.Length - ball.FieldX!.Value;
            var team = now == "A" ? 0 : 1;
            if (progress >= rules.Length / 2 && !_attack) { _attacks[team]++; _attack = true; }
            if (_attack && !_danger && progress >= rules.Length - rules.DangerDepth
                && Math.Abs(ball.FieldY!.Value - rules.Width / 2) <= rules.DangerWidth / 2)
            { _dangerous[team]++; _danger = true; }
        }
        _owner = now; _lastSeconds = seconds; _wasLive = live;
        return Snapshot(seconds, events);
    }

    private MatchSnapshot Snapshot(double seconds, IReadOnlyList<MatchEvent> events)
    {
        var confirmed = new Dictionary<string, int>();
        foreach (var team in new[] { "A", "B" })
        {
            var current = events.Where(e => e.Team == team && e.Status == "confirmed" && e.Seconds <= seconds).ToArray();
            foreach (var type in new[] { "goal", "yellow", "corner" }) confirmed[$"{type}_{team}"] = current.Count(e => e.Type == type);
            var sentOff = current.Where(e => e.Type == "red" && !string.IsNullOrWhiteSpace(e.PlayerId)).Select(e => e.PlayerId).ToHashSet();
            foreach (var player in current.Where(e => e.Type == "yellow" && !string.IsNullOrWhiteSpace(e.PlayerId)).GroupBy(e => e.PlayerId))
                if (player.Count() >= 2) sentOff.Add(player.Key);
            confirmed[$"red_{team}"] = sentOff.Count + current.Count(e => e.Type == "red" && string.IsNullOrWhiteSpace(e.PlayerId));
        }
        return new(_a, _b, _unknown, _inactive, _attacks[0], _attacks[1], _dangerous[0], _dangerous[1], _owner,
            events.Count(e => e.Status == "candidate" && e.Seconds <= seconds), confirmed);
    }
}
