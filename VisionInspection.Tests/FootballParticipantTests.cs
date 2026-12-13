using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballParticipantTests
{
    [Fact]
    public void FootballNode_DoesNotCountRefereeSpectatorOrUnknownAsTeamPlayers()
    {
        using var image = new Mat(600, 1000, MatType.CV_8UC3, new Scalar(30, 140, 30));
        FootballTrack Track(int id, string category, int x, int y, Scalar shirt)
        {
            Cv2.Rectangle(image, new Rect(x - 30, y - 50, 60, 100), shirt, -1);
            return new() { Id = id, ClassName = category, Confidence = .95, Cx = x, Cy = y, Width = 60, Height = 100 };
        }
        var tracks = new[] {
            Track(1, "player", 150, 200, new(20, 20, 220)),
            Track(2, "goalkeeper", 350, 200, new(240, 240, 240)),
            Track(3, "player", 550, 200, Scalar.Black),
            Track(4, "referee", 750, 200, new(20, 20, 220)),
            Track(5, "player", 150, 530, new(20, 20, 220)) };
        var region = new FieldCalibration(1, 1000, 600, [new(0, .1), new(1, .1), new(1, .8), new(0, .8)]);
        using var node = new FootballAnalysisNode("football", new() { ["source"] = "tracks",
            ["team_a_color"] = "#DC1414", ["team_b_color"] = "#F0F0F0", ["pitch_roi_json"] = JsonSerializer.Serialize(region) });
        var ctx = new PipelineRunContext(image); ctx.Images["tracks"] = image;
        var input = new NodeResult(); ctx.Results["tracks"] = input;
        input.Values["tracks_json"] = JsonSerializer.Serialize(tracks);
        input.Values["timestamp_ms"] = "0"; input.Values["stream_id"] = "match";
        input.Values["model_classes_json"] = "[\"player\",\"goalkeeper\",\"referee\",\"ball\"]";
        var result = node.Run(image, ctx);
        using var output = result.OutputImage;
        Assert.Equal("1", result.Values["team_a_count"]);
        Assert.Equal("1", result.Values["team_b_count"]);
        Assert.Equal("1", result.Values["unassigned_players"]);
        Assert.Equal("1", result.Values["referee_count"]);
        Assert.Equal("1", result.Values["outside_count"]);
        Assert.Equal("2", result.Values["player_count"]);
        Assert.Equal("true", result.Values["pitch_filter_enabled"]);
        Assert.Equal("false", result.Values["calibrated"]);
        Assert.Equal("true", result.Values["referee_model_supported"]);
        Assert.DoesNotContain(result.Annotations, a => a.Label.Contains("#3 ") || a.Label.Contains("#4 ") || a.Label.Contains("#5 "));
        var excluded = JsonSerializer.Deserialize<List<FootballTrack>>(result.Values["excluded_tracks_json"])!;
        Assert.Equal(new[] { "referee", "outside" }, excluded.Select(t => t.Role));
        node.SetParam("show_non_players", "显示");
        var visible = node.Run(image, ctx); using var visibleImage = visible.OutputImage;
        Assert.Contains(visible.Annotations, a => a.Label.Contains("#4 ") && a.Label.Contains("裁判候选"));
        Assert.Contains(visible.Annotations, a => a.Label == "#1 A队");
        Assert.Equal("2", visible.Values["player_count"]);
        var recipe = JsonSerializer.Deserialize<VisionInspection.Models.RecipeNode>(JsonSerializer.Serialize(
            new VisionInspection.Models.RecipeNode { Type = node.Type, Params = node.Params.ToDictionary(p => p.Key, p => p.Value) }))!;
        using var restored = new FootballAnalysisNode("restored", recipe.Params);
        var roundTrip = restored.Run(image, ctx); using var restoredImage = roundTrip.OutputImage;
        Assert.Equal("2", roundTrip.Values["player_count"]);
        Assert.Equal("1", roundTrip.Values["outside_count"]);
        input.Values["model_classes_json"] = "[\"player\",\"ball\"]";
        var twoClasses = node.Run(image, ctx); using var twoClassImage = twoClasses.OutputImage;
        Assert.Contains("无独立裁判类别", twoClasses.Values["match_summary"]);
    }

    [Fact]
    public void FootballNode_DoesNotForceCountToTwentyTwo_AndSupportsKeeperColors()
    {
        using var image = new Mat(400, 600, MatType.CV_8UC3, new Scalar(20, 20, 220));
        var tracks = Enumerable.Range(1, 23).Select(id => new FootballTrack { Id = id, ClassName = "player", Confidence = .95,
            Cx = 300, Cy = 200, Width = 60, Height = 100 }).ToList();
        using var node = new FootballAnalysisNode("football", new() { ["source"] = "tracks", ["team_a_color"] = "#DC1414", ["keeper_a_color"] = "#00FFFF" });
        var ctx = new PipelineRunContext(image); ctx.Images["tracks"] = image; var input = new NodeResult(); ctx.Results["tracks"] = input;
        input.Values["tracks_json"] = JsonSerializer.Serialize(tracks); input.Values["timestamp_ms"] = "0"; input.Values["stream_id"] = "m";
        var result = node.Run(image, ctx); using var output = result.OutputImage;
        Assert.Equal("23", result.Values["player_count"]);
        Assert.Contains("未匹配", result.Values["player_count_status"]);
        image.SetTo(new Scalar(255, 255, 0));
        tracks = [tracks[0] with { ClassName = "goalkeeper" }];
        input.Values["tracks_json"] = JsonSerializer.Serialize(tracks);
        var keeper = node.Run(image, ctx); using var keeperImage = keeper.OutputImage;
        Assert.Equal("1", keeper.Values["team_a_count"]);
        Assert.Contains(keeper.Annotations, a => a.Label.Contains("门将"));
        node.SetParam("pitch_roi_json", JsonSerializer.Serialize(new FieldCalibration(1, 600, 400,
            [new(0, 0), new(1, 1), new(1, 0), new(0, 1)])));
        Assert.Throws<System.IO.InvalidDataException>(() => node.Run(image, ctx));
    }
}
