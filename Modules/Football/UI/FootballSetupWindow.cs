using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using VisionInspection.Detection.Football;
using VisionInspection.Models;

namespace VisionInspection;

public sealed class FootballSetupWindow : Window
{
    private readonly RecipeNode _node;
    private readonly Action<string, string> _changed;
    private readonly FootballCalibrationCanvas _canvas = new();
    private readonly FootballCalibrationCanvas _participantCanvas = new();
    private readonly TextBlock _participantStatus = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
    private readonly Border _keeperA = CreateSwatch();
    private readonly Border _keeperB = CreateSwatch();
    private readonly Border _referee = CreateSwatch();
    private readonly TextBlock _status = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
    private readonly Border _aSwatch = CreateSwatch();
    private readonly Border _bSwatch = CreateSwatch();
    private readonly ObservableCollection<MatchEvent> _events;
    private readonly DataGrid _grid;

    private static Brush ResBrush(string key, Brush fallback) =>
        Application.Current?.TryFindResource(key) as Brush ?? fallback;

    private static Border CreateSwatch() => new()
    {
        Width = 24,
        Height = 20,
        Margin = new Thickness(6, 0, 4, 0),
        CornerRadius = new CornerRadius(2),
        BorderBrush = ResBrush("BorderStrongBrush", Brushes.SlateGray),
        BorderThickness = new Thickness(1),
        VerticalAlignment = VerticalAlignment.Center
    };

    private static Border ToolbarSep() => new()
    {
        Width = 1,
        Height = 18,
        Background = ResBrush("BorderBrush", Brushes.LightGray),
        Margin = new Thickness(6, 0, 6, 0),
        VerticalAlignment = VerticalAlignment.Center
    };

