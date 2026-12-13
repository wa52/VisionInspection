using System.IO;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using VisionInspection.Models;
using VisionInspection.Modules.Football;
using VisionInspection.Plugins;
using Xunit;

namespace VisionInspection.Tests;

public sealed class GoalLineMonitorTests
{
    private static GoalLineCalibration Config() => new(1, 1000, 600, [new("right", "右球门", "A", new(.5, .2), new(.5, .8), new(.25, .5))]);
    private static FootballTrack Ball(double x, double y = 300, int id = 1, double confidence = .9, double width = 10) => new()
        { Id = id, ClassName = "ball", Cx = x, Cy = y, Width = width, Height = 10, Confidence = confidence };
    private static GoalMonitorResult Run(GoalLineMonitor monitor, long frame, double x, string stream = "match") =>
        monitor.Update(stream, frame, frame * .04, [Ball(x)], Config(), 1000, 600, new());
    private static GoalMonitorResult Goal(GoalLineMonitor monitor)
    { Run(monitor, 0, 480); Run(monitor, 1, 496); Run(monitor, 2, 508); return Run(monitor, 3, 512); }

    [Fact]
    public void WholeBoxCrossingRequiresConsecutiveConfirmation_AndOnlyCreatesCandidate()
    {
        var monitor = new GoalLineMonitor();
        Assert.Empty(Run(monitor, 0, 480).Candidates);
        Assert.Empty(Run(monitor, 1, 496).Candidates);
        Assert.Empty(Run(monitor, 2, 508).Candidates);
        var result = Run(monitor, 3, 512);
        var candidate = Assert.Single(result.NewCandidates);
        Assert.Equal(2, candidate.FrameIndex); Assert.Equal(3, candidate.EvidenceFrameIndex); Assert.Equal(.08, candidate.Seconds, 8);
        Assert.Equal("A", candidate.Team); Assert.Equal("candidate", candidate.ToEvent().Status);
        Assert.Equal("goal_line_candidate", candidate.ToEvent().Source);
        Assert.Single(Run(monitor, 4, 516).Candidates);
        Assert.Empty(Run(monitor, 4, 516).NewCandidates);
        var statistics = new MatchStatistics().Update("match", 1, [], new(), [candidate.ToEvent()]);
        Assert.Equal(0, statistics.Confirmed["goal_A"]); Assert.Equal(1, statistics.CandidateEvents);
    }
    [Fact]
    public void BallCenterCrossingOrReverseMovementDoesNotScore()
    {
        var monitor = new GoalLineMonitor(); Run(monitor, 0, 480);
        for (var i = 1; i < 8; i++) Assert.Empty(Run(monitor, i, 504).Candidates);
        monitor.Reset(); Run(monitor, 0, 520); Run(monitor, 1, 508); Run(monitor, 2, 496);
        Assert.Empty(Run(monitor, 3, 480).Candidates);
    }
    [Fact]
    public void CooldownAndRearmPreventRepeatedCounting_AllowLaterNewGoal()
    {
        var monitor = new GoalLineMonitor(); Goal(monitor);
        Run(monitor, 4, 480); Run(monitor, 5, 510); Assert.Single(Run(monitor, 6, 515).Candidates);
        Run(monitor, 250, 480); Run(monitor, 251, 510);
        var next = Run(monitor, 252, 515);
        Assert.Equal(2, next.Candidates.Count); Assert.NotEqual(next.Candidates[0].Id, next.Candidates[1].Id);
    }
    [Theory]
    [InlineData("missing")]
    [InlineData("multiple")]
    [InlineData("low_confidence")]
    [InlineData("changed_id")]
    [InlineData("gap")]
    [InlineData("jump")]
    [InlineData("paused")]
    public void UncertainContinuityNeverExtrapolatesGoal(string fault)
    {
        var monitor = new GoalLineMonitor(); Run(monitor, 0, fault == "jump" ? 100 : 480);
        FootballTrack[] tracks = fault switch { "missing" => [], "multiple" => [Ball(510), Ball(520, id: 2)],
            "low_confidence" => [Ball(510, confidence: .1)], "changed_id" => [Ball(510, id: 2)], _ => [Ball(510)] };
        var frame = fault == "gap" ? 20 : 1;
        Assert.Empty(monitor.Update("match", frame, frame * .04, tracks, Config(), 1000, 600, new(), fault != "paused").Candidates);
        Assert.Empty(monitor.Update("match", frame + 1, (frame + 1) * .04, [Ball(515)], Config(), 1000, 600, new()).Candidates);
    }
    [Fact]
    public void OutsidePostsDisabledGoalsAndNewStreamsProduceNoGoal()
    {
        var monitor = new GoalLineMonitor();
        for (var i = 0; i < 4; i++) Assert.Empty(monitor.Update("match", i, i * .04, [Ball(i == 0 ? 480 : 515, y: 110)], Config(), 1000, 600, new()).Candidates);
        monitor.Reset(); var disabled = Config() with { Lines = [Config().Lines[0] with { Enabled = false }] };
        for (var i = 0; i < 4; i++) Assert.Empty(monitor.Update("match", i, i * .04, [Ball(i == 0 ? 480 : 515)], disabled, 1000, 600, new()).Candidates);
        monitor.Reset(); Goal(monitor); Assert.Empty(Run(monitor, 0, 515, "new stream").Candidates);
        Run(monitor, 1, 480, "new stream"); Assert.Empty(Run(monitor, 0, 515, "new stream").Candidates);
    }
    [Fact]
    public void CalibrationAndInputValidationRejectAmbiguousGeometryAndTiming()
    {
        var config = Config();
        Assert.Throws<InvalidDataException>(() => GoalLineCalibration.Parse(JsonSerializer.Serialize(config), 1000, 500));
        Assert.Throws<InvalidDataException>(() => GoalLineCalibration.Parse(JsonSerializer.Serialize(config with { Lines = [config.Lines[0] with { FieldSide = new(.5, .5) }] }), 1000, 600));
        Assert.Throws<InvalidDataException>(() => GoalLineCalibration.Parse(JsonSerializer.Serialize(config with { Lines = [config.Lines[0], config.Lines[0] with { Id = "duplicate geometry" }] }), 1000, 600));
        var monitor = new GoalLineMonitor(); Run(monitor, 0, 480);
        Assert.Throws<InvalidDataException>(() => monitor.Update("match", 0, 1, [Ball(515)], config, 1000, 600, new()));
        Assert.Throws<InvalidDataException>(() => monitor.Update("match", 1, .04, [Ball(double.NaN)], config, 1000, 600, new()));
        Assert.Throws<InvalidDataException>(() => monitor.Update("match", 1, .04, [Ball(515)], config, 1000, 600, new(ConfirmFrames: 1)));
    }

