using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    private readonly StackPanel _parameters = new() { Margin = new Thickness(16) };
    private readonly TextBlock _status = new() { Text = "待启动", Margin = new Thickness(12, 8, 12, 8), TextWrapping = TextWrapping.Wrap };
    private readonly TrackingImageCanvas _canvas = new();
    private readonly Func<bool> _canEdit;
    private readonly StackPanel _tools = new() { Orientation = Orientation.Horizontal };
    public string NodeName => _node.Name;

    public TrackingSetupWindow(RecipeNode node, BitmapSource? image, Action changed, Func<bool>? canEdit = null)
    {
        _node = node; _changed = changed; _canEdit = canEdit ?? (() => true);
        Title = "实时监测与跟踪"; Width = 1100; Height = 720; MinWidth = 780; MinHeight = 520;
        Background = Brushes.White; Foreground = new SolidColorBrush(Color.FromRgb(32, 38, 46));
        var root = new Grid();
        root.ColumnDefinitions.Add(new() { Width = new GridLength(300), MinWidth = 260 });
        root.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star), MinWidth = 340 });
        var scroll = new ScrollViewer { Content = _parameters, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(scroll);
        var preview = new DockPanel { Margin = new Thickness(0, 12, 12, 12) };
        Grid.SetColumn(preview, 1); root.Children.Add(preview);
        var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(toolbar, Dock.Top); preview.Children.Add(toolbar);
        toolbar.Children.Add(_tools);
        var roi = Tool("\uE003", "绘制监测区域", () => SelectMode("roi"));
        var line = Tool("\uE8A7", "绘制触发线", () => SelectMode("line"));
        _tools.Children.Add(roi); _tools.Children.Add(line);
        _tools.Children.Add(Tool("\uE7C9", "退出绘制并查看图像", () => SelectMode("")));
        _tools.Children.Add(Tool("\uE740", "适配窗口", _canvas.Fit));
        _tools.Children.Add(Tool("\uE8B7", "浏览预览图像", LoadImage));
        DockPanel.SetDock(_status, Dock.Bottom); preview.Children.Add(_status);
        preview.Children.Add(_canvas);
        Content = root;
        foreach (var definition in RealtimeTrackingNode.StaticParamDefs.Where(p => p.Kind != "hidden" && p.Key != "source")) AddParameter(definition);
        LoadGeometry();
        if (image != null) _canvas.Present(image);
        _canvas.GeometryChanged += (mode, geometry) =>
        {
            if (!_canEdit()) return;
            _node.Params[mode == "roi" ? "monitor_roi" : "trigger_line"] = JsonSerializer.Serialize(geometry);
            _changed(); LoadGeometry(); SelectMode("");
        };
        Activated += (_, _) => SetRunning(!_canEdit());
    }
    internal static Button Tool(string glyph, string name, Action click)
    {
        var geometry = glyph switch
        {
            "\uE003" => "M3,3 H21 V21 H3 Z M1,1 H6 M1,1 V6 M18,23 H23 V18",
            "\uE8A7" => "M8,3 V21 M5,3 H11 M5,21 H11 M12,12 H22 M18,8 L22,12 L18,16",
            "\uE7C9" => "M4,2 L20,13 L12,14 L8,22 Z",
            "\uE740" => "M3,9 V3 H9 M15,3 H21 V9 M21,15 V21 H15 M9,21 H3 V15 M8,8 H16 V16 H8 Z",
            "\uE7B3" => "M3,4 H21 V18 H3 Z M8,22 H16 M12,18 V22 M6,11 H10 L12,7 L15,14 L18,10",
            _ => "M2,6 H10 L12,9 H22 L19,21 H2 Z M2,9 H22"
        };
        var icon = new System.Windows.Shapes.Path { Data = Geometry.Parse(geometry), Stroke = Brushes.DimGray,
            StrokeThickness = 1.7, Width = 21, Height = 21, Stretch = Stretch.Uniform };
        var b = new Button { Content = icon,
            Width = 36, Height = 34, Margin = new Thickness(0, 0, 6, 0), ToolTip = name };
        AutomationProperties.SetName(b, name);
        ToolTipService.SetInitialShowDelay(b, 1500); ToolTipService.SetBetweenShowDelay(b, 1500);
        b.Click += (_, _) => click();
        return b;
    }
    private void SelectMode(string mode)
    {
        _canvas.DrawMode = mode;
        var index = mode == "roi" ? 0 : mode == "line" ? 1 : 2;
        var tools = _tools.Children.OfType<Button>().Take(3).ToArray();
        for (var i = 0; i < tools.Length; i++) tools[i].Background = i == index
            ? new SolidColorBrush(Color.FromRgb(219, 234, 254)) : new SolidColorBrush(Color.FromRgb(241, 245, 249));
    }
    private void AddParameter(ParamDef definition)
    {
        _parameters.Children.Add(new TextBlock { Text = definition.Label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 4) });
        var value = _node.Params.GetValueOrDefault(definition.Key, definition.Default ?? "");
        if (definition.Kind == "choice")
        {
            var combo = new ComboBox { ItemsSource = definition.Choices, SelectedItem = value, MinHeight = 30 };
            combo.SelectionChanged += (_, _) => Change(definition.Key, combo.SelectedItem?.ToString() ?? "");
            _parameters.Children.Add(combo); return;
        }
        var input = new TextBox { Text = value, MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, ToolTip = value };
        AutomationProperties.SetName(input, definition.Label);
        ToolTipService.SetInitialShowDelay(input, 1500); ToolTipService.SetBetweenShowDelay(input, 1500);
        input.LostKeyboardFocus += (_, _) => Change(definition.Key, input.Text.Trim());
        if (definition.Kind == "folder")
        {
            var row = new DockPanel();
            var browse = Tool("\uE8B7", "浏览模型目录", () =>
            {
                var picker = new OpenFolderDialog();
                if (picker.ShowDialog(this) == true) { input.Text = picker.FolderName; Change(definition.Key, input.Text); }
            });
            DockPanel.SetDock(browse, Dock.Right); row.Children.Add(browse); row.Children.Add(input); _parameters.Children.Add(row);
        }
        else _parameters.Children.Add(input);
    }
    private void Change(string key, string value)
    {
        if (!_canEdit()) return;
        _node.Params[key] = value; _changed();
        if (key == "direction") { _canvas.Reverse = value == "反向"; _canvas.InvalidateVisual(); }
    }
    private void LoadGeometry()
    {
        try
        {
            var options = TrackingOptions.Read(_node.Params);
            _canvas.Region = options.Region; _canvas.Line = options.Line; _canvas.Reverse = options.Reverse;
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
            var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(picker.FileName); image.EndInit(); image.Freeze();
            _canvas.Present(image); _canvas.Fit();
        }
        catch (Exception ex) { _status.Text = "图像读取失败：" + ex.Message; }
    }
    public void SetRunning(bool running)
    {
        _parameters.IsEnabled = !running; _canvas.Editable = !running;
        foreach (var b in _tools.Children.OfType<Button>().Where((_, i) => i != 3)) b.IsEnabled = !running;
        if (running) _canvas.DrawMode = "";
        _status.Text = running ? "监测中" : "已停止";
    }
    public void Present(BitmapSource image, string tracksJson)
    {
        var tracks = JsonSerializer.Deserialize<TrackedObject[]>(tracksJson) ?? [];
        _canvas.Present(image, tracks);
        _status.Text = $"监测中 · 目标 {tracks.Length} · 已提交 {tracks.Count(t => t.Submitted)} · 待提交 {tracks.Count(t => t.Pending)}";
    }
}