    public FootballSetupWindow(RecipeNode node, BitmapSource? image, Action<string, string> changed)
    {
        _node = node;
        _changed = changed;
        Title = $"足球分析配置 — {node.Name}";
        Width = 1120;
        Height = 740;
        MinWidth = 820;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ResBrush("BgBrush", Brushes.WhiteSmoke);
        Foreground = ResBrush("TextBrush", Brushes.Black);

        var shell = new DockPanel();
        var headerBar = new Border
        {
            Background = ResBrush("PanelBrush", Brushes.White),
            BorderBrush = ResBrush("BorderBrush", Brushes.LightGray),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 10, 16, 10)
        };
        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock { Text = $"足球分析与场地标定 · {node.Name}", FontSize = 14.5, FontWeight = FontWeights.SemiBold });
        titleStack.Children.Add(new TextBlock
        {
            Text = "配置四点透视球场标定、主客队与门将/裁判球衣取色样本，以及比赛候选事件人工复核",
            FontSize = 11.5,
            Foreground = ResBrush("MutedTextBrush", Brushes.DimGray),
            Margin = new Thickness(0, 2, 0, 0)
        });
        headerBar.Child = titleStack;
        DockPanel.SetDock(headerBar, Dock.Top);
        shell.Children.Add(headerBar);

        var tabsCard = new Border
        {
            Background = ResBrush("PanelBrush", Brushes.White),
            BorderBrush = ResBrush("BorderBrush", Brushes.LightGray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Margin = new Thickness(12, 10, 12, 12)
        };
        var tabs = new TabControl();
        tabsCard.Child = tabs;
        shell.Children.Add(tabsCard);
        Content = shell;

        var calibration = new DockPanel();
        var toolsBar = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush", Brushes.WhiteSmoke),
            BorderBrush = ResBrush("BorderBrush", Brushes.LightGray),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 6, 10, 6)
        };
        var tools = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        toolsBar.Child = tools;
        DockPanel.SetDock(toolsBar, Dock.Top);
        calibration.Children.Add(toolsBar);

        tools.Children.Add(LabeledTool("Region", "四点标定", "重新标定四角：左上、右上、右下、左下", () =>
        {
            _canvas.Points.Clear(); Apply("calibration_json", ""); _canvas.Mode = "field"; _canvas.InvalidateVisual(); Status();
        }));
        tools.Children.Add(Tool("Undo", "撤回最后一个标定点", () =>
        {
            if (_canvas.Points.Count == 0) return;
            _canvas.Points.RemoveAt(_canvas.Points.Count - 1); Apply("calibration_json", ""); _canvas.Mode = "field"; _canvas.InvalidateVisual(); Status();
        }));
        tools.Children.Add(Tool("Fit", "适配图像", _canvas.Fit));
        tools.Children.Add(Tool("Image", "浏览预览图像", () => Guard(() =>
        {
            var picker = new OpenFileDialog { Filter = "图像|*.png;*.jpg;*.jpeg;*.bmp;*.tif" };
            if (picker.ShowDialog(this) != true) return;
            var bitmap = new BitmapImage(); bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(picker.FileName); bitmap.EndInit(); bitmap.Freeze();
            _canvas.Image = bitmap; _canvas.Fit();
            _participantCanvas.Image = bitmap; _participantCanvas.Fit();
        })));
        tools.Children.Add(Tool("Open", "浏览导入球场标定JSON", ImportCalibration));
        tools.Children.Add(Tool("Save", "保存球场标定JSON", ExportCalibration));
        tools.Children.Add(ToolbarSep());
        tools.Children.Add(new TextBlock { Text = "A队球衣", FontSize = 12, Foreground = ResBrush("SecondaryTextBrush", Brushes.Black), VerticalAlignment = VerticalAlignment.Center });
        tools.Children.Add(_aSwatch);
        tools.Children.Add(Tool("Crosshair", "在球衣上点击取A队颜色", () => { _canvas.Mode = "A"; _status.Text = "取色模式：请在画面中点击 A 队球员球衣区域"; }));
        tools.Children.Add(new TextBlock { Text = "B队球衣", FontSize = 12, Foreground = ResBrush("SecondaryTextBrush", Brushes.Black), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
        tools.Children.Add(_bSwatch);
        tools.Children.Add(Tool("Crosshair", "在球衣上点击取B队颜色", () => { _canvas.Mode = "B"; _status.Text = "取色模式：请在画面中点击 B 队球员球衣区域"; }));
        tools.Children.Add(ToolbarSep());
        tools.Children.Add(LabeledTool("Check", "确认队色", "确认当前两队球衣颜色，用于球权和进攻规则统计", () =>
        {
            if (_node.Params.GetValueOrDefault("team_a_color", "#E02030") == _node.Params.GetValueOrDefault("team_b_color", "#F0F0F0"))
            { MessageBox.Show(this, "两队颜色不能相同，请重新取色", "球队颜色", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            Apply("team_colors_confirmed", "true"); Status();
        }));

        _status.Foreground = ResBrush("SecondaryTextBrush", Brushes.DimGray);
        var statusBar = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush", Brushes.WhiteSmoke),
            BorderBrush = ResBrush("BorderBrush", Brushes.LightGray),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 7, 12, 7),
            Child = _status
        };
        DockPanel.SetDock(statusBar, Dock.Bottom);
        calibration.Children.Add(statusBar);
        calibration.Children.Add(_canvas);
        tabs.Items.Add(new TabItem { Header = "球场标定与球队", Content = calibration });

        _canvas.Image = image;
        _participantCanvas.Image = image;
        if (!string.IsNullOrWhiteSpace(node.Params.GetValueOrDefault("calibration_json"))) Guard(() =>
        {
            var saved = JsonSerializer.Deserialize<FieldCalibration>(node.Params["calibration_json"])!;
            _canvas.Points.AddRange(saved.Points);
        });
        _canvas.Picked += (mode, point) => Guard(() =>
        {
            if (mode == "field")
            {
                if (_canvas.Points.Count == 4) Apply("calibration_json", JsonSerializer.Serialize(CurrentCalibration()));
            }
            else if (_canvas.Image != null)
            {
                var converted = new FormatConvertedBitmap(_canvas.Image, PixelFormats.Bgra32, null, 0);
                var x = Math.Clamp((int)(point.X * converted.PixelWidth), 0, converted.PixelWidth - 1);
                var y = Math.Clamp((int)(point.Y * converted.PixelHeight), 0, converted.PixelHeight - 1);
                Apply(mode == "A" ? "team_a_color" : "team_b_color", SampleColor(converted, x, y));
                Apply("team_colors_confirmed", "false");
                _canvas.Mode = "";
            }
            Status();
        });

        var participants = new DockPanel();
        var partBar = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush", Brushes.WhiteSmoke),
            BorderBrush = ResBrush("BorderBrush", Brushes.LightGray),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 6, 10, 6)
        };
        var participantTools = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        partBar.Child = participantTools;
        DockPanel.SetDock(partBar, Dock.Top);
        participants.Children.Add(partBar);

        participantTools.Children.Add(LabeledTool("Region", "筛选边界", "绘制球场筛选区域四角：按边界顺序点击，仅筛选人员，不作米制标定", () =>
        {
            _participantCanvas.Points.Clear(); Apply("pitch_roi_json", ""); _participantCanvas.Mode = "field"; _participantCanvas.InvalidateVisual(); ParticipantStatus();
        }));
        participantTools.Children.Add(Tool("Undo", "撤回最后一个球场筛选点", () =>
        {
            if (_participantCanvas.Points.Count == 0) return;
            _participantCanvas.Points.RemoveAt(_participantCanvas.Points.Count - 1);
            Apply("pitch_roi_json", ""); _participantCanvas.Mode = "field"; _participantCanvas.InvalidateVisual(); ParticipantStatus();
        }));
        participantTools.Children.Add(Tool("Clear", "清除球场筛选区域", () =>
        {
            _participantCanvas.Points.Clear(); _participantCanvas.Mode = ""; Apply("pitch_roi_json", ""); _participantCanvas.InvalidateVisual(); ParticipantStatus();
        }));
        participantTools.Children.Add(Tool("Fit", "适配人员筛选图像", _participantCanvas.Fit));
        participantTools.Children.Add(ToolbarSep());

        participantTools.Children.Add(new TextBlock { Text = "A门将", FontSize = 12, Foreground = ResBrush("SecondaryTextBrush", Brushes.Black), VerticalAlignment = VerticalAlignment.Center });
        participantTools.Children.Add(_keeperA);
        participantTools.Children.Add(Tool("Crosshair", "点击A队门将球衣取色", () => _participantCanvas.Mode = "keeper_a_color"));
        participantTools.Children.Add(Tool("Close", "清除A队门将颜色样本", () => { Apply("keeper_a_color", ""); ParticipantStatus(); }));

        participantTools.Children.Add(new TextBlock { Text = "B门将", FontSize = 12, Foreground = ResBrush("SecondaryTextBrush", Brushes.Black), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
        participantTools.Children.Add(_keeperB);
        participantTools.Children.Add(Tool("Crosshair", "点击B队门将球衣取色", () => _participantCanvas.Mode = "keeper_b_color"));
        participantTools.Children.Add(Tool("Close", "清除B队门将颜色样本", () => { Apply("keeper_b_color", ""); ParticipantStatus(); }));

        participantTools.Children.Add(new TextBlock { Text = "裁判", FontSize = 12, Foreground = ResBrush("SecondaryTextBrush", Brushes.Black), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
        participantTools.Children.Add(_referee);
        participantTools.Children.Add(Tool("Crosshair", "点击裁判球衣取色；与两队冲突的人员不强行归队", () => _participantCanvas.Mode = "referee_color"));
        participantTools.Children.Add(Tool("Close", "清除裁判颜色样本", () => { Apply("referee_color", ""); ParticipantStatus(); }));

        _participantStatus.Foreground = ResBrush("SecondaryTextBrush", Brushes.DimGray);
        var partStatusBar = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush", Brushes.WhiteSmoke),
            BorderBrush = ResBrush("BorderBrush", Brushes.LightGray),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 7, 12, 7),
            Child = _participantStatus
        };
        DockPanel.SetDock(partStatusBar, Dock.Bottom);
        participants.Children.Add(partStatusBar);
        participants.Children.Add(_participantCanvas);
        tabs.Items.Add(new TabItem { Header = "场地筛选与角色取色", Content = participants });

        if (!string.IsNullOrWhiteSpace(node.Params.GetValueOrDefault("pitch_roi_json"))) Guard(() =>
        {
            var saved = JsonSerializer.Deserialize<FieldCalibration>(node.Params["pitch_roi_json"]) ?? throw new InvalidDataException("筛选区域为空");
            using var check = new FieldMapper(saved, 1, 1, image?.PixelWidth ?? saved.ImageWidth, image?.PixelHeight ?? saved.ImageHeight);
            _participantCanvas.Points.AddRange(saved.Points);
        });
        _participantCanvas.Picked += (mode, point) => Guard(() =>
        {
            if (mode == "field" && _participantCanvas.Points.Count == 4)
            {
                var frame = _participantCanvas.Image ?? throw new InvalidDataException("需要图像");
                var region = new FieldCalibration(1, frame.PixelWidth, frame.PixelHeight, _participantCanvas.Points.ToArray());
                using var check = new FieldMapper(region, 1, 1, frame.PixelWidth, frame.PixelHeight);
                Apply("pitch_roi_json", JsonSerializer.Serialize(region));
            }
            else if (mode is "keeper_a_color" or "keeper_b_color" or "referee_color" && _participantCanvas.Image != null)
            {
                var converted = new FormatConvertedBitmap(_participantCanvas.Image, PixelFormats.Bgra32, null, 0);
                var x = Math.Clamp((int)(point.X * converted.PixelWidth), 0, converted.PixelWidth - 1);
                var y = Math.Clamp((int)(point.Y * converted.PixelHeight), 0, converted.PixelHeight - 1);
                Apply(mode, SampleColor(converted, x, y)); _participantCanvas.Mode = "";
            }
            ParticipantStatus();
        });
        ParticipantStatus();

        _events = new(FootballData.Events(node.Params.GetValueOrDefault("events_json", "[]")));
        var ledger = new DockPanel();
        var eventToolsBar = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush", Brushes.WhiteSmoke),
            BorderBrush = ResBrush("BorderBrush", Brushes.LightGray),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 6, 10, 6)
        };
        var eventTools = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        eventToolsBar.Child = eventTools;
        DockPanel.SetDock(eventToolsBar, Dock.Top);
        ledger.Children.Add(eventToolsBar);

        _grid = new DataGrid
        {
            ItemsSource = _events,
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            MinRowHeight = 32,
            BorderThickness = new Thickness(0),
            HeadersVisibility = DataGridHeadersVisibility.Column,
            SelectionMode = DataGridSelectionMode.Single
        };
        _grid.Columns.Add(new DataGridTextColumn { Header = "时间 (s)", Binding = new System.Windows.Data.Binding(nameof(MatchEvent.Seconds)), Width = 88 });
        _grid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = "事件类型",
            SelectedValueBinding = new System.Windows.Data.Binding(nameof(MatchEvent.Type)),
            SelectedValuePath = "Key",
            DisplayMemberPath = "Value",
            ItemsSource = new Dictionary<string, string> { ["goal"] = "进球", ["yellow"] = "黄牌", ["red"] = "红牌", ["corner"] = "角球" },
            Width = 108
        });
        _grid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = "球队",
            SelectedItemBinding = new System.Windows.Data.Binding(nameof(MatchEvent.Team)),
            ItemsSource = new[] { "A", "B" },
            Width = 76
        });
        _grid.Columns.Add(new DataGridTextColumn { Header = "球员编号", Binding = new System.Windows.Data.Binding(nameof(MatchEvent.PlayerId)), Width = 96 });
        _grid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = "审核状态",
            SelectedValueBinding = new System.Windows.Data.Binding(nameof(MatchEvent.Status)),
            SelectedValuePath = "Key",
            DisplayMemberPath = "Value",
            ItemsSource = new Dictionary<string, string> { ["candidate"] = "待确认", ["confirmed"] = "已确认", ["rejected"] = "已驳回" },
            Width = 112
        });
        _grid.Columns.Add(new DataGridTextColumn { Header = "备注说明", Binding = new System.Windows.Data.Binding(nameof(MatchEvent.Note)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });

        eventTools.Children.Add(LabeledTool("Plus", "新增事件", "新建待确认事件", () => { _events.Add(new()); _grid.SelectedItem = _events.Last(); }));
        eventTools.Children.Add(LabeledTool("Check", "审核确认", "确认选中事件，计入正式统计", () =>
        {
            if (_grid.SelectedItem is MatchEvent e) { Commit(); e.Status = "confirmed"; _grid.Items.Refresh(); StoreEvents(); }
        }));
        eventTools.Children.Add(LabeledTool("Close", "驳回候选", "驳回选中候选事件", () =>
        {
            if (_grid.SelectedItem is MatchEvent e) { Commit(); e.Status = "rejected"; _grid.Items.Refresh(); StoreEvents(); }
        }));
        eventTools.Children.Add(ToolbarSep());
        eventTools.Children.Add(LabeledTool("Save", "应用记录", "应用事件记录到当前方案", StoreEvents));
        eventTools.Children.Add(Tool("Open", "浏览合并导入事件JSON；保留已有审核和其他事件", () => Guard(() =>
        {
            var picker = new OpenFileDialog { Filter = "比赛事件|*.json" };
            if (picker.ShowDialog(this) != true) return;
            Commit(); var events = FootballData.ImportEvents(_events, FootballData.Events(File.ReadAllText(picker.FileName)));
            _events.Clear(); foreach (var e in events) _events.Add(e); StoreEvents();
        })));
        eventTools.Children.Add(Tool("SaveAs", "导出事件JSON", () => Guard(() =>
        {
            Commit(); var json = JsonSerializer.Serialize(_events, new JsonSerializerOptions { WriteIndented = true }); FootballData.Events(json);
            var picker = new SaveFileDialog { Filter = "比赛事件|*.json", FileName = "match-events.json" };
            if (picker.ShowDialog(this) == true) File.WriteAllText(picker.FileName, json);
        })));
        ledger.Children.Add(_grid);
        tabs.Items.Add(new TabItem { Header = "事件审核台账", Content = ledger });

        Status();
        UiInteractionPolicy.ApplyTree(this);
        Closing += (_, e) =>
        {
            try { Commit(); var json = JsonSerializer.Serialize(_events); FootballData.Events(json); Apply("events_json", json); }
            catch (Exception ex) { e.Cancel = true; MessageBox.Show(this, ex.Message, "事件记录未保存", MessageBoxButton.OK, MessageBoxImage.Warning); }
        };
    }

    private void Commit() { _grid.CommitEdit(DataGridEditingUnit.Cell, true); _grid.CommitEdit(DataGridEditingUnit.Row, true); }
    private void StoreEvents() => Guard(() => { Commit(); var json = JsonSerializer.Serialize(_events); FootballData.Events(json); Apply("events_json", json); });
    private void Apply(string key, string value) { _node.Params[key] = value; _changed(key, value); }

    private FieldCalibration CurrentCalibration()
    {
        if (_canvas.Image == null || _canvas.Points.Count != 4) throw new InvalidDataException("需要当前图像和四个有效场角");
        var calibration = new FieldCalibration(1, _canvas.Image.PixelWidth, _canvas.Image.PixelHeight, _canvas.Points.ToArray());
        using var check = new FieldMapper(calibration, 105, 68, calibration.ImageWidth, calibration.ImageHeight);
        return calibration;
    }

    private void ImportCalibration() => Guard(() =>
    {
        var picker = new OpenFileDialog { Filter = "球场标定|*.json" };
        if (picker.ShowDialog(this) != true) return;
        var saved = JsonSerializer.Deserialize<FieldCalibration>(File.ReadAllText(picker.FileName)) ?? throw new InvalidDataException("标定文件为空");
        using var check = new FieldMapper(saved, 105, 68, _canvas.Image?.PixelWidth ?? saved.ImageWidth, _canvas.Image?.PixelHeight ?? saved.ImageHeight);
        _canvas.Points.Clear(); _canvas.Points.AddRange(saved.Points); Apply("calibration_json", JsonSerializer.Serialize(saved)); _canvas.Mode = ""; _canvas.InvalidateVisual(); Status();
    });

    private void ExportCalibration() => Guard(() =>
    {
        var calibration = CurrentCalibration();
        var picker = new SaveFileDialog { Filter = "球场标定|*.json", FileName = "pitch-calibration.json" };
        if (picker.ShowDialog(this) == true) File.WriteAllText(picker.FileName, JsonSerializer.Serialize(calibration, new JsonSerializerOptions { WriteIndented = true }));
    });

    private void Status()
    {
        var confirmed = _node.Params.GetValueOrDefault("team_colors_confirmed",
            _node.Params.ContainsKey("team_a_color") && _node.Params.ContainsKey("team_b_color") ? "true" : "false") == "true";
        _status.Text = $"场角标定点 {_canvas.Points.Count}/4   ·   A队 {_node.Params.GetValueOrDefault("team_a_color", "#E02030")}   ·   B队 {_node.Params.GetValueOrDefault("team_b_color", "#F0F0F0")}   ·   {(confirmed ? "球衣颜色已确认" : "球衣颜色待确认")}";
        _aSwatch.Background = (Brush)new BrushConverter().ConvertFromString(_node.Params.GetValueOrDefault("team_a_color", "#E02030"))!;
        _bSwatch.Background = (Brush)new BrushConverter().ConvertFromString(_node.Params.GetValueOrDefault("team_b_color", "#F0F0F0"))!;
    }

    private void ParticipantStatus()
    {
        var a = _node.Params.GetValueOrDefault("keeper_a_color", "");
        var b = _node.Params.GetValueOrDefault("keeper_b_color", "");
        var referee = _node.Params.GetValueOrDefault("referee_color", "");
        _participantStatus.Text = $"场地筛选边界 {_participantCanvas.Points.Count}/4   ·   A门将 {(a.Length == 0 ? "未取色" : a)}   ·   B门将 {(b.Length == 0 ? "未取色" : b)}   ·   裁判 {(referee.Length == 0 ? "未取色" : referee)}";
        _keeperA.Background = a.Length == 0 ? ResBrush("SurfaceMutedBrush", Brushes.WhiteSmoke) : (Brush)new BrushConverter().ConvertFromString(a)!;
        _keeperB.Background = b.Length == 0 ? ResBrush("SurfaceMutedBrush", Brushes.WhiteSmoke) : (Brush)new BrushConverter().ConvertFromString(b)!;
        _referee.Background = referee.Length == 0 ? ResBrush("SurfaceMutedBrush", Brushes.WhiteSmoke) : (Brush)new BrushConverter().ConvertFromString(referee)!;
    }

    private static string SampleColor(BitmapSource image, int x, int y)
    {
        var region = new Int32Rect(Math.Max(0, x - 2), Math.Max(0, y - 2), Math.Min(5, image.PixelWidth - Math.Max(0, x - 2)), Math.Min(5, image.PixelHeight - Math.Max(0, y - 2)));
        var stride = region.Width * 4;
        var pixels = new byte[stride * region.Height];
        image.CopyPixels(region, pixels, stride, 0);
        byte Median(int channel) => Enumerable.Range(0, region.Width * region.Height).Select(i => pixels[i * 4 + channel]).Order().ElementAt(region.Width * region.Height / 2);
        return $"#{Median(2):X2}{Median(1):X2}{Median(0):X2}";
    }

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "足球分析设置", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    internal static Button Tool(string icon, string text, Action action)
    {
        var button = new Button
        {
            Content = UiIcon.Create(icon, 15),
            Width = 28,
            Height = 28,
            MinHeight = 28,
            Margin = new Thickness(2, 0, 2, 0),
            Padding = new Thickness(5),
            ToolTip = text
        };
        AutomationProperties.SetName(button, text);
        ToolTipService.SetInitialShowDelay(button, 1500);
        ToolTipService.SetBetweenShowDelay(button, 1500);
        button.Click += (_, _) => action();
        return button;
    }

    internal static Button LabeledTool(string icon, string label, string tooltip, Action action)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var ic = UiIcon.Create(icon, 14);
        ic.Margin = new Thickness(0, 0, 5, 0);
        row.Children.Add(ic);
        row.Children.Add(new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });

        var button = new Button
        {
            Content = row,
            Height = 28,
            MinHeight = 28,
            Margin = new Thickness(2, 0, 2, 0),
            Padding = new Thickness(9, 3, 9, 3),
            ToolTip = tooltip
        };
        AutomationProperties.SetName(button, tooltip);
        ToolTipService.SetInitialShowDelay(button, 1500);
        ToolTipService.SetBetweenShowDelay(button, 1500);
        button.Click += (_, _) => action();
        return button;
    }
}

