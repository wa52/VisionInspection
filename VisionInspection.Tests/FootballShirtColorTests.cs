using System.Diagnostics;
using System.IO;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using Xunit;
using Xunit.Abstractions;

namespace VisionInspection.Tests;

public sealed class FootballShirtColorTests(ITestOutputHelper log)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Sampler_MatchesSortedReferenceIncludingClippingAndGrass(bool excludeGreen)
    {
        var random = new Random(8130);
        using var image = new Mat(96, 80, MatType.CV_8UC3);
        for (var sample = 0; sample < 40; sample++)
        {
            for (var y = 0; y < image.Height; y++) for (var x = 0; x < image.Width; x++)
                image.Set(y, x, new Vec3b((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)));
            if (sample % 5 == 0) image.SetTo(new Scalar(30, 180, 30));
            if (sample % 7 == 0) image.SetTo(new Scalar(57, 73, 155));
            var t = new FootballTrack { Cx = random.Next(-5, 85), Cy = random.Next(-5, 101), Width = random.Next(2, 130), Height = random.Next(2, 160) };
            Assert.Equal(SortedReference(image, t, excludeGreen), ShirtColor.SampleLab(image, t, excludeGreen));
        }
    }

    [Fact]
    public void RealFrameSampler_MatchesReference_AndMeasuresEquivalentWork()
    {
        var video = Environment.GetEnvironmentVariable("VISION_FOOTBALL_VIDEO");
        var replay = Environment.GetEnvironmentVariable("VISION_FOOTBALL_REPLAY");
        if (string.IsNullOrWhiteSpace(video) || string.IsNullOrWhiteSpace(replay)) return;
        using var audit = JsonDocument.Parse(File.ReadAllText(replay));
        var json = audit.RootElement.GetProperty("frames")[0].GetProperty("detections").GetProperty("detections_json").GetString()!;
        var people = JsonSerializer.Deserialize<List<YoloDetection>>(json)!.Where(d => !FootballData.IsBall(d.Class))
            .Select(d => new FootballTrack { Cx = d.Cx, Cy = d.Cy, Width = d.W, Height = d.H }).ToArray();
        using var capture = new VideoCapture(video); capture.Set(VideoCaptureProperties.PosFrames, 100);
        using var image = new Mat(); Assert.True(capture.Read(image));
        foreach (var t in people) Assert.Equal(SortedReference(image, t, true), ShirtColor.SampleLab(image, t));
        List<double> Measure(Func<Mat, FootballTrack, Scalar?> sample)
        {
            var durations = new List<double>();
            for (var i = 0; i < 70; i++)
            {
                var timer = Stopwatch.StartNew(); foreach (var t in people) sample(image, t);
                if (i >= 10) durations.Add(timer.Elapsed.TotalMilliseconds);
            }
            return durations;
        }
        var baseline = Measure((m, t) => SortedReference(m, t, true));
        var current = Measure((m, t) => ShirtColor.SampleLab(m, t));
        var report = new { people = people.Length, batches = current.Count, sorted_reference_median_ms = baseline.Order().ElementAt(30),
            current_median_ms = current.Order().ElementAt(30), sorted_reference_p95_ms = baseline.Order().ElementAt(57),
            current_p95_ms = current.Order().ElementAt(57), note = "Same frame and exact color result; sampler only, not end-to-end FPS." };
        log.WriteLine(JsonSerializer.Serialize(report));
        var folder = Environment.GetEnvironmentVariable("VISION_FOOTBALL_REPLAY_OUT");
        if (!string.IsNullOrWhiteSpace(folder))
        { Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, "shirt_sampling.json"), JsonSerializer.Serialize(report)); }
    }

    private static Scalar? SortedReference(Mat image, FootballTrack track, bool excludeGreen)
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
        var colored = pixels.Where(p => Math.Max(p.Item0, Math.Max(p.Item1, p.Item2)) - Math.Min(p.Item0, Math.Min(p.Item1, p.Item2))
            > Math.Max(p.Item0, Math.Max(p.Item1, p.Item2)) * .4).ToList();
        if (colored.Count >= pixels.Count * .25) pixels = colored;
        byte Median(Func<Vec3b, byte> channel) => pixels.Select(channel).Order().ElementAt(pixels.Count / 2);
        using var pixel = new Mat(1, 1, MatType.CV_8UC3, new Scalar(Median(p => p.Item0), Median(p => p.Item1), Median(p => p.Item2)));
        using var lab = new Mat(); Cv2.CvtColor(pixel, lab, ColorConversionCodes.BGR2Lab);
        return Cv2.Mean(lab);
    }
}
