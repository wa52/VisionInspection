using OpenCvSharp;

namespace VisionInspection.Detection.Football;

public static class ShirtColor
{
    public static Scalar? SampleLab(Mat image, FootballTrack track, bool excludeGreen = true)
    {
        if (track.Cx < 0 || track.Cx >= image.Width || track.Cy < 0 || track.Cy >= image.Height) return null;
        var x1 = Math.Clamp((int)(track.Cx - track.Width * .30), 0, image.Width - 1);
        var x2 = Math.Clamp((int)(track.Cx + track.Width * .30), x1 + 1, image.Width);
        var y1 = Math.Clamp((int)(track.Cy - track.Height * .32), 0, image.Height - 1);
        var y2 = Math.Clamp((int)(track.Cy + track.Height * .02), y1 + 1, image.Height);
        if (x2 - x1 < 2 || y2 - y1 < 2) return null;
        var pixels = new List<Vec3b>();
        for (var y = y1; y < y2; y++) for (var x = x1; x < x2; x++)
        {
            var p = image.At<Vec3b>(y, x);
            if (excludeGreen && p.Item1 > p.Item2 * 1.10 && p.Item1 > p.Item0 * 1.15) continue;
            pixels.Add(p);
        }
        if (pixels.Count < Math.Max(4, (x2 - x1) * (y2 - y1) / 5)) return null;
        // Large white back numbers must not turn a colored jersey into the opposing white kit.
        var colored = pixels.Where(p => Math.Max(p.Item0, Math.Max(p.Item1, p.Item2)) - Math.Min(p.Item0, Math.Min(p.Item1, p.Item2))
            > Math.Max(p.Item0, Math.Max(p.Item1, p.Item2)) * .4).ToList();
        if (colored.Count >= pixels.Count * .25) pixels = colored;
        // Exact byte-channel median without three sorts and their temporary arrays.
        Span<int> counts = stackalloc int[256 * 3]; counts.Clear();
        foreach (var p in pixels) { counts[p.Item0]++; counts[256 + p.Item1]++; counts[512 + p.Item2]++; }
        static byte Median(ReadOnlySpan<int> channel, int middle)
        {
            var seen = 0;
            for (var i = 0; i < channel.Length; i++) { seen += channel[i]; if (seen > middle) return (byte)i; }
            throw new InvalidOperationException("Empty jersey color histogram.");
        }
        var middle = pixels.Count / 2;
        using var pixel = new Mat(1, 1, MatType.CV_8UC3, new Scalar(Median(counts[..256], middle), Median(counts[256..512], middle), Median(counts[512..], middle)));
        using var lab = new Mat(); Cv2.CvtColor(pixel, lab, ColorConversionCodes.BGR2Lab);
        return Cv2.Mean(lab);
    }
}
