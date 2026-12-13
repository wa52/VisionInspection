using System.IO;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Modules.Football;
using VisionInspection.Plugins;
using VisionInspection.Models;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballModuleTests
{
    private static string ModelDir => Environment.GetEnvironmentVariable("VISION_FOOTBALL_MODEL_DIR") ?? "";
    private static string VideoPath => Environment.GetEnvironmentVariable("VISION_FOOTBALL_VIDEO") ?? "";
    private static Recipe Recipe(string model) => new() { Nodes =
    [
        new() { Name = "video", Type = "VideoSource", Params = new() { ["path"] = VideoPath, ["start_frame"] = "100" } },
        new() { Name = "football detect", Type = "FootballDetection", Params = new() { ["source"] = "video", ["model_dir"] = model } },
        new() { Name = "football track", Type = "FootballTracking", Params = new() { ["source"] = "football detect" } },
        new() { Name = "football stats", Type = "FootballAnalysis", Params = new() { ["source"] = "football track" } }
    ] };
    private static void Release(PipelineResult result)
    {
        foreach (var image in result.NodeImages.Values.Distinct()) image.Dispose();
    }

    [Fact]
    public void FactoryAndParameters_SeparateFootballFromIndustrialDetection()
    {
        using var industrial = NodeFactory.Create("YOLO", "industrial");
        Assert.IsType<YoloNode>(industrial);
        Assert.Contains(industrial.ParamDefs, p => p.Key == "decision_mode");
        Assert.Contains(industrial.ParamDefs, p => p.Key == "crop_dir");
        Assert.DoesNotContain(industrial.ParamDefs, p => p.Key == "ball_confidence");
        foreach (var type in new[] { "FootballDetection", "FootballTracking", "FootballEvents", "FootballAnalysis" })
        {
            using var node = NodeFactory.Create(type, type);
            Assert.True(FootballModule.Contains(type));
            Assert.Equal(type, node.Type);
        }
        Assert.False(FootballModule.Contains("YOLO"));
        Assert.False(FootballModule.Contains("RealtimeTracking"));
        Assert.False(FootballModule.Contains("MultiObjectTracking"));
        using var detector = new FootballDetectionNode("football");
        Assert.DoesNotContain(detector.ParamDefs, p => p.Key is "decision_mode" or "crop_dir" or "save_mode" or "own_rois");
        Assert.Contains(detector.ParamDefs, p => p.Key == "ball_confidence");
    }

    [Fact]
    public void FootballStatus_NeverMasksIndustrialNgOrErrors()
    {
        var recipe = Recipe("football-model");
        var result = new PipelineResult();
        foreach (var node in recipe.Nodes) result.NodeValues[node.Name] = new();
        Assert.True(NodePresentation.IsExecutionOnly(recipe, result));
        Assert.Equal("执行完成", NodePresentation.StatusText(result));
        result.Decision = "ERROR";
        Assert.Equal("ERROR", NodePresentation.StatusText(result));
        recipe.Nodes.Add(new() { Name = "industrial", Type = "YOLO" });
        result.NodeValues["industrial"] = new() { ["decision"] = "NG" }; result.Decision = "NG";
        Assert.False(NodePresentation.IsExecutionOnly(recipe, result));
        Assert.Equal("NG", NodePresentation.StatusText(result));
        result.NodeValues["unknown"] = new();
        Assert.False(NodePresentation.IsExecutionOnly(recipe, result));
    }

    [Fact]
    public void Recipe_RoundTripPreservesSeparateTypesAndParameters()
    {
        var recipe = Recipe("football-model");
        recipe.Nodes.Add(new() { Name = "industrial", Type = "YOLO", Params = new() { ["decision_mode"] = YoloNode.DecisionMissingNg } });
        var restored = JsonSerializer.Deserialize<Recipe>(JsonSerializer.Serialize(recipe))!;
        Assert.Equal(recipe.Nodes.Select(n => n.Type), restored.Nodes.Select(n => n.Type));
        foreach (var definition in restored.Nodes)
        {
            using var node = NodeFactory.FromRecipeNode(definition);
            Assert.Equal(definition.Type, node.Type);
            foreach (var pair in definition.Params) Assert.Equal(pair.Value, node.Params[pair.Key]);
        }
        Assert.Equal(YoloNode.DecisionMissingNg, restored.Nodes.Last().Params["decision_mode"]);
    }

    [Theory]
    [InlineData("CPU")]
    [InlineData("DirectML")]
    public void RealFootballDetection_FullFrameWithoutIndustrialRoi_OutputsCandidatesNotNg(string provider)
    {
        if (ModelDir.Length == 0 || VideoPath.Length == 0) return;
        Assert.True(File.Exists(Path.Combine(ModelDir, "best.onnx")));
        using var capture = new VideoCapture(VideoPath);
        capture.Set(VideoCaptureProperties.PosFrames, 100);
        using var image = new Mat(); Assert.True(capture.Read(image));
        using var node = new FootballDetectionNode("football", new() { ["source"] = "video", ["model_dir"] = ModelDir, ["execution_provider"] = provider });
        node.EnsureLoaded(Directory.GetCurrentDirectory());
        var ctx = new PipelineRunContext(image); ctx.Images["video"] = image;
        var source = new NodeResult(); ctx.Results["video"] = source;
        source.Values["stream_id"] = "test"; source.Values["frame_index"] = "100"; source.Values["timestamp_ms"] = "4000";
        var output = node.Run(image, ctx);
        try
        {
            Assert.Equal("OK", output.Decision);
            Assert.Equal("execution", output.Values["status_semantics"]);
            Assert.True(int.Parse(output.Values["player_candidates"]) > 0);
            Assert.True(int.Parse(output.Values["ball_candidates"]) > 0);
            Assert.True(int.Parse(output.Values["referee_candidates"]) > 0);
            Assert.Equal("100", output.Values["frame_index"]);
            Assert.Equal("640x640", output.Values["input_size"]);
            Assert.False(output.Values.ContainsKey("decision_mode"));
            Assert.All(output.Annotations, a => Assert.NotEqual(NodeShapeKind.Defect, a.Kind));
        }
        finally { output.OutputImage?.Dispose(); }
        node.SetParam("ball_confidence", "1");
        var filtered = node.Run(image, ctx);
        try
        {
            Assert.Equal("0", filtered.Values["ball_candidates"]);
            Assert.True(int.Parse(filtered.Values["player_candidates"]) > 0);
        }
        finally { filtered.OutputImage?.Dispose(); }
        node.SetParam("confidence", "NaN");
        Assert.Throws<InvalidDataException>(() => node.Run(image, ctx));
        node.Dispose();
        Assert.Throws<InvalidOperationException>(() => node.Run(image, ctx));
    }

    [Fact]
    public void RealFootballFlow_IndependentNodesExecuteAndReuseDebugCache()
    {
        if (ModelDir.Length == 0 || VideoPath.Length == 0) return;
        using var pipeline = new Pipeline(Recipe(ModelDir));
        using var input = new Mat();
        var first = pipeline.Run(input, "football");
        try
        {
            Assert.Equal("OK", first.Decision);
            Assert.Equal(4, first.NodeValues.Count);
            Assert.Equal("100", first.NodeValues["football detect"]["frame_index"]);
            Assert.Equal("100", first.NodeValues["football track"]["frame_index"]);
            Assert.True(int.Parse(first.NodeValues["football track"]["track_count"]) > 0);
            Assert.True(first.NodeValues["football stats"].ContainsKey("match_metrics_json"));
        }
        finally { Release(first); }
        var debug = pipeline.Run(input, "debug", debugTarget: "football track");
        try
        {
            Assert.Equal("100", debug.NodeValues["football track"]["frame_index"]);
            Assert.Equal("football track", debug.DisplayNodeName);
        }
        finally { Release(debug); }
        var next = pipeline.Run(input, "next");
        try { Assert.Equal("101", next.NodeValues["football track"]["frame_index"]); }
        finally { Release(next); }
    }

    [Fact]
    public void InvalidFootballModel_ReportsSpecificNodeAndDoesNotChangeIndustrialDefaults()
    {
        using var detector = new FootballDetectionNode("football");
        Assert.Throws<InvalidDataException>(() => detector.EnsureLoaded(Directory.GetCurrentDirectory()));
        using var input = new Mat(8, 8, MatType.CV_8UC3, Scalar.Black);
        var recipe = new Recipe { Nodes = [new() { Name = "bad football", Type = "FootballDetection" }] };
        using var pipeline = new Pipeline(recipe);
        var output = pipeline.Run(input, "invalid");
        try { Assert.Equal("ERROR", output.Decision); Assert.Equal("ERROR", output.NodeValues["bad football"]["decision"]); }
        finally { Release(output); }
        using var original = new YoloNode("industrial");
        Assert.Equal(YoloNode.DecisionDetectNg, original.Params["decision_mode"]);
    }
}
