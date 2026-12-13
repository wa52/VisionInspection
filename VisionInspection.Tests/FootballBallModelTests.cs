using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Modules.Football;
using VisionInspection.Plugins;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballBallModelTests
{
    [Fact]
    public void ExistingBallAnchorCannotPreventScheduledGlobalReacquisition()
    {
        var people = Environment.GetEnvironmentVariable("VISION_FOOTBALL_MODEL_DIR");
        if (string.IsNullOrWhiteSpace(people)) return;
        using var node = new FootballDetectionNode("detect", new() { ["source"] = "video", ["model_dir"] = people,
            ["ball_refine"] = "开启", ["ball_search_interval"] = "15", ["execution_provider"] = "DirectML" });
        node.EnsureLoaded(Environment.CurrentDirectory);
        void Set(string name, object value) => typeof(FootballDetectionNode).GetField(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(node, value);
        Set("_lastBall", new YoloDetection(0, "ball", .5f, 320, 320, 8, 8));
        Set("_stream", "anchor-test"); Set("_frame", 29L); Set("_ballFrame", 29L); Set("_searchFrame", 0L);
        using var image = new Mat(640, 640, MatType.CV_8UC3, Scalar.Black);
        var ctx = new PipelineRunContext(image); ctx.Images["video"] = image;
        var source = new NodeResult(); ctx.Results["video"] = source;
        source.Values["stream_id"] = "anchor-test"; source.Values["frame_index"] = "30"; source.Values["timestamp_ms"] = "1200";
        var result = node.Run(image, ctx); using var output = result.OutputImage;
        Assert.True(int.Parse(result.Values["ball_search_tiles"]) > 0);
        using var singleChannel = image.Reshape(1);
        Assert.Equal(0, Cv2.CountNonZero(singleChannel));
    }
    [Fact]
    public void BatchDetectionOmitsOnlyPreviewAndPreservesInputAndDetections()
    {
        var people = Environment.GetEnvironmentVariable("VISION_FOOTBALL_MODEL_DIR");
        if (string.IsNullOrWhiteSpace(people)) return;
        using var node = new FootballDetectionNode("detect", new() { ["model_dir"] = people, ["execution_provider"] = "DirectML" });
        node.EnsureLoaded(Environment.CurrentDirectory);
        using var image = new Mat(640, 640, MatType.CV_8UC3, Scalar.Black);
        var context = new PipelineRunContext(image);
        var normal = node.Run(image, context); using var preview = normal.OutputImage;
        var bufferField = typeof(FootballDetectionNode).GetField("_inputBuffer",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var firstBuffer = bufferField.GetValue(node);
        Assert.NotNull(firstBuffer);
        var batch = node.RunForBatch(image, context);
        Assert.Same(firstBuffer, bufferField.GetValue(node));
        Assert.NotNull(preview); Assert.Null(batch.OutputImage);
        Assert.Equal(normal.Values["detections_json"], batch.Values["detections_json"]);
        Assert.Equal(normal.Annotations.Count, batch.Annotations.Count);
        preview!.SetTo(Scalar.White);
        using var singleChannel = image.Reshape(1);
        Assert.Equal(0, Cv2.CountNonZero(singleChannel));
        node.Dispose(); Assert.Null(bufferField.GetValue(node));
    }
    [Fact]
    public void InstalledPlugin_DedicatedBallModelExecutesWithTrackingOnBothVideos()
    {
        var directory = Environment.GetEnvironmentVariable("VISION_INSTALLED_BALL_PLUGIN_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        var ball = Environment.GetEnvironmentVariable("VISION_DEDICATED_BALL_MODEL")!;
        var people = Environment.GetEnvironmentVariable("VISION_FOOTBALL_MODEL_DIR")!;
        using var catalog = new PluginCatalog(); catalog.Reload(directory);
        foreach (var video in new[] { @"D:\codex\github-updates\VisionInspection-condition-fix\runs\football_acceptance\0bfacc_0.mp4",
            @"D:\codex\football-node-qa\recovery_v17\2e57b9_0.mp4" })
        {
            using var node = catalog.Create("FootballDetection", "detect", new() { ["source"] = "video", ["model_dir"] = people,
                ["ball_model_dir"] = ball, ["ball_refine"] = "开启", ["execution_provider"] = "DirectML" })!;
            ((IPluginRuntime)node).Initialize(new(Environment.CurrentDirectory, _ => { }));
            using var tracker = catalog.Create("FootballTracking", "track", new() { ["source"] = "detect" })!;
            using var capture = new VideoCapture(video); Assert.True(capture.IsOpened());
            capture.Set(VideoCaptureProperties.PosFrames, 100);
            for (var frame = 100; frame < 120; frame++)
            {
                using var image = new Mat(); Assert.True(capture.Read(image));
                var ctx = new PipelineRunContext(image); ctx.Images["video"] = image;
                var source = new NodeResult(); ctx.Results["video"] = source;
                source.Values["stream_id"] = video; source.Values["frame_index"] = frame.ToString();
                source.Values["timestamp_ms"] = (frame * 40).ToString();
                var detected = node.Run(image, ctx); using var di = detected.OutputImage;
                Assert.True(int.Parse(detected.Values["player_candidates"]) > 0);
                ctx.Results["detect"] = detected; ctx.Images["detect"] = di!;
                var tracked = tracker.Run(image, ctx); using var ti = tracked.OutputImage;
                Assert.Contains("tracks_json", tracked.Values.Keys);
            }
        }
    }

    [Fact]
    public void DedicatedBallOnlyModel_LoadsAsRefiner_NotAsPersonnelModel()
    {
        var ball = Environment.GetEnvironmentVariable("VISION_DEDICATED_BALL_MODEL");
        if (string.IsNullOrWhiteSpace(ball)) return;
        var people = Environment.GetEnvironmentVariable("VISION_FOOTBALL_MODEL_DIR")!;
        using var invalidMain = new FootballDetectionNode("invalid", new() { ["model_dir"] = ball });
        Assert.Throws<System.IO.InvalidDataException>(() => invalidMain.EnsureLoaded(Environment.CurrentDirectory));
        using var node = new FootballDetectionNode("detect", new() { ["model_dir"] = people, ["ball_model_dir"] = ball,
            ["ball_refine"] = "开启", ["execution_provider"] = "DirectML" });
        node.EnsureLoaded(Environment.CurrentDirectory);
        using var image = new Mat(640, 640, MatType.CV_8UC3, Scalar.Black);
        var result = node.Run(image, new PipelineRunContext(image));
        using var output = result.OutputImage;
        Assert.True(int.Parse(result.Values["inference_passes"]) > 1);
        node.Dispose();
        node.EnsureLoaded(Environment.CurrentDirectory);
    }
}
