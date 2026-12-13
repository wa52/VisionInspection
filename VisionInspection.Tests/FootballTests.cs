using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using VisionInspection.Models;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballTests
{
    private static FootballTrack Player(string team, double x) => new() { Id = team == "A" ? 1 : 2, ClassName = "player", Team = team, Confidence = .95, FieldX = x, FieldY = 34, Width = 20, Height = 50 };
    private static FootballTrack Ball(double x) => new() { Id = 3, ClassName = "ball", Confidence = .95, FieldX = x, FieldY = 34, Width = 5, Height = 5 };
    private static FootballTrack[] Owned(string team, double x) => [Player(team, x), Ball(x)];
    private static readonly FootballRules Rules = new(ConfirmSeconds: 0);
    private static FieldCalibration Calibration() => new(1, 1000, 600, [new(0, 0), new(1, 0), new(1, 1), new(0, 1)]);

    [Fact]
    public void Mapping_MapsCenter_RejectsCrossedCornersAndAspectChanges()
    {
        using var mapper = new FieldMapper(Calibration(), 100, 60, 1000, 600);
        Assert.Equal(50, mapper.Map(500, 300).X, 4); Assert.Equal(30, mapper.Map(500, 300).Y, 4);
        Assert.Throws<System.IO.InvalidDataException>(() => new FieldMapper(Calibration() with { Points = [new(0, 0), new(1, 1), new(1, 0), new(0, 1)] }, 100, 60, 1000, 600));
        Assert.Throws<System.IO.InvalidDataException>(() => new FieldMapper(Calibration(), 100, 60, 1000, 500));
    }

    [Fact]
    public void AttacksAndDanger_CountOncePerEpisode_AndDuplicateFrameDoesNotAddTime()
    {
        var engine = new MatchStatistics(); MatchSnapshot? result = null;
        for (var i = 0; i <= 20; i++) result = engine.Update("match", i / 10d, Owned("A", i < 10 ? 60 : 90), Rules, []);
        Assert.Equal(2, result!.ASeconds, 6); Assert.Equal(100, result.APercent);
        Assert.Equal(1, result.AAttacks); Assert.Equal(1, result.ADangerous);
        var duplicate = engine.Update("match", 2, Owned("A", 90), Rules, []);
        Assert.Equal(result.ASeconds, duplicate.ASeconds); Assert.Equal(1, duplicate.AAttacks);
        for (var i = 21; i <= 25; i++) result = engine.Update("match", i / 10d, Owned("B", 20), Rules, []);
        Assert.Equal(1, result!.BAttacks); Assert.Equal(1, result.BDangerous); Assert.True(result.UnknownSeconds > 0);
    }

    [Fact]
    public void MissingContestedMultipleBallsAndGaps_AreUnknown()
    {
        var engine = new MatchStatistics(); engine.Update("match", 0, Owned("A", 60), Rules, []);
        Assert.Equal("Unknown", engine.Update("match", .1, [Player("A", 60)], Rules, []).Possession);
        Assert.Equal("Unknown", engine.Update("match", .2, [Player("A", 60), Player("B", 60.1), Ball(60)], Rules, []).Possession);
        Assert.Equal("Unknown", engine.Update("match", .3, [Player("A", 60), Ball(60), Ball(61) with { Id = 4 }], Rules, []).Possession);
        var gap = engine.Update("match", 20, Owned("A", 60), Rules with { ConfirmSeconds = .3 }, []);
        Assert.Equal(0, gap.ASeconds); Assert.Equal(20, gap.UnknownSeconds, 6);
    }

    [Fact]
    public void PausesAndNewStreams_ResetEpisodesAndSeparateInactiveTime()
    {
        var engine = new MatchStatistics(); engine.Update("match", 0, Owned("A", 90), Rules, []);
        var pause = engine.Update("match", .2, Owned("A", 90), Rules, [], false);
        Assert.Equal(.2, pause.InactiveSeconds, 6); Assert.Equal(0, pause.ASeconds);
        var replay = engine.Update("new", 0, Owned("B", 10), Rules, []);
        Assert.Equal(0, replay.AAttacks); Assert.Equal(1, replay.BAttacks); Assert.Equal(0, replay.InactiveSeconds);
    }

    [Fact]
    public void ConfirmationAndReverseDirection_AreApplied()
    {
        var engine = new MatchStatistics(); var rules = Rules with { ConfirmSeconds = .3, APositive = false };
        for (var i = 0; i < 3; i++) Assert.Equal("Unknown", engine.Update("match", i / 10d, Owned("A", 10), rules, []).Possession);
        var result = engine.Update("match", .3, Owned("A", 10), rules, []);
        Assert.Equal("A", result.Possession); Assert.Equal(1, result.ADangerous);
    }

    [Fact]
    public void ConfirmedEventsAndTwoYellows_AreIdempotent()
    {
        var events = new List<MatchEvent> { new() { Id = "goal" }, new() { Id = "corner", Type = "corner", Team = "B", Status = "confirmed" },
            new() { Id = "y1", Type = "yellow", PlayerId = "A7", Status = "confirmed" }, new() { Id = "y2", Type = "yellow", PlayerId = "A7", Status = "confirmed" },
            new() { Id = "r", Type = "red", PlayerId = "A7", Status = "confirmed" }, new() { Id = "future", Seconds = 100, Status = "confirmed" } };
        var engine = new MatchStatistics(); var result = engine.Update("match", 1, [], Rules, events);
        Assert.Equal(0, result.Confirmed["goal_A"]); Assert.Equal(2, result.Confirmed["yellow_A"]); Assert.Equal(1, result.Confirmed["red_A"]);
        Assert.Equal(1, result.Confirmed["corner_B"]); Assert.Equal(1, result.CandidateEvents);
        events[0].Status = "confirmed"; Assert.Equal(1, engine.Update("match", 1, [], Rules, events).Confirmed["goal_A"]);
        Assert.Throws<System.IO.InvalidDataException>(() => FootballData.Events(JsonSerializer.Serialize(new[] { events[0], events[0] })));
    }

    [Fact]
    public void ByteTrack_HandlesClassesMotionAndRepeatedFrames()
    {
        using var node = new ByteTrackNode("track", new() { ["source"] = "detect" });
        using var image = new Mat(600, 1000, MatType.CV_8UC3, Scalar.Black);
        List<FootballTrack> Run(int frame, double dx)
        {
            var ctx = new PipelineRunContext(image); ctx.Images["detect"] = image; var input = new NodeResult(); ctx.Results["detect"] = input;
            input.Values["stream_id"] = "match"; input.Values["frame_index"] = frame.ToString(); input.Values["timestamp_ms"] = (frame * 100).ToString();
            input.Values["detections_json"] = JsonSerializer.Serialize(new[] { new YoloDetection(0, "player", .95f, 300 + dx, 300, 60, 120), new YoloDetection(1, "ball", .95f, 350 + dx, 360, 12, 12) });
            var output = node.Run(image, ctx);
            try { return JsonSerializer.Deserialize<List<FootballTrack>>(output.Values["tracks_json"])!; } finally { output.OutputImage?.Dispose(); }
        }
        var first = Run(0, 0); Assert.Equal(2, first.Count); Assert.Equal(2, first.Select(t => t.Id).Distinct().Count());
        var second = Run(1, 3); Assert.Equal(first.Select(t => t.Id), second.Select(t => t.Id)); Assert.Equal(second, Run(1, 100));
    }

    [Fact]
    public void FootballNode_RecognizesTeamColorsMapsFeetAndPreservesParameters()
    {
        var parameters = new Dictionary<string, string> { ["source"] = "tracks", ["team_a_color"] = "#DC1414", ["team_b_color"] = "#F0F0F0",
            ["pitch_length"] = "100", ["pitch_width"] = "60", ["calibration_json"] = JsonSerializer.Serialize(Calibration()), ["confirm_seconds"] = "0" };
        using var node = new FootballAnalysisNode("football", parameters);
        using var image = new Mat(600, 1000, MatType.CV_8UC3, new Scalar(30, 140, 30));
        Cv2.Rectangle(image, new Rect(350, 200, 100, 200), new Scalar(20, 20, 220), -1);
        Cv2.Rectangle(image, new Rect(650, 200, 100, 200), new Scalar(240, 240, 240), -1);
        var tracks = new[] { new FootballTrack { Id = 1, ClassName = "player", Cx = 400, Cy = 300, Width = 100, Height = 200, Confidence = .95 },
            new FootballTrack { Id = 2, ClassName = "player", Cx = 700, Cy = 300, Width = 100, Height = 200, Confidence = .95 } };
        var ctx = new PipelineRunContext(image); ctx.Images["tracks"] = image; var input = new NodeResult(); ctx.Results["tracks"] = input;
        input.Values["tracks_json"] = JsonSerializer.Serialize(tracks); input.Values["timestamp_ms"] = "0"; input.Values["stream_id"] = "match";
        var output = node.Run(image, ctx);
        try
        {
            var classified = JsonSerializer.Deserialize<List<FootballTrack>>(output.Values["football_tracks_json"])!;
            Assert.Equal("A", classified[0].Team); Assert.Equal("B", classified[1].Team); Assert.Equal(40, classified[0].FieldY!.Value, 4);
            Assert.Equal("Unknown", output.Values["possession"]); Assert.Equal("true", output.Values["calibrated"]);
        }
        finally { output.OutputImage?.Dispose(); }
        var restored = JsonSerializer.Deserialize<RecipeNode>(JsonSerializer.Serialize(new RecipeNode { Type = node.Type, Params = parameters }))!;
        Assert.Equal(parameters, restored.Params);
        node.SetParam("calibration_json", ""); var uncalibrated = node.Run(image, ctx);
        try { Assert.Equal("false", uncalibrated.Values["calibrated"]); Assert.Contains("未标定", uncalibrated.Values["match_summary"]); }
        finally { uncalibrated.OutputImage?.Dispose(); }
        input.Values.Remove("timestamp_ms"); Assert.Throws<System.IO.InvalidDataException>(() => node.Run(image, ctx));
    }
}
