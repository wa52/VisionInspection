using System.Globalization;
using System.Text.Json;

namespace VisionInspection.Detection.Tracking;

public sealed record TriggerGeometry(double X1, double Y1, double X2, double Y2)
{
    public static TriggerGeometry Parse(string? json, TriggerGeometry fallback) =>
        string.IsNullOrWhiteSpace(json) ? fallback : JsonSerializer.Deserialize<TriggerGeometry>(json)
            ?? throw new ArgumentException("区域或触发线格式无效");
    public void Validate(bool rectangle)
    {
        var values = new[] { X1, Y1, X2, Y2 };
        if (values.Any(v => !double.IsFinite(v) || v < 0 || v > 1)
            || (rectangle ? X2 <= X1 || Y2 <= Y1 : Math.Sqrt(Math.Pow(X2 - X1, 2) + Math.Pow(Y2 - Y1, 2)) < .01))
            throw new ArgumentException(rectangle ? "监测区域无效，请重新绘制" : "触发线过短，请重新绘制");
    }
}

public sealed record TrackingOptions(int ConfirmFrames, int LostFrames, double Hysteresis,
    bool Reverse, TriggerGeometry Line, TriggerGeometry Region)
{
    public static TrackingOptions Read(IReadOnlyDictionary<string, string> p)
    {
        var result = new TrackingOptions(Int(p, "confirm_frames", 3, 1, 100),
            Int(p, "lost_frames", 15, 1, 300), Number(p, "hysteresis", .01, 0, .2),
            p.GetValueOrDefault("direction") == "反向",
            TriggerGeometry.Parse(p.GetValueOrDefault("trigger_line"), new(.5, .1, .5, .9)),
            TriggerGeometry.Parse(p.GetValueOrDefault("monitor_roi"), new(0, 0, 1, 1)));
        result.Line.Validate(false);
        result.Region.Validate(true);
        return result;
    }
    public static int Int(IReadOnlyDictionary<string, string> p, string key, int fallback, int min, int max) =>
        (int)Number(p, key, fallback, min, max);
    public static double Number(IReadOnlyDictionary<string, string> p, string key, double fallback, double min, double max)
    {
        if (!p.TryGetValue(key, out var text) || string.IsNullOrWhiteSpace(text)) return fallback;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || !double.IsFinite(value) || value < min || value > max)
            throw new ArgumentException($"参数 {key} 必须在 {min} 到 {max} 之间");
        return value;
    }
}

public sealed record TrackedObject(int Id, int ClassId, double X, double Y, double Width, double Height,
    double Confidence, bool Confirmed, bool Armed, bool Pending, bool Submitted,
    IReadOnlyList<TrackPoint> Trail);

public sealed record TrackPoint(double X, double Y);
