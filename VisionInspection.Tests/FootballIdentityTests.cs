using System.IO;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Modules.Football;
using VisionInspection.Detection.Football;
using System.Text.Json;
using System.Diagnostics;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballIdentityTests
{
    [Fact]
    public void BatchedRealCameraAppearanceMatchesSeparateInferenceAndBoundsBatchSize()
    {
        if (Environment.GetEnvironmentVariable("VISION_BATCH_REID_AUDIT") != "1") return;
        const string root = @"D:\codex\football-node-qa";
        using var a = Cv2.ImRead(Path.Combine(root, "acceptance_20261116/inputs/cam3_2005.png"));
        using var b = Cv2.ImRead(Path.Combine(root, "acceptance_20261116/inputs/cam4_2005.png"));
        YoloDetection[] left = [new(0, "player", .9f, 579, 851, 60, 120)];
        YoloDetection[] right = [new(0, "player", .9f, 1157, 86, 32, 70)];
        using var model = new FootballIdentityModels(Path.Combine(root, "reid_models/osnet_soccernet"), null, "DirectML");
        var expectedA = model.Observe(a, left, false)[0]!.Embedding!;
        var expectedB = model.Observe(b, right, false)[0]!.Embedding!;
        var batched = model.ObserveAppearanceBatch([(a, left), (b, right)]);
        Assert.Equal(1, model.AppearanceInferenceCalls);
        Assert.InRange(FootballTrackContinuity.Cosine(expectedA, batched[0][0]!.Embedding!), 0, 1e-6);
        Assert.InRange(FootballTrackContinuity.Cosine(expectedB, batched[1][0]!.Embedding!), 0, 1e-6);
        var many = model.ObserveAppearanceBatch(Enumerable.Range(0, 33)
            .Select(_ => (a, (IReadOnlyList<YoloDetection>)left)).ToArray());
        Assert.Equal(2, model.AppearanceInferenceCalls); Assert.Equal(33, model.EmbeddedCount);
        Assert.All(many, row => Assert.NotNull(row[0]!.Embedding));
        using var invalid = new Mat();
        Assert.Throws<InvalidDataException>(() => model.ObserveAppearanceBatch([(a, left), (invalid, right)]));
        var recovered = model.ObserveAppearanceBatch([(a, left)]);
        Assert.NotNull(recovered[0][0]!.Embedding);
    }
    [Fact]
    public void FixedBatchAppearanceModelsHandleRemainders()
    {
        var root = Environment.GetEnvironmentVariable("VISION_FIXED_REID_FIXTURES");
        if (string.IsNullOrWhiteSpace(root)) return;
        using var image = new Mat(200, 200, MatType.CV_8UC3, new Scalar(30, 40, 220));
        IReadOnlyList<YoloDetection> people = [Person(100)];
        foreach (var batch in new[] { 1, 4 })
        {
            using var model = new FootballIdentityModels(Path.Combine(root, "fixed" + batch), null, "DirectML");
            var result = model.ObserveAppearanceBatch(Enumerable.Range(0, 3).Select(_ => (image, people)).ToArray());
            Assert.Equal(3, result.Length); Assert.Equal(3, model.EmbeddedCount);
            Assert.Equal(batch == 1 ? 3 : 1, model.AppearanceInferenceCalls);
            Assert.All(result, r => Assert.Equal(512, r[0]!.Embedding!.Length));
        }
    }
    [Fact]
    public void IdentityOptionsAreOffByDefault_AndParametersRoundTripWithoutLoadingWeights()
    {
        using var legacy = new FootballTrackingNode("legacy", new() { ["source"] = "detect" });
        Assert.Equal("关闭", legacy.ParamDefs.Single(p => p.Key == "reid_enabled").Default);
        Assert.Equal("关闭", legacy.ParamDefs.Single(p => p.Key == "jersey_enabled").Default);
        legacy.SetParam("reid_enabled", "开启"); legacy.SetParam("jersey_enabled", "开启");
        legacy.SetParam("reid_model", @"C:\Research Models\ReID"); legacy.SetParam("jersey_model", @"C:\Research Models\Jersey");
        legacy.SetParam("identity_provider", "DirectML"); legacy.SetParam("jersey_interval", "7");
        using var restored = new FootballTrackingNode("restored", JsonSerializer.Deserialize<Dictionary<string, string>>(JsonSerializer.Serialize(legacy.Params)));
        foreach (var pair in legacy.Params) Assert.Equal(pair.Value, restored.Params[pair.Key]);
    }

    private static YoloDetection Person(double x) => new(2, "player", .9f, x, 100, 24, 60);
    [Fact]
    public void CSharpPreprocessingMatchesPythonOnRealPlayerCrop()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VISION_IDENTITY_AUDIT"))) return;
        const string root = @"D:\codex\football-node-qa";
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "reid_models/osnet_soccernet/csharp_reference.json")));
        var person = JsonSerializer.Deserialize<YoloDetection>(reference.RootElement.GetProperty("box"))!;
        var expected = reference.RootElement.GetProperty("embedding").EnumerateArray().Select(v => v.GetSingle()).ToArray();
        using var image = Cv2.ImRead(Path.Combine(root, "crossing/inference650/frame_100.png"));
        using var model = new FootballIdentityModels(Path.Combine(root, "reid_models/osnet_soccernet"), null);
        var actual = Assert.Single(model.Observe(image, [person], false))!.Embedding!;
        Assert.InRange(FootballTrackContinuity.Cosine(expected, actual), 0, 1e-6);
        Assert.All(expected.Select((v, i) => Math.Abs(v - actual[i])), delta => Assert.InRange(delta, 0, 1e-3));
    }
    [Fact]
    public void RealReadableCrop_CSharpJerseyInferenceMatchesPythonCandidate_NotGroundTruth()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VISION_IDENTITY_AUDIT"))) return;
        const string root = @"D:\codex\football-node-qa";
        using var image = Cv2.ImRead(Path.Combine(root, "crossing/inference650/frame_200.png"));
        var raw = JsonSerializer.Deserialize<List<YoloDetection>>(File.ReadAllText(Path.Combine(root, "crossing/inference650/detections_200.json")))!;
        var target = raw.Where(d => d.Class == "player").MinBy(d => Math.Abs(d.Cx - 463.6) + Math.Abs(d.Cy - 663.1))!;
        using var model = new FootballIdentityModels(null, Path.Combine(root, "reid_models/jersey_research"));
        var candidate = Assert.Single(model.Observe(image, [target], true));
        Assert.NotNull(candidate); Assert.Equal("27", candidate.Number); Assert.InRange(candidate.NumberConfidence, .94, .97);
        // This asserts cross-runtime decoding only. It does not label the physical player's jersey as 27.
    }

    [Fact]
    public void SameKitAfterLongOcclusion_UsesDistinctAppearanceWithoutPredictedBoxes()
    {
        using var image = new Mat(200, 400, MatType.CV_8UC3, Scalar.White);
        var tracker = new FootballTrackContinuity();
        IdentityEvidence?[] features = [new([1, 0]), new([0, 1])];
        var before = tracker.Update(image, [Person(100), Person(125)], [], "s", 0, .25, .1, 30, evidence: features);
        Assert.Empty(tracker.Update(image, [], [], "s", 11, .25, .1, 30, evidence: []));
        var after = tracker.Update(image, [Person(114), Person(110)], [], "s", 12, .25, .1, 30, evidence: features);
        Assert.Equal(before[0].Id, after[0].Id); Assert.Equal(before[1].Id, after[1].Id);
        Assert.Equal(2, tracker.AppearanceRecoveredCount); Assert.Equal(114, after[0].Cx);
    }
    [Fact]
    public void IdenticalFeaturesRemainAmbiguous_ExpiredIdentityIsNotResurrected()
    {
        using var image = new Mat(200, 400, MatType.CV_8UC3, Scalar.White);
        var tracker = new FootballTrackContinuity();
        var before = tracker.Update(image, [Person(100), Person(120)], [], "s", 0, .25, .1, 30,
            evidence: [new([1, 0]), new([1, 0])]);
        var ambiguous = Assert.Single(tracker.Update(image, [Person(110)], [], "s", 12, .25, .1, 30, evidence: [new([1, 0])]));
        Assert.DoesNotContain(before, t => t.Id == ambiguous.Id);
        var expired = Assert.Single(tracker.Update(image, [Person(110)], [], "s", 100, .25, .1, 30, evidence: [new([1, 0])]));
        Assert.NotEqual(ambiguous.Id, expired.Id);
    }
    [Fact]
    public void JerseyRequiresRepeatedHighConfidenceEvidence_ConflictsInvalidateConsensus()
    {
        var votes = new JerseyVotes(); votes.Add(new(null, "12", .99)); votes.Add(new(null, "12", .99)); Assert.Null(votes.Confirmed);
        votes.Add(new(null, "12", .99)); Assert.Equal("12", votes.Confirmed);
        votes.Add(new(null, "7", .4)); Assert.Equal("12", votes.Confirmed);
        for (var i = 0; i < 3; i++) votes.Add(new(null, "7", .99)); Assert.Null(votes.Confirmed);
    }
    [Fact]
    public void NumberDecoderRejectsLettersLowConfidenceAndMissingEos()
    {
        string[] chars = ["[E]", "0", "1", "2", "x"];
        float[] Logits(params int[] ids) => ids.SelectMany(id => Enumerable.Range(0, 5).Select(i => i == id ? 12f : -12f)).ToArray();
        Assert.Equal("12", FootballIdentityModels.Decode(Logits(2, 3, 0), chars).Number);
        Assert.Null(FootballIdentityModels.Decode(Logits(4, 0, 0), chars).Number);
        Assert.Null(FootballIdentityModels.Decode(Logits(2, 3, 2), chars).Number);
        Assert.Null(FootballIdentityModels.Decode(new float[15], chars).Number);
    }

    [Fact]
    public void RealVideo_IdentityComparison()
    {
        var output = Environment.GetEnvironmentVariable("VISION_IDENTITY_AUDIT");
        if (string.IsNullOrWhiteSpace(output)) return;
        var root = @"D:\codex\github-updates\VisionInspection-condition-fix\runs";
        using var audit = JsonDocument.Parse(File.ReadAllText(@"D:\codex\football-node-qa\crossing\inference650\audit.json"));
        Directory.CreateDirectory(output);
        var summaries = new List<object>();
        foreach (var mode in new[] { "off", "reid", "both" })
        {
            using var capture = new VideoCapture(Path.Combine(root, "football_acceptance", "0bfacc_0.mp4"));
            capture.Set(VideoCaptureProperties.PosFrames, 100);
            using var node = new FootballTrackingNode("track", new() { ["source"] = "detect", ["reid_enabled"] = mode == "off" ? "关闭" : "开启",
                ["reid_model"] = @"D:\codex\football-node-qa\reid_models\osnet_soccernet",
                ["identity_provider"] = Environment.GetEnvironmentVariable("VISION_IDENTITY_PROVIDER") ?? "CPU",
                ["jersey_enabled"] = mode == "both" ? "开启" : "关闭", ["jersey_model"] = @"D:\codex\football-node-qa\reid_models\jersey_research" });
            var rows = new List<object>(); var times = new List<double>(); var ids = new HashSet<int>();
            var recovered = 0; var numbers = 0; var embeddings = 0;
            var end = int.TryParse(Environment.GetEnvironmentVariable("VISION_IDENTITY_END"), out var n) ? n : 750;
            foreach (var sample in audit.RootElement.GetProperty("frames").EnumerateArray().Where(s => s.GetProperty("frame").GetInt32() < end))
            {
                using var image = new Mat(); Assert.True(capture.Read(image));
                var ctx = new PipelineRunContext(image); ctx.Images["detect"] = image; var input = new NodeResult(); ctx.Results["detect"] = input;
                foreach (var p in sample.GetProperty("detections").EnumerateObject()) input.Values[p.Name] = p.Value.GetString()!;
                var timer = Stopwatch.StartNew(); var result = node.Run(image, ctx); using var rendered = result.OutputImage;
                times.Add(timer.Elapsed.TotalMilliseconds);
                var tracks = JsonSerializer.Deserialize<List<FootballTrack>>(result.Values["tracks_json"])!;
                foreach (var t in tracks.Where(t => FootballData.IsPlayer(t.ClassName))) ids.Add(t.Id);
                recovered += int.Parse(result.Values["reid_recovered_count"]); embeddings += int.Parse(result.Values["reid_embeddings"]);
                numbers += int.Parse(result.Values["jersey_observed_count"]);
                rows.Add(new { frame = sample.GetProperty("frame").GetInt32(), values = result.Values });
                var raw = JsonSerializer.Deserialize<List<YoloDetection>>(input.Values["detections_json"])!;
                foreach (var t in tracks) Assert.Contains(raw, d => d.Class == t.ClassName && Math.Abs(d.Cx - t.Cx) < .01 && Math.Abs(d.Cy - t.Cy) < .01);
            }
            var summary = new { mode, frames = rows.Count, ids = ids.Count, recovered, embeddings, number_observations = numbers,
                mean_ms = times.Skip(1).Average(), p95_ms = times.Order().ElementAt((int)(times.Count * .95)) };
            summaries.Add(summary);
            File.WriteAllText(Path.Combine(output, mode + ".json"), JsonSerializer.Serialize(new { summary, frames = rows }));
        }
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(summaries, new JsonSerializerOptions { WriteIndented = true }));
    }

    [Fact]
    public void RealVideo_ControlledMissingDetectionComparison()
    {
        var output = Environment.GetEnvironmentVariable("VISION_IDENTITY_AUDIT");
        if (string.IsNullOrWhiteSpace(output)) return;
        using var audit = JsonDocument.Parse(File.ReadAllText(@"D:\codex\football-node-qa\crossing\inference650\audit.json"));
        var summaries = new List<object>();
        var recoveredAllEnabled = true;
        var dropoutEnd = int.TryParse(Environment.GetEnvironmentVariable("VISION_DROPOUT_END"), out var end) ? end : 180;
        var firstTracks = JsonSerializer.Deserialize<List<FootballTrack>>(audit.RootElement.GetProperty("frames")[0].GetProperty("tracks").GetProperty("tracks_json").GetString()!)!;
        var targetId = firstTracks.Where(t => t.ClassName == "player").MinBy(t => Math.Pow(t.Cx - 627, 2) + Math.Pow(t.Cy - 722, 2))!.Id;
        foreach (var mode in new[] { "off", "reid", "both" })
        {
            using var capture = new VideoCapture(@"D:\codex\github-updates\VisionInspection-condition-fix\runs\football_acceptance\0bfacc_0.mp4");
            capture.Set(VideoCaptureProperties.PosFrames, 100);
            using var node = new FootballTrackingNode("track", new() { ["source"] = "detect", ["reid_enabled"] = mode == "off" ? "关闭" : "开启",
                ["reid_model"] = @"D:\codex\football-node-qa\reid_models\osnet_soccernet", ["identity_provider"] = "DirectML",
                ["jersey_enabled"] = mode == "both" ? "开启" : "关闭", ["jersey_model"] = @"D:\codex\football-node-qa\reid_models\jersey_research" });
            int? before = null, after = null; var removed = 0; var rows = new List<object>();
            foreach (var sample in audit.RootElement.GetProperty("frames").EnumerateArray().Where(s => s.GetProperty("frame").GetInt32() <= 200))
            {
                var frame = sample.GetProperty("frame").GetInt32();
                using var image = new Mat(); Assert.True(capture.Read(image));
                var ctx = new PipelineRunContext(image); ctx.Images["detect"] = image; var input = new NodeResult(); ctx.Results["detect"] = input;
                foreach (var p in sample.GetProperty("detections").EnumerateObject()) input.Values[p.Name] = p.Value.GetString()!;
                var sourceTracks = JsonSerializer.Deserialize<List<FootballTrack>>(sample.GetProperty("tracks").GetProperty("tracks_json").GetString()!)!;
                var target = sourceTracks.FirstOrDefault(t => t.Id == targetId && t.ClassName == "player");
                if (frame >= 130 && frame <= dropoutEnd && target != null)
                {
                    var raw = JsonSerializer.Deserialize<List<YoloDetection>>(input.Values["detections_json"])!;
                    removed += raw.RemoveAll(d => d.Class == "player" && Math.Abs(d.Cx - target.Cx) < 2 && Math.Abs(d.Cy - target.Cy) < 2);
                    input.Values["detections_json"] = JsonSerializer.Serialize(raw);
                }
                var result = node.Run(image, ctx); using var rendered = result.OutputImage;
                var tracks = JsonSerializer.Deserialize<List<FootballTrack>>(result.Values["tracks_json"])!;
                if (frame is 100 or 200)
                {
                    var x = frame == 100 ? 627 : 797; var y = frame == 100 ? 722 : 637;
                    var person = tracks.Where(t => t.ClassName == "player").MinBy(t => Math.Pow(t.Cx - x, 2) + Math.Pow(t.Cy - y, 2))!;
                    Assert.InRange(Math.Abs(person.Cx - x), 0, 15); Assert.InRange(Math.Abs(person.Cy - y), 0, 15);
                    if (frame == 100) before = person.Id; else after = person.Id;
                }
                rows.Add(new { frame, values = result.Values });
            }
            Assert.Equal(dropoutEnd - 129, removed);
            if (mode != "off" && before != after) recoveredAllEnabled = false;
            summaries.Add(new { mode, before, after, restored = before == after, removed_observations = removed,
                note = "Real video pixels with controlled detection dropout, not a measured natural-occlusion accuracy." });
            File.WriteAllText(Path.Combine(output!, "dropout_" + mode + ".json"), JsonSerializer.Serialize(rows));
        }
        File.WriteAllText(Path.Combine(output!, "dropout_summary.json"), JsonSerializer.Serialize(summaries, new JsonSerializerOptions { WriteIndented = true }));
        if (Environment.GetEnvironmentVariable("VISION_REQUIRE_RECOVERY") == "1") Assert.True(recoveredAllEnabled, "启用身份恢复后仍未恢复缺检前ID。");
    }

    [Fact]
    public void EnabledReIdWithoutWeightsFailsExplicitly()
    {
        using var image = new Mat(100, 100, MatType.CV_8UC3, Scalar.White);
        using var node = new FootballTrackingNode("track", new() { ["source"] = "detect", ["reid_enabled"] = "开启", ["reid_model"] = "" });
        var ctx = new PipelineRunContext(image); ctx.Images["detect"] = image;
        var source = new NodeResult(); ctx.Results["detect"] = source;
        source.Values["stream_id"] = "test"; source.Values["frame_index"] = "0"; source.Values["detections_json"] = "[]";
        Assert.ThrowsAny<IOException>(() => node.Run(image, ctx));
    }
}
