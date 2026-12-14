using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using VisionInspection.Camera;

namespace VisionInspection;

/// <summary>
/// 相机管理窗口（设备级）：相机列表/连接/预览/软触发 + 采集参数 + 触发参数（含 PLC 输入沿）。
/// IO 结果输出配置属于「相机IO通信」节点参数弹窗，不在本窗口。
/// 只接收主窗口持有的控制器，不创建第二个相机句柄。
/// </summary>
public sealed class CameraManagementDialog : Window
{
    private readonly ICameraController _camera;
    private readonly CameraParameterStore? _store;
    private readonly Action<string> _log;
    private readonly Action<CameraInfo> _connected;
    private readonly Action<CameraParameters, TriggerSettings> _saveCamera;
    private readonly Func<bool> _canModify;
    private readonly ListBox _cameraList = new() { BorderThickness = new Thickness(0) };
    private readonly TextBlock _emptyHint = new();
    private readonly TextBlock _status = new();
    private readonly ComboBox _exposureAuto = new();
    private readonly TextBox _exposure = new();
    private readonly ComboBox _gainAuto = new();
    private readonly TextBox _gain = new();
    private readonly TextBox _gamma = new();
    private readonly TextBox _imageWidth = new();
    private readonly TextBox _imageHeight = new();
    private readonly TextBox _frameRate = new();
    private readonly TextBox _actualFrameRate = new() { IsReadOnly = true };
    private readonly ComboBox _pixelFormat = new();
    private readonly ComboBox _triggerMode = new();
    private readonly ComboBox _triggerEdge = new();
    private readonly TextBox _delay = new();
    private readonly TextBox _filter = new();
    private readonly TextBox _burstCount = new();
    private readonly TextBox _timeout = new();
    private readonly ComboBox _ioLine = new();
    private readonly ComboBox _ioMode = new();
    private readonly CheckBox _ioInvert = new();

    public CameraManagementDialog(
        Window owner,
        ICameraController camera,
        IReadOnlyList<CameraInfo> cameras,
        CameraInfo? selected,
        CameraParameterStore? store,
        Action<CameraInfo> connected,
        Action<string> log,
        Action<CameraParameters, TriggerSettings> saveCamera,
        Func<bool> canModify)
    {
        Owner = owner;
        _camera = camera;
        _store = store;
        _connected = connected;
        _log = log;
        _saveCamera = saveCamera;
        _canModify = canModify;
        Title = "相机管理";
        Width = 980;
        Height = 660;
        MinWidth = 840;
        MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ResBrush("BgBrush");
        Foreground = ResBrush("TextBrush");
        Content = BuildContent();
        SetCameras(cameras);
        if (selected is not null)
        {
            _cameraList.SelectedItem = cameras.FirstOrDefault(c => c.SerialNumber == selected.SerialNumber);
        }
        else if (cameras.Count > 0)
        {
            _cameraList.SelectedIndex = 0;
        }
        LoadValues();
        _status.Text = cameras.Count > 0 ? $"已枚举 {cameras.Count} 台相机" : "当前未检测到在线相机，连接硬件后点击「刷新相机」";
    }

    private static Brush ResBrush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Black;

