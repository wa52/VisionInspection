using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using VisionInspection.Models;
using VisionInspection.Plugins;

namespace VisionInspection.Modules.Football;

/// <summary>Football candidates only; no industrial ROI judgement, defect rules or OK/NG crop storage.</summary>
public sealed class FootballDetectionNode : IModelNode, IPluginRuntime
{
    public static readonly IReadOnlyList<ParamDef> StaticParamDefs =
    [
        new() { Key = "source", Label = "图像来源", Kind = "nodesource", Default = "@input" },
        new() { Key = "model_dir", Label = "足球模型目录(best.onnx+classes.txt)", Kind = "folder", Default = "" },
        new() { Key = "confidence", Label = "人员候选置信度", Kind = "double", Default = "0.25" },
        new() { Key = "ball_confidence", Label = "足球候选置信度", Kind = "double", Default = "0.10" },
        new() { Key = "ball_refine", Label = "足球小目标补检", Kind = "choice", Default = "关闭", Choices = ["关闭", "开启"] },
        new() { Key = "ball_model_dir", Label = "足球补检模型目录（可选）", Kind = "folder", Default = "" },
        new() { Key = "ball_search_interval", Label = "全图足球搜索间隔(帧)", Kind = "int", Default = "15" },
        new() { Key = "ball_search_mode", Label = "足球全图搜索方式", Kind = "choice", Default = "快速", Choices = ["快速", "原分辨率分块"] },
        new() { Key = "ball_tile_overlap", Label = "原分辨率图块重叠(px)", Kind = "int", Default = "128" },
        new() { Key = "ball_max_step", Label = "足球每帧最大位移(1920宽基准px)", Kind = "double", Default = "160" },
        new() { Key = "iou", Label = "NMS阈值", Kind = "double", Default = "0.45" },
        new() { Key = "execution_provider", Label = "推理后端", Kind = "choice", Default = "CPU", Choices = ["CPU", "DirectML"] },
        new() { Key = "gpu_device", Label = "GPU设备编号", Kind = "int", Default = "0" },
        new() { Key = "cpu_threads", Label = "CPU线程数(0为自动)", Kind = "int", Default = "0" }
    ];
    private readonly Dictionary<string, string> _params = StaticParamDefs.ToDictionary(p => p.Key, p => p.Default ?? "");
    private InferenceSession? _session;
    private float[]? _inputBuffer;
    private FootballDetectionNode? _ballRefiner;
    private string[] _classes = [];
    private string _inputName = "images";
    private int _width = 640, _height = 640;
    private bool _endToEnd;
    private bool _heatmap;
    private readonly bool _ballOnly;
    private YoloDetection? _lastBall;
    private string _stream = "";
    private long _frame = -1, _ballFrame = -100, _searchFrame = -100;
    public FootballDetectionNode(string name, Dictionary<string, string>? init = null)
    {
        Name = name;
        if (init != null) foreach (var pair in init) _params[pair.Key] = pair.Value;
    }
    private FootballDetectionNode(string name, Dictionary<string, string> init, bool ballOnly) : this(name, init)
        => _ballOnly = ballOnly;
    public string Name { get; set; }
    public string Type => "FootballDetection";
    public bool Enabled { get; set; } = true;
    public IReadOnlyList<ParamDef> ParamDefs => StaticParamDefs;
    public IReadOnlyDictionary<string, string> Params => _params;
    public string ResolvedModelDir { get; private set; } = "";
    public Action<string>? Log { get; set; }
    public void Initialize(PluginInitializationContext context) { Log = context.Log; EnsureLoaded(context.BaseDirectory); }
    public void SetParam(string key, string value)
    {
        if (_params.GetValueOrDefault(key) == value) return;
        _params[key] = value;
        if (key is "model_dir" or "ball_model_dir" or "execution_provider" or "gpu_device" or "cpu_threads") Dispose();
        if (key is "source" or "confidence" or "ball_confidence" or "iou" or "ball_refine"
            or "ball_search_interval" or "ball_max_step" or "ball_search_mode" or "ball_tile_overlap")
            ResetBallState();
    }
    private void ResetBallState()
    {
        _lastBall = null;
        _stream = "";
        _frame = -1;
        _ballFrame = _searchFrame = -100;
    }
    public void EnsureLoaded(string baseDirectory)
    {
        if (_session != null) return;
        if (string.IsNullOrWhiteSpace(_params["model_dir"])) throw new InvalidDataException("请选择足球模型目录。");
        ResolvedModelDir = Path.GetFullPath(Path.IsPathRooted(_params["model_dir"]) ? _params["model_dir"]
            : Path.Combine(string.IsNullOrWhiteSpace(baseDirectory) ? Directory.GetCurrentDirectory() : baseDirectory, _params["model_dir"]));
        var namesFile = Path.Combine(ResolvedModelDir, "classes.txt");
        var modelFile = Path.Combine(ResolvedModelDir, "best.onnx");
        if (!File.Exists(namesFile) || !File.Exists(modelFile)) throw new FileNotFoundException("足球模型目录需要best.onnx和classes.txt。");
        _classes = File.ReadAllLines(namesFile).Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
        if (_classes.Length == 0 || (_ballOnly ? !_classes.Any(FootballData.IsBall) : !_classes.Any(FootballData.IsPlayer)))
            throw new InvalidDataException(_ballOnly ? "足球补检模型缺少ball类别。" : "足球模型类别表需要player、goalkeeper、person或球员类别。");
        using var options = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
        var threads = Integer("cpu_threads", 0, 256);
        if (threads > 0) options.IntraOpNumThreads = threads;
        if (_params["execution_provider"] == "DirectML")
        {
            options.EnableMemoryPattern = false;
            options.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL;
            options.AppendExecutionProvider_DML(Integer("gpu_device", 0, int.MaxValue));
        }
        else if (_params["execution_provider"] != "CPU") throw new InvalidDataException("推理后端只能选择CPU或DirectML。");
        var session = new InferenceSession(modelFile, options);
        try
        {
            var input = session.InputMetadata.Single();
            var dimensions = input.Value.Dimensions;
            _heatmap = _ballOnly && session.ModelMetadata.CustomMetadataMap.GetValueOrDefault("vision_format") == FootballBallHeatmap.Format;
            if (_heatmap)
            {
                if(dimensions.Length!=4||dimensions[0]!=1||dimensions[1]!=3||dimensions[2]>0||dimensions[3]>0)
                    throw new InvalidDataException("足球热图模型输入需要[1,3,H,W]动态原分辨率图像。");
                _inputName=input.Key;
                _session=session;
                Log?.Invoke($"[足球补检模型] {Name}: 原分辨率热图，仅用于足球候选。");
                return;
            }
            if (dimensions.Length != 4 || dimensions[1] != 3 || dimensions[0] != 1 || dimensions[2] <= 0 || dimensions[3] <= 0)
                throw new InvalidDataException("足球模型输入需要固定尺寸[1,3,H,W]。");
            _height = dimensions[2]; _width = dimensions[3]; _inputName = input.Key;
            _endToEnd = bool.TryParse(session.ModelMetadata.CustomMetadataMap.GetValueOrDefault("end2end"), out var value) && value;
            _endToEnd |= session.ModelMetadata.CustomMetadataMap.GetValueOrDefault("vision_output_format") == "xyxy_score_class_v1";
            _session = session;
            if (!string.IsNullOrWhiteSpace(_params["ball_model_dir"]))
            {
                _ballRefiner = new FootballDetectionNode(Name + " ball model", new() { ["model_dir"] = _params["ball_model_dir"],
                    ["execution_provider"] = _params["execution_provider"], ["gpu_device"] = _params["gpu_device"], ["cpu_threads"] = _params["cpu_threads"] }, ballOnly: true);
                _ballRefiner.Log = Log; _ballRefiner.EnsureLoaded(baseDirectory);
                if (!_ballRefiner._classes.Any(FootballData.IsBall)) throw new InvalidDataException("足球补检模型缺少ball类别。");
            }
        }
        catch { Dispose(); session.Dispose(); throw; }
        Log?.Invoke($"[足球模型] {Name}: {_params["execution_provider"]}, 输入{_width}x{_height}, 类别{string.Join(",", _classes)}");
    }
    private int Integer(string key, int min, int max) => int.TryParse(_params[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
        && value >= min && value <= max ? value : throw new InvalidDataException($"{key}需要{min}到{max}之间的整数。");
    public NodeResult Run(Mat bgr, PipelineRunContext ctx) => RunCore(bgr, ctx, true);
    internal NodeResult RunForBatch(Mat bgr, PipelineRunContext ctx) => RunCore(bgr, ctx, false);
    private NodeResult RunCore(Mat bgr, PipelineRunContext ctx, bool includePreview)
    {
        if (_session == null) throw new InvalidOperationException($"{Name}: 足球模型未加载，请检查模型目录和推理后端。");
        var confidence = (float)FootballData.Number(_params, "confidence", .25, .001, 1);
        var ballConfidence = (float)FootballData.Number(_params, "ball_confidence", .1, .001, 1);
        var iou = (float)FootballData.Number(_params, "iou", .45, .01, 1);
        var source = _params["source"];
        var image = source == "@input" ? bgr : ctx.Images.GetValueOrDefault(source);
        if (image == null || image.Empty()) throw new InvalidDataException($"足球检测图像来源不可用: {source}");
        var timer = Stopwatch.StartNew();
        using var normalized = image.Type() == MatType.CV_8UC3 ? null : FootballData.NormalizeImage(image);
        var modelImage = normalized ?? image;
        var detections = Detect(modelImage, Math.Min(confidence, ballConfidence), iou)
            .Where(d => (FootballData.IsPlayer(d.Class) || FootballData.IsReferee(d.Class) || FootballData.IsBall(d.Class))
                && d.Conf >= (FootballData.IsBall(d.Class) ? ballConfidence : confidence)).ToList();
        if (_params["ball_refine"] is not ("关闭" or "开启")) throw new InvalidDataException("足球补检设置无效。");
        if (_params["ball_search_mode"] is not ("快速" or "原分辨率分块")) throw new InvalidDataException("足球搜索方式无效。");
        var passes = 1; var searchTiles = 0;
        if (_params["ball_refine"] == "开启")
        {
            var values = ctx.Results.GetValueOrDefault(source)?.Values;
            var stream = values?.GetValueOrDefault("stream_id", "") ?? "";
            var frame = long.TryParse(values?.GetValueOrDefault("frame_index"), out var index) ? index : _frame + 1;
            if (stream != _stream || frame < _frame) { _lastBall = null; _ballFrame = _searchFrame = -100; }
            var candidates = detections.Where(d => FootballData.IsBall(d.Class)).ToList();
            if (_ballRefiner?._heatmap == true)
            {
                var ballClass=Array.FindIndex(_classes,FootballData.IsBall);
                if(ballClass<0)throw new InvalidDataException("主足球模型缺少ball类别。");
                candidates.AddRange(_ballRefiner.Detect(modelImage,ballConfidence,iou)
                    .Select(d=>d with {ClassIndex=ballClass,Class=_classes[ballClass]}));
                passes++;searchTiles=1;_searchFrame=frame;
            }
            else
            {
            var anchor = frame - _ballFrame <= 8 ? _lastBall : candidates.Count == 1 ? candidates[0] : (YoloDetection?)null;
            if (anchor is { } ball)
            {
                var edge = Math.Min(640, Math.Min(image.Width, image.Height));
                var crop = new Rect(Math.Clamp((int)ball.Cx - edge / 2, 0, image.Width - edge), Math.Clamp((int)ball.Cy - edge / 2, 0, image.Height - edge), edge, edge);
                AddCrop(crop); passes++;
            }
            if (frame - _searchFrame >= Integer("ball_search_interval", 1, 300))
            {
                if (_params["ball_search_mode"] == "原分辨率分块")
                {
                    // Keep each search crop at the detector input scale; merge candidates below as before.
                    var edge = Math.Min((_ballRefiner ?? this)._width, (_ballRefiner ?? this)._height);
                    foreach (var crop in FootballBallSearch.Tiles(image.Size(), edge, Integer("ball_tile_overlap", 0, edge - 1)))
                    { AddCrop(crop); passes++; searchTiles++; }
                }
                else
                {
                    var edge = Math.Min(Math.Max(image.Width, image.Height) / 2, Math.Min(image.Width, image.Height));
                    for (var y = 0; y < 2; y++) for (var x = 0; x < 3; x++)
                    { AddCrop(new Rect(x * (image.Width - edge) / 2, y * (image.Height - edge), edge, edge)); passes++; searchTiles++; }
                }
                _searchFrame = frame;
            }
            }
            var merged = new List<YoloDetection>();
            foreach (var candidate in candidates.OrderByDescending(d => d.Conf))
            {
                if (searchTiles == 0 && _lastBall is { } previous && frame > _ballFrame && frame - _ballFrame <= 8
                    && Math.Sqrt(Math.Pow(candidate.Cx - previous.Cx, 2) + Math.Pow(candidate.Cy - previous.Cy, 2)) > FootballData.Number(_params, "ball_max_step", 160, 10, 1000) * (frame - _ballFrame) * image.Width / 1920d) continue;
                if (!merged.Any(d => BallOverlap(d, candidate) > iou || Math.Sqrt(Math.Pow(d.Cx - candidate.Cx, 2) + Math.Pow(d.Cy - candidate.Cy, 2)) < Math.Min(d.W, candidate.W))) merged.Add(candidate);
            }
            detections.RemoveAll(d => FootballData.IsBall(d.Class)); detections.AddRange(merged);
            if (merged.Count == 1) { _lastBall = merged[0]; _ballFrame = frame; }
            _stream = stream; _frame = frame;
            void AddCrop(Rect crop)
            {
                using var patch = new Mat(modelImage, crop);
                var ballClass = Array.FindIndex(_classes, FootballData.IsBall);
                if (ballClass < 0) throw new InvalidDataException("主足球模型缺少ball类别。");
                candidates.AddRange((_ballRefiner ?? this).Detect(patch, ballConfidence, iou).Where(d => FootballData.IsBall(d.Class) && d.Conf >= ballConfidence)
                    .Select(d => d with { ClassIndex = ballClass, Class = _classes[ballClass], Cx = d.Cx + crop.X, Cy = d.Cy + crop.Y }));
            }
        }
        var candidateCount = detections.Count;
        detections = FootballPersonCandidates.SuppressDuplicates(detections);
        var output = new NodeResult { OutputImage = includePreview ? modelImage.Clone() : null };
        output.Values["person_duplicates_removed"] = (candidateCount - detections.Count).ToString(CultureInfo.InvariantCulture);
        if (ctx.Results.TryGetValue(source, out var upstream)) FootballData.CopyTiming(upstream, output);
        output.Values["status_semantics"] = "execution";
        output.Values["detections_json"] = JsonSerializer.Serialize(detections);
        output.Values["model_classes_json"] = JsonSerializer.Serialize(_classes);
        output.Values["input_size"] = $"{_width}x{_height}";
        output.Values["count"] = detections.Count.ToString(CultureInfo.InvariantCulture);
        output.Values["inference_passes"] = passes.ToString(CultureInfo.InvariantCulture);
        output.Values["ball_search_mode"] = _params["ball_search_mode"];
        output.Values["ball_refine_format"] = _ballRefiner?._heatmap == true ? "native_ball_heatmap" : "yolo";
        output.Values["ball_search_tiles"] = searchTiles.ToString(CultureInfo.InvariantCulture);
        output.Values["player_candidates"] = detections.Count(d => FootballData.IsPlayer(d.Class)).ToString(CultureInfo.InvariantCulture);
        output.Values["referee_candidates"] = detections.Count(d => FootballData.IsReferee(d.Class)).ToString(CultureInfo.InvariantCulture);
        output.Values["ball_candidates"] = detections.Count(d => FootballData.IsBall(d.Class)).ToString(CultureInfo.InvariantCulture);
        output.Values["detection_summary"] = $"人员候选 {output.Values["player_candidates"]}，裁判候选 {output.Values["referee_candidates"]}，足球候选 {output.Values["ball_candidates"]}";
        output.Values["inference_ms"] = timer.Elapsed.TotalMilliseconds.ToString("F2", CultureInfo.InvariantCulture);
        foreach (var d in detections) output.Annotations.Add(new()
        {
            Box = new Rect((int)(d.Cx - d.W / 2), (int)(d.Cy - d.H / 2), Math.Max(1, (int)d.W), Math.Max(1, (int)d.H)),
            Label = $"{d.Class} {d.Conf:F2}", Kind = NodeShapeKind.Info
        });
        return output;
    }
    private List<YoloDetection> Detect(Mat image, float confidence, float iou)
    {
        if(_heatmap)
        {
            var input=FootballBallHeatmap.Encode(image,ref _inputBuffer);
            using var result=_session!.Run([NamedOnnxValue.CreateFromTensor(_inputName,input)]);
            return FootballBallHeatmap.Decode(result.First().AsTensor<float>(),image.Size(),confidence);
        }
        var (scale, dx, dy) = YoloPostprocess.LetterboxFit(image.Width, image.Height, _width, _height);
        using var letter = new Mat(_height, _width, MatType.CV_8UC3, Scalar.All(114));
        using var resized = new Mat();
        Cv2.Resize(image, resized, new Size((int)Math.Round(image.Width * scale), (int)Math.Round(image.Height * scale)));
        using (var view = new Mat(letter, new Rect((int)dx, (int)dy, resized.Width, resized.Height))) resized.CopyTo(view);
        using var rgb = new Mat(); using var floats = new Mat();
        Cv2.CvtColor(letter, rgb, ColorConversionCodes.BGR2RGB);
        rgb.ConvertTo(floats, MatType.CV_32FC3, 1d / 255);
        Cv2.Split(floats, out var planes);
        var area = checked(_height * _width);
        var inputBuffer = _inputBuffer ??= new float[checked(3 * area)];
        var tensor = new DenseTensor<float>(inputBuffer, [1, 3, _height, _width]);
        try
        {
            for (var c = 0; c < 3; c++)
            {
                if (planes[c].Type() != MatType.CV_32FC1 || !planes[c].IsContinuous() || planes[c].Total() != area)
                    throw new InvalidDataException("足球模型输入通道读取失败。");
                Marshal.Copy(planes[c].Data, inputBuffer, c * area, area);
            }
        }
        finally { foreach (var plane in planes) plane.Dispose(); }
        using var results = _session!.Run([NamedOnnxValue.CreateFromTensor(_inputName, tensor)]);
        var output = results.First().AsTensor<float>();
        var dims = output.Dimensions;
        if (dims.Length != 3 || dims[0] != 1) throw new InvalidDataException("足球模型输出需要batch=1的三维检测张量。");
        if (_endToEnd && dims[2] != 6) throw new InvalidDataException("端到端足球检测模型输出需要[1,N,6]。");
        if (!_endToEnd && dims[1] != 4 + _classes.Length) throw new InvalidDataException("足球模型输出通道与classes.txt不匹配。");
        var boxes = _endToEnd ? YoloPostprocess.ParseEndToEnd(output.ToArray(), confidence, _classes.Length)
            : YoloPostprocess.ParseAndNms(output.ToArray(), dims[1], dims[2], confidence, iou);
        return boxes.Select(box =>
        {
            var (x, y, w, h) = YoloPostprocess.MapToSource(box.Cx, box.Cy, box.W, box.H, scale, dx, dy);
            return new YoloDetection(box.ClassIndex, _classes[box.ClassIndex], box.Conf, x, y, w, h);
        }).ToList();
    }
    private static double BallOverlap(YoloDetection a, YoloDetection b)
    {
        var w = Math.Max(0, Math.Min(a.Cx + a.W / 2, b.Cx + b.W / 2) - Math.Max(a.Cx - a.W / 2, b.Cx - b.W / 2));
        var h = Math.Max(0, Math.Min(a.Cy + a.H / 2, b.Cy + b.H / 2) - Math.Max(a.Cy - a.H / 2, b.Cy - b.H / 2));
        return w * h / Math.Max(1e-9, a.W * a.H + b.W * b.H - w * h);
    }
    public void Dispose() { _session?.Dispose(); _session = null; _heatmap=false; _inputBuffer = null; _ballRefiner?.Dispose(); _ballRefiner = null; ResetBallState(); }
}