public sealed class FootballCalibrationCanvas : FrameworkElement
{
    public BitmapSource? Image { get; set; }
    public List<FieldPoint> Points { get; } = [];
    public string Mode { get; set; } = "";
    public int MaximumPoints { get; set; } = 4;
    public int ConnectedPoints { get; set; } = 4;
    public bool ClosePolygon { get; set; } = true;
    public event Action<string, FieldPoint>? Picked;
    private double _zoom = 1;
    private Vector _pan;
    private Point? _drag;

    public FootballCalibrationCanvas() { ClipToBounds = true; Focusable = true; }
    public void Fit() { _zoom = 1; _pan = new(); InvalidateVisual(); }

    private Rect ImageRect()
    {
        if (Image == null) return Rect.Empty;
        var scale = Math.Min(ActualWidth / Image.PixelWidth, ActualHeight / Image.PixelHeight) * _zoom;
        var width = Image.PixelWidth * scale;
        var height = Image.PixelHeight * scale;
        return new((ActualWidth - width) / 2 + _pan.X, (ActualHeight - height) / 2 + _pan.Y, width, height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(22, 26, 32)), null, new Rect(RenderSize));
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (Image == null)
        {
            var title = new FormattedText("未载入球场参考帧", CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                new Typeface("Segoe UI, Microsoft YaHei UI"), 13.5, new SolidColorBrush(Color.FromRgb(148, 163, 184)), dpi);
            var sub = new FormattedText("请先在主窗口运行一帧视频，或点击上方图像图标浏览本地比赛画面", CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                new Typeface("Segoe UI, Microsoft YaHei UI"), 11.5, new SolidColorBrush(Color.FromRgb(100, 116, 139)), dpi);
            dc.DrawText(title, new Point(Math.Max(16, (ActualWidth - title.Width) / 2), Math.Max(20, ActualHeight / 2 - 18)));
            dc.DrawText(sub, new Point(Math.Max(16, (ActualWidth - sub.Width) / 2), Math.Max(42, ActualHeight / 2 + 4)));
            return;
        }
        var bounds = ImageRect();
        if (bounds.IsEmpty) return;
        dc.DrawImage(Image, bounds);

