using System.IO;
using System.Diagnostics;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using VisionInspection.Modules.Football;
using Xunit;
using Xunit.Abstractions;

namespace VisionInspection.Tests;

public sealed class FootballTrackingContinuityTests(ITestOutputHelper log)
{
    private static FootballTrack Person(int id, double x, string category = "player") => new()
        { Id = id, ClassName = category, Confidence = .9, Cx = x, Cy = 100, Width = 24, Height = 60 };
    private static YoloDetection Detection(FootballTrack t, float confidence = .9f) =>
        new(1, t.ClassName, confidence, t.Cx, t.Cy, t.Width, t.Height);

    [Fact]
    public void ShortOcclusion_NewByteId_RecoversIdentityButNeverPublishesPredictions()
    {
        using var image = new Mat(200, 400, MatType.CV_8UC3, new Scalar(57, 73, 155));
        var continuity = new FootballTrackContinuity();
        var a = Person(10, 100, "referee");
        var initial = Assert.Single(continuity.Update(image, [Detection(a)], [a], "m", 0, .25, .1, 8));
        var b = a with { Cx = 110 };
        continuity.Update(image, [Detection(b)], [b], "m", 1, .25, .1, 8);
        Assert.Empty(continuity.Update(image, [], [b], "m", 2, .25, .1, 8));
        var c = b with { Id = 77, Cx = 130 };
        var recovered = Assert.Single(continuity.Update(image, [Detection(c, .43f)], [c], "m", 3, .25, .1, 8));
        Assert.Equal(initial.Id, recovered.Id); Assert.Equal(1, continuity.RecoveredCount);
        Assert.Equal(130, recovered.Cx); Assert.Equal(.43, recovered.Confidence, 5);
    }

    [Fact]
    public void CurrentHighConfidenceDetection_IsVisibleWhileByteTrackWaitsForConfirmation()
    {
        using var image = new Mat(200, 400, MatType.CV_8UC3, Scalar.White);
        var continuity = new FootballTrackContinuity(); var person = Person(10, 100);
        var first = Assert.Single(continuity.Update(image, [Detection(person)], [], "m", 0, .25, .1, 8));
        Assert.Equal("person_observed", first.Role);
        var next = person with { Cx = 103 };
        var second = Assert.Single(continuity.Update(image, [Detection(next)], [next], "m", 1, .25, .1, 8));
        Assert.Equal(first.Id, second.Id); Assert.Equal("unassigned", second.Role);
        var duplicate = continuity.Update(image, [], [], "m", 1, .25, .1, 8);
        Assert.Equal(second, Assert.Single(duplicate));
    }

    [Fact]
    public void AmbiguousSameKit_ReturnDoesNotForceAnOldIdentity()
    {
        using var image = new Mat(200, 400, MatType.CV_8UC3, Scalar.White);
        var continuity = new FootballTrackContinuity(); var left = Person(1, 90); var right = Person(2, 110);
        var original = continuity.Update(image, [Detection(left), Detection(right)], [left, right], "m", 0, .25, .1, 8);
        var middle = Person(3, 100);
        var candidate = Assert.Single(continuity.Update(image, [Detection(middle)], [], "m", 2, .25, .1, 8));
        Assert.DoesNotContain(original, t => t.Id == candidate.Id);
        Assert.Equal("person_observed", candidate.Role); Assert.Equal(0, continuity.RecoveredCount);
    }

    [Fact]
    public void ChangedJerseyOrRole_IsNotStitchedToOldIdentity()
    {
        using var image = new Mat(200, 400, MatType.CV_8UC3, new Scalar(57, 73, 155));
        var continuity = new FootballTrackContinuity(); var p = Person(10, 100);
        var original = Assert.Single(continuity.Update(image, [Detection(p)], [p], "m", 0, .25, .1, 8));
        image.SetTo(Scalar.White);
        var white = Assert.Single(continuity.Update(image, [Detection(p)], [p with { Id = 20 }], "m", 2, .25, .1, 8));
        Assert.NotEqual(original.Id, white.Id);
        var referee = p with { ClassName = "referee" };
        var official = Assert.Single(continuity.Update(image, [Detection(referee)], [], "m", 3, .25, .1, 8));
        Assert.NotEqual(white.Id, official.Id);
    }

