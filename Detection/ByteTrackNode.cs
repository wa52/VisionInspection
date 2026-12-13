using System.Globalization;
using System.IO;
using System.Text.Json;
using ByteTrack;
using OpenCvSharp;
using VisionInspection.Detection.Tracking;
using VisionInspection.Models;

namespace VisionInspection.Detection;

public sealed class ByteTrackNode : IModelNode
{
    public static readonly IReadOnlyList<ParamDef> StaticParamDefs =
    [
        new() { Key = "source", Label = "目标检测来源", Kind = "nodesource", Default = "" },
        new() { Key = "high_conf", Label = "高置信度关联阈值", Default = "0.25" },
        new() { Key = "low_conf", Label = "低置信度保留阈值", Default = "0.1" },
        new() { Key = "match_cost", Label = "关联代价上限（越大允许位移越大）", Default = "0.99" },
        new() { Key = "score_fusion", Label = "关联分数融合", Kind = "choice", Default = "关闭", Choices = ["关闭", "开启"] },
        new() { Key = "lost_frames", Label = "允许丢失帧数", Default = "30" }
    ];
    private readonly Dictionary<string, string> _params = StaticParamDefs.ToDictionary(p => p.Key, p => p.Default ?? "");
    private readonly Dictionary<int, ByteTracker> _trackers = new();
    private readonly Dictionary<int, string> _classes = new();
    private readonly Dictionary<(int Class, int Id), (int Id, long Seen)> _ids = new();
    private List<TrackedDetection> _last = [];
    private string _stream = "";
    private long _frame = -1, _updates;
    private int _nextId;
    public ByteTrackNode(string name, Dictionary<string, string>? init = null)
    { Name = name; if (init != null) foreach (var pair in init) _params[pair.Key] = pair.Value; }
    public string Name { get; set; }
    public string Type => "ByteTrack";
    public bool Enabled { get; set; } = true;
    public IReadOnlyList<ParamDef> ParamDefs => StaticParamDefs;
    public IReadOnlyDictionary<string, string> Params => _params;
    public void SetParam(string key, string value) { _params[key] = value; Reset(); }
    private void Reset() { _trackers.Clear(); _classes.Clear(); _ids.Clear(); _last.Clear(); _stream = ""; _frame = -1; _nextId = 0; _updates = 0; }
    public NodeResult Run(Mat bgr, PipelineRunContext ctx)
    {
        var source = _params["source"];
        if (!ctx.Results.TryGetValue(source, out var upstream) || !upstream.Values.TryGetValue("detections_json", out var json)
            || !ctx.Images.TryGetValue(source, out var image) || image.Empty()) throw new InvalidDataException("ByteTrack需要上游目标检测图像与detections_json");
        var stream = upstream.Values.GetValueOrDefault("stream_id", "");
        if (stream.Length == 0 || !long.TryParse(upstream.Values.GetValueOrDefault("frame_index"), out var frame) || frame < 0)
            throw new InvalidDataException("跟踪需要图像源提供流编号和帧号");
        if (_stream != stream || frame < _frame) Reset();
        var high = TrackingData.Number(_params, "high_conf", .25, .1, 1);
        var low = TrackingData.Number(_params, "low_conf", .1, .01, high);
        var lost = (int)TrackingData.Number(_params, "lost_frames", 30, 1, 1000);
        var matchCost = TrackingData.Number(_params, "match_cost", .99, .1, 1);
        if (_frame != frame)
        {
            var detections = JsonSerializer.Deserialize<List<YoloDetection>>(json) ?? [];
            if (detections.Count > 1000 || detections.Any(d => d.ClassIndex < 0 || !float.IsFinite(d.Conf) || d.Conf < 0 || d.Conf > 1
                || !double.IsFinite(d.Cx) || !double.IsFinite(d.Cy) || !double.IsFinite(d.W) || !double.IsFinite(d.H) || d.W <= 0 || d.H <= 0))
                throw new InvalidDataException("检测框数量或坐标无效");
            foreach (var cls in detections.Select(d => d.ClassIndex).Distinct())
            {
                _classes[cls] = detections.First(d => d.ClassIndex == cls).Class;
                if (!_trackers.ContainsKey(cls)) _trackers[cls] = new ByteTracker(new ByteTrackerConfig
                    { TrackThresh = (float)high, TrackBuffer = lost, MatchThresh = (float)matchCost, Mot20 = _params["score_fusion"] == "关闭" }, frameRate: 30);
            }
            _updates++;
            var visible = new List<TrackedDetection>();
            foreach (var (cls, tracker) in _trackers)
            {
                var selected = detections.Where(d => d.ClassIndex == cls && d.Conf >= low).ToArray();
                var name = _classes[cls];
                foreach (var track in tracker.Update(selected.Select(d => new ByteTrack.Detection(d.Cx - d.W / 2, d.Cy - d.H / 2,
                    d.Cx + d.W / 2, d.Cy + d.H / 2, d.Conf)).ToList()))
                {
                    var key = (cls, track.TrackId);
                    if (!_ids.TryGetValue(key, out var id)) id = (++_nextId, _updates);
                    _ids[key] = (id.Id, _updates);
                    var box = track.Tlbr;
                    visible.Add(new() { Id = id.Id, ClassName = name, Confidence = track.Score, Cx = (box[0] + box[2]) / 2,
                        Cy = (box[1] + box[3]) / 2, Width = box[2] - box[0], Height = box[3] - box[1] });
                }
            }
            foreach (var key in _ids.Where(p => _updates - p.Value.Seen > lost + 2).Select(p => p.Key).ToArray()) _ids.Remove(key);
            _last = visible; _stream = stream; _frame = frame;
        }
        var output = new NodeResult { OutputImage = image.Clone() };
        TrackingData.CopyMetadata(upstream, output);
        output.Values["tracks_json"] = JsonSerializer.Serialize(_last);
        output.Values["track_count"] = _last.Count.ToString(CultureInfo.InvariantCulture);
        foreach (var t in _last) output.Annotations.Add(new() { Box = new Rect((int)(t.Cx - t.Width / 2), (int)(t.Cy - t.Height / 2),
            Math.Max(1, (int)t.Width), Math.Max(1, (int)t.Height)), Label = $"#{t.Id} {t.ClassName}" });
        return output;
    }
    public void Dispose() => Reset();
}
