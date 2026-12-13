using System.Windows;
using System.Windows.Controls;
using VisionInspection.Detection;
using VisionInspection.Models;
using VisionInspection.Plugins;

namespace VisionInspection;

public partial class MainWindow
{
    private readonly List<Window> _pluginWindows = [];
    private void ShowPluginEditor(RecipeNode node)
    {
        var registration = PluginCatalog.Default.Find(node.Type);
        if (registration == null)
        {
            if (!NodeFactory.IsRegistered(node.Type)) EditorPanel.Children.Add(new TextBlock { Text = "插件缺失，参数与方案已保留。", TextWrapping = TextWrapping.Wrap });
            return;
        }
        var metadata = registration.Descriptor;
        EditorPanel.Children.Add(new TextBlock { Text = $"{metadata.Help}\n插件 {registration.PluginId} · {registration.Version}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10) });
        if (metadata.CreateEditor == null) return;
        var source = node.Params.GetValueOrDefault("source", "");
        var image = _thumbImages.GetValueOrDefault(node.Name) ?? _thumbImages.GetValueOrDefault(source);
        try
        {
            var context = new PluginEditorContext(node, image, (key, value) =>
            {
                if (_recipe?.Nodes.Contains(node) != true) { AppendLog("[插件] 方案已切换，忽略旧窗口参数。"); return; }
                HotApplyParam(node, key, value);
            }, window =>
            {
                if (_execution.IsRunning || IsTriggerDriven || _recipe?.Nodes.Contains(node) != true)
                { window.Close(); AppendLog("[插件] 请先停止执行，再打开节点设置。"); return; }
                var existing = _pluginWindows.FirstOrDefault(w => ReferenceEquals(w.Tag, node));
                if (existing != null) { window.Close(); existing.Activate(); return; }
                window.Tag = node; window.Owner = this; _pluginWindows.Add(window);
                window.Closed += (_, _) => _pluginWindows.Remove(window);
                window.Show(); UiInteractionPolicy.ApplyTree(window);
            });
            if (metadata.CreateEditor(context) is { } editor) EditorPanel.Children.Add(editor);
        }
        catch (Exception ex) { AppendLog($"[插件设置] {node.Name}: {ex.GetBaseException().Message}"); }
    }
    private void ReloadNodePlugins()
    {
        if (_execution.IsRunning || _execution.IsPreparing || IsTriggerDriven) { AppendLog("[插件] 模型加载或执行中不能重载，请先等待并停止执行。"); return; }
        try
        {
            foreach (var window in _pluginWindows.ToArray()) window.Close();
            _paramDialog?.Close();
            _execution.ReleaseIdlePipeline();
            InspectorPanel.Children.Clear();
            NodeFactory.ReloadPlugins(AppendLog);
            RefreshNodeTree();
            AppendLog($"[插件] 重载完成，{PluginCatalog.Default.Registrations.Count} 个插件节点；方案参数未改变。");
        }
        catch (Exception ex) { AppendLog("[插件] 重载失败：" + ex.GetBaseException().Message); }
    }
}
