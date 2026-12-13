using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Models;
using Xunit;

namespace VisionInspection.Tests;

public sealed class NodeDebugTests
{
    private sealed class CounterNode(string name, Dictionary<string, string>? init, Dictionary<string, int> counts) : IModelNode
    {
        private readonly Dictionary<string, string> _params = init == null ? new() : new(init);
        public string Name { get; set; } = name;
        public string Type => "counter";
        public bool Enabled { get; set; } = true;
        public IReadOnlyList<ParamDef> ParamDefs => [new() { Key = "source", Kind = "nodesource" }];
        public IReadOnlyDictionary<string, string> Params => _params;
        public void SetParam(string key, string value) => _params[key] = value;
        public NodeResult Run(Mat bgr, PipelineRunContext ctx)
        {
            counts[Name] = counts.GetValueOrDefault(Name) + 1;
            if (_params.GetValueOrDefault("fail") == "true") throw new InvalidOperationException("debug failure");
            var source = _params.GetValueOrDefault("source");
            var value = source == null ? counts[Name] : int.Parse(ctx.Results[source].Values["number"]);
            var result = new NodeResult { OutputImage = source == null ? new Mat(4, 8, MatType.CV_8UC3, Scalar.Red) : ctx.Images[source].Clone() };
            result.Values["number"] = (value + int.Parse(_params.GetValueOrDefault("delta", "0"))).ToString();
            return result;
        }
        public void Dispose() { }
    }

    private static Recipe CreateRecipe(Dictionary<string, int> counts)
    {
        var type = "DebugCounter_" + Guid.NewGuid().ToString("N");
        NodeFactory.Register(type, (name, init) => new CounterNode(name, init, counts));
        return new Recipe { Nodes =
        {
            new RecipeNode { Name = "A", Type = type },
            new RecipeNode { Name = "unrelated", Type = type },
            new RecipeNode { Name = "B", Type = type, Params = new() { ["source"] = "A" } },
            new RecipeNode { Name = "C", Type = type, Params = new() { ["source"] = "B" } }
        } };
    }
    private static void Release(PipelineResult result)
    {
        foreach (var image in result.NodeImages.Values.Distinct()) image.Dispose();
    }

    [Fact]
    public void Debug_OnlyRunsRequiredAncestors_AndReusesOwnedCache()
    {
        var counts = new Dictionary<string, int>();
        using var pipeline = new Pipeline(CreateRecipe(counts));
        using var input = new Mat();
        var first = pipeline.Run(input, "debug", debugTarget: "B");
        Assert.Equal("B", first.DebugNodeName);
        Assert.Equal("B", first.DisplayNodeName);
        Release(first);
        Assert.Equal(1, counts["A"]); Assert.Equal(1, counts["B"]);
        Assert.False(counts.ContainsKey("unrelated")); Assert.False(counts.ContainsKey("C"));
        var second = pipeline.Run(input, "debug", debugTarget: "C");
        Assert.False(second.NodeImages["B"].IsDisposed);
        Assert.Equal("1", second.NodeValues["C"]["number"]);
        Release(second);
        Assert.Equal(1, counts["A"]); Assert.Equal(1, counts["B"]); Assert.Equal(1, counts["C"]);
    }

    [Fact]
    public void SourceRerun_AndParameterChange_InvalidateDownstream()
    {
        var counts = new Dictionary<string, int>();
        using var pipeline = new Pipeline(CreateRecipe(counts));
        using var input = new Mat();
        Release(pipeline.Run(input, "debug", debugTarget: "C"));
        pipeline.ApplyNodeParam("B", "delta", "10");
        var changed = pipeline.Run(input, "debug", debugTarget: "C");
        Assert.Equal("11", changed.NodeValues["C"]["number"]); Release(changed);
        Assert.Equal(1, counts["A"]); Assert.Equal(2, counts["B"]);
        Release(pipeline.Run(input, "debug", debugTarget: "A"));
        var fresh = pipeline.Run(input, "debug", debugTarget: "C");
        Assert.Equal("12", fresh.NodeValues["C"]["number"]); Release(fresh);
    }

    [Fact]
    public void WholeFlowOutput_CanBeDisposedWithoutInvalidatingDebugCache()
    {
        var counts = new Dictionary<string, int>();
        using var pipeline = new Pipeline(CreateRecipe(counts));
        using var input = new Mat();
        Release(pipeline.Run(input, "whole"));
        var debug = pipeline.Run(input, "debug", debugTarget: "C");
        Assert.Equal(1, counts["A"]); Assert.Equal(1, counts["B"]); Assert.Equal(2, counts["C"]);
        Assert.False(debug.NodeImages["B"].Empty()); Release(debug);
    }

    [Fact]
    public void WholeFlowScope_IsNotInferredFromTaskName()
    {
        using var pipeline = new Pipeline(CreateRecipe(new()));
        using var input = new Mat();
        var result = pipeline.Run(input, "NODE_B_123");
        Assert.Null(result.DebugNodeName);
        Release(result);
    }

    [Fact]
    public void Debug_RejectsDisabledOrForwardDependencies()
    {
        var counts = new Dictionary<string, int>();
        var recipe = CreateRecipe(counts);
        recipe.Nodes[0].Enabled = false;
        using var input = new Mat();
        using (var pipeline = new Pipeline(recipe))
            Assert.Throws<System.IO.InvalidDataException>(() => pipeline.Run(input, "debug", debugTarget: "B"));
        recipe.Nodes[0].Enabled = true;
        recipe.Nodes[2].Params["source"] = "C";
        using (var pipeline = new Pipeline(recipe))
            Assert.Throws<System.IO.InvalidDataException>(() => pipeline.Run(input, "debug", debugTarget: "B"));
        Assert.Empty(counts);
    }

    [Fact]
    public void Debug_DoesNotAutoRunExternalSideEffects()
    {
        var counts = new Dictionary<string, int>();
        var recipe = CreateRecipe(counts);
        recipe.Nodes[0].Type = "SaveImage";
        using var pipeline = new Pipeline(recipe);
        using var input = new Mat();
        var error = Assert.Throws<System.IO.InvalidDataException>(() => pipeline.Run(input, "debug", debugTarget: "B"));
        Assert.Contains("外部副作用", error.Message);
        Assert.Empty(counts);
    }

    [Fact]
    public async Task Service_DebugFailure_IsLocated_AndRunningFlagsRecover()
    {
        var counts = new Dictionary<string, int>();
        var recipe = CreateRecipe(counts);
        recipe.Nodes[2].Params["fail"] = "true";
        using var service = new RecipeExecutionService(() => recipe, _ => { }, () => _ => null, () => null);
        PipelineResult? got = null;
        service.Completed += result => { got = result; Release(result); };
        await service.RunNodeAsync("C");
        Assert.NotNull(got); Assert.Equal("ERROR", got.Decision);
        Assert.Equal("ERROR", got.NodeValues["B"]["decision"]);
        Assert.False(counts.ContainsKey("C")); Assert.False(service.IsRunning);
        await service.RunNodeAsync("missing");
        Assert.Equal("ERROR", got.NodeValues["missing"]["decision"]);
        Assert.Equal("missing", got.DebugNodeName);
    }
}
