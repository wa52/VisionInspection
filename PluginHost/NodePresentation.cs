using VisionInspection.Detection;
using VisionInspection.Models;

namespace VisionInspection.Plugins;

public static class NodePresentation
{
    public static bool IsExecutionOnly(Recipe? recipe, PipelineResult result)
    {
        if (recipe == null || result.NodeValues.Count == 0) return false;
        var types = result.NodeValues.Keys.Select(name => recipe.Nodes.FirstOrDefault(n => n.Name == name)?.Type).ToArray();
        return types.Any(t => t != null && NodeFactory.PluginDescriptor(t)?.ExecutionStatusOnly == true)
            && types.All(t => t != null && (NodeFactory.PluginDescriptor(t)?.ExecutionStatusOnly == true || t is "VideoSource" or "ImageSource" or "Display" or "OverlayDisplay"));
    }
    public static string StatusText(PipelineResult result) => result.Decision == "OK" ? "执行完成" : result.Decision;
}
