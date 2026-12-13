using System.IO;
using System.Text.Json;
using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;

namespace VisionInspection.Detection.Football;

internal sealed record IdentityEvidence(float[]? Embedding, string? Number = null, double NumberConfidence = 0, string? ConfirmedNumber = null);

internal sealed class JerseyVotes
{
    private readonly Dictionary<string, int> _votes = [];
    private int _total;
    private readonly Queue<string> _recent = [];
    public string? Confirmed => _total >= 3 && _votes.Count > 0 && _votes.MaxBy(p => p.Value).Value >= Math.Max(3, _total * .75)
        ? _votes.MaxBy(p => p.Value).Key : null;
    public void Add(IdentityEvidence? evidence)
    {
        if (evidence?.Number is not { } number || evidence.NumberConfidence < .9) return;
        if (_total >= 30) { var old = _recent.Dequeue(); _votes[old]--; _total--; }
        _recent.Enqueue(number);
        _votes[number] = _votes.GetValueOrDefault(number) + 1; _total++;
    }
}

// These sessions belong to one football node; no industrial runtime or global model cache is changed.
internal sealed class FootballIdentityModels : IDisposable
{
    private InferenceSession? _reid, _jersey, _legibility;
    private string[] _charset = [];
    public int EmbeddedCount { get; private set; }
    public int NumberCount { get; private set; }
    public int AppearanceInferenceCalls { get; private set; }
    public double AppearancePreprocessMilliseconds { get; private set; }
    public double AppearanceInferenceMilliseconds { get; private set; }
    public double AppearanceOutputMilliseconds { get; private set; }
    public FootballIdentityModels(string? reidDirectory, string? jerseyDirectory, string provider = "CPU")
    {
        try
        {
            if (reidDirectory != null) _reid = Load(reidDirectory, "reid.onnx", 256, 128, provider);
            if (_reid != null) CheckOutput(_reid, [512]);
            if (jerseyDirectory != null)
            {
                _legibility = Load(jerseyDirectory, "legibility.onnx", 256, 256, provider);
                _jersey = Load(jerseyDirectory, "jersey.onnx", 32, 128, provider);
                _charset = JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(jerseyDirectory, "charset.json")))
                    ?? throw new InvalidDataException("号码字符表为空。");
                if (_charset.Length < 11 || _charset[0] != "[E]") throw new InvalidDataException("号码字符表需要以[E]结束符开头。");
                CheckOutput(_jersey, [3, _charset.Length]); CheckOutput(_legibility, [1]);
            }
        }
        catch { Dispose(); throw; }
    }
    private static void CheckOutput(InferenceSession session, int[] dimensions)
    {
        if (session.OutputMetadata.Count != 1 || session.OutputMetadata.Single().Value.ElementType != typeof(float)
            || !session.OutputMetadata.Single().Value.Dimensions.Skip(1).SequenceEqual(dimensions))
            throw new InvalidDataException("足球身份模型输出形状或类型不符。");
    }
    private static InferenceSession Load(string directory, string file, int height, int width, string provider)
    {
        var path = Path.Combine(directory, file);
        if (string.IsNullOrWhiteSpace(directory) || !File.Exists(path)) throw new FileNotFoundException($"足球身份模型不存在: {path}");
        using var options = new SessionOptions { IntraOpNumThreads = 4, GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
        if (provider == "DirectML") { options.EnableMemoryPattern = false; options.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL; options.AppendExecutionProvider_DML(0); }
        else if (provider != "CPU") throw new InvalidDataException("身份推理后端无效。");
        var session = new InferenceSession(path, options);
        var inputs = session.InputMetadata;
        if (inputs.Count != 1 || inputs.Single().Value.ElementType != typeof(float)
            || !inputs.Single().Value.Dimensions.Skip(1).SequenceEqual(new[] { 3, height, width }))
        { session.Dispose(); throw new InvalidDataException($"足球身份模型输入协议不符: {file}"); }
        return session;
    }
    internal static List<(int Index, Rect Box)> EligibleCandidates(Mat image, IReadOnlyList<YoloDetection> people)
    {
        var valid = new List<(int Index, Rect Box)>();
        for (var i = 0; i < people.Count; i++)
        {
            var p = people[i];
            if (!FootballData.IsPlayer(p.Class) || p.Conf < .25 || p.W < 12 || p.H < 28) continue;
            var box = new Rect((int)(p.Cx - p.W / 2), (int)(p.Cy - p.H / 2), Math.Max(1, (int)p.W), Math.Max(1, (int)p.H));
            var clipped = box & new Rect(0, 0, image.Width, image.Height);
            if (clipped.Width * clipped.Height < box.Width * box.Height * .85) continue;
            // Do not contaminate identity galleries with a crop substantially covered by another person.
            if (people.Where((other, j) => j != i && (FootballData.IsPlayer(other.Class) || FootballData.IsReferee(other.Class))).Any(other =>
            {
                var r = new Rect((int)(other.Cx - other.W / 2), (int)(other.Cy - other.H / 2), Math.Max(1, (int)other.W), Math.Max(1, (int)other.H));
                var overlap = r & clipped; return overlap.Width * overlap.Height > clipped.Width * clipped.Height * .4;
            })) continue;
            valid.Add((i, clipped));
        }
        return valid;
    }
    public IdentityEvidence?[] Observe(Mat image, IReadOnlyList<YoloDetection> people, bool readNumbers)
    {
        if (image.Empty() || image.Type() != MatType.CV_8UC3) throw new InvalidDataException("足球身份图像需要8位三通道BGR。");
        EmbeddedCount = NumberCount = 0;
        var evidence = new IdentityEvidence?[people.Count];
        var valid = EligibleCandidates(image, people);
        // Bound each inference batch; never retain native crop views after this call.
        foreach (var chunk in valid.Chunk(32))
        {
            var views = chunk.Select(p => new Mat(image, p.Box)).ToArray();
            try
            {
                var features = _reid == null ? null : InferBatch(_reid, views, 256, 128, false);
                var legibleIndices = readNumbers && _legibility != null ? Enumerable.Range(0, chunk.Length)
                    .Where(k => people[chunk[k].Index].H >= 48 && people[chunk[k].Index].W >= 20).ToArray() : [];
                var legibility = legibleIndices.Length > 0 ? InferBatch(_legibility!, legibleIndices.Select(k => views[k]).ToArray(), 256, 256, false) : [];
                if (legibility.Length != legibleIndices.Length || legibility.Any(v => !float.IsFinite(v) || v is < 0 or > 1)) throw new InvalidDataException("号码可读性输出无效。");
                var readable = legibleIndices.Where((_, k) => legibility[k] >= .9).ToHashSet();
                for (var k = 0; k < chunk.Length; k++)
                {
                    var crop = views[k]; var i = chunk[k].Index;
                    float[]? embedding = null;
                    if (features != null)
                    {
                        if (features.Length != chunk.Length * 512) throw new InvalidDataException("ReID输出必须为每人512维特征。");
                        var result = features.Skip(k * 512).Take(512).ToArray();
                        var norm = Math.Sqrt(result.Sum(v => (double)v * v));
                        if (!double.IsFinite(norm) || norm < 1e-8) throw new InvalidDataException("ReID输出无效。");
                        embedding = result.Select(v => (float)(v / norm)).ToArray(); EmbeddedCount++;
                    }
                    string? number = null; double confidence = 0;
                    if (_jersey != null && readable.Contains(k))
                    {
                        using var torso = new Mat(crop, new Rect(0, (int)(crop.Height * .15), crop.Width, Math.Max(1, (int)(crop.Height * .5))));
                        (number, confidence) = Decode(InferBatch(_jersey, [torso], 32, 128, true), _charset);
                        if (number != null) NumberCount++;
                    }
                    evidence[i] = new(embedding, number, confidence);
                }
            }
            finally { foreach (var view in views) view.Dispose(); }
        }
        return evidence;
    }
    public IdentityEvidence?[][] ObserveAppearanceBatch(IReadOnlyList<(Mat Image, IReadOnlyList<YoloDetection> People)> requests)
    {
        if (_reid == null) throw new InvalidOperationException("跨机位批量外观推理需要ReID模型。");
        EmbeddedCount = NumberCount = AppearanceInferenceCalls = 0;
        AppearancePreprocessMilliseconds = AppearanceInferenceMilliseconds = AppearanceOutputMilliseconds = 0;
        var result = requests.Select(r => new IdentityEvidence?[r.People.Count]).ToArray();
        var views = new List<(int Request, int Index, Mat Crop)>();
        try
        {
            for (var request = 0; request < requests.Count; request++)
            {
                var input = requests[request];
                if (input.Image.Empty() || input.Image.Type() != MatType.CV_8UC3)
                    throw new InvalidDataException("足球身份图像需要8位三通道BGR。");
                foreach (var candidate in EligibleCandidates(input.Image, input.People))
                    views.Add((request, candidate.Index, new Mat(input.Image, candidate.Box)));
            }
            var fixedBatch = _reid.InputMetadata.Single().Value.Dimensions[0];
            if (fixedBatch > 32) throw new InvalidDataException("ReID固定批大小超过32。");
            foreach (var chunk in views.Chunk(fixedBatch > 0 ? fixedBatch : 32))
            {
                var crops = chunk.Select(v => v.Crop).ToList();
                while (fixedBatch > 0 && crops.Count < fixedBatch) crops.Add(crops[^1]);
                var features = InferBatch(_reid, crops.ToArray(), 256, 128, false,
                    (prepare, infer, copy) => {
                        AppearancePreprocessMilliseconds += prepare; AppearanceInferenceMilliseconds += infer;
                        AppearanceOutputMilliseconds += copy; AppearanceInferenceCalls++;
                    });
                if (features.Length != crops.Count * 512) throw new InvalidDataException("ReID输出必须为每人512维特征。");
                for (var i = 0; i < chunk.Length; i++)
                {
                    var vector = features.AsSpan(i * 512, 512).ToArray();
                    var norm = Math.Sqrt(vector.Sum(v => (double)v * v));
                    if (!double.IsFinite(norm) || norm < 1e-8) throw new InvalidDataException("ReID输出无效。");
                    result[chunk[i].Request][chunk[i].Index] = new(vector.Select(v => (float)(v / norm)).ToArray());
                    EmbeddedCount++;
                }
            }
            return result;
        }
        finally { foreach (var view in views) view.Crop.Dispose(); }
    }
    internal static (string? Number, double Confidence) Decode(float[] logits, string[] charset)
    {
        if (logits.Length != charset.Length * 3 || logits.Any(v => !float.IsFinite(v))) throw new InvalidDataException("号码输出需要[1,3,字符数]有限浮点张量。");
        var text = ""; var confidence = 1d;
        for (var step = 0; step < 3; step++)
        {
            var row = logits.Skip(step * charset.Length).Take(charset.Length).ToArray();
            var max = row.Max(); var index = Array.IndexOf(row, max);
            confidence = Math.Min(confidence, 1 / row.Sum(v => Math.Exp(v - max)));
            if (index == 0) return text.Length is 1 or 2 && confidence >= .9 ? (text, confidence) : (null, 0);
            if (charset[index].Length != 1 || charset[index][0] is < '0' or > '9') return (null, 0);
            text += charset[index];
        }
        return (null, 0);
    }
    private static float[] InferBatch(InferenceSession session, Mat[] crops, int height, int width, bool parseq,
        Action<double, double, double>? timing = null)
    {
        var timer = Stopwatch.StartNew();
        var input = new DenseTensor<float>(new[] { crops.Length, 3, height, width });
        double[] mean = [.485, .456, .406], std = [.229, .224, .225];
        for (var n = 0; n < crops.Length; n++)
        {
            using var resized = new Mat(); Cv2.Resize(crops[n], resized, new Size(width, height), 0, 0, InterpolationFlags.Linear);
            Cv2.Split(resized, out var channels);
            try
            {
                for (var c = 0; c < 3; c++)
                {
                    if (!channels[2 - c].GetArray(out byte[] bytes)) throw new InvalidDataException("身份输入通道读取失败。");
                    var span = input.Buffer.Span.Slice((n * 3 + c) * width * height, width * height);
                    var m = parseq ? .5 : mean[c]; var s = parseq ? .5 : std[c];
                    for (var j = 0; j < bytes.Length; j++) span[j] = (float)((bytes[j] / 255d - m) / s);
                }
            }
            finally { foreach (var channel in channels) channel.Dispose(); }
        }
        var prepare = timer.Elapsed.TotalMilliseconds; timer.Restart();
        using var results = session.Run([NamedOnnxValue.CreateFromTensor(session.InputMetadata.Single().Key, input)]);
        var infer = timer.Elapsed.TotalMilliseconds; timer.Restart();
        var output = results.Single().AsTensor<float>().ToArray();
        timing?.Invoke(prepare, infer, timer.Elapsed.TotalMilliseconds);
        return output;
    }
    public void Dispose() { _reid?.Dispose(); _jersey?.Dispose(); _legibility?.Dispose(); _reid = _jersey = _legibility = null; }
}
