using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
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

    private void BtnClearLog_Click(object sender, RoutedEventArgs e)
    {
        LogBox.Clear();
        _logLines = 0;
    }

    private void BtnClearRecords_Click(object sender, RoutedEventArgs e)
    {
        ResultGrid.Items.Clear();
        UpdateRecordCount();
    }

    internal void UpdateRecordCount()
    {
        if (RecordCountText != null)
        {
            RecordCountText.Text = $"{ResultGrid.Items.Count} 条";
        }
    }

    internal void UpdateImageMetaText()
    {
        if (ImageMetaText == null) return;
        if (DisplayedImageSize is { } size)
        {
            var zoomPct = (int)Math.Round(_imageScale.ScaleX * 100);
            ImageMetaText.Text = $"{size.W} × {size.H} px  ·  {zoomPct}%";
        }
        else
        {
            ImageMetaText.Text = "";
        }
    }

    private void Shell_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (EvidenceRow != null) EvidenceRow.MaxHeight = Math.Max(110, Math.Min(360, e.NewSize.Height - 450));
    }

    private void Workspace_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (WorkspaceGrid.ColumnDefinitions.Count != 5) return;
        var columns = WorkspaceGrid.ColumnDefinitions;
        var sideSpace = Math.Max(472, e.NewSize.Width - 388);
        columns[0].MaxWidth = Math.Max(216, Math.Min(420, sideSpace - 256));
        columns[4].MaxWidth = Math.Max(256, Math.Min(480, sideSpace - Math.Max(216, columns[0].ActualWidth)));
    }

    private sealed record NodeRowUi(TextBlock Subtitle, ContentControl Icon, Border StepBadge, TextBlock StepIndexText);

    private Grid CreateNodeRow(RecipeNode node)
    {
        var index = (_recipe?.Nodes.IndexOf(node) ?? 0) + 1;
        var row = new Grid
        {
            Margin = new Thickness(0, 2, 0, 2),
            Opacity = node.Enabled ? 1.0 : 0.56,
            Background = Brushes.Transparent
        };
        row.SetBinding(WidthProperty, new Binding("ActualWidth") { Source = NodeTree, Converter = new AvailableWidthConverter() });
        row.ColumnDefinitions.Add(new() { Width = new GridLength(28) });
        row.ColumnDefinitions.Add(new() { Width = new GridLength(22) });
        row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var stepText = new TextBlock
        {
            Text = index.ToString("D2"),
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI"),
            Foreground = (Brush)FindResource("SecondaryTextBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var stepBadge = new Border
        {
            Width = 22,
            Height = 20,
            CornerRadius = new CornerRadius(2),
            Background = (Brush)FindResource("SurfaceMutedBrush"),
            BorderBrush = (Brush)FindResource("BorderBrush"),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Child = stepText
        };
        row.Children.Add(stepBadge);

        var kind = NodeFactory.PluginDescriptor(node.Type)?.Icon ?? node.Type switch
        {
            "ImageSource" or "ImageLoad" or "VideoSource" => "Image",
            "CameraIo" or "SendData" or "ReceiveData" => "Connect",
            "SaveImage" => "Save",
            "Decision" => "Check",
            "RealtimeTracking" or "MultiObjectTracking" or "ByteTrack" => "Crosshair",
            "PositionCorrection" => "Crosshair",
            _ => "Region"
        };
        var icon = new ContentControl
        {
            Content = UiIcon.Create(kind, 15),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("MutedTextBrush"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        Grid.SetColumn(icon, 1);
        row.Children.Add(icon);

        var text = new StackPanel { Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(text, 2);
        var titlePrefix = node.Enabled ? "" : "[已停用] ";
        text.Children.Add(new TextBlock
        {
            Text = titlePrefix + node.Name,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = node.Name
        });
        var subtitle = new TextBlock
        {
            Text = TypeDisplay(node.Type),
            FontSize = 11,
            Foreground = (Brush)FindResource("MutedTextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 2, 0, 0)
        };
        text.Children.Add(subtitle);
        row.Children.Add(text);

        var settings = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Content = UiIcon.Create("Settings", 14),
            Width = 26,
            Height = 26,
            MinHeight = 26,
            Padding = new Thickness(4),
            ToolTip = "节点参数：" + node.Name,
            VerticalAlignment = VerticalAlignment.Center
        };
        System.Windows.Automation.AutomationProperties.SetName(settings, "节点参数：" + node.Name);
        settings.Click += (_, _) => OpenNodeDialog(node);
        Grid.SetColumn(settings, 3);
        row.Children.Add(settings);

        row.ContextMenu = BuildNodeContextMenu(node);
        row.Tag = new NodeRowUi(subtitle, icon, stepBadge, stepText);
        return row;
    }

    private ContextMenu BuildNodeContextMenu(RecipeNode node)
    {
        var menu = new ContextMenu();
        var edit = new MenuItem { Header = "编辑节点参数", Icon = UiIcon.Create("Settings", 14) };
        edit.Click += (_, _) => OpenNodeDialog(node);
        menu.Items.Add(edit);

        var runNode = new MenuItem { Header = "单步运行此节点", Icon = UiIcon.Create("Play", 14), IsEnabled = node.Enabled };
        runNode.Click += (_, _) =>
        {
            var treeItem = NodeTree.Items.OfType<TreeViewItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, node));
            if (treeItem != null) treeItem.IsSelected = true;
            RunSelectedNode_Click(this, new RoutedEventArgs());
        };
        menu.Items.Add(runNode);

        var toggle = new MenuItem
        {
            Header = node.Enabled ? "停用此节点" : "启用此节点",
            Icon = UiIcon.Create(node.Enabled ? "Close" : "Check", 14)
        };
        toggle.Click += (_, _) =>
        {
            node.Enabled = !node.Enabled;
            RefreshNodeTree();
            ApplyNodeEnabledHot(node);
        };
        menu.Items.Add(toggle);

        menu.Items.Add(new Separator());
        var up = new MenuItem { Header = "上移节点", Icon = UiIcon.Create("Up", 14) };
        up.Click += (_, _) => MoveNode(node, -1);
        var down = new MenuItem { Header = "下移节点", Icon = UiIcon.Create("Down", 14) };
        down.Click += (_, _) => MoveNode(node, 1);
        menu.Items.Add(up);
        menu.Items.Add(down);

        menu.Items.Add(new Separator());
        var del = new MenuItem
        {
            Header = "删除此节点",
            Icon = UiIcon.Create("Delete", 14),
            Foreground = (Brush)FindResource("NgBrush")
        };
        del.Click += async (_, _) =>
        {
            if (!EnsureUnlocked("删除节点")) return;
            if (await ConfirmStop("删除节点将停止当前服务。继续？"))
            {
                PushUndoSnapshot();
                _recipe?.Nodes.RemoveAll(n => n.Name == node.Name);
                RefreshNodeTree();
            }
        };
        menu.Items.Add(del);
        return menu;
    }

    private void RenderCompactNodeStatus()
    {
        if (NodeCountText != null)
        {
            var total = _recipe?.Nodes.Count ?? 0;
            NodeCountText.Text = total > 0 ? $"({total})" : "";
        }

        InspectorPanel.Children.Clear();
        if (_latestResult?.Error is { Length: > 0 } error)
        {
            InspectorPanel.Children.Add(new Border
            {
                Background = (Brush)FindResource("NgSoftBrush"),
                BorderBrush = (Brush)FindResource("NgBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock
                {
                    Text = error,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 11.5,
                    Foreground = (Brush)FindResource("NgBrush")
                }
            });
        }

        if (_recipe == null || _recipe.Nodes.Count == 0)
        {
            InspectorPanel.Children.Add(new TextBlock
            {
                Text = "暂无流程节点",
                Foreground = (Brush)FindResource("MutedTextBrush"),
                Margin = new Thickness(2, 12, 2, 0)
            });
            return;
        }

        foreach (var node in _recipe.Nodes.OrderByDescending(n =>
                     _latestResult?.NodeValues.ContainsKey(n.Name) == true ? NodeFactory.PluginDescriptor(n.Type)?.ResultPriority ?? 0 : 0))
        {
            var values = _latestResult?.NodeValues.GetValueOrDefault(node.Name);
            var state = !node.Enabled
                ? "停用"
                : !NodeFactory.IsRegistered(node.Type)
                    ? "ERROR"
                    : values?.GetValueOrDefault("decision", "未执行") ?? "未执行";
            var executionOnly = NodeFactory.PluginDescriptor(node.Type)?.ExecutionStatusOnly == true;
            var stateLabel = executionOnly && state == "OK" ? "已执行" : state;

            var (fgKey, bgKey, bdKey) = state switch
            {
                "OK" when executionOnly => ("AccentHoverBrush", "AccentSoftBrush", "AccentBorderBrush"),
                "OK" => ("OkBrush", "OkSoftBrush", "OkBorderBrush"),
                "NG" or "ERROR" => ("NgBrush", "NgSoftBrush", "NgBorderBrush"),
                _ => ("MutedTextBrush", "SurfaceMutedBrush", "BorderBrush")
            };
            var fgBrush = (Brush)FindResource(fgKey);
            var bgBrush = (Brush)FindResource(bgKey);
            var bdBrush = (Brush)FindResource(bdKey);

            var cardStack = new StackPanel();
            var header = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            header.Children.Add(new TextBlock
            {
                Text = node.Name,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = node.Name,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
                Margin = new Thickness(0, 0, 8, 0)
            });

            var statusPill = new Border
            {
                Background = bgBrush,
                BorderBrush = bdBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(6, 1, 6, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = stateLabel,
                    Foreground = fgBrush,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold
                }
            };
            Grid.SetColumn(statusPill, 1);
            header.Children.Add(statusPill);
            cardStack.Children.Add(header);

            var summary = !NodeFactory.IsRegistered(node.Type)
                ? "插件缺失，请安装对应插件后重载。"
                : values == null
                    ? TypeDisplay(node.Type)
                    : SummarizeNodeValues(values);
            cardStack.Children.Add(new TextBlock
            {
                Text = summary.Length > 180 ? summary[..180] + "..." : summary,
                ToolTip = values == null ? summary : BuildNodeStatusLine(values),
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("MutedTextBrush"),
                FontSize = 11.5
            });

            if (values != null && NodeFactory.PluginDescriptor(node.Type)?.CreateResultView is { } resultView)
            {
                try
                {
                    if (resultView(values) is { } view)
                    {
                        view.Margin = new Thickness(0, 6, 0, 0);
                        cardStack.Children.Add(view);
                    }
                }
                catch (Exception ex)
                {
                    cardStack.Children.Add(new TextBlock
                    {
                        Text = "插件结果显示失败：" + ex.GetBaseException().Message,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = (Brush)FindResource("NgBrush"),
                        Margin = new Thickness(0, 4, 0, 0)
                    });
                }
            }

            var itemBorder = new Border
            {
                Background = (Brush)FindResource("PanelBrush"),
                BorderBrush = (Brush)FindResource("BorderSubtleBrush"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(2, 7, 2, 8),
                Cursor = _thumbImages.ContainsKey(node.Name) ? Cursors.Hand : Cursors.Arrow,
                Child = cardStack
            };
            var capturedName = node.Name;
            itemBorder.MouseLeftButtonUp += (_, _) =>
            {
                if (_thumbImages.ContainsKey(capturedName)) ShowNodeImage(capturedName);
            };
            InspectorPanel.Children.Add(itemBorder);

            var treeItem = NodeTree.Items.OfType<TreeViewItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, node));
            if (treeItem?.Header is Grid { Tag: NodeRowUi parts })
            {
                var elapsed = values?.GetValueOrDefault("elapsed_ms");
                parts.Subtitle.Text = TypeDisplay(node.Type)
                    + (state == "未执行" ? "" : " · " + stateLabel)
                    + (elapsed == null ? "" : " · " + elapsed + " ms");
                parts.Subtitle.ToolTip = parts.Subtitle.Text;
                parts.Icon.Foreground = state is "NG" or "ERROR" ? fgBrush : (Brush)FindResource("MutedTextBrush");
                parts.StepBadge.Background = bgBrush;
                parts.StepBadge.BorderBrush = bdBrush;
                parts.StepIndexText.Foreground = state == "未执行" ? (Brush)FindResource("SecondaryTextBrush") : fgBrush;
            }
        }

        if (CheckCropRoiMismatch())
        {
            InspectorPanel.Children.Add(new Border
            {
                Background = (Brush)FindResource("WarnSoftBrush"),
                BorderBrush = (Brush)FindResource("WarnBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 8, 0, 0),
                Child = new TextBlock
                {
                    Text = "切图目录中的样本与当前节点 ROI 不一致，请核对训练数据。",
                    Foreground = (Brush)FindResource("WarnBrush"),
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }
    }

    private static string SummarizeNodeValues(Dictionary<string, string> values)
    {
        if (values.TryGetValue("error", out var error)) return error;
        if (values.TryGetValue("readiness_summary", out var readiness)) return readiness;
        if (values.TryGetValue("detection_summary", out var detection)) return detection;
        if (values.TryGetValue("match_summary", out var match)) return match;
        var parts = new List<string>();
        if (values.TryGetValue("out_w", out var w) && values.TryGetValue("out_h", out var h)) parts.Add($"{w}×{h}");
        if (values.TryGetValue("det_all", out var detected)) parts.Add("检出 " + detected);
        else if (values.TryGetValue("count", out var count)) parts.Add("目标 " + count);
        if (values.TryGetValue("frame_index", out var frame)) parts.Add("帧 " + frame);
        if (values.TryGetValue("track_count", out var tracks)) parts.Add("跟踪 " + tracks);
        if (values.TryGetValue("score", out var score)) parts.Add("分数 " + score);
        if (values.TryGetValue("elapsed_ms", out var elapsed)) parts.Add(elapsed + " ms");
        if (values.TryGetValue("decision_reason", out var reason)) parts.Add(reason);
        return parts.Count == 0 ? "已执行" : string.Join(" · ", parts);
    }
}