    private void SetCameras(IReadOnlyList<CameraInfo> cameras)
    {
        _cameraList.ItemsSource = cameras;
        _emptyHint.Visibility = cameras.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private UIElement BuildContent()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var headerBar = new Border { Style = (Style)Application.Current.Resources["DialogHeaderBar"] };
        var headerDock = new DockPanel();
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        toolbar.Children.Add(ActionButton("刷新相机", RefreshAsync));
        toolbar.Children.Add(ActionButton("连接选中", ConnectAsync));
        toolbar.Children.Add(ActionButton("断开", DisconnectAsync));
        toolbar.Children.Add(new Border
        {
            Width = 1,
            Height = 18,
            Background = ResBrush("BorderBrush"),
            Margin = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        toolbar.Children.Add(ActionButton("开始预览", StartPreviewAsync));
        toolbar.Children.Add(ActionButton("停止预览", StopPreviewAsync));
        toolbar.Children.Add(ActionButton("软触发", SoftTriggerAsync));
        DockPanel.SetDock(toolbar, Dock.Right);
        headerDock.Children.Add(toolbar);

        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        titles.Children.Add(new TextBlock { Text = "工业相机管理", FontSize = 14.5, FontWeight = FontWeights.SemiBold });
        titles.Children.Add(new TextBlock
        {
            Text = "设备枚举、曝光采集、硬触发输入沿与频闪输出控制（预览画面同步至主窗口视口）",
            FontSize = 11.5,
            Foreground = ResBrush("MutedTextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 2, 0, 0)
        });
        headerDock.Children.Add(titles);
        headerBar.Child = headerDock;
        root.Children.Add(headerBar);

        var body = new Grid { Margin = new Thickness(12, 10, 12, 10) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(276) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftGrid = new Grid();
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var listCard = new Border { Style = (Style)Application.Current.Resources["Card"] };
        var listDock = new DockPanel();
        var listHeader = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush"),
            BorderBrush = ResBrush("BorderBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 7, 10, 7),
            Child = new TextBlock { Text = "在线相机列表", FontWeight = FontWeights.SemiBold, FontSize = 12.5 }
        };
        DockPanel.SetDock(listHeader, Dock.Top);
        listDock.Children.Add(listHeader);

        var listHost = new Grid();
        _cameraList.DisplayMemberPath = "DisplayName";
        listHost.Children.Add(_cameraList);
        _emptyHint.Text = "未发现在线工业相机\n请确认网线/电源后点击「刷新相机」";
        _emptyHint.TextAlignment = TextAlignment.Center;
        _emptyHint.TextWrapping = TextWrapping.Wrap;
        _emptyHint.FontSize = 11.5;
        _emptyHint.Foreground = ResBrush("MutedTextBrush");
        _emptyHint.HorizontalAlignment = HorizontalAlignment.Center;
        _emptyHint.VerticalAlignment = VerticalAlignment.Center;
        _emptyHint.Margin = new Thickness(16);
        _emptyHint.IsHitTestVisible = false;
        listHost.Children.Add(_emptyHint);
        listDock.Children.Add(listHost);
        listCard.Child = listDock;
        leftGrid.Children.Add(listCard);

        var noteCard = new Border
        {
            Style = (Style)Application.Current.Resources["RaisedCard"],
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 10, 0, 0),
            Child = new TextBlock
            {
                Text = "链路说明：\n• 连接后自动下发已保存的曝光、触发与 IO 参数。\n• 硬触发默认监听 Line0（PNP 选上升沿，NPN 选下降沿）。\n• NG 脉冲脉宽与判定来源请在流程「相机IO通信」节点配置。",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                LineHeight = 17,
                Foreground = ResBrush("MutedTextBrush")
            }
        };
        Grid.SetRow(noteCard, 1);
        leftGrid.Children.Add(noteCard);
        body.Children.Add(leftGrid);

        var rightPanel = new StackPanel();
        FillParameterSections(rightPanel);
        var scroll = new ScrollViewer
        {
            Content = rightPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetColumn(scroll, 2);
        body.Children.Add(scroll);

        Grid.SetRow(body, 1);
        root.Children.Add(body);

        var footer = new Border { Style = (Style)Application.Current.Resources["DialogFooterBar"] };
        _status.Foreground = ResBrush("SecondaryTextBrush");
        _status.FontSize = 11.5;
        footer.Child = _status;
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        return root;
    }

    private void FillParameterSections(StackPanel host)
    {
        _exposureAuto.Items.Add("关闭");
        _exposureAuto.Items.Add("单次");
        _exposureAuto.Items.Add("连续");

        _gainAuto.Items.Add("关闭");
        _gainAuto.Items.Add("单次");
        _gainAuto.Items.Add("连续");

        _pixelFormat.Items.Add("Mono8");
        _pixelFormat.Items.Add("RGB8");

        _triggerMode.Items.Add("连续");
        _triggerMode.Items.Add("软触发");
        _triggerMode.Items.Add("硬触发");

        _triggerEdge.Items.Add("上升沿");
        _triggerEdge.Items.Add("下降沿");

        _ioLine.Items.Add("Line1");
        _ioLine.Items.Add("Line2");
        _ioLine.Items.Add("Line3");
        _ioMode.Items.Add("频闪输出 (Strobe)");

        var acqGrid = CreateTwoColumnGrid(
            ("曝光模式", _exposureAuto),
            ("曝光时间 (μs)", _exposure),
            ("增益模式", _gainAuto),
            ("增益 (dB)", _gain),
            ("Gamma 校正", _gamma),
            ("像素格式", _pixelFormat),
            ("图像宽度 (px, 0=保持)", _imageWidth),
            ("图像高度 (px, 0=保持)", _imageHeight),
            ("目标帧率 (fps, 0=不限)", _frameRate),
            ("实际帧率 (fps)", _actualFrameRate));
        host.Children.Add(BuildSectionCard("图像采集与曝光参数", acqGrid, null));

        var trigGrid = CreateTwoColumnGrid(
            ("触发模式", _triggerMode),
            ("硬触发有效沿 (Line0)", _triggerEdge),
            ("触发延迟 (μs)", _delay),
            ("输入滤波 (μs)", _filter),
            ("单次触发帧数", _burstCount),
            ("取图超时 (ms)", _timeout));
        var applyCameraBtn = ActionButton("应用采集/触发参数", ApplyCameraSettingsAsync);
        applyCameraBtn.HorizontalAlignment = HorizontalAlignment.Right;
        host.Children.Add(BuildSectionCard("触发控制参数", trigGrid, applyCameraBtn));

        var ioStack = new StackPanel();
        ioStack.Children.Add(CreateTwoColumnGrid(
            ("IO 输出端口", _ioLine),
            ("硬件工作模式", _ioMode)));
        _ioInvert.Content = "反相输出（低电平有效）";
        _ioInvert.Margin = new Thickness(0, 8, 0, 2);
        ioStack.Children.Add(_ioInvert);
        var applyIoBtn = ActionButton("应用 IO 输出配置", ApplyIoSettingsAsync);
        applyIoBtn.HorizontalAlignment = HorizontalAlignment.Right;
        host.Children.Add(BuildSectionCard("硬件 IO 输出配置（设备级初始状态）", ioStack, applyIoBtn, isLast: true));
    }

    private static Border BuildSectionCard(string title, UIElement body, UIElement? footerAction, bool isLast = false)
    {
        var card = new Border
        {
            Style = (Style)Application.Current.Resources["Card"],
            Margin = new Thickness(0, 0, 0, isLast ? 0 : 10)
        };
        var stack = new StackPanel();
        stack.Children.Add(new Border
        {
            Background = ResBrush("SurfaceRaisedBrush"),
            BorderBrush = ResBrush("BorderBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 7, 12, 7),
            Child = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 12.5 }
        });
        var contentWrap = new StackPanel { Margin = new Thickness(12, 10, 12, 12) };
        contentWrap.Children.Add(body);
        if (footerAction != null)
        {
            var actionRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(footerAction, Dock.Right);
            actionRow.Children.Add(footerAction);
            contentWrap.Children.Add(actionRow);
        }
        stack.Children.Add(contentWrap);
        card.Child = stack;
        return card;
    }

    private static Grid CreateTwoColumnGrid(params (string Label, Control Input)[] fields)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var rows = (fields.Length + 1) / 2;
        for (var r = 0; r < rows; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var i = 0; i < fields.Length; i++)
        {
            var (label, input) = fields[i];
            var r = i / 2;
            var c = (i % 2) * 2;
            var cell = new StackPanel { Margin = new Thickness(0, r == 0 ? 0 : 8, 0, 0) };
            cell.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = ResBrush("SecondaryTextBrush"),
                Margin = new Thickness(0, 0, 0, 4)
            });
            cell.Children.Add(input);
            Grid.SetRow(cell, r);
            Grid.SetColumn(cell, c);
            grid.Children.Add(cell);
        }
        return grid;
    }

    private Button ActionButton(string text, Func<Task> action)
    {
        var button = new Button { Content = text, Margin = new Thickness(2, 0, 2, 0) };
        button.Click += async (_, _) =>
        {
            if (!_canModify()) { _status.Text = "生产检测运行中，设备参数暂不可修改"; return; }
            try { await action(); }
            catch (Exception ex) { _status.Text = ex.Message; _log($"[相机管理] {text}失败: {ex.Message}"); }
        };
        return button;
    }

    private async Task RefreshAsync()
    {
        var cameras = await _camera.EnumerateAsync();
        SetCameras(cameras);
        _status.Text = $"枚举完成：发现 {cameras.Count} 台工业相机";
        _log($"相机管理：枚举完成，发现 {cameras.Count} 台相机");
    }

    private async Task ConnectAsync()
    {
        if (_cameraList.SelectedItem is not CameraInfo info) { _status.Text = "请先在左侧列表选择一台相机"; return; }
        if (_camera.State == CameraConnectionState.Connected) { _status.Text = "已有相机处于连接状态，请先断开"; return; }
        await _camera.ConnectAsync(info);
        _connected(info);
        if (_store is not null)
        {
            await _camera.ApplyParametersAsync(_store.Load());
            var trigger = _store.LoadTriggerSettings();
            await _camera.ApplyTriggerSettingsAsync(trigger);
            await _camera.SetTriggerModeAsync(trigger.TriggerMode == "软触发" ? CameraTriggerMode.Software : trigger.TriggerMode == "硬触发" ? CameraTriggerMode.Hardware : CameraTriggerMode.Continuous);
            await _camera.ConfigureIoCommunicationAsync(_store.LoadIoCommunicationSettings());
        }
        RefreshActualFrameRate();
        _status.Text = $"已连接：{info.DisplayName}";
        _log($"相机管理：已连接 {info.DisplayName} ({info.SerialNumber})");
    }

    private async Task DisconnectAsync() { await _camera.DisconnectAsync(); _status.Text = "相机已断开连接"; _log("相机管理：相机已断开"); }
    private async Task StartPreviewAsync() { await _camera.SetTriggerModeAsync(CameraTriggerMode.Continuous); await _camera.StartPreviewAsync(); _status.Text = "连续预览已开启（画面显示在主窗口视口）"; }
    private async Task StopPreviewAsync() { await _camera.StopPreviewAsync(); _status.Text = "预览已停止"; }
    private async Task SoftTriggerAsync() { await _camera.SetTriggerModeAsync(CameraTriggerMode.Software); await _camera.SoftTriggerAsync(); _status.Text = "软触发指令已发送"; }

    private async Task ApplyIoSettingsAsync()
    {
        var io = _store?.LoadIoCommunicationSettings() ?? new IoCommunicationSettings();
        io.Enabled = true;
        io.OutputMode = "NgOnly";
        io.NgOutputLine = _ioLine.SelectedIndex switch { 1 => "Line2", 2 => "Line3", _ => "Line1" };
        io.StrobeSource = string.IsNullOrWhiteSpace(io.StrobeSource) ? "FrameTriggerWait" : io.StrobeSource.Trim();
        io.ActiveLevel = _ioInvert.IsChecked == true ? "Low" : "High";
        await _camera.ConfigureIoCommunicationAsync(io);
        _store?.SaveIoCommunicationSettings(io);
        RefreshActualFrameRate();
        _status.Text = $"IO 输出配置已应用：{io.NgOutputLine} / Strobe / {(io.ActiveLevel == "Low" ? "反相(低电平有效)" : "标准(高电平有效)")}";
        _log($"相机管理：IO 输出配置已应用（{io.NgOutputLine}，{io.ActiveLevel}）");
    }

    private async Task ApplyCameraSettingsAsync()
    {
        var parameters = new CameraParameters
        {
            ExposureAuto = _exposureAuto.SelectedIndex switch { 1 => "Once", 2 => "Continuous", _ => "Off" },
            ExposureTimeUs = Number(_exposure.Text, 5000),
            GainAuto = _gainAuto.SelectedIndex switch { 1 => "Once", 2 => "Continuous", _ => "Off" },
            Gain = Number(_gain.Text, 0),
            Gamma = Number(_gamma.Text, 1),
            ImageWidth = (int)Number(_imageWidth.Text, 0),
            ImageHeight = (int)Number(_imageHeight.Text, 0),
            FrameRate = Number(_frameRate.Text, 0),
            PixelFormat = _pixelFormat.SelectedIndex == 1 ? "RGB8" : "Mono8",
        };
        await _camera.ApplyParametersAsync(parameters);
        var trigger = new TriggerSettings
        {
            TriggerMode = _triggerMode.SelectedIndex switch { 1 => "软触发", 2 => "硬触发", _ => "连续" },
            TriggerSource = "Line0",
            TriggerActivation = _triggerEdge.SelectedIndex == 1 ? "Falling" : "Rising",
            TriggerDelayUs = Number(_delay.Text, 0),
            TriggerFilterUs = Number(_filter.Text, 0),
            BurstFrameCount = Math.Max(1, (int)Number(_burstCount.Text, 1)),
            GrabTimeoutMs = Number(_timeout.Text, 500),
        };
        await _camera.ApplyTriggerSettingsAsync(trigger);
        await _camera.SetTriggerModeAsync(_triggerMode.SelectedIndex switch { 1 => CameraTriggerMode.Software, 2 => CameraTriggerMode.Hardware, _ => CameraTriggerMode.Continuous });
        _saveCamera(parameters, trigger);
        RefreshActualFrameRate();
        _status.Text = "采集与触发参数已保存并应用至设备";
        _log("相机管理：采集与触发参数已应用");
    }

    private void RefreshActualFrameRate() =>
        _actualFrameRate.Text = _camera.ResultingFrameRate is { } fps ? fps.ToString("F1", CultureInfo.InvariantCulture) : "-";

    private void LoadValues()
    {
        var p = _store?.Load() ?? new CameraParameters();
        _exposureAuto.SelectedIndex = p.ExposureAuto.Equals("Once", StringComparison.OrdinalIgnoreCase) ? 1 : p.ExposureAuto.Equals("Continuous", StringComparison.OrdinalIgnoreCase) ? 2 : 0;
        _exposure.Text = p.ExposureTimeUs.ToString("F0", CultureInfo.InvariantCulture);
        _gainAuto.SelectedIndex = p.GainAuto.Equals("Once", StringComparison.OrdinalIgnoreCase) ? 1 : p.GainAuto.Equals("Continuous", StringComparison.OrdinalIgnoreCase) ? 2 : 0;
        _gain.Text = p.Gain.ToString("F1", CultureInfo.InvariantCulture);
        _gamma.Text = p.Gamma.ToString("F2", CultureInfo.InvariantCulture);
        _imageWidth.Text = p.ImageWidth.ToString(CultureInfo.InvariantCulture);
        _imageHeight.Text = p.ImageHeight.ToString(CultureInfo.InvariantCulture);
        _frameRate.Text = p.FrameRate > 0 ? p.FrameRate.ToString("F0", CultureInfo.InvariantCulture) : "0";
        _pixelFormat.SelectedIndex = p.PixelFormat == "RGB8" ? 1 : 0;
        var t = _store?.LoadTriggerSettings() ?? new TriggerSettings();
        _triggerMode.SelectedIndex = t.TriggerMode == "软触发" ? 1 : t.TriggerMode == "硬触发" ? 2 : 0;
        _triggerEdge.SelectedIndex = t.TriggerActivation == "Falling" ? 1 : 0;
        _delay.Text = t.TriggerDelayUs.ToString("F0", CultureInfo.InvariantCulture);
        _filter.Text = t.TriggerFilterUs.ToString("F0", CultureInfo.InvariantCulture);
        _burstCount.Text = Math.Max(1, t.BurstFrameCount).ToString(CultureInfo.InvariantCulture);
        _timeout.Text = t.GrabTimeoutMs.ToString("F0", CultureInfo.InvariantCulture);
        var io = _store?.LoadIoCommunicationSettings() ?? new IoCommunicationSettings();
        _ioLine.SelectedIndex = io.NgOutputLine == "Line2" ? 1 : io.NgOutputLine == "Line3" ? 2 : 0;
        _ioMode.SelectedIndex = 0;
        _ioInvert.IsChecked = string.Equals(io.ActiveLevel, "Low", StringComparison.OrdinalIgnoreCase);
        RefreshActualFrameRate();
    }

    private static double Number(string? value, double fallback) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : fallback;
}
