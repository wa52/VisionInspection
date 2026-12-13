using OpenCvSharp;
using System.IO;

namespace VisionInspection.Detection.Football;

internal sealed class FootballAppearanceSampler
{
    internal sealed record Frame(string Camera, string Stream, double Milliseconds, Mat Image, IReadOnlyList<FootballTrack> Tracks);
    internal sealed record SampleResult(IdentityEvidence?[] Evidence, int Fresh, int Cached);
    private sealed record Plan(Frame Frame, YoloDetection[] People, IdentityEvidence?[] Evidence,
        List<int> Pending, Dictionary<int, Scalar?> Colors, int Hits);
    public SampleResult[] SampleMany(IReadOnlyList<Frame> frames, double refreshMilliseconds,
        Func<IReadOnlyList<(Mat Image, IReadOnlyList<YoloDetection> People)>, IdentityEvidence?[][]> observe)
    {
        if (frames.Select(f => f.Camera).Distinct().Count() != frames.Count)
            throw new InvalidDataException("同一批次的ReID机位不能重复。");
        var plans = frames.Select(frame => Prepare(frame, refreshMilliseconds)).ToArray();
        var pending = plans.Where(p => p.Pending.Count > 0).ToArray();
        var requests = pending.Select(p => (p.Frame.Image, (IReadOnlyList<YoloDetection>)p.Pending.Select(i => p.People[i]).ToArray())).ToArray();
        var observed = requests.Length == 0 ? [] : observe(requests);
        if (observed == null || observed.Length != pending.Length
            || observed.Where((items, i) => items == null || items.Length != pending[i].Pending.Count).Any())
            throw new InvalidDataException("ReID批量采样返回数量错误。");
        var fresh = new Dictionary<Plan, int>();
        // Commit only after the entire inference result has a valid shape.
        for (var request = 0; request < pending.Length; request++)
        {
            var plan = pending[request]; var count = 0;
            for (var i = 0; i < plan.Pending.Count; i++)
            {
                var index = plan.Pending[i]; var evidence = observed[request][i]; plan.Evidence[index] = evidence;
                if (evidence?.Embedding is not { } feature) continue;
                var track = plan.Frame.Tracks[index];
                _cache[(plan.Frame.Camera, track.ClassName, track.Id)] = new(feature, plan.Frame.Milliseconds, track, plan.Colors[index]); count++;
            }
            fresh[plan] = count;
        }
        return plans.Select(p => new SampleResult(p.Evidence, fresh.GetValueOrDefault(p), p.Hits)).ToArray();
    }
    private sealed record Entry(float[] Feature, double Time, FootballTrack Track, Scalar? Color);
    private readonly Dictionary<(string Camera, string Class, int Id), Entry> _cache = new();
    private readonly Dictionary<string, (string Stream, double Time, int Width, int Height)> _streams = new();
    public (IdentityEvidence?[] Evidence, int Fresh, int Cached) Sample(string camera, string stream, double milliseconds,
        Mat image, IReadOnlyList<FootballTrack> tracks, double refreshMilliseconds,
        Func<Mat, IReadOnlyList<YoloDetection>, IdentityEvidence?[]> observe)
    {
        var sample = SampleMany([new(camera, stream, milliseconds, image, tracks)], refreshMilliseconds,
            requests => requests.Select(r => observe(r.Image, r.People)).ToArray())[0];
        return (sample.Evidence, sample.Fresh, sample.Cached);
    }
    private Plan Prepare(Frame frame, double refreshMilliseconds)
    {
        var (camera, stream, milliseconds, image, tracks) = frame;
        if (!double.IsFinite(milliseconds) || milliseconds < 0 || !double.IsFinite(refreshMilliseconds) || refreshMilliseconds is < 0 or > 5000
            || string.IsNullOrWhiteSpace(camera) || string.IsNullOrWhiteSpace(stream) || image.Empty() || image.Type() != MatType.CV_8UC3)
            throw new InvalidDataException("ReID采样图像、会话或时间配置无效。");
        if (_streams.TryGetValue(camera, out var last) && (last.Stream != stream || milliseconds < last.Time || last.Width != image.Width || last.Height != image.Height))
            foreach (var key in _cache.Keys.Where(k => k.Camera == camera).ToArray()) _cache.Remove(key);
        _streams[camera] = (stream, milliseconds, image.Width, image.Height);
        foreach (var key in _cache.Where(p => p.Key.Camera == camera && milliseconds - p.Value.Time > 5000).Select(p => p.Key).ToArray()) _cache.Remove(key);
        var people = tracks.Select(t => new YoloDetection(0, t.ClassName, (float)t.Confidence, t.Cx, t.Cy, t.Width, t.Height)).ToArray();
        var evidence = new IdentityEvidence?[tracks.Count];
        var pending = new List<int>(); var colors = new Dictionary<int, Scalar?>(); var hits = 0;
        foreach (var candidate in FootballIdentityModels.EligibleCandidates(image, people))
        {
            var index = candidate.Index; var track = tracks[index]; var key = (camera, track.ClassName, track.Id);
            var color = ShirtColor.SampleLab(image, track); colors[index] = color;
            if (_cache.TryGetValue(key, out var entry) && track.Role != "person_observed" && entry.Track.Role != "person_observed" && milliseconds - entry.Time < refreshMilliseconds
                && double.Hypot(track.Cx - entry.Track.Cx, track.Cy - entry.Track.Cy) <= Math.Max(track.Height, entry.Track.Height) * 1.5
                && track.Height / entry.Track.Height is >= .5 and <= 2 && track.Width / entry.Track.Width is >= .5 and <= 2
                && color is { } current && entry.Color is { } previous
                && Math.Sqrt(Math.Pow((current.Val0 - previous.Val0) * .25, 2) + Math.Pow(current.Val1 - previous.Val1, 2) + Math.Pow(current.Val2 - previous.Val2, 2)) <= 18)
            { evidence[index] = new(entry.Feature); hits++; }
            else pending.Add(index);
        }
        return new(frame, people, evidence, pending, colors, hits);
    }
    public void Clear() { _cache.Clear(); _streams.Clear(); }
}
