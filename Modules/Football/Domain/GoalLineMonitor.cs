using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VisionInspection.Detection.Football;

public sealed record GoalLine(string Id, string Name, string ScoringTeam, FieldPoint Start, FieldPoint End, FieldPoint FieldSide, bool Enabled = true);
public sealed record GoalLineCalibration(int Version, int ImageWidth, int ImageHeight, GoalLine[] Lines)
{
    public static GoalLineCalibration Parse(string json, int width, int height)
    {
        var calibration = JsonSerializer.Deserialize<GoalLineCalibration>(json) ?? throw new InvalidDataException("球门线配置为空。");
        if (calibration.Version != 1 || calibration.ImageWidth <= 0 || calibration.ImageHeight <= 0 || width <= 0 || height <= 0
            || calibration.Lines == null || calibration.Lines.Length is < 1 or > 2
            || Math.Abs((double)width / height / ((double)calibration.ImageWidth / calibration.ImageHeight) - 1) > .01)
            throw new InvalidDataException("球门线版本、数量或图像比例无效，请在当前固定画面重新绘制。");
        var ids = new HashSet<string>();
        foreach (var line in calibration.Lines)
        {
            if (line == null || string.IsNullOrWhiteSpace(line.Id) || !ids.Add(line.Id) || line.ScoringTeam is not ("A" or "B")
                || new[] { line.Start, line.End, line.FieldSide }.Any(p => p == null || !double.IsFinite(p.X) || !double.IsFinite(p.Y) || p.X < 0 || p.X > 1 || p.Y < 0 || p.Y > 1))
                throw new InvalidDataException("球门线编号、计分球队或手绘点无效。");
            var geometry = new GoalGeometry(line, width, height);
            if (geometry.Length < 5 || Math.Abs(geometry.Distance(line.FieldSide.X * width, line.FieldSide.Y * height)) < 5)
                throw new InvalidDataException("两根门柱及场内方向点距离过近，请重新绘制。");
        }
        if (calibration.Lines.Length == 2)
        {
            var a = calibration.Lines[0]; var b = calibration.Lines[1];
            double Distance(FieldPoint p, FieldPoint q) => Math.Sqrt(Math.Pow((p.X - q.X) * width, 2) + Math.Pow((p.Y - q.Y) * height, 2));
            if ((Distance(a.Start, b.Start) < 5 && Distance(a.End, b.End) < 5) || (Distance(a.Start, b.End) < 5 && Distance(a.End, b.Start) < 5))
                throw new InvalidDataException("不能为两个球门重复绘制同一条球门线。");
        }
        return calibration;
    }
}

internal sealed class GoalGeometry
{
    private readonly double _x, _y, _tx, _ty, _nx, _ny;
    public double Length { get; }
    public GoalGeometry(GoalLine line, int width, int height)
    {
        _x = line.Start.X * width; _y = line.Start.Y * height;
        var dx = (line.End.X - line.Start.X) * width; var dy = (line.End.Y - line.Start.Y) * height;
        Length = Math.Sqrt(dx * dx + dy * dy);
        _tx = dx / Math.Max(Length, 1e-9); _ty = dy / Math.Max(Length, 1e-9);
        var sign = Math.Sign(-_ty * (line.FieldSide.X * width - _x) + _tx * (line.FieldSide.Y * height - _y));
        _nx = -_ty * sign; _ny = _tx * sign;
    }
    public double Distance(double x, double y) => _nx * (x - _x) + _ny * (y - _y);
    public (double Distance, double Radius, bool BetweenPosts) Project(FootballTrack ball, double margin)
    {
        var along = _tx * (ball.Cx - _x) + _ty * (ball.Cy - _y);
        var halfAlong = (Math.Abs(_tx) * ball.Width + Math.Abs(_ty) * ball.Height) / 2;
        return (Distance(ball.Cx, ball.Cy), (Math.Abs(_nx) * ball.Width + Math.Abs(_ny) * ball.Height) / 2,
            along - halfAlong >= margin && along + halfAlong <= Length - margin);
    }
}

public sealed record GoalMonitorRules(double Confidence = .5, double MarginPixels = 2, int ConfirmFrames = 2,
    double MaxGapSeconds = .25, double CrossingWindowSeconds = 1, double CooldownSeconds = 8, double MaxSpeedPixelsPerSecond = 1600);
public sealed record GoalCandidate(string Id, string StreamId, long FrameIndex, long EvidenceFrameIndex, double Seconds, string GoalId,
    string Team, int TrackId, double Confidence, double Cx, double Cy, double Width, double Height)
{
    public MatchEvent ToEvent() => new() { Id = Id, Seconds = Seconds, Team = Team, Type = "goal", Status = "candidate",
        Source = "goal_line_candidate", StreamId = StreamId, FrameIndex = FrameIndex,
        Note = $"二维球门线越线候选；球门={GoalId}，TrackId={TrackId}，证据帧={EvidenceFrameIndex}，置信度={Confidence:F3}；需核对横梁、机位与裁判判罚" };
}
public sealed record GoalMonitorResult(string Status, IReadOnlyList<GoalCandidate> Candidates, IReadOnlyList<GoalCandidate> NewCandidates);

public sealed class GoalLineMonitor
{
    private sealed class State
    {
        public bool Armed;
        public int TrackId, Behind;
        public double FrontSeconds, Confidence, LastTrigger = double.NegativeInfinity;
        public long CrossingFrame;
        public double CrossingSeconds;
        public void Clear() { Armed = false; TrackId = 0; Behind = 0; }
    }
    private readonly Dictionary<string, State> _states = new();
    private readonly List<GoalCandidate> _events = [];
    private string _stream = "", _status = "等待图像";
    private long _frame = -1;
    private double _seconds = -1;
    private FootballTrack? _previous;
    public void Reset() { _states.Clear(); _events.Clear(); _stream = ""; _frame = -1; _seconds = -1; _previous = null; }

