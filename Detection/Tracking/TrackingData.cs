using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;

namespace VisionInspection.Detection.Tracking;

internal sealed record TrackedDetection
{
    [JsonPropertyName("track_id")] public int Id { get; init; }
    [JsonPropertyName("class_name")] public string ClassName { get; init; } = "";
    [JsonPropertyName("confidence")] public double Confidence { get; init; }
    [JsonPropertyName("cx")] public double Cx { get; init; }
    [JsonPropertyName("cy")] public double Cy { get; init; }
    [JsonPropertyName("width")] public double Width { get; init; }
    [JsonPropertyName("height")] public double Height { get; init; }
}

internal static class TrackingData
{
    public static double Number(IReadOnlyDictionary<string, string> values, string key, double fallback, double min, double max)
    {
        if (!double.TryParse(values.GetValueOrDefault(key, fallback.ToString(CultureInfo.InvariantCulture)),
                NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value) || value < min || value > max)
            throw new InvalidDataException($"{key} 必须在 {min} 到 {max} 之间");
        return value;
    }

    public static void CopyMetadata(NodeResult source, NodeResult target)
    {
        foreach (var key in new[] { "stream_id", "frame_index", "timestamp_ms", "timestamp_source", "fps", "model_classes_json" })
            if (source.Values.TryGetValue(key, out var value)) target.Values[key] = value;
    }
}