    [Fact]
    public void LongGap_DoesNotReuseIdentity_AndStreamSeekOrResizeResetsMemory()
    {
        using var image = new Mat(200, 400, MatType.CV_8UC3, Scalar.White);
        var continuity = new FootballTrackContinuity(); var p = Person(10, 100);
        var first = Assert.Single(continuity.Update(image, [Detection(p)], [p], "m", 0, .25, .1, 8));
        var late = Assert.Single(continuity.Update(image, [Detection(p)], [p], "m", 12, .25, .1, 8));
        Assert.NotEqual(first.Id, late.Id);
        Assert.Equal(1, Assert.Single(continuity.Update(image, [Detection(p)], [p], "new", 13, .25, .1, 8)).Id);
        Assert.Equal(1, Assert.Single(continuity.Update(image, [Detection(p)], [p], "new", 0, .25, .1, 8)).Id);
        using var resized = new Mat(250, 450, MatType.CV_8UC3, Scalar.White);
        Assert.Equal(1, Assert.Single(continuity.Update(resized, [Detection(p)], [p], "new", 1, .25, .1, 8)).Id);
        continuity.Reset();
        Assert.Empty(continuity.Update(image, [Detection(p, .15f)], [], "new", 2, .25, .1, 8));
    }

    [Fact]
    public void SameKitCrossing_ConflictingByteAliases_DoNotSwapPhysicalTrajectories()
    {
        using var image = new Mat(200, 400, MatType.CV_8UC3, new Scalar(57, 73, 155));
        var continuity = new FootballTrackContinuity();
        List<FootballTrack> output = [];
        var leftId = 0; var rightId = 0;
        var positions = new[] { (80d, 200d), (100d, 180d), (120d, 160d), (138d, 142d) };
        for (var frame = 0; frame < positions.Length; frame++)
        {
            var a = Person(11, positions[frame].Item1); var b = Person(22, positions[frame].Item2);
            output = continuity.Update(image, [Detection(a), Detection(b)], [a, b], "crossing", frame, .25, .1, 30);
            if (frame == 0) { leftId = output[0].Id; rightId = output[1].Id; }
        }
        var movingRight = Person(22, 158); var movingLeft = Person(11, 122);
        output = continuity.Update(image, [Detection(movingRight), Detection(movingLeft)], [movingRight, movingLeft], "crossing", 4, .25, .1, 30);
        Assert.Equal(leftId, output.Single(t => t.Cx == 158).Id);
        Assert.Equal(rightId, output.Single(t => t.Cx == 122).Id);
        Assert.Equal(2, continuity.ReassociatedCount);
        Assert.Equal(output, continuity.Update(image, [], [], "crossing", 4, .25, .1, 30));
        Assert.Equal(2, continuity.ReassociatedCount);
    }

