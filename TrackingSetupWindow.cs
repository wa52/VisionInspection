using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using VisionInspection.Detection;
using VisionInspection.Detection.Tracking;
using VisionInspection.Models;

namespace VisionInspection;

public sealed class TrackingSetupWindow : Window
{
    private readonly RecipeNode _node;
    private readonly Action _changed;
    private readonly StackPanel _parameters = new() { Margin = new Thickness(12, 10, 12, 14) };
    private readonly TextBlock _status = new() { Text = "已停止 · 等待启动连续监测", FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
    private readonly Border _stateBadge = new()
    {
        CornerRadius = new CornerRadius(2),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(8, 2, 8, 2),
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock _stateBadgeText = new() { Text = "已停止", FontSize = 11, FontWeight = FontWeights.SemiBold };
    private readonly TrackingImageCanvas _canvas = new();
    private readonly Func<bool> _canEdit;
    private readonly StackPanel _tools = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    public string NodeName => _node.Name;

    private static Brush ResBrush(string key, Brush fallback) =>
        Application.Current?.TryFindResource(key) as Brush ?? fallback;

    public TrackingSetupWindow(RecipeNode node, BitmapSource? image, Action changed, Func<bool>? canEdit = null)
    {
        _node = node;
        _changed = changed;
        _canEdit = canEdit ?? (() => true);
        Title = $"实时监测与跟踪 — {node.Name}";
        Width = 1120;
        Height = 720;
        MinWidth = 820;
        MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ResBrush("BgBrush", Brushes.WhiteSmoke);
        Foreground = ResBrush("TextBrush", Brushes.Black);

        var shell = new Grid();
        shell.RowDefinitions.Add(new() { Height = GridLength.Auto });
        shell.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        shell.RowDefinitions.Add(new() { Height = GridLength.Auto });

        var header = new Border
        {
            Background = ResBrush("PanelBrush", Brushes.White),
            BorderBrush = ResBrush("BorderBrush", Brushes.LightGray),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 10, 16, 10)
        };
        var headerDock = new DockPanel();
        _stateBadge.Child = _stateBadgeText;
        DockPanel.SetDock(_stateBadge, Dock.Right);
        headerDock.Children.Add(_stateBadge);

        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock { Text = $"实时监测与穿线跟踪 · {node.Name}", FontSize = 14.5, FontWeight = FontWeights.SemiBold });
        titleStack.Children.Add(new TextBlock
        {
            Text = "设置目标检测模型、轨迹确认帧数以及监测有效区与穿线触发方向",
            FontSize = 11.5,
            Foreground = ResBrush("MutedTextBrush", Brushes.DimGray),
            Margin = new Thickness(0, 2, 0, 0)
        });
        headerDock.Children.Add(titleStack);
        header.Child = headerDock;
        shell.Children.Add(header);

        var body = new Grid { Margin = new Thickness(12, 10, 12, 10) };
        body.ColumnDefinitions.Add(new() { Width = new GridLength(312), MinWidth = 264 });
        body.ColumnDefinitions.Add(new() { Width = new GridLength(12) });
        body.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star), MinWidth = 360 });

        var leftCard = new Border
        {
            Background = ResBrush("PanelBrush", Brushes.White),
            BorderBrush = ResBrush("BorderBrush", Brushes.LightGray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3)
        };
        var leftDock = new DockPanel();
        var leftHeader = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush", Brushes.WhiteSmoke),
            BorderBrush = ResBrush("BorderBrush", Brushes.LightGray),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 7, 12, 7),
            Child = new TextBlock { Text = "跟踪与触发参数", FontWeight = FontWeights.SemiBold, FontSize = 12.5 }
        };
        DockPanel.SetDock(leftHeader, Dock.Top);
        leftDock.Children.Add(leftHeader);
        leftDock.Children.Add(new ScrollViewer
        {
            Content = _parameters,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        leftCard.Child = leftDock;
        body.Children.Add(leftCard);

        var rightCard = new Border
        {
            Background = ResBrush("PanelBrush", Brushes.White),
            BorderBrush = ResBrush("BorderBrush", Brushes.LightGray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3)
        };
        var previewDock = new DockPanel();
        var toolbarBorder = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush", Brushes.WhiteSmoke),
            BorderBrush = ResBrush("BorderBrush", Brushes.LightGray),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 6, 10, 6)
        };
        var toolbarDock = new DockPanel();
        var hintRight = new TextBlock
        {
            Text = "滚轮缩放 · 中键平移 · ESC 退出绘制",
            FontSize = 11,
            Foreground = ResBrush("MutedTextBrush", Brushes.DimGray),
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(hintRight, Dock.Right);
        toolbarDock.Children.Add(hintRight);

        _tools.Children.Add(LabeledTool("\uE003", "监测区域", "绘制监测区域", () => SelectMode("roi")));
        _tools.Children.Add(LabeledTool("\uE8A7", "触发线", "绘制触发线", () => SelectMode("line")));
        _tools.Children.Add(LabeledTool("\uE7C9", "查看", "退出绘制并查看图像", () => SelectMode("")));
        _tools.Children.Add(new Border
        {
            Width = 1,
            Height = 18,
            Background = ResBrush("BorderBrush", Brushes.LightGray),
            Margin = new Thickness(4, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        _tools.Children.Add(Tool("\uE740", "适配窗口", _canvas.Fit));
        _tools.Children.Add(LabeledTool("\uE8B7", "加载测试图", "浏览预览图像", LoadImage));
        toolbarDock.Children.Add(_tools);
        toolbarBorder.Child = toolbarDock;
        DockPanel.SetDock(toolbarBorder, Dock.Top);
        previewDock.Children.Add(toolbarBorder);
        previewDock.Children.Add(_canvas);
        rightCard.Child = previewDock;
        Grid.SetColumn(rightCard, 2);
        body.Children.Add(rightCard);

        Grid.SetRow(body, 1);
        shell.Children.Add(body);

        var footer = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush", Brushes.WhiteSmoke),
            BorderBrush = ResBrush("BorderBrush", Brushes.LightGray),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 7, 14, 7),
            Child = _status
        };
        _status.Foreground = ResBrush("SecondaryTextBrush", Brushes.DimGray);
        Grid.SetRow(footer, 2);
        shell.Children.Add(footer);

        Content = shell;

        BuildGroupedParameters();
        LoadGeometry();
        SelectMode("");
        SetRunning(!_canEdit());
        if (image != null) _canvas.Present(image);
        _canvas.GeometryChanged += (mode, geometry) =>
        {
            if (!_canEdit()) return;
            _node.Params[mode == "roi" ? "monitor_roi" : "trigger_line"] = JsonSerializer.Serialize(geometry);
            _changed();
            LoadGeometry();
            SelectMode("");
            _status.Text = mode == "roi" ? "监测有效区域已更新" : "穿线触发线已更新";
        };
        Activated += (_, _) => SetRunning(!_canEdit());
    }

    private void BuildGroupedParameters()
    {
        var defs = RealtimeTrackingNode.StaticParamDefs
            .Where(p => p.Kind != "hidden" && p.Key != "source")
            .ToList();

        string? currentGroup = null;
        for (var i = 0; i < defs.Count; i++)
        {
            var def = defs[i];
            var group = def.Key switch
            {
                "model_dir" or "confidence" or "classes" => "模型与检测过滤",
                "confirm_frames" or "lost_frames" or "interval_ms" => "轨迹确认与采样周期",
                _ => "穿线触发与缓冲保护"
            };
            if (group != currentGroup)
            {
                if (currentGroup != null)
                {
                    _parameters.Children.Add(new Border
                    {
                        Height = 1,
                        Background = ResBrush("BorderSubtleBrush", Brushes.Gainsboro),
                        Margin = new Thickness(0, 12, 0, 8)
                    });
                }
                _parameters.Children.Add(new TextBlock
                {
                    Text = group,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ResBrush("AccentHoverBrush", Brushes.RoyalBlue),
                    Margin = new Thickness(0, 0, 0, 2)
                });
                currentGroup = group;
            }
            AddParameter(def);
        }
    }

    private static string ToolGeometry(string glyph) => glyph switch
    {
        "\uE003" => "M4,4 H20 V20 H4 Z M2,2 H6 M2,2 V6 M18,22 H22 V18",
        "\uE8A7" => "M8,3 V21 M5,3 H11 M5,21 H11 M12,12 H22 M18,8 L22,12 L18,16",
        "\uE7C9" => "M5,3 L19,12.5 L12,13.8 L8.5,20.5 Z",
        "\uE740" => "M3,8 V3 H8 M16,3 H21 V8 M21,16 V21 H16 M8,21 H3 V16",
        "\uE7B3" => "M3,4 H21 V18 H3 Z M8,21 H16 M12,18 V21 M6,11 H10 L12,7 L15,14 L18,10",
        _ => "M3,6 H9 L11.5,8.5 H21 L19,20 H3 Z M3,9 H21"
    };

    internal static Button Tool(string glyph, string name, Action click)
    {
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(ToolGeometry(glyph)),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 15,
            Height = 15,
            Stretch = Stretch.Uniform,
            IsHitTestVisible = false
        };
        icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
            new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1) });

        var b = new Button
        {
            Content = icon,
            Width = 28,
            Height = 28,
            MinHeight = 28,
            Padding = new Thickness(5),
            Margin = new Thickness(0, 0, 5, 0),
            ToolTip = name
        };
        AutomationProperties.SetName(b, name);
        ToolTipService.SetInitialShowDelay(b, 1500);
        ToolTipService.SetBetweenShowDelay(b, 1500);
        b.Click += (_, _) => click();
        return b;
    }

    internal static Button LabeledTool(string glyph, string shortLabel, string tooltip, Action click)
    {
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(ToolGeometry(glyph)),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 14,
            Height = 14,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
            new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1) });

        var text = new TextBlock { Text = shortLabel, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        text.SetBinding(TextBlock.ForegroundProperty,
            new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1) });

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(icon);
        row.Children.Add(text);

        var b = new Button
        {
            Content = row,
            Height = 28,
            MinHeight = 28,
            Padding = new Thickness(9, 3, 9, 3),
            Margin = new Thickness(0, 0, 5, 0),
            ToolTip = tooltip
        };
        AutomationProperties.SetName(b, tooltip);
        ToolTipService.SetInitialShowDelay(b, 1500);
        ToolTipService.SetBetweenShowDelay(b, 1500);
        b.Click += (_, _) => click();
        return b;
    }

    private void SelectMode(string mode)
    {
        _canvas.DrawMode = mode;
        var index = mode == "roi" ? 0 : mode == "line" ? 1 : 2;
        var tools = _tools.Children.OfType<Button>().Take(3).ToArray();
        for (var i = 0; i < tools.Length; i++)
        {
            var active = i == index;
            tools[i].Background = ResBrush(active ? "AccentSoftBrush" : "PanelBrush", Brushes.White);
            tools[i].BorderBrush = ResBrush(active ? "AccentBrush" : "InputBorderBrush", Brushes.Gray);
            tools[i].Foreground = ResBrush(active ? "AccentHoverBrush" : "TextBrush", Brushes.Black);
            tools[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void AddParameter(ParamDef definition)
    {
        _parameters.Children.Add(new TextBlock
        {
            Text = definition.Label,
            FontSize = 12,
            Foreground = ResBrush("SecondaryTextBrush", Brushes.DarkSlateGray),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 7, 0, 4)
        });
        var value = _node.Params.GetValueOrDefault(definition.Key, definition.Default ?? "");
        if (definition.Kind == "choice")
        {
            var combo = new ComboBox { ItemsSource = definition.Choices, SelectedItem = value, MinHeight = 28 };
            combo.SelectionChanged += (_, _) => Change(definition.Key, combo.SelectedItem?.ToString() ?? "");
            _parameters.Children.Add(combo);
            return;
        }
        var input = new TextBox
        {
            Text = value,
            MinHeight = 28,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = string.IsNullOrEmpty(value) ? definition.Label : value
        };
        AutomationProperties.SetName(input, definition.Label);
        ToolTipService.SetInitialShowDelay(input, 1500);
        ToolTipService.SetBetweenShowDelay(input, 1500);
        input.LostKeyboardFocus += (_, _) => Change(definition.Key, input.Text.Trim());
        if (definition.Kind == "folder")
        {
            var row = new DockPanel();
            var browse = Tool("\uE8B7", "浏览模型目录", () =>
            {
                var picker = new OpenFolderDialog();
                if (picker.ShowDialog(this) == true) { input.Text = picker.FolderName; Change(definition.Key, input.Text); }
            });
            browse.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(browse, Dock.Right);
            row.Children.Add(browse);
            row.Children.Add(input);
            _parameters.Children.Add(row);
        }
        else
        {
            _parameters.Children.Add(input);
        }
    }

    private void Change(string key, string value)
    {
        if (!_canEdit()) return;
        _node.Params[key] = value;
        _changed();
        if (key == "direction") { _canvas.Reverse = value == "反向"; _canvas.InvalidateVisual(); }
    }

    private void LoadGeometry()
    {
        try
        {
            var options = TrackingOptions.Read(_node.Params);
            _canvas.Region = options.Region;
            _canvas.Line = options.Line;
            _canvas.Reverse = options.Reverse;
            _canvas.InvalidateVisual();
        }
        catch (ArgumentException ex) { _status.Text = ex.Message; }
        catch (JsonException ex) { _status.Text = "绘制数据无效：" + ex.Message; }
    }

    private void LoadImage()
    {
        var picker = new OpenFileDialog { Filter = "图像|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(picker.FileName);
            image.EndInit();
            image.Freeze();
            _canvas.Present(image);
            _canvas.Fit();
            _status.Text = $"已载入测试图：{System.IO.Path.GetFileName(picker.FileName)} ({image.PixelWidth}×{image.PixelHeight})";
        }
        catch (Exception ex) { _status.Text = "图像读取失败：" + ex.Message; }
    }

    public void SetRunning(bool running)
    {
        _parameters.IsEnabled = !running;
        _canvas.Editable = !running;
        foreach (var b in _tools.Children.OfType<Button>().Where((_, i) => i != 3)) b.IsEnabled = !running;
        if (running) _canvas.DrawMode = "";
        _status.Text = running ? "实时监测运行中 · 参数与几何区域已锁定" : "已停止 · 可编辑参数或绘制监测区域与触发线";
        _stateBadgeText.Text = running ? "监测运行中" : "已停止";
        _stateBadge.Background = ResBrush(running ? "OkSoftBrush" : "SurfaceMutedBrush", Brushes.WhiteSmoke);
        _stateBadge.BorderBrush = ResBrush(running ? "OkBorderBrush" : "BorderBrush", Brushes.LightGray);
        _stateBadgeText.Foreground = ResBrush(running ? "OkBrush" : "MutedTextBrush", Brushes.DimGray);
    }

    public void Present(BitmapSource image, string tracksJson)
    {
        var tracks = JsonSerializer.Deserialize<TrackedObject[]>(tracksJson) ?? [];
        _canvas.Present(image, tracks);
        _stateBadgeText.Text = "监测运行中";
        _stateBadge.Background = ResBrush("OkSoftBrush", Brushes.Honeydew);
        _stateBadge.BorderBrush = ResBrush("OkBorderBrush", Brushes.MediumSeaGreen);
        _stateBadgeText.Foreground = ResBrush("OkBrush", Brushes.ForestGreen);
        _status.Text = $"监测运行中  ·  当前目标 {tracks.Length}  ·  已触发提交 {tracks.Count(t => t.Submitted)}  ·  待提交 {tracks.Count(t => t.Pending)}";
    }
}
