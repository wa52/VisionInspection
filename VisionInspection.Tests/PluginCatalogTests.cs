using System.IO;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Models;
using VisionInspection.Modules.Football;
using VisionInspection.Plugins;
using Xunit;

namespace VisionInspection.Tests;

public sealed class PluginCatalogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "VisionInspectionPluginTests", Guid.NewGuid().ToString("N"));
    private string Install(string name = "echo", int api = 1, string version = "1.0.0")
    {
        var folder = Path.Combine(_root, name); Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestPluginFixtures", "VisionInspection.PluginFixture.dll"), Path.Combine(folder, "VisionInspection.PluginFixture.dll"), true);
        File.WriteAllText(Path.Combine(folder, "plugin.json"), JsonSerializer.Serialize(new { id = "sdk.echo", version, sdkApiVersion = api,
            entryAssembly = "VisionInspection.PluginFixture.dll", entryType = "PluginFixture.EchoPlugin" }));
        return folder;
    }
    [Fact]
    public void Assemblies_HaveNoCircularHostOrFootballReferences()
    {
        Assert.Equal("VisionInspection.Sdk", typeof(IModelNode).Assembly.GetName().Name);
        Assert.Equal("VisionInspection.Runtime", typeof(ByteTrackNode).Assembly.GetName().Name);
        Assert.Equal("VisionInspection.Football", typeof(FootballModule).Assembly.GetName().Name);
        Assert.DoesNotContain(typeof(FootballModule).Assembly.GetReferencedAssemblies(), a => a.Name == "VisionInspection");
        Assert.DoesNotContain(typeof(NodeFactory).Assembly.GetReferencedAssemblies(), a => a.Name == "VisionInspection.Football");
    }
    [Fact]
    public void NewSdkOnlyDll_IsDiscoveredWithoutChangingHost_AndGeneratesMetadata()
    {
        var host = typeof(NodeFactory).Assembly.Location; var hash = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(host));
        using var catalog = new PluginCatalog(); catalog.Reload(_root); Assert.Empty(catalog.Registrations);
        Install(); catalog.Reload(_root);
        Assert.True(Assert.Single(catalog.Diagnostics).Loaded);
        Assert.Equal("扩展调试", catalog.Find("sdk.echo")!.Descriptor.Category);
        using var node = catalog.Create("sdk.echo", "echo", new() { ["text"] = "新插件" })!;
        Assert.Single(node.ParamDefs); Assert.Equal("文本", node.ParamDefs[0].Label);
        using var image = new Mat(); var result = node.Run(image, new(image));
        Assert.Equal("新插件", result.Values["text"]);
        Assert.Equal(hash, System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(host)));
    }
    [Fact]
    public void Reload_ShadowCopyAllowsReplacement_AndOldLeaseRemainsUsable()
    {
        var folder = Install(); using var catalog = new PluginCatalog(); catalog.Reload(_root);
        using var old = catalog.Create("sdk.echo", "old", new() { ["text"] = "old" })!;
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestPluginFixtures", "VisionInspection.PluginFixture.dll"), Path.Combine(folder, "VisionInspection.PluginFixture.dll"), true);
        Install(version: "1.1.0"); catalog.Reload(_root);
        Assert.Equal("1.1.0", catalog.Find("sdk.echo")!.Version);
        using var current = catalog.Create("sdk.echo", "new", new() { ["text"] = "new" })!;
        using var image = new Mat();
        Assert.Equal("old", old.Run(image, new(image)).Values["text"]);
        Assert.Equal("new", current.Run(image, new(image)).Values["text"]);
        old.Dispose(); old.Dispose();
    }
    [Theory]
    [InlineData(2)]
    [InlineData(0)]
    public void IncompatibleSdk_IsRejectedWithoutCrashing(int api)
    {
        Install(api: api); using var catalog = new PluginCatalog(); catalog.Reload(_root);
        Assert.Empty(catalog.Registrations); Assert.Contains("版本不兼容", Assert.Single(catalog.Diagnostics).Message);
    }
    [Fact]
    public void BadPluginDoesNotPreventGoodPluginLoading_AndCannotOverrideReservedNodes()
    {
        Install(); var bad = Path.Combine(_root, "broken"); Directory.CreateDirectory(bad);
        File.WriteAllText(Path.Combine(bad, "plugin.json"), "{ invalid json");
        using var catalog = new PluginCatalog(); catalog.Reload(_root);
        Assert.Single(catalog.Registrations); Assert.Equal(2, catalog.Diagnostics.Count);
        Assert.Contains(catalog.Diagnostics, d => !d.Loaded);
        catalog.Reload(_root, ["sdk.echo"]);
        Assert.Empty(catalog.Registrations); Assert.Contains(catalog.Diagnostics, d => d.Message.Contains("冲突"));
        using var original = NodeFactory.Create("YOLO", "industrial"); Assert.IsType<YoloNode>(original);
    }
    [Fact]
    public void MissingPlugin_PreservesRecipeAndReportsCurrentNodeError()
    {
        var recipe = new Recipe { Nodes = [new() { Name = "missing", Type = "external.missing", Params = new() { ["text"] = "保留参数" } }] };
        using var pipeline = new Pipeline(recipe); using var image = new Mat(4, 4, MatType.CV_8UC3, Scalar.Black);
        var result = pipeline.Run(image, "missing");
        try { Assert.Equal("ERROR", result.Decision); Assert.Equal("ERROR", result.NodeValues["missing"]["decision"]); Assert.Contains("插件缺失", result.Error); }
        finally { foreach (var output in result.NodeImages.Values.Distinct()) output.Dispose(); }
        Assert.Equal("external.missing", recipe.Nodes[0].Type); Assert.Equal("保留参数", recipe.Nodes[0].Params["text"]);
    }
    [Fact]
    public void DisposeException_IsIsolatedAndLeaseCanBeRetired()
    {
        Install(); using var catalog = new PluginCatalog(); catalog.Reload(_root);
        var node = catalog.Create("sdk.echo", "dispose", new() { ["dispose_throw"] = "true" })!;
        node.Dispose(); node.Dispose(); catalog.Reload(_root);
        Assert.Single(catalog.Registrations);
    }
    [Theory]
    [InlineData("missing")]
    [InlineData("corrupt")]
    [InlineData("path")]
    public void InvalidEntry_IsRejected(string mode)
    {
        var folder = Install();
        var entry = Path.Combine(folder, "VisionInspection.PluginFixture.dll");
        if (mode == "missing") File.Delete(entry);
        if (mode == "corrupt") File.WriteAllText(entry, "not a DLL");
        if (mode == "path") File.WriteAllText(Path.Combine(folder, "plugin.json"), JsonSerializer.Serialize(new { id = "sdk.echo", version = "1.0.0", sdkApiVersion = 1,
            entryAssembly = "../VisionInspection.PluginFixture.dll", entryType = "PluginFixture.EchoPlugin" }));
        using var catalog = new PluginCatalog(); catalog.Reload(_root);
        Assert.Empty(catalog.Registrations); Assert.False(Assert.Single(catalog.Diagnostics).Loaded);
    }
    [Fact]
    public void PluginExecuteException_IsCaughtByExistingPipeline()
    {
        using var original = NodeFactory.Create("YOLO", "original");
        Install(); using var catalog = new PluginCatalog(); catalog.Reload(_root);
        var type = "fixture_" + Guid.NewGuid().ToString("N");
        NodeFactory.Register(type, (name, parameters) => catalog.Create("sdk.echo", name, parameters)!);
        var recipe = new Recipe { Nodes = [new() { Name = "faulty", Type = type, Params = new() { ["throw"] = "true" } }] };
        using var pipeline = new Pipeline(recipe); using var image = new Mat(4, 4, MatType.CV_8UC3, Scalar.Black);
        var result = pipeline.Run(image, "failure");
        try { Assert.Equal("ERROR", result.Decision); Assert.Contains("fixture execute failure", result.Error); Assert.Contains("sdk.echo", result.Error); Assert.Contains("plugin.json", result.Error); }
        finally { foreach (var output in result.NodeImages.Values.Distinct()) output.Dispose(); }
        Assert.Equal(YoloNode.DecisionDetectNg, original.Params["decision_mode"]);
    }
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
