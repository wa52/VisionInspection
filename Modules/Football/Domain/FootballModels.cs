using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenCvSharp;

namespace VisionInspection.Detection.Football;

public sealed record FootballTrack
{
    [JsonPropertyName("track_id")] public int Id { get; init; }
    [JsonPropertyName("class_name")] public string ClassName { get; init; } = "";
    [JsonPropertyName("confidence")] public double Confidence { get; init; }
    [JsonPropertyName("cx")] public double Cx { get; init; }
    [JsonPropertyName("cy")] public double Cy { get; init; }
    [JsonPropertyName("width")] public double Width { get; init; }
    [JsonPropertyName("height")] public double Height { get; init; }
    public string Team { get; init; } = "Unknown";
    public string Role { get; init; } = "unassigned";
    public double? FieldX { get; init; }
    public double? FieldY { get; init; }
    public string? JerseyNumber { get; init; }
}

public sealed record FieldPoint(double X, double Y);
public sealed record FieldCalibration(int Version, int ImageWidth, int ImageHeight, FieldPoint[] Points);

public sealed class MatchEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public double Seconds { get; set; }
    public string Type { get; set; } = "goal";
    public string Team { get; set; } = "A";
    public string PlayerId { get; set; } = "";
    public string Status { get; set; } = "candidate";
    public string Note { get; set; } = "";
    public string Source { get; set; } = "manual";
    public string StreamId { get; set; } = "";
    public long? FrameIndex { get; set; }
}

public sealed record FootballRules(double Length = 105, double Width = 68, double PossessionRadius = 2,
    double AmbiguityDistance = .5, double ConfirmSeconds = .3, double MaxFrameGap = .5,
    double UnknownTimeout = 2, double DangerDepth = 30, double DangerWidth = 44, bool APositive = true);

public static class FootballData
{
    public static Mat NormalizeImage(Mat image)
    {
        if (image.Channels() == 3) return image.Clone();
        if (image.Channels() is not (1 or 4)) throw new InvalidDataException("足球图像必须为1、3或4通道。");
        var output = new Mat();
        try
        {
            Cv2.CvtColor(image, output, image.Channels() == 1 ? ColorConversionCodes.GRAY2BGR : ColorConversionCodes.BGRA2BGR);
            return output;
        }
        catch { output.Dispose(); throw; }
    }
    public static double Number(IReadOnlyDictionary<string, string> p, string key, double fallback, double min, double max)
    {
        if (!double.TryParse(p.GetValueOrDefault(key, fallback.ToString(CultureInfo.InvariantCulture)),
            NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value) || value < min || value > max)
            throw new InvalidDataException($"{key} 必须在 {min} 到 {max} 之间");
        return value;
    }
    public static bool IsBall(string name) => name.Equals("ball", StringComparison.OrdinalIgnoreCase) || name == "足球";
    public static bool IsPlayer(string name) => new[] { "player", "goalkeeper", "person", "球员", "守门员" }.Contains(name, StringComparer.OrdinalIgnoreCase);
    public static bool IsReferee(string name) => new[] { "referee", "official", "裁判" }.Contains(name, StringComparer.OrdinalIgnoreCase);
    public static void CopyTiming(NodeResult source, NodeResult output)
    {
        foreach (var key in new[] { "stream_id", "frame_index", "timestamp_ms", "timestamp_source", "fps", "model_classes_json" })
            if (source.Values.TryGetValue(key, out var value)) output.Values[key] = value;
    }
    public static List<MatchEvent> Events(string json)
    {
        var events = JsonSerializer.Deserialize<List<MatchEvent>>(json) ?? [];
        if (events.Count > 10000 || events.Any(e => string.IsNullOrWhiteSpace(e.Id) || !double.IsFinite(e.Seconds) || e.Seconds < 0
            || !new[] { "goal", "yellow", "red", "corner" }.Contains(e.Type)
            || !new[] { "A", "B" }.Contains(e.Team) || !new[] { "candidate", "confirmed", "rejected" }.Contains(e.Status))
            || events.Select(e => e.Id).Distinct().Count() != events.Count)
            throw new InvalidDataException("事件记录的类型、时间、球队、状态或唯一编号无效");
        return events;
    }

    public static List<MatchEvent> MergeEvents(IEnumerable<MatchEvent> upstream, IEnumerable<MatchEvent> reviewed)
    {
        var merged = upstream.ToDictionary(e => e.Id);
        foreach (var item in reviewed) merged[item.Id] = item;
        return Events(JsonSerializer.Serialize(merged.Values.OrderBy(e => e.Seconds).ThenBy(e => e.Id)));
    }

    public static List<MatchEvent> ImportEvents(IEnumerable<MatchEvent> existing, IEnumerable<MatchEvent> imported)
    {
        var merged = existing.ToDictionary(e => e.Id);
        foreach (var item in imported)
        {
            if (merged.TryGetValue(item.Id, out var current) && current.Status is "confirmed" or "rejected" && item.Status == "candidate") continue;
            merged[item.Id] = item;
        }
        return Events(JsonSerializer.Serialize(merged.Values.OrderBy(e => e.Seconds).ThenBy(e => e.Id)));
    }
}

public sealed class FieldMapper : IDisposable
{
    private readonly Mat _transform;
    public FieldMapper(FieldCalibration calibration, double length, double width, int imageWidth, int imageHeight)
    {
        var points = calibration.Points;
        if (calibration.Version != 1 || calibration.ImageWidth <= 0 || calibration.ImageHeight <= 0 || points == null || points.Length != 4
            || imageWidth <= 0 || imageHeight <= 0 || length <= 0 || width <= 0
            || points.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y) || p.X < 0 || p.X > 1 || p.Y < 0 || p.Y > 1)
            || Math.Abs((double)imageWidth / imageHeight / ((double)calibration.ImageWidth / calibration.ImageHeight) - 1) > .01)
            throw new InvalidDataException("球场标定无效或图像比例变化，请在当前画面重新四点标定");
        var crosses = Enumerable.Range(0, 4).Select(i =>
        {
            var a = points[i]; var b = points[(i + 1) % 4]; var c = points[(i + 2) % 4];
            return (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
        }).ToArray();
        if (crosses.Any(c => Math.Abs(c) < .00001) || crosses.Any(c => Math.Sign(c) != Math.Sign(crosses[0])))
            throw new InvalidDataException("四个场角必须按左上、右上、右下、左下顺序组成凸四边形");
        _transform = Cv2.GetPerspectiveTransform(points.Select(p => new Point2f((float)(p.X * imageWidth), (float)(p.Y * imageHeight))),
            new[] { new Point2f(0, 0), new Point2f((float)length, 0), new Point2f((float)length, (float)width), new Point2f(0, (float)width) });
    }
    public FieldPoint Map(double x, double y)
    {
        var point = Cv2.PerspectiveTransform(new[] { new Point2f((float)x, (float)y) }, _transform)[0];
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) throw new InvalidDataException("球场坐标变换无效");
        return new(point.X, point.Y);
    }
    public void Dispose() => _transform.Dispose();
}