    public GoalMonitorResult Update(string stream, long frame, double seconds, IReadOnlyList<FootballTrack> tracks,
        GoalLineCalibration calibration, int width, int height, GoalMonitorRules rules, bool live = true)
    {
        if (string.IsNullOrWhiteSpace(stream) || frame < 0 || !double.IsFinite(seconds) || seconds < 0) throw new InvalidDataException("自动事件需要有效流编号、帧号及视频时间戳。");
        if (!double.IsFinite(rules.Confidence) || rules.Confidence < 0 || rules.Confidence > 1 || rules.ConfirmFrames is < 2 or > 30
            || !double.IsFinite(rules.MaxGapSeconds) || rules.MaxGapSeconds <= 0 || !double.IsFinite(rules.MarginPixels) || rules.MarginPixels < 0
            || !double.IsFinite(rules.CrossingWindowSeconds) || rules.CrossingWindowSeconds < rules.MaxGapSeconds
            || !double.IsFinite(rules.CooldownSeconds) || rules.CooldownSeconds < rules.CrossingWindowSeconds
            || !double.IsFinite(rules.MaxSpeedPixelsPerSecond) || rules.MaxSpeedPixelsPerSecond <= 0) throw new InvalidDataException("自动事件阈值、确认帧数或时序规则无效。");
        GoalLineCalibration.Parse(JsonSerializer.Serialize(calibration), width, height);
        if (_stream != stream || frame < _frame || seconds < _seconds) Reset();
        if (frame == _frame)
        {
            if (seconds != _seconds) throw new InvalidDataException("同一帧号的时间戳不一致。");
            return new(_status, _events.ToArray(), []);
        }
        var dt = seconds - _seconds;
        if (_frame >= 0 && seconds <= _seconds) throw new InvalidDataException("不同帧必须有递增的视频时间戳。");
        if (tracks.Count > 1000 || tracks.Any(t => t.Id <= 0 || !double.IsFinite(t.Confidence) || t.Confidence < 0 || t.Confidence > 1
                || !double.IsFinite(t.Cx) || !double.IsFinite(t.Cy) || !double.IsFinite(t.Width) || !double.IsFinite(t.Height) || t.Width <= 0 || t.Height <= 0))
            throw new InvalidDataException("自动事件收到无效目标框。");
        var balls = tracks.Where(t => FootballData.IsBall(t.ClassName) && t.Confidence >= rules.Confidence).ToArray();
        var ball = balls.Length == 1 ? balls[0] : null;
        var discontinuous = dt > rules.MaxGapSeconds || ball == null || !live;
        if (_previous != null && ball != null)
        {
            var distance = Math.Sqrt(Math.Pow(ball.Cx - _previous.Cx, 2) + Math.Pow(ball.Cy - _previous.Cy, 2));
            discontinuous |= ball.Id != _previous.Id || distance > rules.MaxSpeedPixelsPerSecond * Math.Max(0, dt)
                || Math.Max(ball.Width / _previous.Width, _previous.Width / ball.Width) > 2.5
                || Math.Max(ball.Height / _previous.Height, _previous.Height / ball.Height) > 2.5;
        }
        if (discontinuous) foreach (var state in _states.Values) state.Clear();
        var added = new List<GoalCandidate>();
        _status = !live ? "非比赛中，暂停候选识别" : balls.Length == 0 ? "足球未检出或置信度不足" : balls.Length > 1 ? "多球候选，停止越线判断" : "监测中";
        if (ball != null && live)
        foreach (var line in calibration.Lines.Where(l => l.Enabled))
        {
            if (!_states.TryGetValue(line.Id, out var state)) _states[line.Id] = state = new();
            if (state.TrackId != ball.Id) { state.Clear(); state.TrackId = ball.Id; }
            var (distance, radius, between) = new GoalGeometry(line, width, height).Project(ball, rules.MarginPixels);
            if (!between) { state.Clear(); state.TrackId = ball.Id; continue; }
            if (distance - radius > rules.MarginPixels)
            {
                state.Armed = seconds - state.LastTrigger >= rules.CooldownSeconds;
                state.FrontSeconds = seconds; state.Confidence = ball.Confidence; state.Behind = 0;
            }
            else if (state.Armed && seconds - state.FrontSeconds <= rules.CrossingWindowSeconds && distance + radius < -rules.MarginPixels)
            {
                if (state.Behind++ == 0) { state.CrossingFrame = frame; state.CrossingSeconds = seconds; }
                state.Confidence = Math.Min(state.Confidence, ball.Confidence);
                if (state.Behind >= rules.ConfirmFrames)
                {
                    if (_events.Count >= 10000) throw new InvalidDataException("候选事件已达10000条，请导出并新建会话。");
                    var id = "goal_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{stream}|{line.Id}|{state.CrossingFrame}")))[..24];
                    var candidate = new GoalCandidate(id, stream, state.CrossingFrame, frame, state.CrossingSeconds, line.Id, line.ScoringTeam,
                        ball.Id, state.Confidence, ball.Cx, ball.Cy, ball.Width, ball.Height);
                    _events.Add(candidate); added.Add(candidate); state.LastTrigger = seconds; state.Clear();
                }
            }
            else { state.Behind = 0; if (seconds - state.FrontSeconds > rules.CrossingWindowSeconds) state.Clear(); }
        }
        _previous = live ? ball : null; _frame = frame; _seconds = seconds; _stream = stream;
        if (added.Count > 0) _status = "检测到越线候选，等待人工确认";
        return new(_status, _events.ToArray(), added);
    }
}
