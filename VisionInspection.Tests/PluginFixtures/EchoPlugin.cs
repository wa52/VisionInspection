using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Models;
using VisionInspection.Plugins;

namespace PluginFixture;

public sealed class EchoPlugin : INodePlugin
{
    public string Id => "sdk.echo";
    public IReadOnlyList<PluginNodeDescriptor> Nodes { get; } =
    [new() { TypeId = "sdk.echo", Name = "SDK回声", Category = "扩展调试", Icon = "Image", Help = "独立SDK测试节点",
        ExecutionStatusOnly = true, Create = (name, values) => new EchoNode(name, values) }];
}

public sealed class EchoNode : IModelNode
{
    private readonly Dictionary<string, string> _values;
    public EchoNode(string name, Dictionary<string, string>? values) { Name = name; _values = values ?? new(); }
    public string Name { get; set; }
    public string Type => "sdk.echo";
    public bool Enabled { get; set; } = true;
    public IReadOnlyList<ParamDef> ParamDefs => [new() { Key = "text", Label = "文本", Kind = "string", Default = "hello" }];
    public IReadOnlyDictionary<string, string> Params => _values;
    public void SetParam(string key, string value) => _values[key] = value;
    public NodeResult Run(Mat bgr, PipelineRunContext context)
    {
        if (_values.GetValueOrDefault("throw") == "true") throw new InvalidOperationException("fixture execute failure");
        var result = new NodeResult(); result.Values["text"] = _values.GetValueOrDefault("text", "hello"); return result;
    }
    public void Dispose() { if (_values.GetValueOrDefault("dispose_throw") == "true") throw new InvalidOperationException("fixture dispose failure"); }
}
