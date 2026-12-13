using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using VisionInspection.Modules.Football;
using Xunit;
using Xunit.Abstractions;

namespace VisionInspection.Tests;

public sealed class FootballCameraMotionTests(ITestOutputHelper log)
{
    private static Mat Background()
    {
        var image = new Mat(400, 600, MatType.CV_8UC3, new Scalar(30, 110, 30));
        var random = new Random(751);
        for (var i = 0; i < 180; i++) Cv2.Circle(image, new Point(random.Next(10, 590), random.Next(10, 390)), random.Next(2, 5), Scalar.All(random.Next(50, 240)), -1);
        Cv2.Rectangle(image, new Rect(108, 170, 24, 60), new Scalar(57, 73, 155), -1);
        return image;
    }

    [Theory]
    [InlineData("开启", true)]
    [InlineData("关闭", false)]
    public void CameraPan_WithCurrentDetection_RetainsIdentityOnlyWhenCompensated(string mode, bool sameIdentity)
    {
        using var first = Background(); using var second = new Mat();
        using var transform = Mat.FromArray(new double[,] { { 1, 0, 36 }, { 0, 1, 6 } });
        Cv2.WarpAffine(first, second, transform, first.Size());
        using var node = new FootballTrackingNode("track", new() { ["source"] = "detect", ["camera_motion"] = mode });
        FootballTrack Run(Mat image, int frame, double x, double y)
        {
            var input = new NodeResult(); input.Values["stream_id"] = "pan"; input.Values["frame_index"] = frame.ToString();
            input.Values["detections_json"] = JsonSerializer.Serialize(new[] { new YoloDetection(2, "player", .9f, x, y, 24, 24) });
            var ctx = new PipelineRunContext(image); ctx.Images["detect"] = image; ctx.Results["detect"] = input;
            var result = node.Run(image, ctx); using var output = result.OutputImage;
            log.WriteLine($"frame={frame}, motion={result.Values.GetValueOrDefault("camera_motion_state")}, transform={result.Values.GetValueOrDefault("camera_motion_json")}, inliers={result.Values.GetValueOrDefault("camera_motion_inliers")}");
            return Assert.Single(JsonSerializer.Deserialize<List<FootballTrack>>(result.Values["tracks_json"])!);
        }
        var before = Run(first, 0, 120, 200); var after = Run(second, 1, 156, 206);
        Assert.Equal(sameIdentity, before.Id == after.Id); Assert.Equal(156, after.Cx); Assert.Equal(206, after.Cy);
    }

    [Fact]
    public void Estimator_ReportsTranslation_AndResetsOnStreamSeekResizeAndDispose()
    {
        using var first = Background(); using var second = new Mat();
        using var transform = Mat.FromArray(new double[,] { { 1, 0, 36 }, { 0, 1, 6 } });
        Cv2.WarpAffine(first, second, transform, first.Size());
        using var motion = new FootballCameraMotion();
        Assert.Null(motion.Update(first, [], "m", 0));
        var accepted = motion.Update(second, [], "m", 1); Assert.NotNull(accepted);
        Assert.InRange(accepted!.Value.Tx, 35, 37); Assert.InRange(accepted.Value.Ty, 5, 7);
        Assert.Equal(accepted, motion.Update(second, [], "m", 1));
        Assert.Null(motion.Update(first, [], "new", 2)); Assert.Null(motion.Update(second, [], "new", 1));
        using var resized = new Mat(); Cv2.Resize(first, resized, new Size(300, 200));
        Assert.Null(motion.Update(resized, [], "new", 2));
        motion.Dispose(); Assert.Null(motion.Update(first, [], "new", 3));
        Assert.Null(motion.Update(second, [], "new", 20));
    }

    [Fact]
    public void TexturelessBackground_IsUnavailableRatherThanInventingCameraMotion()
    {
        using var image = new Mat(400, 600, MatType.CV_8UC3, Scalar.Black);
        using var motion = new FootballCameraMotion();
        Assert.Null(motion.Update(image, [], "m", 0)); Assert.Null(motion.Update(image, [], "m", 1));
        Assert.Equal("背景特征不足", motion.State); Assert.Equal(0, motion.Inliers);
    }

    [Fact]
    public void CameraPanAcrossMissingObservation_NeverPublishesAPredictedPerson()
    {
        using var first = Background(); using var second = new Mat(); using var third = new Mat();
        using var transform = Mat.FromArray(new double[,] { { 1, 0, 36 }, { 0, 1, 6 } });
        Cv2.WarpAffine(first, second, transform, first.Size()); Cv2.WarpAffine(second, third, transform, first.Size());
        using var node = new FootballTrackingNode("track", new() { ["source"] = "detect", ["camera_motion"] = "开启" });
        int? initialId = null;
        foreach (var (image, frame) in new[] { (first, 0), (second, 1), (third, 2) })
        {
            var input = new NodeResult(); input.Values["stream_id"] = "missing"; input.Values["frame_index"] = frame.ToString();
            input.Values["detections_json"] = JsonSerializer.Serialize(frame == 1 ? Array.Empty<YoloDetection>()
                : new[] { new YoloDetection(2, "player", .9f, 120 + 36 * frame, 200 + 6 * frame, 24, 24) });
            var ctx = new PipelineRunContext(image); ctx.Images["detect"] = image; ctx.Results["detect"] = input;
            var result = node.Run(image, ctx); using var output = result.OutputImage;
            var tracks = JsonSerializer.Deserialize<List<FootballTrack>>(result.Values["tracks_json"])!;
            if (frame == 0) initialId = Assert.Single(tracks).Id;
            else if (frame == 1) Assert.Empty(tracks);
            else Assert.Equal(initialId, Assert.Single(tracks).Id);
        }
    }
}
