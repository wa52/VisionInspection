using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Models;
using System.Text.Json;
using VisionInspection.Detection.Football;
using VisionInspection.Plugins;

namespace VisionInspection.Modules.Football;

/// <summary>Football entry point over the domain-neutral ByteTrack implementation.</summary>
public sealed class FootballTrackingNode : IModelNode, IPluginRuntime
{
    private readonly ByteTrackNode _tracker;
    private readonly ByteTrackNode _balls;
    private readonly FootballTrackContinuity _continuity = new();
    private readonly FootballCameraMotion _cameraMotion = new();
    private FootballIdentityModels? _identity;
    private string _baseDirectory = System.IO.Directory.GetCurrentDirectory();
    private static readonly IReadOnlyList<ParamDef> TrackingParameters = [.. ByteTrackNode.StaticParamDefs,
        new() { Key = "camera_motion", Label = "相机运动补偿（背景光流）", Kind = "choice", Default = "关闭", Choices = ["关闭", "开启"] },
        new() { Key = "reid_enabled", Label = "足球外观ReID", Kind = "choice", Default = "关闭", Choices = ["关闭", "开启"] },
        new() { Key = "reid_model", Label = "ReID模型目录(reid.onnx)", Kind = "folder", Default = "" },
        new() { Key = "identity_provider", Label = "身份模型推理后端", Kind = "choice", Default = "CPU", Choices = ["CPU", "DirectML"] },
        new() { Key = "reid_memory", Label = "ReID身份保留帧数", Kind = "int", Default = "75" },
        new() { Key = "jersey_enabled", Label = "球衣号码识别（需可读性模型）", Kind = "choice", Default = "关闭", Choices = ["关闭", "开启"] },
        new() { Key = "jersey_model", Label = "号码模型目录(jersey/legibility.onnx)", Kind = "folder", Default = "" },
        new() { Key = "jersey_interval", Label = "号码采样间隔(帧)", Kind = "int", Default = "5" }];
    public FootballTrackingNode(string name, Dictionary<string, string>? init = null)
    {
        _tracker = new(name, init);
        _balls = new(name + " ball", new() { ["source"] = "ball_input", ["high_conf"] = "0.1", ["low_conf"] = "0.01", ["lost_frames"] = "8" });
    }
    public string Name { get => _tracker.Name; set => _tracker.Name = value; }
    public string Type => "FootballTracking";
    public bool Enabled { get => _tracker.Enabled; set => _tracker.Enabled = value; }
    public IReadOnlyList<ParamDef> ParamDefs => TrackingParameters;
    public IReadOnlyDictionary<string, string> Params => _tracker.Params;
    public void SetParam(string key, string value) { _tracker.SetParam(key, value); _balls.Dispose(); _continuity.Reset(); _cameraMotion.Dispose(); _identity?.Dispose(); _identity = null; }
    public void Initialize(PluginInitializationContext context) { _baseDirectory = context.BaseDirectory; EnsureIdentity(); }
    private bool Option(string key)
    {
        var value = Params.GetValueOrDefault(key, "关闭");
        if (value is not ("关闭" or "开启")) throw new System.IO.InvalidDataException($"{key}设置无效。");
        return value == "开启";
    }
    private void EnsureIdentity()
    {
        var reid = Option("reid_enabled"); var jersey = Option("jersey_enabled");
        string Resolve(string key) => string.IsNullOrWhiteSpace(Params.GetValueOrDefault(key, ""))
            ? "" : System.IO.Path.GetFullPath(Params[key], _baseDirectory);
        if (_identity == null && (reid || jersey)) _identity = new(reid ? Resolve("reid_model") : null, jersey ? Resolve("jersey_model") : null, Params.GetValueOrDefault("identity_provider", "CPU"));
    }
    public NodeResult Run(Mat bgr, PipelineRunContext ctx)
    {
        EnsureIdentity();
        var sourceName = Params.GetValueOrDefault("source", "");
        if (!ctx.Results.TryGetValue(sourceName, out var source) || !ctx.Images.TryGetValue(sourceName, out var image))
            throw new System.IO.InvalidDataException("足球跟踪需要检测图像及结果。");
        var detections = JsonSerializer.Deserialize<List<YoloDetection>>(source.Values.GetValueOrDefault("detections_json", "[]")) ?? [];
        if (detections.Count > 1000 || detections.Any(d => d.ClassIndex < 0 || !float.IsFinite(d.Conf) || d.Conf < 0 || d.Conf > 1
            || !double.IsFinite(d.Cx) || !double.IsFinite(d.Cy) || !double.IsFinite(d.W) || !double.IsFinite(d.H) || d.W <= 0 || d.H <= 0))
            throw new System.IO.InvalidDataException("足球检测框数量、置信度或坐标无效。");
        var balls = detections.Where(d => FootballData.IsBall(d.Class)).ToArray();
        var local = new PipelineRunContext(bgr); local.Images[sourceName] = image;
        var peopleInput = new NodeResult(); foreach (var pair in source.Values) peopleInput.Values[pair.Key] = pair.Value;
        peopleInput.Values["detections_json"] = JsonSerializer.Serialize(detections.Where(d => !FootballData.IsBall(d.Class)));
        local.Results[sourceName] = peopleInput;
        var result = _tracker.Run(bgr, local);
        try
        {
            var ballInput = new NodeResult(); foreach (var pair in source.Values) ballInput.Values[pair.Key] = pair.Value;
            // Association scores are separate from reported model confidence; low-score observed balls must be able to start a track.
            ballInput.Values["detections_json"] = JsonSerializer.Serialize(balls.Select(d => d with
                { Conf = .5f + d.Conf * .5f, W = Math.Max(64, d.W * 4), H = Math.Max(64, d.H * 4) }));
            local.Images["ball_input"] = image; local.Results["ball_input"] = ballInput;
            var ballResult = _balls.Run(bgr, local); using var ballImage = ballResult.OutputImage;
            var frame = long.Parse(source.Values["frame_index"], System.Globalization.CultureInfo.InvariantCulture);
            var high = FootballData.Number(Params, "high_conf", .25, .1, 1);
            var low = FootballData.Number(Params, "low_conf", .1, .01, high);
            var gap = (int)FootballData.Number(Params, "lost_frames", 30, 1, 1000);
            using var colorImage = image.Channels() == 3 ? null : FootballData.NormalizeImage(image);
            var motionMode = Params.GetValueOrDefault("camera_motion", "关闭");
            if (motionMode is not ("关闭" or "开启")) throw new System.IO.InvalidDataException("相机运动补偿设置无效。");
            var motion = motionMode == "开启" ? _cameraMotion.Update(colorImage ?? image, detections, source.Values["stream_id"], frame) : null;
            var people = detections.Where(d => !FootballData.IsBall(d.Class) && d.Conf >= low).ToArray();
            var identity = _identity?.Observe(colorImage ?? image, people,
                frame % (int)FootballData.Number(Params, "jersey_interval", 5, 1, 300) == 0);
            var tracks = _continuity.Update(colorImage ?? image, people,
                JsonSerializer.Deserialize<List<FootballTrack>>(result.Values["tracks_json"])!, source.Values["stream_id"], frame, high, low, gap, motion,
                identity, (int)FootballData.Number(Params, "reid_memory", 75, 1, 300));
            result.Values["reid_state"] = Option("reid_enabled") ? "已启用ONNX外观特征" : "关闭";
            result.Values["reid_embeddings"] = (_identity?.EmbeddedCount ?? 0).ToString();
            result.Values["reid_recovered_count"] = _continuity.AppearanceRecoveredCount.ToString();
            result.Values["jersey_state"] = Option("jersey_enabled") ? "可读性筛选 + PARSeq + 跨帧投票" : "关闭";
            result.Values["jersey_observed_count"] = (_identity?.NumberCount ?? 0).ToString();
            result.Values["jersey_confirmed_count"] = tracks.Count(t => t.JerseyNumber != null).ToString();
            result.Values["camera_motion_state"] = motionMode == "开启" ? _cameraMotion.State : "关闭";
            result.Values["camera_motion_inliers"] = _cameraMotion.Inliers.ToString(System.Globalization.CultureInfo.InvariantCulture);
            result.Values["camera_motion_json"] = motion is { } h ? JsonSerializer.Serialize(new[] { h.A, h.B, h.Tx, h.C, h.D, h.Ty }) : "null";
            result.Annotations.Clear();
            foreach (var t in tracks) result.Annotations.Add(new()
            {
                Box = new Rect((int)(t.Cx - t.Width / 2), (int)(t.Cy - t.Height / 2), Math.Max(1, (int)t.Width), Math.Max(1, (int)t.Height)),
                Label = $"#{t.Id} {t.ClassName}" + (t.JerseyNumber is { } number ? $" 号码{number}" : "") + (t.Role == "person_observed" ? "（身份待确认）" : "")
            });
            result.Values["person_recovered_count"] = _continuity.RecoveredCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            result.Values["person_reassociated_count"] = _continuity.ReassociatedCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            result.Values["person_unconfirmed_count"] = tracks.Count(t => t.Role == "person_observed").ToString(System.Globalization.CultureInfo.InvariantCulture);
            result.Values["person_identity_method"] = Option("reid_enabled") ? "ByteTrack + ONNX ReID + bounded ambiguous-match rejection" : "ByteTrack + bounded motion/jersey tracklet stitching; not neural ReID";
            var remaining = balls.ToList();
            foreach (var t in JsonSerializer.Deserialize<List<FootballTrack>>(ballResult.Values["tracks_json"])!)
            {
                if (remaining.Count == 0) break;
                var observed = remaining.OrderBy(d => Math.Pow(d.Cx - t.Cx, 2) + Math.Pow(d.Cy - t.Cy, 2)).First();
                if (Math.Sqrt(Math.Pow(observed.Cx - t.Cx, 2) + Math.Pow(observed.Cy - t.Cy, 2)) > Math.Max(64, Math.Max(observed.W, observed.H) * 4)) continue;
                remaining.Remove(observed);
                tracks.Add(t with { Id = 1000000 + t.Id, Confidence = observed.Conf, Cx = observed.Cx, Cy = observed.Cy, Width = observed.W, Height = observed.H });
            }
            var stableBalls = tracks.Count(t => FootballData.IsBall(t.ClassName));
            for (var i = 0; i < remaining.Count; i++)
            {
                var d = remaining[i];
                // A fresh observation is useful for proximity, but is not advertised as a persistent identity.
                tracks.Add(new() { Id = 200000000 + (int)(frame % 1000000) * 1000 + i, ClassName = d.Class,
                    Confidence = d.Conf, Cx = d.Cx, Cy = d.Cy, Width = d.W, Height = d.H, Role = "ball_observed" });
            }
            result.Values["tracks_json"] = JsonSerializer.Serialize(tracks);
            result.Values["track_count"] = tracks.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            result.Values["ball_detections_json"] = JsonSerializer.Serialize(balls);
            result.Values["ball_stable_tracks"] = stableBalls.ToString(System.Globalization.CultureInfo.InvariantCulture);
            result.Values["ball_unconfirmed_count"] = remaining.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (var t in tracks.Where(t => FootballData.IsBall(t.ClassName))) result.Annotations.Add(new()
            {
                Box = new Rect((int)(t.Cx - t.Width / 2), (int)(t.Cy - t.Height / 2), Math.Max(1, (int)t.Width), Math.Max(1, (int)t.Height)),
                Label = t.Role == "ball_observed" ? $"足球候选 {t.Confidence:F2}（身份待确认）" : $"#{t.Id} 足球 {t.Confidence:F2}"
            });
        }
        catch { result.OutputImage?.Dispose(); throw; }
        result.Values["status_semantics"] = "execution";
        return result;
    }
    public void Dispose() { _tracker.Dispose(); _balls.Dispose(); _continuity.Reset(); _cameraMotion.Dispose(); _identity?.Dispose(); _identity = null; }
}
