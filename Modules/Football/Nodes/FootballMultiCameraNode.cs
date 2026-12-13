using System.Globalization;
using System.IO;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using VisionInspection.Models;
using VisionInspection.Plugins;

namespace VisionInspection.Modules.Football;

public sealed class FootballMultiCameraNode : IModelNode, IPluginRuntime
{
    public static readonly IReadOnlyList<ParamDef> Definitions = [
        .. Enumerable.Range(1, 6).Select(i => new ParamDef { Key = $"source{i}", Label = $"机位{i}足球跟踪/分队来源", Kind = "nodesource", Default = "" }),
        new() { Key = "calibration", Label = "多机位标定JSON", Kind = "path", Default = "" },
        new() { Key = "mirrored", Label = "需水平翻转的机位编号（逗号分隔）", Kind = "text", Default = "" },
        new() { Key = "max_skew_ms", Label = "最大同步偏差(ms)", Kind = "double", Default = "20" },
        new() { Key = "radius", Label = "人员关联距离(m)", Kind = "double", Default = "1.2" },
        new() { Key = "ambiguity", Label = "关联歧义余量(m)", Kind = "double", Default = "0.25" },
        new() { Key = "ball_error", Label = "足球重投影上限(px)", Kind = "double", Default = "8" },
        new() { Key = "field_mark_guard", Label = "罚球点静态候选复核", Kind = "choice", Default = "开启", Choices = ["开启", "关闭"] },
        new() { Key = "pitch_length", Label = "球场长度(m，中心坐标)", Kind = "double", Default = "105" },
        new() { Key = "penalty_distance", Label = "罚球点距球门线(m)", Kind = "double", Default = "11" },
        new() { Key = "cross_reid", Label = "跨机位足球ReID（实验）", Kind = "choice", Default = "关闭", Choices = ["关闭", "开启"] },
        new() { Key = "cross_reid_model", Label = "跨机位ReID模型目录", Kind = "folder", Default = "" },
        new() { Key = "cross_reid_provider", Label = "跨机位ReID后端", Kind = "choice", Default = "CPU", Choices = ["CPU", "DirectML"] },
        new() { Key = "cross_reid_refresh_ms", Label = "稳定目标ReID刷新间隔(ms，0为逐帧)", Kind = "double", Default = "400" }
    ];
    private readonly Dictionary<string, string> _params = Definitions.ToDictionary(d => d.Key, d => d.Default ?? "");
    private readonly FootballMultiCameraFusion _fusion = new();
    private string _baseDirectory = Directory.GetCurrentDirectory();
    private FootballIdentityModels? _identity;
    private readonly FootballAppearanceSampler _appearanceSampler = new();
    public FootballMultiCameraNode(string name, Dictionary<string, string>? init = null)
    { Name = name; if (init != null) foreach (var p in init) _params[p.Key] = p.Value; }
    public string Name { get; set; }
    public string Type => "FootballMultiCamera";
    public bool Enabled { get; set; } = true;
    public IReadOnlyList<ParamDef> ParamDefs => Definitions;
    public IReadOnlyDictionary<string, string> Params => _params;
    public void SetParam(string key, string value) { _params[key] = value; Dispose(); }
    public void Dispose() { _fusion.Reset(); _identity?.Dispose(); _identity = null; _appearanceSampler.Clear(); }
    public void Initialize(PluginInitializationContext context) => _baseDirectory = context.BaseDirectory;
    public NodeResult Run(Mat bgr, PipelineRunContext context)
    {
        var sources = Enumerable.Range(1, 6).Where(i => !string.IsNullOrWhiteSpace(_params[$"source{i}"])).ToArray();
        if (sources.Length < 2 || sources.Select(i => _params[$"source{i}"]).Distinct().Count() != sources.Length)
            throw new InvalidDataException("请选择至少两个不同的足球跟踪来源。");
        if (string.IsNullOrWhiteSpace(_params["calibration"])) throw new InvalidDataException("请选择多机位标定JSON。");
        using var json = JsonDocument.Parse(File.ReadAllText(Path.GetFullPath(_params["calibration"], _baseDirectory)));
        var mirrors = _params["mirrored"].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => int.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToHashSet();
        if (mirrors.Any(i => i is < 1 or > 6)) throw new InvalidDataException("翻转机位编号必须为1至6。");
        var cameras = new Dictionary<string, FootballCameraCalibration>(); var observations = new List<CameraObservation>();
        if (_params["cross_reid"] is not ("关闭" or "开启")) throw new InvalidDataException("跨机位ReID开关无效。");
        if (_params["cross_reid"] == "开启" && _identity == null)
        {
            if (string.IsNullOrWhiteSpace(_params["cross_reid_model"])) throw new InvalidDataException("请选择跨机位ReID模型目录。");
            _identity = new(Path.GetFullPath(_params["cross_reid_model"], _baseDirectory), null, _params["cross_reid_provider"]);
        }
        var embedded = 0; var reused = 0; double appearanceMs = 0;
        var refresh = FootballData.Number(_params, "cross_reid_refresh_ms", 400, 0, 5000);
        var times = new List<double>(); var streams = new List<string>(); var streamIds = new HashSet<string>(); Mat? preview = null;
        var frames = new List<(int Index, bool Classified, FootballAppearanceSampler.Frame Frame)>();
        var normalizedImages = new List<Mat>();
        try
        {
            foreach (var i in sources)
            {
                var source = _params[$"source{i}"]; var key = $"cam{i}";
                if (!context.Results.TryGetValue(source, out var result) || !context.Images.TryGetValue(source, out var image) || image.Empty()
                    || !double.TryParse(result.Values.GetValueOrDefault("timestamp_ms"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms)
                    || !double.IsFinite(ms) || ms < 0 || string.IsNullOrWhiteSpace(result.Values.GetValueOrDefault("stream_id")))
                    throw new InvalidDataException($"{key}缺少足球跟踪结果、图像或时间戳。");
                if (!streamIds.Add(result.Values["stream_id"])) throw new InvalidDataException("多个机位引用了同一视频流，拒绝重复计数。");
                cameras[key] = new(json.RootElement.GetProperty(key)); times.Add(ms); streams.Add(key + ":" + result.Values["stream_id"]); preview ??= image;
                var classified = result.Values.TryGetValue("football_tracks_json", out var tracksJson);
                if (!classified && !result.Values.TryGetValue("tracks_json", out tracksJson)) throw new InvalidDataException($"{key}缺少跟踪数据。");
                var tracks = JsonSerializer.Deserialize<List<FootballTrack>>(tracksJson!) ?? [];
                if (classified && result.Values.TryGetValue("excluded_tracks_json", out var excludedJson))
                    tracks.AddRange((JsonSerializer.Deserialize<List<FootballTrack>>(excludedJson) ?? []).Where(t => t.Role == "referee"));
                if (tracks.Count > 1000 || tracks.Any(t => !double.IsFinite(t.Cx + t.Cy + t.Width + t.Height) || t.Width <= 0 || t.Height <= 0))
                    throw new InvalidDataException($"{key}跟踪框无效或数量过多。");
                var modelImage = image;
                if (_identity != null && image.Type() != MatType.CV_8UC3)
                {
                    modelImage = FootballData.NormalizeImage(image); normalizedImages.Add(modelImage);
                }
                frames.Add((i, classified, new(key, result.Values["stream_id"], ms, modelImage, tracks)));
            }
            double N(string key, double fallback, double min, double max) => FootballData.Number(_params, key, fallback, min, max);
            if (times.Max() - times.Min() > N("max_skew_ms", 20, 0, 1000)) throw new InvalidDataException("机位时间不同步，拒绝合并计数。");
            FootballAppearanceSampler.SampleResult[]? samples = null;
            if (_identity != null)
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                samples = _appearanceSampler.SampleMany(frames.Select(f => f.Frame).ToArray(), refresh, _identity.ObserveAppearanceBatch);
                appearanceMs = timer.Elapsed.TotalMilliseconds;
                embedded = samples.Sum(s => s.Fresh); reused = samples.Sum(s => s.Cached);
            }
            for (var camera = 0; camera < frames.Count; camera++)
            {
                var (i, classified, frame) = frames[camera]; var key = frame.Camera; var image = frame.Image;
                var tracks = frame.Tracks; var evidence = samples?[camera].Evidence;
                for (var index = 0; index < tracks.Count; index++)
                {
                    var t = tracks[index];
                    var role = classified ? t.Role is "player" or "goalkeeper" ? "player" : t.Role is "referee" or "ball" or "unassigned" ? t.Role : ""
                        : FootballData.IsBall(t.ClassName) ? "ball" : FootballData.IsReferee(t.ClassName) ? "referee" : FootballData.IsPlayer(t.ClassName) ? "player" : "";
                    if (t.Role == "person_observed") role = "unassigned";
                    if (role == "") continue;
                    if (!double.IsFinite(t.Cx + t.Cy + t.Width + t.Height) || t.Width <= 0 || t.Height <= 0)
                        throw new InvalidDataException($"{key}跟踪框坐标无效。");
                    var y = role == "ball" ? t.Cy : t.Cy + t.Height / 2;
                    if (role != "ball" && y >= image.Height - 1) role = "unassigned";
                    var x = mirrors.Contains(i) ? image.Width - 1 - t.Cx : t.Cx;
                    observations.Add(new(key, t.Id, role, t.Team, x, y, t.Confidence) { BodyX = x, BodyY = t.Cy, Appearance = evidence?[index]?.Embedding });
                }
            }
            if (_params["field_mark_guard"] is not ("开启" or "关闭")) throw new InvalidDataException("罚球点复核开关无效。");
            var fused = _fusion.Update(string.Join("|", streams), times.Average() / 1000, observations, cameras,
                N("radius", 1.2, .01, 5), N("ambiguity", .25, 0, 2), N("ball_error", 8, .1, 30),
                _params["field_mark_guard"] == "开启", N("pitch_length", 105, 60, 120), N("penalty_distance", 11, 1, 20));
            var output = new NodeResult { OutputImage = preview!.Clone() };
            output.Values["global_targets_json"] = JsonSerializer.Serialize(fused.Targets);
            output.Values["identity_aliases_json"] = JsonSerializer.Serialize(_fusion.IdentityAliases);
            output.Values["recent_separation_rejections"] = _fusion.RecentSeparationRejections.ToString(CultureInfo.InvariantCulture);
            output.Values["cross_reid_observations"] = embedded.ToString(CultureInfo.InvariantCulture);
            output.Values["cross_reid_cached_observations"] = reused.ToString(CultureInfo.InvariantCulture);
            output.Values["cross_reid_ms"] = appearanceMs.ToString("F2", CultureInfo.InvariantCulture);
            output.Values["cross_reid_model_calls"] = (embedded == 0 ? 0 : _identity?.AppearanceInferenceCalls ?? 0).ToString(CultureInfo.InvariantCulture);
            output.Values["cross_reid_prepare_ms"] = (embedded == 0 ? 0 : _identity?.AppearancePreprocessMilliseconds ?? 0).ToString("F2", CultureInfo.InvariantCulture);
            output.Values["cross_reid_model_ms"] = (embedded == 0 ? 0 : _identity?.AppearanceInferenceMilliseconds ?? 0).ToString("F2", CultureInfo.InvariantCulture);
            output.Values["suspected_field_mark_json"] = JsonSerializer.Serialize(_fusion.SuspectedMarkObservations);
            output.Values["unresolved_observations_json"] = JsonSerializer.Serialize(fused.Unresolved);
            foreach (var role in new[] { "player", "referee", "ball" })
                output.Values[$"global_{role}_count"] = fused.Targets.Count(t => t.Role == role).ToString(CultureInfo.InvariantCulture);
            output.Values["unresolved_count"] = fused.Unresolved.Length.ToString(CultureInfo.InvariantCulture);
            output.Values["raw_observation_count"] = observations.Count.ToString(CultureInfo.InvariantCulture);
            output.Values["fusion_state"] = fused.Unresolved.Length == 0 ? "试验性几何候选数，未通过准确度验收" : "存在待确认观测，候选数不代表总人数";
            output.Values["identity_scope"] = "会话内候选关联；歧义或遮挡后可能新建编号，不用于累计整场参赛人数";
            output.Values["counts_authoritative"] = "false";
            output.Values["ball_candidate_state"] = fused.Targets.Count(t => t.Role == "ball") > 1
                ? "存在多个空间位置不同的足球候选，可能含误检，不作为比赛用球数量" : "足球候选未经过整场准确度验收";
            output.Values["timestamp_ms"] = times.Average().ToString(CultureInfo.InvariantCulture);
            return output;
        }
        finally { foreach (var image in normalizedImages) image.Dispose(); }
    }
}
