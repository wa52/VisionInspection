using System.Globalization;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection.Tracking;
using VisionInspection.Models;

namespace VisionInspection.Detection;

public sealed class RealtimeTrackingNode : IModelNode
{
    public static readonly IReadOnlyList<ParamDef> StaticParamDefs =
    [
        new() { Key = "source", Label = "图像来源", Kind = "nodesource", Default = "@input" },
        new() { Key = "model_dir", Label = "模型目录", Kind = "folder" },
        new() { Key = "confidence", Label = "目标置信度", Default = "0.5" },
        new() { Key = "classes", Label = "监测类别（逗号分隔，空为全部）", Default = "" },
        new() { Key = "confirm_frames", Label = "稳定确认帧数", Default = "3" },
        new() { Key = "lost_frames", Label = "允许丢失监测帧数", Default = "15" },
        new() { Key = "interval_ms", Label = "监测间隔 ms", Default = "33" },
        new() { Key = "hysteresis", Label = "触发滞回（图像比例）", Default = "0.01" },
        new() { Key = "direction", Label = "穿线方向（正向为线段右法向）", Kind = "choice", Default = "正向", Choices = ["正向", "反向"] },
        new() { Key = "queue_capacity", Label = "检测队列容量（满时报警停止）", Default = "8" },
        new() { Key = "monitor_roi", Kind = "hidden" },
        new() { Key = "trigger_line", Kind = "hidden" },
    ];
    private readonly Dictionary<string, string> _params;
    private YoloNode? _detector;
    private WorkpieceTracker? _tracker;
    private TrackingOptions? _options;
    private (int Width, int Height)? _frameSize;
    public RealtimeTrackingNode(string name, Dictionary<string, string>? init = null)
    {
        Name = name;
        _params = StaticParamDefs.Where(d => d.Default != null).ToDictionary(d => d.Key, d => d.Default!);
        if (init != null) foreach (var (k, v) in init) _params[k] = v;
    }
    public string Name { get; set; }
    public string Type => "RealtimeTracking";
    public bool Enabled { get; set; } = true;
    public IReadOnlyList<ParamDef> ParamDefs => StaticParamDefs;
    public IReadOnlyDictionary<string, string> Params => _params;
    public IReadOnlyList<TrackedObject> Tracks { get; private set; } = [];
    public int[] PendingIds => Tracks.Where(t => t.Pending && !t.Submitted).Select(t => t.Id).ToArray();
    public void SetParam(string key, string value) { _params[key] = value; Reset(); }
    public void Reset() { _detector?.Dispose(); _detector = null; _tracker = null; _frameSize = null; Tracks = []; }
    public void EnsureLoaded(string baseDir)
    {
        _options = TrackingOptions.Read(_params);
        _ = TrackingOptions.Number(_params, "confidence", .5, .1, 1);
        _ = TrackingOptions.Int(_params, "interval_ms", 33, 1, 10000);
        _ = TrackingOptions.Int(_params, "queue_capacity", 8, 1, 128);
        _tracker ??= new WorkpieceTracker(_options);
        _detector ??= new YoloNode(Name + ".监测", new() { ["model_dir"] = _params.GetValueOrDefault("model_dir", "") });
        _detector.EnsureLoaded(baseDir);
    }
    public NodeResult Run(Mat bgr, PipelineRunContext ctx)
    {
        var source = _params.GetValueOrDefault("source", "@input");
        var image = source == "@input" ? bgr : ctx.Images.GetValueOrDefault(source);
        if (image == null || image.Empty()) throw new InvalidOperationException("实时监测没有可用图像，请选择上游图像源");
        var size = (image.Width, image.Height);
        if (_frameSize is { } previous && previous != size)
            throw new InvalidOperationException("监测图像尺寸发生变化，请停止后重新启动以建立新的跟踪会话");
        _frameSize = size;
        if (_detector == null || _tracker == null || _options == null) throw new InvalidOperationException("实时监测模型未加载，请浏览选择模型目录");
        using var normalized = YoloNode.Normalize3ch(image);
        var region = _options.Region;
        var allowed = _params.GetValueOrDefault("classes", "").Split([',', '，', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var detections = _detector.Detect(normalized, (float)TrackingOptions.Number(_params, "confidence", .5, .1, 1))
            .Where(d => (allowed.Length == 0 || allowed.Contains(d.Class, StringComparer.OrdinalIgnoreCase))
                && d.Cx / image.Width >= region.X1 && d.Cx / image.Width <= region.X2
                && d.Cy / image.Height >= region.Y1 && d.Cy / image.Height <= region.Y2).ToArray();
        Tracks = _tracker.Update(detections, image.Width, image.Height);
        var output = new NodeResult { OutputImage = image.Clone() };
        output.Values["tracks"] = JsonSerializer.Serialize(Tracks);
        output.Values["track_count"] = Tracks.Count.ToString(CultureInfo.InvariantCulture);
        output.Values["trigger_ids"] = string.Join(",", PendingIds);
        output.Values["trigger_count"] = PendingIds.Length.ToString(CultureInfo.InvariantCulture);
        if (ctx.Results.TryGetValue(source, out var upstream))
            foreach (var key in new[] { "stream_id", "frame_index", "timestamp_ms", "fps" })
                if (upstream.Values.TryGetValue(key, out var value)) output.Values[key] = value;
        foreach (var t in Tracks)
        {
            var x = t.X * image.Width; var y = t.Y * image.Height;
            output.Annotations.Add(new() { Box = new Rect((int)(x - t.Width * image.Width / 2), (int)(y - t.Height * image.Height / 2),
                Math.Max(1, (int)(t.Width * image.Width)), Math.Max(1, (int)(t.Height * image.Height))),
                Label = $"ID {t.Id} · {(t.Submitted ? "已提交" : t.Pending ? "待提交" : t.Armed ? "跟踪中" : "待确认")} {t.Confidence:F2}" });
            if (t.Trail.Count > 1) output.Annotations.Add(new() { Polys = [t.Trail.Select(p => new Point(p.X * image.Width, p.Y * image.Height)).ToArray()] });
        }
        var line = _options.Line;
        output.Annotations.Add(new() { Polys = [[new(line.X1 * image.Width, line.Y1 * image.Height), new(line.X2 * image.Width, line.Y2 * image.Height)]], Label = "触发线" });
        return output;
    }
    public void Accept(IEnumerable<int> ids)
    {
        var accepted = ids.ToHashSet();
        _tracker?.Accept(accepted);
        Tracks = Tracks.Select(t => accepted.Contains(t.Id) ? t with { Submitted = true, Pending = false } : t).ToArray();
    }
    public void Dispose() => Reset();
}
