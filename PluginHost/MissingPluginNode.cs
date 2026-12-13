using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Models;

namespace VisionInspection.Plugins;

public sealed class MissingPluginNode(string type, string name, Dictionary<string, string> parameters, string error) : IModelNode
{
    public string Name { get; set; } = name;
    public string Type => type;
    public bool Enabled { get; set; } = true;
    public IReadOnlyList<ParamDef> ParamDefs => parameters.ContainsKey("source") ? [new() { Key = "source", Kind = "nodesource" }] : [];
    public IReadOnlyDictionary<string, string> Params => parameters;
    public void SetParam(string key, string value) => parameters[key] = value;
    public NodeResult Run(Mat bgr, PipelineRunContext ctx) => throw new InvalidOperationException($"插件缺失或不可用: {type} / {Name}: {error}");
    public void Dispose() { }
}
