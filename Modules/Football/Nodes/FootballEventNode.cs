using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using VisionInspection.Models;
using VisionInspection.Plugins;

namespace VisionInspection.Modules.Football;

public sealed class FootballEventNode : IModelNode, IPluginRuntime
{
    public static readonly IReadOnlyList<ParamDef> StaticParamDefs =
    [
        new() { Key = "source", Label = "足球跟踪来源", Kind = "nodesource", Default = "" },
        new() { Key = "auto_goal", Label = "自动越线候选", Kind = "choice", Choices = ["关闭", "开启"], Default = "关闭" },
        new() { Key = "fixed_camera", Label = "机位确认", Kind = "choice", Choices = ["未确认", "固定机位已确认"], Default = "未确认" },
        new() { Key = "play_state", Label = "比赛状态", Kind = "choice", Choices = ["比赛中", "死球", "暂停"], Default = "比赛中" },
        new() { Key = "confidence", Label = "足球最低置信度", Kind = "double", Default = "0.5" },
        new() { Key = "margin", Label = "越线安全余量 px", Kind = "double", Default = "2" },
        new() { Key = "confirm_frames", Label = "线后连续确认帧数", Kind = "int", Default = "2" },
        new() { Key = "max_gap", Label = "最大相邻帧间隔 s", Kind = "double", Default = "0.25" },
        new() { Key = "crossing_window", Label = "穿越确认窗口 s", Kind = "double", Default = "1" },
        new() { Key = "cooldown", Label = "同球门去重间隔 s", Kind = "double", Default = "8" },
        new() { Key = "max_speed", Label = "最大足球位移速度 px/s", Kind = "double", Default = "1600" },
        new() { Key = "save_evidence", Label = "保存候选证据", Kind = "choice", Choices = ["开启", "关闭"], Default = "开启" },
        new() { Key = "output_dir", Label = "候选证据目录", Kind = "folder", Default = "event_candidates" },
        new() { Key = "goal_lines_json", Label = "", Kind = "hidden", Default = "" }
    ];
    private readonly Dictionary<string, string> _params = StaticParamDefs.ToDictionary(p => p.Key, p => p.Default ?? "");
    private readonly GoalLineMonitor _monitor = new();
    private string _baseDirectory = Directory.GetCurrentDirectory();
    private Action<string>? _log;
    private string _evidencePath = "", _evidenceStream = "";
    private long _evidenceFrame = -1;
    public FootballEventNode(string name, Dictionary<string, string>? init = null)
    { Name = name; if (init != null) foreach (var pair in init) _params[pair.Key] = pair.Value; }
    public string Name { get; set; }
    public string Type => "FootballEvents";
    public bool Enabled { get; set; } = true;
    public IReadOnlyList<ParamDef> ParamDefs => StaticParamDefs;
    public IReadOnlyDictionary<string, string> Params => _params;
    public void Initialize(PluginInitializationContext context) { _baseDirectory = context.BaseDirectory; _log = context.Log; }
    public void SetParam(string key, string value)
    {
        if (_params.GetValueOrDefault(key) == value) return;
        _params[key] = value;
        if (key is not ("output_dir" or "save_evidence")) { _monitor.Reset(); _evidencePath = ""; _evidenceFrame = -1; _log?.Invoke($"[足球事件] {Name}: 配置改变，重置当前会话候选；已保存的证据文件保留。"); }
    }
    private double N(string key, double fallback, double min, double max) => FootballData.Number(_params, key, fallback, min, max);
    public NodeResult Run(Mat bgr, PipelineRunContext ctx)
    {
        var source = _params["source"];
        if (!ctx.Results.TryGetValue(source, out var upstream) || !ctx.Images.TryGetValue(source, out var image) || image.Empty()
            || !upstream.Values.TryGetValue("tracks_json", out var json)) throw new InvalidDataException("足球事件需要上游跟踪图像与tracks_json。");
        var streamId = upstream.Values.GetValueOrDefault("stream_id", "");
        if (_evidenceStream != streamId) { _evidenceStream = streamId; _evidencePath = ""; _evidenceFrame = -1; }
        if (_params["auto_goal"] is not ("开启" or "关闭") || _params["fixed_camera"] is not ("固定机位已确认" or "未确认")
            || _params["play_state"] is not ("比赛中" or "死球" or "暂停") || _params["save_evidence"] is not ("开启" or "关闭"))
            throw new InvalidDataException("足球事件开关、机位或比赛状态无效。");
        GoalMonitorResult result = new(_params["auto_goal"] == "关闭" ? "自动候选未启用" : "固定机位未确认，禁止越线判断", [], []);
        GoalLineCalibration? calibration = null;
        if (_params["auto_goal"] == "开启" && _params["fixed_camera"] == "固定机位已确认")
        {
            if (string.IsNullOrWhiteSpace(_params["goal_lines_json"])) throw new InvalidDataException("请先在球门线设置中手绘门柱与场内方向点。");
            calibration = GoalLineCalibration.Parse(_params["goal_lines_json"], image.Width, image.Height);
            if (!long.TryParse(upstream.Values.GetValueOrDefault("frame_index"), out var frame)
                || !double.TryParse(upstream.Values.GetValueOrDefault("timestamp_ms"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms))
                throw new InvalidDataException("足球事件需要视频帧号和时间戳，不能使用程序执行时间。");
            if (frame < _evidenceFrame) _evidencePath = "";
            _evidenceFrame = frame;
            var confirm = N("confirm_frames", 2, 2, 30);
            if (confirm != Math.Truncate(confirm)) throw new InvalidDataException("确认帧数必须是整数。");
            var rules = new GoalMonitorRules(N("confidence", .5, 0, 1), N("margin", 2, 0, 100), (int)confirm,
                N("max_gap", .25, .01, 2), N("crossing_window", 1, .05, 10), N("cooldown", 8, .05, 120), N("max_speed", 1600, 1, 50000));
            var tracked = JsonSerializer.Deserialize<List<FootballTrack>>(json) ?? [];
            var observed = upstream.Values.TryGetValue("ball_detections_json", out var raw)
                ? (JsonSerializer.Deserialize<List<YoloDetection>>(raw) ?? []).Where(d => FootballData.IsBall(d.Class) && d.Conf >= rules.Confidence).ToArray() : [];
            if (observed.Any(d => !double.IsFinite(d.Cx) || !double.IsFinite(d.Cy) || !double.IsFinite(d.W) || !double.IsFinite(d.H)
                || d.W <= 0 || d.H <= 0 || !float.IsFinite(d.Conf) || d.Conf > 1)) throw new InvalidDataException("当前帧足球原始检测框无效。");
            var balls = tracked.Where(t => FootballData.IsBall(t.ClassName) && t.Confidence >= rules.Confidence).ToArray();
            var matched = observed.Length == 1 && balls.Length == 1 && Overlap(balls[0], observed[0]) > .1;
            FootballTrack[] evidence = matched ? [balls[0] with { Cx = observed[0].Cx, Cy = observed[0].Cy, Width = observed[0].W,
                Height = observed[0].H, Confidence = Math.Min(balls[0].Confidence, observed[0].Conf) }] : [];
            result = _monitor.Update(upstream.Values.GetValueOrDefault("stream_id", ""), frame, ms / 1000,
                evidence, calibration, image.Width, image.Height, rules, _params["play_state"] == "比赛中");
            if (!matched && _params["play_state"] == "比赛中") result = result with { Status = observed.Length > 1 || balls.Length > 1
                ? "多球候选，停止越线判断" : "缺少当前帧匹配的足球实测框，禁止使用预测补判" };
            if (!calibration.Lines.Any(l => l.Enabled)) result = result with { Status = "全部球门已禁用" };
        }
        var inherited = FootballData.Events(upstream.Values.GetValueOrDefault("events_json", "[]"));
        var events = FootballData.MergeEvents(result.Candidates.Select(c => c.ToEvent()), inherited);
        var output = new NodeResult { OutputImage = image.Clone() };
        FootballData.CopyTiming(upstream, output);
        output.Values["tracks_json"] = json;
        output.Values["events_json"] = JsonSerializer.Serialize(events);
        output.Values["goal_candidates_json"] = JsonSerializer.Serialize(result.Candidates);
        output.Values["goal_candidate_count"] = result.Candidates.Count.ToString(CultureInfo.InvariantCulture);
        output.Values["goal_event_state"] = result.Status;
        output.Values["detection_summary"] = $"越线候选 {result.Candidates.Count}，本帧新增 {result.NewCandidates.Count} · {result.Status}";
        output.Values["status_semantics"] = "execution";
        output.Annotations.AddRange(upstream.Annotations);
        foreach (var line in calibration?.Lines.Where(l => l.Enabled) ?? []) output.Annotations.Add(new()
        {
            Polys = [[new((int)(line.Start.X * image.Width), (int)(line.Start.Y * image.Height)), new((int)(line.End.X * image.Width), (int)(line.End.Y * image.Height))]],
            Label = line.Name + " → " + line.ScoringTeam + "队（候选）", Kind = NodeShapeKind.Info
        });
        if (result.NewCandidates.Count > 0)
        {
            foreach (var candidate in result.NewCandidates) _log?.Invoke($"[越线候选] {Name}: {candidate.Id}, {candidate.Team}队, 首次越线帧={candidate.FrameIndex}, 证据帧={candidate.EvidenceFrameIndex}，待确认");
            if (_params["save_evidence"] == "开启")
            try
            {
                if (string.IsNullOrWhiteSpace(_params["output_dir"])) throw new InvalidDataException("候选证据目录为空。");
                var folder = Path.GetFullPath(Path.IsPathRooted(_params["output_dir"]) ? _params["output_dir"] : Path.Combine(_baseDirectory, _params["output_dir"]));
                Directory.CreateDirectory(folder);
                var session = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Name + upstream.Values["stream_id"])))[..16];
                var path = Path.Combine(folder, $"goal_candidates_{session}.json");
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { File.WriteAllText(temporary, JsonSerializer.Serialize(events, new JsonSerializerOptions { WriteIndented = true })); File.Move(temporary, path, true); }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
                _evidencePath = path;
                foreach (var candidate in result.NewCandidates)
                {
                    var png = Path.Combine(folder, $"{candidate.Id}_evidence_{candidate.EvidenceFrameIndex}.png");
                    if (!File.Exists(png) && !Cv2.ImWrite(png, image)) throw new IOException("候选证据图保存失败。");
                    File.WriteAllText(Path.ChangeExtension(png, ".json"), JsonSerializer.Serialize(candidate));
                }
            }
            catch (Exception ex) { output.Values["evidence_error"] = ex.Message; _log?.Invoke($"[候选存储] {Name}: {ex.Message}"); }
        }
        if (_evidencePath.Length > 0) output.Values["candidate_events_path"] = _evidencePath;
        return output;
    }
    private static double Overlap(FootballTrack track, YoloDetection box)
    {
        var left = Math.Max(track.Cx - track.Width / 2, box.Cx - box.W / 2);
        var top = Math.Max(track.Cy - track.Height / 2, box.Cy - box.H / 2);
        var right = Math.Min(track.Cx + track.Width / 2, box.Cx + box.W / 2);
        var bottom = Math.Min(track.Cy + track.Height / 2, box.Cy + box.H / 2);
        var intersection = Math.Max(0, right - left) * Math.Max(0, bottom - top);
        return intersection / Math.Max(1e-9, track.Width * track.Height + box.W * box.H - intersection);
    }
    public void Dispose() { _monitor.Reset(); _evidencePath = ""; _evidenceFrame = -1; }
}