    [Fact]
    public void EventNodePassesTracksSavesEvidence_AndReviewedGoalCountsOnce()
    {
        var dir = Path.Combine(Path.GetTempPath(), "GoalEventTests", Guid.NewGuid().ToString("N"));
        try
        {
            using var node = new FootballEventNode("events", new() { ["source"] = "tracks", ["auto_goal"] = "开启", ["fixed_camera"] = "固定机位已确认",
                ["goal_lines_json"] = JsonSerializer.Serialize(Config()), ["output_dir"] = dir });
            node.Initialize(new(dir, _ => { }));
            using var image = new Mat(600, 1000, MatType.CV_8UC3, Scalar.Green);
            NodeResult Execute(int frame, double x)
            {
                var ctx = new PipelineRunContext(image); ctx.Images["tracks"] = image;
                var upstream = new NodeResult(); ctx.Results["tracks"] = upstream;
                upstream.Values["tracks_json"] = JsonSerializer.Serialize(new[] { Ball(x) });
                upstream.Values["ball_detections_json"] = JsonSerializer.Serialize(new[] { new YoloDetection(0, "ball", .9f, x, 300, 10, 10) });
                upstream.Values["stream_id"] = "match"; upstream.Values["frame_index"] = frame.ToString();
                upstream.Values["timestamp_ms"] = (frame * 40).ToString();
                return node.Run(image, ctx);
            }
            for (var i = 0; i < 3; i++) Execute(i, i == 0 ? 480 : 510).OutputImage?.Dispose();
            var output = Execute(3, 515);
            try
            {
                Assert.Equal("OK", output.Decision); Assert.Equal("1", output.Values["goal_candidate_count"]);
                Assert.True(File.Exists(output.Values["candidate_events_path"]));
                Assert.Single(Directory.GetFiles(dir, "*.png"));
                var events = FootballData.Events(output.Values["events_json"]); Assert.Equal("candidate", Assert.Single(events).Status);
                using var analysis = new FootballAnalysisNode("analysis", new() { ["source"] = "events" });
                var ctx = new PipelineRunContext(image); ctx.Images["events"] = output.OutputImage!; ctx.Results["events"] = output;
                var pending = analysis.Run(image, ctx);
                try { Assert.Equal("0", pending.Values["goal_a"]); Assert.Equal("1", pending.Values["candidate_events"]); }
                finally { pending.OutputImage?.Dispose(); }
                events[0].Status = "confirmed"; analysis.SetParam("events_json", JsonSerializer.Serialize(events));
                var confirmed = analysis.Run(image, ctx);
                try { Assert.Equal("1", confirmed.Values["goal_a"]); Assert.Equal("0", confirmed.Values["candidate_events"]); Assert.Equal("0", confirmed.Values["goal_pending_count"]); Assert.Equal("越线候选已审核", confirmed.Values["goal_event_state"]); Assert.Single(FootballData.Events(confirmed.Values["events_json"])); }
                finally { confirmed.OutputImage?.Dispose(); }
                events[0].Status = "rejected"; analysis.SetParam("events_json", JsonSerializer.Serialize(events));
                var rejected = analysis.Run(image, ctx);
                try { Assert.Equal("0", rejected.Values["goal_a"]); }
                finally { rejected.OutputImage?.Dispose(); }
                var duplicate = Execute(3, 515);
                try { Assert.Equal("1", duplicate.Values["goal_candidate_count"]); Assert.Equal(output.Values["candidate_events_path"], duplicate.Values["candidate_events_path"]); }
                finally { duplicate.OutputImage?.Dispose(); }
            }
            finally { output.OutputImage?.Dispose(); }
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
    [Fact]
    public void RealVideoEventChainPassesFreshBallObservationsAndKeepsCandidatesOffByDefault()
    {
        var model = Environment.GetEnvironmentVariable("VISION_FOOTBALL_MODEL_DIR"); var video = Environment.GetEnvironmentVariable("VISION_FOOTBALL_VIDEO");
        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(video)) return;
        var recipe = new Recipe { Nodes = [
            new() { Name = "video", Type = "VideoSource", Params = new() { ["path"] = video, ["start_frame"] = "100" } },
            new() { Name = "detect", Type = "FootballDetection", Params = new() { ["source"] = "video", ["model_dir"] = model } },
            new() { Name = "track", Type = "FootballTracking", Params = new() { ["source"] = "detect" } },
            new() { Name = "events", Type = "FootballEvents", Params = new() { ["source"] = "track" } },
            new() { Name = "stats", Type = "FootballAnalysis", Params = new() { ["source"] = "events" } } ] };
        using var pipeline = new Pipeline(recipe); using var input = new Mat();
        var output = pipeline.Run(input, "real event chain");
        try
        {
            Assert.Equal("OK", output.Decision); Assert.Equal(5, output.NodeValues.Count);
            var raw = JsonSerializer.Deserialize<List<YoloDetection>>(output.NodeValues["track"]["ball_detections_json"])!;
            Assert.NotEmpty(raw); Assert.All(raw, d => Assert.True(FootballData.IsBall(d.Class)));
            Assert.Equal("0", output.NodeValues["events"]["goal_candidate_count"]);
            Assert.Contains("未启用", output.NodeValues["stats"]["goal_event_state"]);
        }
        finally { foreach (var image in output.NodeImages.Values.Distinct()) image.Dispose(); }
    }
    [Theory]
    [InlineData("missing")]
    [InlineData("unmatched")]
    [InlineData("multiple")]
    public void PredictedOrAmbiguousBallCannotGenerateCandidate(string mode)
    {
        using var node = new FootballEventNode("events", new() { ["source"] = "track", ["auto_goal"] = "开启", ["fixed_camera"] = "固定机位已确认",
            ["goal_lines_json"] = JsonSerializer.Serialize(Config()), ["save_evidence"] = "关闭" });
        using var image = new Mat(600, 1000, MatType.CV_8UC3, Scalar.Green);
        for (var frame = 0; frame < 4; frame++)
        {
            var x = frame == 0 ? 480 : 515; var ctx = new PipelineRunContext(image); ctx.Images["track"] = image;
            var input = new NodeResult(); ctx.Results["track"] = input;
            input.Values["tracks_json"] = JsonSerializer.Serialize(new[] { Ball(x) });
            var current = new YoloDetection(0, "ball", .9f, x, 300, 10, 10);
            YoloDetection[] observed = frame == 0 ? [current] : mode switch { "missing" => [], "unmatched" => [current with { Cx = 900 }], _ => [current, current with { Cx = 700 }] };
            input.Values["ball_detections_json"] = JsonSerializer.Serialize(observed);
            input.Values["stream_id"] = "s"; input.Values["frame_index"] = frame.ToString(); input.Values["timestamp_ms"] = (frame * 40).ToString();
            var output = node.Run(image, ctx);
            try { Assert.Equal("0", output.Values["goal_candidate_count"]); }
            finally { output.OutputImage?.Dispose(); }
        }
    }
    [Fact]
    public void CandidateImportNeverDropsOtherEventsOrDowngradesReviewedDecisions()
    {
        var existing = new[] { new MatchEvent { Id = "reviewed", Status = "confirmed" }, new MatchEvent { Id = "yellow", Type = "yellow", Status = "confirmed" } };
        var imported = new[] { new MatchEvent { Id = "reviewed" }, new MatchEvent { Id = "new" } };
        var merged = FootballData.ImportEvents(existing, imported);
        Assert.Equal(3, merged.Count); Assert.Equal("confirmed", merged.Single(e => e.Id == "reviewed").Status);
        Assert.Contains(merged, e => e.Id == "yellow");
        var reviewed = FootballData.ImportEvents(merged, [new() { Id = "new", Status = "rejected" }]);
        Assert.Equal("rejected", reviewed.Single(e => e.Id == "new").Status);
    }
    [Fact]
    public void InstalledPlugin_CanProvideNewEventNodeWithoutHostRecompile()
    {
        var directory = Environment.GetEnvironmentVariable("VISION_PLUGIN_ACCEPTANCE_DIR");
        if (string.IsNullOrWhiteSpace(directory)) directory = PluginCatalog.DefaultDirectory;
        using var catalog = new PluginCatalog(); catalog.Reload(directory);
        var descriptor = catalog.Find("FootballEvents"); Assert.NotNull(descriptor);
        Assert.Equal("1.6.3", descriptor.Version); Assert.NotNull(descriptor.Descriptor.CreateEditor);
        using var node = catalog.Create("FootballEvents", "events", new() { ["source"] = "tracks" })!;
        using var image = new Mat(600, 1000, MatType.CV_8UC3, Scalar.Green);
        var upstream = new NodeResult(); upstream.Values["tracks_json"] = "[]";
        var ctx = new PipelineRunContext(image); ctx.Images["tracks"] = image; ctx.Results["tracks"] = upstream;
        var output = node.Run(image, ctx);
        try { Assert.Equal("OK", output.Decision); Assert.Equal("0", output.Values["goal_candidate_count"]); }
        finally { output.OutputImage?.Dispose(); }
        node.SetParam("auto_goal", "开启"); node.SetParam("fixed_camera", "固定机位已确认");
        node.SetParam("goal_lines_json", JsonSerializer.Serialize(Config())); node.SetParam("save_evidence", "关闭");
        for (var frame = 0; frame < 4; frame++)
        {
            var x = frame == 0 ? 480 : 515;
            upstream.Values["tracks_json"] = JsonSerializer.Serialize(new[] { Ball(x) });
            upstream.Values["ball_detections_json"] = JsonSerializer.Serialize(new[] { new YoloDetection(0, "ball", .9f, x, 300, 10, 10) });
            upstream.Values["stream_id"] = "installed"; upstream.Values["frame_index"] = frame.ToString(); upstream.Values["timestamp_ms"] = (frame * 40).ToString();
            output = node.Run(image, ctx);
            try { Assert.Equal(frame >= 2 ? "1" : "0", output.Values["goal_candidate_count"]); }
            finally { output.OutputImage?.Dispose(); }
        }
    }
    [Fact]
    public void EventNodeDefaultsOff_AndUnconfirmedCameraCannotGenerateCandidates()
    {
        using var image = new Mat(60, 100, MatType.CV_8UC3, Scalar.Green);
        var ctx = new PipelineRunContext(image); ctx.Images["tracks"] = image;
        var source = new NodeResult(); source.Values["tracks_json"] = "[]"; ctx.Results["tracks"] = source;
        using var node = new FootballEventNode("events", new() { ["source"] = "tracks" });
        var output = node.Run(image, ctx); try { Assert.Contains("未启用", output.Values["goal_event_state"]); } finally { output.OutputImage?.Dispose(); }
        node.SetParam("auto_goal", "开启"); output = node.Run(image, ctx);
        try { Assert.Contains("未确认", output.Values["goal_event_state"]); Assert.Equal("0", output.Values["goal_candidate_count"]); } finally { output.OutputImage?.Dispose(); }
    }
}