    [Fact]
    public void CloseSameKitParallelMotion_IsNotTreatedAsOpposingCrossing()
    {
        using var image = new Mat(200, 400, MatType.CV_8UC3, Scalar.White);
        var continuity = new FootballTrackContinuity();
        for (var frame = 0; frame < 4; frame++)
        {
            var a = Person(11, 80 + frame * 20); var b = Person(22, 100 + frame * 20);
            continuity.Update(image, [Detection(a), Detection(b)], [a, b], "parallel", frame, .25, .1, 30);
        }
        var next = Person(22, 160); var other = Person(11, 180);
        var output = continuity.Update(image, [Detection(next), Detection(other)], [next, other], "parallel", 4, .25, .1, 30);
        Assert.Equal(0, continuity.ReassociatedCount); Assert.Equal(2, output.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public void StationarySameKitCrowd_DoesNotReceiveMotionBasedAliasCorrection()
    {
        using var image = new Mat(200, 400, MatType.CV_8UC3, Scalar.White);
        var continuity = new FootballTrackContinuity();
        var a = Person(11, 100); var b = Person(22, 110);
        for (var frame = 0; frame < 4; frame++) continuity.Update(image, [Detection(a), Detection(b)], [a, b], "crowd", frame, .25, .1, 30);
        var output = continuity.Update(image, [Detection(a), Detection(b)], [a with { Id = 22 }, b with { Id = 11 }], "crowd", 4, .25, .1, 30);
        Assert.Equal(0, continuity.ReassociatedCount); Assert.Equal(2, output.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public void ExistingByteTrackAlias_HonorsLostFrames_ButNewAliasCannotStitchLongGaps()
    {
        using var image = new Mat(200, 400, MatType.CV_8UC3, Scalar.White);
        var continuity = new FootballTrackContinuity(); var p = Person(10, 100);
        var initial = Assert.Single(continuity.Update(image, [Detection(p)], [p], "m", 0, .25, .1, 30));
        var retained = Assert.Single(continuity.Update(image, [Detection(p)], [p], "m", 12, .25, .1, 30));
        Assert.Equal(initial.Id, retained.Id);
        var newAlias = p with { Id = 99 };
        var fresh = Assert.Single(continuity.Update(image, [Detection(p)], [newAlias], "m", 24, .25, .1, 30));
        Assert.NotEqual(initial.Id, fresh.Id);
    }

    [Fact]
    public void OpposingKits_CanRecoverWithoutExchangingIdentities()
    {
        using var image = new Mat(200, 400, MatType.CV_8UC3, new Scalar(30, 140, 30));
        var a = Person(1, 80); var b = Person(2, 140);
        void Paint(FootballTrack red, FootballTrack white)
        {
            image.SetTo(new Scalar(30, 140, 30));
            foreach (var (t, color) in new[] { (red, new Scalar(57, 73, 155)), (white, new Scalar(231, 223, 206)) })
                Cv2.Rectangle(image, new Rect((int)t.Cx - 12, 70, 24, 60), color, -1);
        }
        Paint(a, b); var continuity = new FootballTrackContinuity();
        var initial = continuity.Update(image, [Detection(a), Detection(b)], [a, b], "m", 0, .25, .1, 8);
        a = a with { Cx = 110 }; b = b with { Cx = 150 }; Paint(a, b);
        var recovered = continuity.Update(image, [Detection(a), Detection(b)], [], "m", 2, .25, .1, 8);
        Assert.Equal(initial[0].Id, recovered[0].Id); Assert.Equal(initial[1].Id, recovered[1].Id);
        Assert.Equal(2, recovered.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public void WholeRecordedClip_OutputsOnlyCurrentObservations_AndAuditsStatistics()
    {
        var auditPath = Environment.GetEnvironmentVariable("VISION_FOOTBALL_REPLAY");
        var video = Environment.GetEnvironmentVariable("VISION_FOOTBALL_VIDEO");
        if (string.IsNullOrWhiteSpace(auditPath) || string.IsNullOrWhiteSpace(video)) return;
        using var audit = JsonDocument.Parse(File.ReadAllText(auditPath));
        using var capture = new VideoCapture(video); capture.Set(VideoCaptureProperties.PosFrames, 100);
        using var node = new FootballTrackingNode("tracking", new() { ["source"] = "detector", ["camera_motion"] = Environment.GetEnvironmentVariable("VISION_FOOTBALL_CAMERA_MOTION") ?? "关闭" });
        using var analysis = new FootballAnalysisNode("analysis", new() { ["source"] = "tracking", ["team_a_color"] = "#9B4939",
            ["team_b_color"] = "#E7DFCE", ["team_colors_confirmed"] = "true", ["referee_color"] = "#CCDD7F",
            ["color_distance"] = "58", ["color_margin"] = "12", ["ball_conf"] = "0.10", ["possession_mode"] = "画面近邻估计", ["confirm_seconds"] = "0.12" });
        var rows = new List<object>(); var durations = new List<double>();
        var oldIds = new HashSet<int>(); var ids = new HashSet<int>();
        var oldMissing = 0; var recovered = 0; var observed = 0; var reassociated = 0; var motionAccepted = 0;
        foreach (var sample in audit.RootElement.GetProperty("frames").EnumerateArray())
        {
            var frame = sample.GetProperty("frame").GetInt32();
            using var image = new Mat(); Assert.True(capture.Read(image));
            var input = new NodeResult();
            foreach (var value in sample.GetProperty("detections").EnumerateObject()) input.Values[value.Name] = value.Value.GetString()!;
            var raw = JsonSerializer.Deserialize<List<YoloDetection>>(input.Values["detections_json"])!;
            var before = JsonSerializer.Deserialize<List<FootballTrack>>(sample.GetProperty("tracks").GetProperty("tracks_json").GetString()!)!;
            foreach (var t in before.Where(t => !FootballData.IsBall(t.ClassName))) oldIds.Add(t.Id);
            var ctx = new PipelineRunContext(image); ctx.Images["detector"] = image; ctx.Results["detector"] = input;
            var timer = Stopwatch.StartNew();
            var result = node.Run(image, ctx); using var output = result.OutputImage;
            durations.Add(timer.Elapsed.TotalMilliseconds);
            var tracks = JsonSerializer.Deserialize<List<FootballTrack>>(result.Values["tracks_json"])!;
            Assert.Equal(tracks.Count, tracks.Select(t => t.Id).Distinct().Count());
            foreach (var t in tracks.Where(t => !FootballData.IsBall(t.ClassName)))
            {
                ids.Add(t.Id);
                Assert.Contains(raw, d => d.Class == t.ClassName && Math.Abs(d.Cx - t.Cx) < .001 && Math.Abs(d.Cy - t.Cy) < .001 && Math.Abs(d.Conf - t.Confidence) < .00001);
            }
            foreach (var d in raw.Where(d => !FootballData.IsBall(d.Class) && d.Conf >= .25))
            {
                observed++;
                Assert.Contains(tracks, t => t.ClassName == d.Class && Math.Abs(t.Cx - d.Cx) < .001 && Math.Abs(t.Cy - d.Cy) < .001);
                if (!before.Any(t => t.ClassName == d.Class && Math.Abs(t.Cx - d.Cx) < 12 && Math.Abs(t.Cy - d.Cy) < 12)) oldMissing++;
            }
            recovered += int.Parse(result.Values["person_recovered_count"]);
            reassociated += int.Parse(result.Values["person_reassociated_count"]);
            if (result.Values["camera_motion_state"] == "已估计") motionAccepted++;
            ctx.Images["tracking"] = output!; ctx.Results["tracking"] = result;
            var stats = analysis.Run(image, ctx); using var preview = stats.OutputImage;
            rows.Add(new { frame, tracks = result.Values, analysis = stats.Values });
        }
        var summary = new { frame_count = rows.Count, high_confidence_person_observations = observed, baseline_missing_nearby_output = oldMissing,
            old_unique_person_ids = oldIds.Count, new_unique_person_ids = ids.Count, stitched_observations = recovered, crossing_reassignments = reassociated, camera_motion_accepted_frames = motionAccepted,
            tracking_average_ms = durations.Skip(1).Average(), tracking_p95_ms = durations.Order().ElementAt((int)(durations.Count * .95)),
            note = "Detection replay only; identity counts are not ID-switch ground truth or accuracy metrics." };
        log.WriteLine(JsonSerializer.Serialize(summary));
        var folder = Environment.GetEnvironmentVariable("VISION_FOOTBALL_REPLAY_OUT");
        if (!string.IsNullOrWhiteSpace(folder))
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "full_replay.json"), JsonSerializer.Serialize(new { summary, frames = rows }));
        }
        Assert.Equal(audit.RootElement.GetProperty("frames").GetArrayLength(), rows.Count);
    }

    [Theory]
    [InlineData("player", 627, 722, 797, 637)]
    [InlineData("referee", 907, 508, 782, 505)]
    public void RecordedVisibleSubject_KeepsIdentityAcrossShortOcclusion(string category, int startX, int startY, int endX, int endY)
    {
        var auditPath = Environment.GetEnvironmentVariable("VISION_FOOTBALL_REPLAY");
        var video = Environment.GetEnvironmentVariable("VISION_FOOTBALL_VIDEO");
        if (string.IsNullOrWhiteSpace(auditPath) || string.IsNullOrWhiteSpace(video)) return;
        using var audit = JsonDocument.Parse(File.ReadAllText(auditPath));
        using var capture = new VideoCapture(video); capture.Set(VideoCaptureProperties.PosFrames, 100);
        using var node = new FootballTrackingNode("tracking", new() { ["source"] = "detector" });
        int? first = null, last = null;
        var rows = new List<object>();
        foreach (var sample in audit.RootElement.GetProperty("frames").EnumerateArray().Where(e => e.GetProperty("frame").GetInt32() <= 200))
        {
            var frame = sample.GetProperty("frame").GetInt32();
            using var image = new Mat(); Assert.True(capture.Read(image));
            var input = new NodeResult();
            foreach (var value in sample.GetProperty("detections").EnumerateObject()) input.Values[value.Name] = value.Value.GetString()!;
            var ctx = new PipelineRunContext(image); ctx.Images["detector"] = image; ctx.Results["detector"] = input;
            var result = node.Run(image, ctx); using var output = result.OutputImage;
            var tracks = JsonSerializer.Deserialize<List<FootballTrack>>(result.Values["tracks_json"])!;
            rows.Add(new { frame, result.Values });
            if (category == "player" && frame is >= 149 and <= 152)
            {
                var x = new[] { 1136, 1129, 1122, 1112 }[frame - 149];
                var observation = JsonSerializer.Deserialize<List<YoloDetection>>(input.Values["detections_json"])!
                    .Where(d => d.Class == "player").MinBy(d => Math.Abs(d.Cx - x))!;
                Assert.True(observation.Conf > .8);
                Assert.Contains(tracks, t => t.ClassName == "player" && Math.Abs(t.Cx - observation.Cx) < 12 && Math.Abs(t.Cy - observation.Cy) < 12);
            }
            if (frame is 100 or 200)
            {
                var x = frame == 100 ? startX : endX; var y = frame == 100 ? startY : endY;
                var observed = JsonSerializer.Deserialize<List<YoloDetection>>(input.Values["detections_json"])!
                    .Where(d => d.Class == category).OrderBy(d => Math.Pow(d.Cx - x, 2) + Math.Pow(d.Cy - y, 2)).First();
                Assert.InRange(Math.Sqrt(Math.Pow(observed.Cx - x, 2) + Math.Pow(observed.Cy - y, 2)), 0, 25);
                var match = tracks.Where(t => t.ClassName == category).OrderBy(t => Math.Pow(t.Cx - x, 2) + Math.Pow(t.Cy - y, 2)).First();
                Assert.InRange(Math.Sqrt(Math.Pow(match.Cx - x, 2) + Math.Pow(match.Cy - y, 2)), 0, 25);
                if (frame == 100) first = match.Id; else last = match.Id;
            }
        }
        log.WriteLine($"{category}: frame100 ID={first}, frame200 ID={last}");
        var folder = Environment.GetEnvironmentVariable("VISION_FOOTBALL_REPLAY_OUT");
        if (!string.IsNullOrWhiteSpace(folder))
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, category + "_replay.json"), JsonSerializer.Serialize(rows));
        }
        Assert.NotNull(first); Assert.NotNull(last); Assert.Equal(first, last);
    }
}
