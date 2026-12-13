using OpenCvSharp;
using VisionInspection.Detection.Football;
using VisionInspection.Modules.Football;
using System.Text.Json;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballBallSearchTests
{
    [Fact]
    public void LegacyParametersKeepFastDefaults_AndNewSettingsRoundTrip()
    {
        using var legacyDetect = new FootballDetectionNode("detect", new() { ["source"] = "video" });
        using var legacyTrack = new FootballTrackingNode("track", new() { ["source"] = "detect" });
        Assert.Equal("快速", legacyDetect.Params["ball_search_mode"]);
        Assert.Equal("关闭", legacyTrack.Params.GetValueOrDefault("camera_motion", "关闭"));
        legacyDetect.SetParam("ball_search_mode", "原分辨率分块");
        legacyDetect.SetParam("ball_tile_overlap", "160");
        legacyTrack.SetParam("camera_motion", "开启");
        using var restoredDetect = new FootballDetectionNode("detect", JsonSerializer.Deserialize<Dictionary<string, string>>(JsonSerializer.Serialize(legacyDetect.Params)));
        using var restoredTrack = new FootballTrackingNode("track", JsonSerializer.Deserialize<Dictionary<string, string>>(JsonSerializer.Serialize(legacyTrack.Params)));
        Assert.Equal("原分辨率分块", restoredDetect.Params["ball_search_mode"]);
        Assert.Equal("160", restoredDetect.Params["ball_tile_overlap"]);
        Assert.Equal("开启", restoredTrack.Params["camera_motion"]);
    }

    [Theory]
    [InlineData(1920, 1080, 8)]
    [InlineData(640, 640, 1)]
    [InlineData(320, 240, 1)]
    [InlineData(1280, 720, 6)]
    public void Tiles_CoverWholeImageWithoutShrinkingOrGoingOutOfBounds(int width, int height, int expected)
    {
        var tiles = FootballBallSearch.Tiles(new Size(width, height));
        Assert.Equal(expected, tiles.Count); Assert.Equal(tiles.Count, tiles.Distinct().Count());
        foreach (var tile in tiles)
        {
            Assert.InRange(tile.Width, 1, 640); Assert.InRange(tile.Height, 1, 640);
            Assert.InRange(tile.X, 0, width - tile.Width); Assert.InRange(tile.Y, 0, height - tile.Height);
        }
        using var covered = new Mat(height, width, MatType.CV_8UC1, Scalar.Black);
        foreach (var tile in tiles) Cv2.Rectangle(covered, tile, Scalar.White, -1);
        Assert.Equal(width * height, Cv2.CountNonZero(covered));
    }

    [Fact]
    public void InvalidOverlap_IsRejectedInsteadOfLoopingForever()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FootballBallSearch.Tiles(new Size(1920, 1080), 640, 640));
        Assert.Throws<ArgumentOutOfRangeException>(() => FootballBallSearch.Tiles(new Size(1920, 1080), 640, -1));
    }
}
