using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using VisionInspection.Models;
using VisionInspection.Detection;

namespace VisionInspection;

public partial class MainWindow
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _pendingUiLogs = new();

    private void FlushUiLogs()
    {
        var lines = new List<string>();
        while (lines.Count < 1000 && _pendingUiLogs.TryDequeue(out var line)) lines.Add(line);
        if (lines.Count == 0) return;
        _logLines += lines.Count - 1;
        AppendLogOnUiThread(string.Join(Environment.NewLine, lines));
    }

    private void Shell_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (EvidenceRow != null) EvidenceRow.MaxHeight = Math.Max(110, Math.Min(360, e.NewSize.Height - 460));
    }
    private void Workspace_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (WorkspaceGrid.ColumnDefinitions.Count != 5) return;
        var columns = WorkspaceGrid.ColumnDefinitions;
        var sideSpace = Math.Max(460, e.NewSize.Width - 392);
        columns[0].MaxWidth = Math.Max(210, Math.Min(420, sideSpace - 250));
        columns[4].MaxWidth = Math.Max(250, Math.Min(480, sideSpace - Math.Max(210, columns[0].ActualWidth)));
    }
    private sealed record NodeRowUi(TextBlock Subtitle, ContentControl Icon);

    private Grid CreateNodeRow(RecipeNode node)
    {
        var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        row.SetBinding(WidthProperty, new Binding("ActualWidth") { Source = NodeTree, Converter = new AvailableWidthConverter() });
        row.ColumnDefinitions.Add(new() { Width = new GridLength(28) });
        row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var kind = node.Type switch
        {
            "ImageSource" or "ImageLoad" or "VideoSource" => "Image", "CameraIo" => "Connect", "SaveImage" => "Save",
            "Decision" => "Check", "RealtimeTracking" => "Camera", _ => "Region"
        };
        var icon = new ContentControl { Content = UiIcon.Create(kind, 17), VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("MutedTextBrush"), HorizontalAlignment = HorizontalAlignment.Left };
        row.Children.Add(icon);
        var text = new StackPanel { Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(text, 1);
        text.Children.Add(new TextBlock { Text = node.Name, FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = node.Name });
        var subtitle = new TextBlock { Text = TypeDisplay(node.Type), FontSize = 11,
            Foreground = (Brush)FindResource("MutedTextBrush"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) };
        text.Children.Add(subtitle); row.Children.Add(text);
        var settings = new Button { Content = UiIcon.Create("Settings", 16), Width = 30, Height = 30, MinHeight = 30,
            Padding = new Thickness(6), ToolTip = "节点参数：" + node.Name, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(settings, "节点参数：" + node.Name);
        settings.Click += (_, _) => OpenNodeDialog(node);
        Grid.SetColumn(settings, 2); row.Children.Add(settings);
        row.Tag = new NodeRowUi(subtitle, icon);
        return row;
    }

    private void RenderCompactNodeStatus()
    {
        InspectorPanel.Children.Clear();
        if (_latestResult?.Error is { Length: > 0 } error)
            InspectorPanel.Children.Add(new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("NgBrush"), Margin = new Thickness(0, 0, 0, 12) });
        if (_recipe == null || _recipe.Nodes.Count == 0)
        {
            InspectorPanel.Children.Add(new TextBlock { Text = "暂无节点结果", Foreground = (Brush)FindResource("MutedTextBrush") });
            return;
        }
        foreach (var node in _recipe.Nodes.OrderByDescending(n => _latestResult?.NodeValues.ContainsKey(n.Name) == true ? NodeFactory.PluginDescriptor(n.Type)?.ResultPriority ?? 0 : 0))
        {
            var values = _latestResult?.NodeValues.GetValueOrDefault(node.Name);
            var state = !node.Enabled ? "停用" : !NodeFactory.IsRegistered(node.Type) ? "ERROR" : values?.GetValueOrDefault("decision", "未执行") ?? "未执行";
            var stateLabel = NodeFactory.PluginDescriptor(node.Type)?.ExecutionStatusOnly == true && state == "OK" ? "已执行" : state;
            var brush = (Brush)FindResource(state == "OK" ? "OkBrush" : state is "NG" or "ERROR" ? "NgBrush" : "MutedTextBrush");
            var header = new Grid { Margin = new Thickness(0, 6, 0, 4) };
            header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            header.Children.Add(new TextBlock { Text = node.Name, TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = node.Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 0) });
            var status = new TextBlock { Text = stateLabel, Foreground = brush, FontSize = 11, FontWeight = FontWeights.SemiBold };
            Grid.SetColumn(status, 1); header.Children.Add(status);
            InspectorPanel.Children.Add(header);
            var summary = !NodeFactory.IsRegistered(node.Type) ? "插件缺失，请安装对应插件后重载。" : values == null ? TypeDisplay(node.Type) : SummarizeNodeValues(values);
            InspectorPanel.Children.Add(new TextBlock { Text = summary.Length > 180 ? summary[..180] + "..." : summary,
                ToolTip = values == null ? summary : BuildNodeStatusLine(values), TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("MutedTextBrush"),
                FontSize = 11, Margin = new Thickness(0, 0, 0, 10) });
            if (values != null && NodeFactory.PluginDescriptor(node.Type)?.CreateResultView is { } resultView)
            {
                try { if (resultView(values) is { } view) InspectorPanel.Children.Add(view); }
                catch (Exception ex) { InspectorPanel.Children.Add(new TextBlock { Text = "插件结果显示失败：" + ex.GetBaseException().Message, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick }); }
            }
            InspectorPanel.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("BorderBrush") });
            var treeItem = NodeTree.Items.OfType<TreeViewItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, node));
            if (treeItem?.Header is Grid { Tag: NodeRowUi parts })
            {
                var elapsed = values?.GetValueOrDefault("elapsed_ms");
                parts.Subtitle.Text = TypeDisplay(node.Type) + (state == "未执行" ? "" : " · " + stateLabel)
                    + (elapsed == null ? "" : " · " + elapsed + " ms");
                parts.Subtitle.ToolTip = parts.Subtitle.Text;
                parts.Icon.Foreground = state is "NG" or "ERROR" ? brush : (Brush)FindResource("MutedTextBrush");
            }
        }
        if (CheckCropRoiMismatch()) InspectorPanel.Children.Add(new TextBlock { Text = "切图与当前 ROI 不一致，请检查训练数据。",
            Foreground = (Brush)FindResource("NgBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
    }

    private static string SummarizeNodeValues(Dictionary<string, string> values)
    {
        if (values.TryGetValue("error", out var error)) return error;
        if (values.TryGetValue("readiness_summary", out var readiness)) return readiness;
        if (values.TryGetValue("detection_summary", out var detection)) return detection;
        if (values.TryGetValue("match_summary", out var match)) return match;
        var parts = new List<string>();
        if (values.TryGetValue("out_w", out var w) && values.TryGetValue("out_h", out var h)) parts.Add($"图像 {w} × {h}");
        if (values.TryGetValue("det_all", out var detected)) parts.Add("检出 " + detected);
        else if (values.TryGetValue("count", out var count)) parts.Add("目标 " + count);
        if (values.TryGetValue("frame_index", out var frame)) parts.Add("帧 " + frame);
        if (values.TryGetValue("track_count", out var tracks)) parts.Add("跟踪 " + tracks);
        if (values.TryGetValue("score", out var score)) parts.Add("分数 " + score);
        if (values.TryGetValue("elapsed_ms", out var elapsed)) parts.Add("耗时 " + elapsed + " ms");
        if (values.TryGetValue("decision_reason", out var reason)) parts.Add(reason);
        return parts.Count == 0 ? "已执行" : string.Join("  ·  ", parts);
    }
}