        Point Map(FieldPoint p) => new(bounds.Left + p.X * bounds.Width, bounds.Top + p.Y * bounds.Height);

        if (ClosePolygon && Points.Count == MaximumPoints && MaximumPoints >= 3)
        {
            var geo = new StreamGeometry();
            using (var gctx = geo.Open())
            {
                gctx.BeginFigure(Map(Points[0]), isFilled: true, isClosed: true);
                for (var k = 1; k < Points.Count; k++) gctx.LineTo(Map(Points[k]), isStroked: false, isSmoothJoin: false);
            }
            geo.Freeze();
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(26, 56, 189, 248)), null, geo);
        }

        var strokeBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));
        var pen = new Pen(strokeBrush, 1.8);
        for (var i = 0; i < Points.Count; i++)
        {
            var point = Map(Points[i]);
            if (i > 0 && i < ConnectedPoints) dc.DrawLine(pen, Map(Points[i - 1]), point);
            if (ClosePolygon && i == MaximumPoints - 1) dc.DrawLine(pen, point, Map(Points[0]));

            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(15, 23, 42)), new Pen(strokeBrush, 2), point, 6, 6);
            var badgeRect = new Rect(point.X + 8, point.Y - 10, 18, 18);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(224, 15, 23, 42)), new Pen(strokeBrush, 1), badgeRect, 3, 3);
            var numText = new FormattedText((i + 1).ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11.5, Brushes.White, dpi);
            dc.DrawText(numText, new Point(badgeRect.Left + (badgeRect.Width - numText.Width) / 2, badgeRect.Top + 1));
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        var bounds = ImageRect();
        var point = e.GetPosition(this);
        if (e.ChangedButton == MouseButton.Middle) { _drag = point; CaptureMouse(); return; }
        if (e.ChangedButton != MouseButton.Left || bounds.IsEmpty || !bounds.Contains(point) || Mode.Length == 0) return;
        var normalized = new FieldPoint((point.X - bounds.Left) / bounds.Width, (point.Y - bounds.Top) / bounds.Height);
        var mode = Mode;
        if (mode == "field")
        {
            if (Points.Count >= MaximumPoints) return;
            Points.Add(normalized);
            if (Points.Count == MaximumPoints) Mode = "";
        }
        Picked?.Invoke(mode, normalized);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag is not { } previous) return;
        var point = e.GetPosition(this);
        _pan += point - previous;
        _drag = point;
        InvalidateVisual();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle) { _drag = null; ReleaseMouseCapture(); }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15), .25, 8);
        InvalidateVisual();
        e.Handled = true;
    }
}
