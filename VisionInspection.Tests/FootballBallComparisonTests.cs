using System.Diagnostics;
using System.IO;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Modules.Football;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballBallComparisonTests
{
    [Fact]
    public void RealVideos_BallModelComparison()
    {
        var folder = Environment.GetEnvironmentVariable("VISION_BALL_EVAL_DIR");
        if (string.IsNullOrWhiteSpace(folder)) return;
        var models = JsonSerializer.Deserialize<Dictionary<string, string>>(Environment.GetEnvironmentVariable("VISION_BALL_EVAL_MODELS")!)!;
        var people = Environment.GetEnvironmentVariable("VISION_FOOTBALL_MODEL_DIR")!;
        Dictionary<string, string> videos = new()
        {
            ["original"] = @"D:\codex\github-updates\VisionInspection-condition-fix\runs\football_acceptance\0bfacc_0.mp4",
            ["second"] = @"D:\codex\football-node-qa\recovery_v17\2e57b9_0.mp4"
        };
        foreach (var model in models) foreach (var video in videos)
        {
            var path = Path.Combine(folder, model.Key, video.Key); Directory.CreateDirectory(path);
            using var capture = new VideoCapture(video.Value); Assert.True(capture.IsOpened());
            using var node = new FootballDetectionNode("detect", new() { ["source"] = "video", ["model_dir"] = people,
                ["ball_model_dir"] = model.Value, ["execution_provider"] = "DirectML", ["ball_refine"] = "开启",
                ["ball_search_mode"] = Environment.GetEnvironmentVariable("VISION_BALL_SEARCH_MODE") ?? "快速" });
            var init = Stopwatch.StartNew(); node.EnsureLoaded(Environment.CurrentDirectory); init.Stop();
            var rows = new List<object>(); var durations = new List<double>();
            capture.Set(VideoCaptureProperties.PosFrames, 75);
            for (var index = 75; index < 750; index++)
            {
                using var image = new Mat(); Assert.True(capture.Read(image));
                var ctx = new PipelineRunContext(image); ctx.Images["video"] = image;
                var input = new NodeResult(); ctx.Results["video"] = input;
                input.Values["stream_id"] = video.Key; input.Values["frame_index"] = index.ToString();
                input.Values["timestamp_ms"] = (index * 40).ToString();
                var watch = Stopwatch.StartNew(); var result = node.Run(image, ctx); watch.Stop();
                using var output = result.OutputImage;
                if (index < 100) continue;
                durations.Add(watch.Elapsed.TotalMilliseconds);
                rows.Add(new { frame = index, detections = result.Values, detector_ms = watch.Elapsed.TotalMilliseconds });
            }
            Assert.Equal(650, rows.Count);
            var audit = new { model = model.Key, video = video.Key, frames = rows, average_ms = durations.Average(),
                p95_ms = durations.Order().ElementAt((int)(durations.Count * .95)), initialization_ms = init.Elapsed.TotalMilliseconds,
                note = "DirectML detector node only, warmup frames 75..99, excludes decoding/GUI/tracking and model initialization. Candidate coverage is not recall." };
            File.WriteAllText(Path.Combine(path, "audit.json"), JsonSerializer.Serialize(audit));
            Console.WriteLine($"{model.Key}/{video.Key}: {audit.average_ms:F2} ms, P95 {audit.p95_ms:F2} ms");
        }
    }
}
