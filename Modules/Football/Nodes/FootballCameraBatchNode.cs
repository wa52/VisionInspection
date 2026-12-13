using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using VisionInspection.Models;
using VisionInspection.Plugins;

namespace VisionInspection.Modules.Football;

/// <summary>Bounded multi-camera scheduling, with independent per-camera models and tracking state.</summary>
public sealed class FootballCameraBatchNode : IModelNode, IPluginRuntime
{
    public static readonly IReadOnlyList<ParamDef> Definitions = [
        .. Enumerable.Range(1, 6).Select(i => new ParamDef { Key = $"source{i}", Label = $"机位{i}图像来源", Kind = "nodesource", Default = "" }),
        .. FootballMultiCameraNode.Definitions.Skip(6),
        .. FootballDetectionNode.StaticParamDefs.Where(p => p.Key != "source").Select(p => new ParamDef {
            Key = p.Key, Label = p.Label, Kind = p.Kind, Choices = p.Choices, Default = p.Key == "cpu_threads" ? "1" : p.Default }),
        new() { Key = "parallelism", Label = "最大并行机位数", Kind = "int", Default = "3" }
    ];
    private readonly Dictionary<string, string> _params = Definitions.ToDictionary(d => d.Key, d => d.Default ?? "");
    private readonly Dictionary<int, FootballDetectionNode> _detectors = new();
    private readonly Dictionary<int, FootballTrackingNode> _trackers = new();
    private FootballMultiCameraNode? _fusion;
    private PluginInitializationContext _initialization = new(Directory.GetCurrentDirectory(), _ => { });
    public FootballCameraBatchNode(string name, Dictionary<string, string>? init = null)
    { Name = name; if (init != null) foreach (var pair in init) _params[pair.Key] = pair.Value; }
    public string Name { get; set; }
    public string Type => "FootballCameraBatch";
    public bool Enabled { get; set; } = true;
    public IReadOnlyList<ParamDef> ParamDefs => Definitions;
    public IReadOnlyDictionary<string, string> Params => _params;
    public void SetParam(string key, string value)
    { if (_params.GetValueOrDefault(key) == value) return; _params[key] = value; Dispose(); }
    private int[] Sources()
    {
        var sources = Enumerable.Range(1, 6).Where(i => !string.IsNullOrWhiteSpace(_params[$"source{i}"])).ToArray();
        if (sources.Length < 2 || sources.Select(i => _params[$"source{i}"]).Distinct().Count() != sources.Length)
            throw new InvalidDataException("并行足球检测需要至少两个不同的图像来源。");
        var degree = FootballData.Number(_params, "parallelism", 3, 1, 6);
        if (degree != Math.Truncate(degree)) throw new InvalidDataException("并行机位数必须为整数。");
        return sources;
    }
    public void Initialize(PluginInitializationContext context)
    { _initialization = context; Prepare(Sources()); }
    private void Prepare(int[] sources)
    {
        if (_fusion != null) return;
        try
        {
            foreach (var i in sources)
            {
                var config = FootballDetectionNode.StaticParamDefs.ToDictionary(p => p.Key,
                    p => p.Key == "source" ? "input" : _params[p.Key]);
                var detector = new FootballDetectionNode($"{Name}/cam{i}", config); _detectors[i] = detector;
                detector.Initialize(_initialization);
                _trackers[i] = new($"{Name}/track{i}", new() { ["source"] = "detection", ["high_conf"] = "0.25", ["low_conf"] = "0.1" });
            }
            var fusionConfig = FootballMultiCameraNode.Definitions.ToDictionary(p => p.Key,
                p => p.Key.StartsWith("source", StringComparison.Ordinal) ? "" : _params[p.Key]);
            // Source images are already transformed before both inference and fusion.
            fusionConfig["mirrored"] = "";
            foreach (var i in sources) fusionConfig[$"source{i}"] = $"cam{i}";
            _fusion = new(Name + "/fusion", fusionConfig); _fusion.Initialize(_initialization);
        }
        catch { Dispose(); throw; }
    }
    public NodeResult Run(Mat bgr, PipelineRunContext context)
    {
        var sources = Sources();
        var mirrors = _params["mirrored"].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => int.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToHashSet();
        if (mirrors.Any(i => i is < 1 or > 6)) throw new InvalidDataException("翻转机位编号必须为1至6。");
        var inputs = new Dictionary<int, (Mat Image, NodeResult Result)>();
        var times = new List<double>(); var streams = new HashSet<string>();
        foreach (var i in sources)
        {
            var source = _params[$"source{i}"];
            if (!context.Images.TryGetValue(source, out var image) || image.Empty() || !context.Results.TryGetValue(source, out var result)
                || !double.TryParse(result.Values.GetValueOrDefault("timestamp_ms"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms)
                || !double.IsFinite(ms) || ms < 0 || !long.TryParse(result.Values.GetValueOrDefault("frame_index"), out var frame) || frame < 0
                || string.IsNullOrWhiteSpace(result.Values.GetValueOrDefault("stream_id")) || !streams.Add(result.Values["stream_id"]))
                throw new InvalidDataException($"cam{i}缺少有效图像、独立视频流或帧时间。");
            times.Add(ms); inputs[i] = (image, result);
        }
        if (times.Max() - times.Min() > FootballData.Number(_params, "max_skew_ms", 20, 0, 1000))
            throw new InvalidDataException("机位时间不同步，拒绝并行检测。");
        Prepare(sources);
        var outputs = new ConcurrentDictionary<int, (Mat Image, NodeResult Result)>();
        var timings = new ConcurrentDictionary<int, double>(); var owned = new ConcurrentBag<Mat>();
        var total = Stopwatch.StartNew();
        try
        {
            Parallel.ForEach(sources, new ParallelOptions { MaxDegreeOfParallelism = (int)FootballData.Number(_params, "parallelism", 3, 1, 6) }, i =>
            {
                try
                {
                    var timer = Stopwatch.StartNew(); var input = inputs[i]; var image = input.Image;
                    if (mirrors.Contains(i)) { image = new Mat(); owned.Add(image); Cv2.Flip(input.Image, image, FlipMode.Y); }
                    var local = new PipelineRunContext(image); local.Images["input"] = image; local.Results["input"] = input.Result;
                    var detected = _detectors[i].RunForBatch(image, local);
                    local.Images["detection"] = image; local.Results["detection"] = detected;
                    var tracked = _trackers[i].Run(image, local); if (tracked.OutputImage != null) owned.Add(tracked.OutputImage);
                    foreach (var key in new[] { "inference_ms", "inference_passes", "ball_search_mode", "ball_search_tiles", "person_duplicates_removed" })
                        if (detected.Values.TryGetValue(key, out var value)) tracked.Values["detector_" + key] = value;
                    outputs[i] = (image, tracked); timings[i] = timer.Elapsed.TotalMilliseconds;
                }
                catch (Exception error) { throw new InvalidOperationException($"{Name}/cam{i}: {error.Message}", error); }
            });
            var detectionTrackingWall = total.Elapsed.TotalMilliseconds;
            var combined = new PipelineRunContext(bgr);
            foreach (var i in sources) { combined.Images[$"cam{i}"] = outputs[i].Image; combined.Results[$"cam{i}"] = outputs[i].Result; }
            var fusionTimer = Stopwatch.StartNew(); var result = _fusion!.Run(bgr, combined);
            var fusionWall = fusionTimer.Elapsed.TotalMilliseconds;
            result.Values["camera_results_json"] = JsonSerializer.Serialize(sources.ToDictionary(i => $"t{i}", i => outputs[i].Result.Values));
            result.Values["camera_processing_ms_json"] = JsonSerializer.Serialize(timings.OrderBy(p => p.Key).ToDictionary(p => p.Key, p => p.Value));
            result.Values["batch_processing_ms"] = total.Elapsed.TotalMilliseconds.ToString("F2", CultureInfo.InvariantCulture);
            result.Values["detection_tracking_wall_ms"] = detectionTrackingWall.ToString("F2", CultureInfo.InvariantCulture);
            result.Values["fusion_wall_ms"] = fusionWall.ToString("F2", CultureInfo.InvariantCulture);
            result.Values["execution_provider"] = _params["execution_provider"];
            return result;
        }
        finally { foreach (var image in owned.Distinct()) image.Dispose(); }
    }
    public void Dispose()
    {
        foreach (var detector in _detectors.Values) detector.Dispose(); _detectors.Clear();
        foreach (var tracker in _trackers.Values) tracker.Dispose(); _trackers.Clear();
        _fusion?.Dispose(); _fusion = null;
    }
}
