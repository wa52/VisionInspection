using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using VisionInspection.Modules.Football;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballOptimizationTests
{
    [Fact]
    public void NumberPatchAndGrass_DoNotChangeRedJerseyToWhiteTeam()
    {
        using var image = new Mat(200, 200, MatType.CV_8UC3, new Scalar(30, 140, 30));
        Cv2.Rectangle(image, new Rect(70, 45, 60, 60), new Scalar(57, 73, 155), -1);
        Cv2.Rectangle(image, new Rect(89, 50, 22, 28), new Scalar(230, 235, 240), -1);
        var track = new FootballTrack { Id = 1, ClassName = "player", Confidence = .9, Cx = 100, Cy = 100, Width = 80, Height = 160 };
        var sample = ShirtColor.SampleLab(image, track);
        Assert.NotNull(sample);
        using var red = new Mat(1, 1, MatType.CV_8UC3, new Scalar(57, 73, 155));
        using var lab = new Mat(); Cv2.CvtColor(red, lab, ColorConversionCodes.BGR2Lab);
        Assert.InRange(Math.Abs(sample!.Value.Val1 - Cv2.Mean(lab).Val1), 0, 5);
    }

    [Fact]
    public void ImagePossession_AccumulatesOnlyObservedUnambiguousTime_NotAttacksOrGuessedGaps()
    {
        var stats = new MatchStatistics(); var rules = new FootballRules(ConfirmSeconds: .1);
        MatchSnapshot snapshot = null!;
        for (var i = 0; i <= 10; i++) snapshot = stats.Update("m", i * .1, [], rules, [], imagePossession: "A");
        Assert.True(snapshot.ASeconds > .7); Assert.Equal(0, snapshot.BSeconds); Assert.Equal(0, snapshot.AAttacks);
        var known = snapshot.ASeconds;
        snapshot = stats.Update("m", 1.1, [], rules, [], imagePossession: "Unknown");
        Assert.Equal(known, snapshot.ASeconds); Assert.True(snapshot.UnknownSeconds > 0);
        var metrics = FootballMetrics.Build(snapshot, [], 1.1, false, true, true);
        Assert.Equal(100, metrics.Single(m => m.Key == "possession").A);
        Assert.Null(metrics.Single(m => m.Key == "attacks").A);
        snapshot = stats.Update("m", 10, [], rules, [], imagePossession: "A");
        Assert.Equal(known, snapshot.ASeconds);
        snapshot = stats.Update("new-stream", 0, [], rules, [], imagePossession: "A"); Assert.Equal(0, snapshot.ASeconds);
    }

    [Fact]
    public void TeamChangeRequiresThreeFrames_AndDebugReplayIsIdempotent()
    {
        using var image = new Mat(200, 200, MatType.CV_8UC3, new Scalar(57, 73, 155));
        using var node = new FootballAnalysisNode("analysis", new() { ["source"] = "track", ["team_a_color"] = "#9B4939", ["team_b_color"] = "#E7DFCE" });
        var ctx = new PipelineRunContext(image); ctx.Images["track"] = image;
        var input = new NodeResult(); ctx.Results["track"] = input;
        input.Values["stream_id"] = "m";
        input.Values["tracks_json"] = JsonSerializer.Serialize(new[] { new FootballTrack { Id = 1, ClassName = "player", Confidence = .9, Cx = 100, Cy = 100, Width = 60, Height = 100 } });
        string Run(int ms)
        {
            input.Values["timestamp_ms"] = ms.ToString(); var r = node.Run(image, ctx); using var oi = r.OutputImage;
            return JsonSerializer.Deserialize<List<FootballTrack>>(r.Values["football_tracks_json"])![0].Team;
        }
        Assert.Equal("A", Run(0)); image.SetTo(new Scalar(206, 223, 231));
        Assert.Equal("Unknown", Run(40)); Assert.Equal("Unknown", Run(40)); Assert.Equal("Unknown", Run(80)); Assert.Equal("B", Run(120));
    }

    [Fact]
    public void RefereeColorAndBlackKeeperSample_DoNotAssignOfficialsOrBlackStaffToTeams()
    {
        using var image = new Mat(300, 400, MatType.CV_8UC3, new Scalar(30, 140, 30));
        Cv2.Rectangle(image, new Rect(50, 50, 60, 100), new Scalar(0, 240, 240), -1);
        Cv2.Rectangle(image, new Rect(200, 50, 60, 100), Scalar.Black, -1);
        using var node = new FootballAnalysisNode("analysis", new() { ["source"] = "track", ["team_a_color"] = "#9B4939", ["team_b_color"] = "#E7DFCE",
            ["referee_color"] = "#F0F000", ["keeper_a_color"] = "#000000" });
        var ctx = new PipelineRunContext(image); ctx.Images["track"] = image; var input = new NodeResult(); ctx.Results["track"] = input;
        input.Values["stream_id"] = "m"; input.Values["timestamp_ms"] = "0";
        input.Values["tracks_json"] = JsonSerializer.Serialize(new[] {
            new FootballTrack { Id = 1, ClassName = "player", Confidence = .9, Cx = 80, Cy = 100, Width = 60, Height = 100 },
            new FootballTrack { Id = 2, ClassName = "player", Confidence = .9, Cx = 230, Cy = 100, Width = 60, Height = 100 } });
        var result = node.Run(image, ctx); using var output = result.OutputImage;
        Assert.Equal("0", result.Values["player_count"]); Assert.Equal("1", result.Values["referee_count"]); Assert.Equal("1", result.Values["unassigned_players"]);
    }

    [Fact]
    public void ConfiguredGreenKeeper_IsNotErasedAsGrass()
    {
        using var image = new Mat(200, 200, MatType.CV_8UC3, new Scalar(30, 180, 30));
        using var node = new FootballAnalysisNode("analysis", new() { ["source"] = "track", ["keeper_a_color"] = "#1EB41E" });
        var ctx = new PipelineRunContext(image); ctx.Images["track"] = image; var input = new NodeResult(); ctx.Results["track"] = input;
        input.Values["stream_id"] = "m"; input.Values["timestamp_ms"] = "0";
        input.Values["tracks_json"] = JsonSerializer.Serialize(new[] { new FootballTrack { Id = 1, ClassName = "goalkeeper", Confidence = .9, Cx = 100, Cy = 100, Width = 60, Height = 100 } });
        var result = node.Run(image, ctx); using var output = result.OutputImage;
        Assert.Equal("1", result.Values["team_a_count"]);
    }

    [Fact]
    public void LowConfidenceObservedBall_ReachesTrackingWithoutInventedConfidence()
    {
        using var image = new Mat(400, 600, MatType.CV_8UC3, Scalar.Black);
        using var tracker = new FootballTrackingNode("track", new() { ["source"] = "detect" });
        var ctx = new PipelineRunContext(image); ctx.Images["detect"] = image;
        var input = new NodeResult(); ctx.Results["detect"] = input;
        input.Values["stream_id"] = "low-ball";
        for (var frame = 0; frame < 6; frame++)
        {
            input.Values["frame_index"] = frame.ToString();
            input.Values["timestamp_ms"] = (frame * 40).ToString();
            input.Values["detections_json"] = JsonSerializer.Serialize(new[] { new YoloDetection(0, "ball", .15f, 100 + frame, 200, 8, 8) });
            var result = tracker.Run(image, ctx); using var output = result.OutputImage;
            var balls = JsonSerializer.Deserialize<List<FootballTrack>>(result.Values["tracks_json"])!.Where(t => FootballData.IsBall(t.ClassName)).ToArray();
            Assert.Single(balls); Assert.Equal(.15, balls[0].Confidence, 5);
            Assert.Equal(100 + frame, balls[0].Cx, 3);
        }
        input.Values["frame_index"] = "6"; input.Values["timestamp_ms"] = "240"; input.Values["detections_json"] = "[]";
        var missing = tracker.Run(image, ctx); using var missingImage = missing.OutputImage;
        Assert.DoesNotContain(JsonSerializer.Deserialize<List<FootballTrack>>(missing.Values["tracks_json"])!, t => FootballData.IsBall(t.ClassName));
    }

    [Fact]
    public void RealVideo_OptimizationAudit()
    {
        var folder = Environment.GetEnvironmentVariable("VISION_FOOTBALL_AUDIT_DIR");
        if (string.IsNullOrEmpty(folder)) return;
        var model = Environment.GetEnvironmentVariable("VISION_FOOTBALL_MODEL_DIR")!;
        var video = Environment.GetEnvironmentVariable("VISION_FOOTBALL_VIDEO")!;
        Directory.CreateDirectory(folder);
        using var capture = new VideoCapture(video);
        using var detect = new FootballDetectionNode("detect", new() { ["source"] = "video", ["model_dir"] = model,
            ["ball_model_dir"] = Environment.GetEnvironmentVariable("VISION_FOOTBALL_BALL_MODEL") ?? "",
            ["execution_provider"] = "DirectML", ["ball_refine"] = Environment.GetEnvironmentVariable("VISION_BALL_REFINE") ?? "关闭",
            ["ball_search_mode"] = Environment.GetEnvironmentVariable("VISION_BALL_SEARCH_MODE") ?? "快速" });
        detect.EnsureLoaded(Directory.GetCurrentDirectory());
        using var track = new FootballTrackingNode("track", new() { ["source"] = "detect", ["camera_motion"] = Environment.GetEnvironmentVariable("VISION_FOOTBALL_CAMERA_MOTION") ?? "关闭" });
        using var analysis = new FootballAnalysisNode("analysis", new() { ["source"] = "track",
            ["team_a_color"] = "#9B4939", ["team_b_color"] = "#E7DFCE", ["team_colors_confirmed"] = "true",
            ["color_distance"] = "58", ["color_margin"] = "12", ["ball_conf"] = "0.10", ["team_a"] = "红衣队", ["team_b"] = "白衣队",
            ["referee_color"] = Environment.GetEnvironmentVariable("VISION_REFEREE_COLOR") ?? "",
            ["possession_mode"] = "画面近邻估计", ["confirm_seconds"] = "0.12" });
        var rows = new List<object>(); var durations = new List<double>(); var globalSearches = 0;
        capture.Set(VideoCaptureProperties.PosFrames, 100);
        var lastFrame = int.TryParse(Environment.GetEnvironmentVariable("VISION_AUDIT_LAST_FRAME"), out var end) ? end : 250;
        for (var frame = 100; frame < lastFrame; frame++)
        {
            using var image = new Mat(); Assert.True(capture.Read(image));
            var timer = Stopwatch.StartNew();
            var ctx = new PipelineRunContext(image); ctx.Images["video"] = image;
            var src = new NodeResult(); ctx.Results["video"] = src;
            src.Values["stream_id"] = "audit"; src.Values["frame_index"] = frame.ToString();
            src.Values["timestamp_ms"] = (frame * 40).ToString();
            var detected = detect.Run(image, ctx); using var di = detected.OutputImage;
            if (int.Parse(detected.Values["ball_search_tiles"]) > 0) globalSearches++;
            ctx.Images["detect"] = di!; ctx.Results["detect"] = detected;
            var tracked = track.Run(image, ctx); using var ti = tracked.OutputImage;
            ctx.Images["track"] = ti!; ctx.Results["track"] = tracked;
            var result = analysis.Run(image, ctx); using var ai = result.OutputImage;
            durations.Add(timer.Elapsed.TotalMilliseconds);
            rows.Add(new { frame, detections = detected.Values, tracks = tracked.Values, analysis = result.Values });
            if (frame is 100 or 150 or 200)
            {
                image.SaveImage(Path.Combine(folder, $"frame_{frame}.png"));
                File.WriteAllText(Path.Combine(folder, $"detections_{frame}.json"), detected.Values["detections_json"]);
            }
        }
        File.WriteAllText(Path.Combine(folder, "audit.json"), JsonSerializer.Serialize(new { frames = rows, global_search_frames = globalSearches, average_ms = durations.Average(),
            p95_ms = durations.Order().ElementAt((int)(durations.Count * .95)), note = "Candidate coverage, not labelled accuracy. Image proximity possession, not metric field calibration." },
            new JsonSerializerOptions { WriteIndented = true }));
        Assert.Equal(lastFrame - 100, rows.Count);
        if (detect.Params["ball_search_mode"] == "原分辨率分块" && detect.Params["ball_refine"] == "开启")
            Assert.InRange(globalSearches, (rows.Count + 14) / 15, rows.Count);
    }
}
