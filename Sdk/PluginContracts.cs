using System.Windows;
using System.Windows.Media.Imaging;
using VisionInspection.Detection;
using VisionInspection.Models;

namespace VisionInspection.Plugins;

public interface INodePlugin
{
    string Id { get; }
    IReadOnlyList<PluginNodeDescriptor> Nodes { get; }
}

public sealed class PluginNodeDescriptor
{
    public required string TypeId { get; init; }
    public required string Name { get; init; }
    public required string Category { get; init; }
    public string Icon { get; init; } = "Region";
    public string Help { get; init; } = "";
    public bool IsModel { get; init; }
    public bool PreferPreview { get; init; }
    public bool ExecutionStatusOnly { get; init; }
    public int Order { get; init; }
    public int ResultPriority { get; init; }
    public required Func<string, Dictionary<string, string>?, IModelNode> Create { get; init; }
    public Func<PluginEditorContext, FrameworkElement?>? CreateEditor { get; init; }
    public Func<IReadOnlyDictionary<string, string>, FrameworkElement?>? CreateResultView { get; init; }
}

public sealed record PluginInitializationContext(string BaseDirectory, Action<string> Log);

/// <summary>Optional initialization for model loading and host services; exceptions are node-local.</summary>
public interface IPluginRuntime
{
    void Initialize(PluginInitializationContext context);
}

public sealed record PluginEditorContext(RecipeNode Node, BitmapSource? Image,
    Action<string, string> ApplyParameter, Action<Window> ShowWindow);
