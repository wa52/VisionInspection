using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using VisionInspection.Comm;

namespace VisionInspection;

/// <summary>
/// 通信管理窗口（设备级）：通信设备列表 + 协议参数 + 连接/断开/保存设备 + 发送测试 + 接收日志。
/// 支持 TCP客户端 / TCP服务端 / UDP / 串口，ModBus通信 为占位。
/// </summary>
public sealed class CommManagementDialog : Window
{
    private static readonly string[] Protocols = ["TCP客户端", "TCP服务端", "UDP", "串口", "ModBus通信"];

    private readonly CommDeviceStore? _store;
    private readonly Action<string> _log;
    private readonly ICommRuntime? _commRuntime;
    private readonly ListBox _deviceList = new() { BorderThickness = new Thickness(0) };
    private readonly TextBlock _status = new();
    private readonly TextBox _name = new();
    private readonly ComboBox _protocol = new();
    private readonly TextBox _host = new();
    private readonly TextBox _port = new();
    private readonly TextBox _serialPortName = new();
    private readonly TextBox _baudRate = new();
    private readonly TextBox _dataBits = new();
    private readonly ComboBox _parity = new();
    private readonly ComboBox _stopBits = new();
    private readonly CheckBox _autoReconnect = new();
    private readonly TextBox _terminator = new();
    private readonly TextBox _sendText = new() { Text = "Hello" };
    private readonly ListBox _receiveLog = new() { BorderThickness = new Thickness(0) };
    private readonly TextBlock _protocolHint = new();
    private readonly TextBlock _paramDeviceHeader = new();
    private readonly Dictionary<Control, FrameworkElement> _fieldHosts = new();
    private List<CommDevice> _devices = [];
    private List<DeviceItem> _items = [];
    private readonly List<(CommDevice Device, ICommLink Link)> _connected = [];

    private sealed class DeviceItem : System.ComponentModel.INotifyPropertyChanged
    {
        public DeviceItem(CommDevice device) => Device = device;
        public CommDevice Device { get; }
        private bool _isConnected;
        public bool IsConnected
        {
            get => _isConnected;
            set
            {
                _isConnected = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsConnected)));
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(SwitchText)));
            }
        }
        public string SwitchText => IsConnected ? "已连" : "连接";
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private static Brush ResBrush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Black;

    private ICommLink? LinkOf(CommDevice device) =>
        _connected.FirstOrDefault(c => ReferenceEquals(c.Device, device)).Link;

    private void DisconnectDevice(CommDevice device)
    {
        var index = _connected.FindIndex(c => ReferenceEquals(c.Device, device));
        if (index < 0) return;
        var link = _connected[index].Link;
        _connected.RemoveAt(index);
        link.Dispose();
        MarkConnected(device, false);
    }

    private void MarkConnected(CommDevice device, bool connected)
    {
        var item = _items.FirstOrDefault(i => ReferenceEquals(i.Device, device));
        if (item is not null) item.IsConnected = connected;
    }

    private void DisposeAllLinks()
    {
        foreach (var entry in _connected)
        {
            try { entry.Link.Dispose(); } catch { }
        }
        _connected.Clear();
    }

    private void SetStatus(string text)
    {
        if (Dispatcher.CheckAccess()) _status.Text = text;
        else Dispatcher.BeginInvoke(() => _status.Text = text);
    }

    public CommManagementDialog(Window owner, CommDeviceStore? store, Action<string> log, ICommRuntime? commRuntime = null)
    {
        Owner = owner;
        _store = store;
        _log = log;
        _commRuntime = commRuntime;
        Title = "通信管理";
        Width = 980;
        Height = 660;
        MinWidth = 840;
        MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ResBrush("BgBrush");
        Foreground = ResBrush("TextBrush");
        Content = BuildContent();
        BuildDeviceListTemplate();
        _devices = store?.Load() ?? [];
        RefreshDeviceList(_devices.Count > 0 ? _devices[0] : null);
        _status.Text = _devices.Count > 0 ? $"已加载 {_devices.Count} 个通信设备配置" : "暂无通信设备，点击左侧「添加」新建配置";

        _name.TextChanged += (_, _) =>
        {
            if (SelectedDevice is not { } device || string.IsNullOrWhiteSpace(_name.Text)) return;
            if (!string.Equals(device.Name, _name.Text, StringComparison.Ordinal))
            {
                device.Name = _name.Text;
                UpdateParamDeviceHeader();
            }
        };
    }

    private void BuildDeviceListTemplate()
    {
        var template = new DataTemplate();
        var panel = new FrameworkElementFactory(typeof(DockPanel));

        var toggle = new FrameworkElementFactory(typeof(ToggleButton));
        toggle.SetValue(DockPanel.DockProperty, Dock.Right);
        toggle.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
        toggle.SetValue(FrameworkElement.MinWidthProperty, 48.0);
        toggle.SetValue(FrameworkElement.HeightProperty, 24.0);
        toggle.SetValue(FrameworkElement.MinHeightProperty, 24.0);
        toggle.SetValue(Control.PaddingProperty, new Thickness(6, 2, 6, 2));
        toggle.SetValue(Control.FontSizeProperty, 11.0);
        toggle.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        toggle.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(DeviceItem.IsConnected)));
        toggle.SetBinding(ButtonBase.ContentProperty, new Binding(nameof(DeviceItem.SwitchText)));
        toggle.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(DeviceSwitch_Checked));
        toggle.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(DeviceSwitch_Unchecked));

        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("Device.Display"));
        text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        var textStyle = new Style(typeof(TextBlock));
        var boldWhenSelected = new DataTrigger
        {
            Binding = new Binding(nameof(ListBoxItem.IsSelected))
            {
                RelativeSource = new RelativeSource
                {
                    Mode = RelativeSourceMode.FindAncestor,
                    AncestorType = typeof(ListBoxItem),
                    AncestorLevel = 1,
                },
            },
            Value = true,
        };
        boldWhenSelected.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
        textStyle.Triggers.Add(boldWhenSelected);
        text.SetValue(FrameworkElement.StyleProperty, textStyle);

        panel.AppendChild(toggle);
        panel.AppendChild(text);
        template.VisualTree = panel;
        _deviceList.ItemTemplate = template;
    }

    private async void DeviceSwitch_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { DataContext: DeviceItem item } || LinkOf(item.Device) is not null) return;
        try
        {
            _deviceList.SelectedItem = item;
            await ConnectDeviceCoreAsync(item.Device);
        }
        catch (Exception ex)
        {
            MarkConnected(item.Device, false);
            SetStatus($"{item.Device.Name} 连接失败: {ex.Message}");
            _log($"[通信管理] {item.Device.Name} 连接失败: {ex.Message}");
        }
    }

    private void DeviceSwitch_Unchecked(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { DataContext: DeviceItem item } || LinkOf(item.Device) is null) return;
        DisconnectDevice(item.Device);
        SetStatus($"{item.Device.Name} 已断开");
        _log($"[通信管理] 通信设备已断开: {item.Device.Name}");
    }

    private UIElement BuildContent()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var headerBar = new Border { Style = (Style)Application.Current.Resources["DialogHeaderBar"] };
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = "通信设备与联调管理", FontSize = 14.5, FontWeight = FontWeights.SemiBold });
        titles.Children.Add(new TextBlock
        {
            Text = "配置 TCP 客户端 / 服务端、UDP 与串口链路，支持多设备独立建链及报文收发测试",
            FontSize = 11.5,
            Foreground = ResBrush("MutedTextBrush"),
            Margin = new Thickness(0, 2, 0, 0)
        });
        headerBar.Child = titles;
        root.Children.Add(headerBar);

        var body = new Grid { Margin = new Thickness(12, 10, 12, 10) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(272) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftCard = new Border { Style = (Style)Application.Current.Resources["Card"] };
        var leftDock = new DockPanel();
        var leftHeader = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush"),
            BorderBrush = ResBrush("BorderBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 6, 8, 6)
        };
        var leftHeaderDock = new DockPanel();
        var listButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        listButtons.Children.Add(ActionButton("添加", AddDeviceAsync));
        listButtons.Children.Add(ActionButton("删除", DeleteDeviceAsync));
        DockPanel.SetDock(listButtons, Dock.Right);
        leftHeaderDock.Children.Add(listButtons);
        leftHeaderDock.Children.Add(new TextBlock { Text = "设备列表", FontWeight = FontWeights.SemiBold, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
        leftHeader.Child = leftHeaderDock;
        DockPanel.SetDock(leftHeader, Dock.Top);
        leftDock.Children.Add(leftHeader);

        _deviceList.SelectionChanged += DeviceList_SelectionChanged;
        leftDock.Children.Add(_deviceList);
        leftCard.Child = leftDock;
        body.Children.Add(leftCard);

        var rightGrid = new Grid();
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        rightGrid.Children.Add(BuildParamCard());

        var logCard = BuildTerminalCard();
        Grid.SetRow(logCard, 2);
        rightGrid.Children.Add(logCard);

        Grid.SetColumn(rightGrid, 2);
        body.Children.Add(rightGrid);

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

    private Border BuildParamCard()
    {
        var card = new Border { Style = (Style)Application.Current.Resources["Card"] };
        var stack = new StackPanel();

        var header = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush"),
            BorderBrush = ResBrush("BorderBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 6, 10, 6)
        };
        var headerDock = new DockPanel();
        var connectRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        connectRow.Children.Add(ActionButton("连接", ConnectAsync));
        connectRow.Children.Add(ActionButton("断开", DisconnectAsync));
        connectRow.Children.Add(ActionButton("保存设备", SaveDeviceAsync));
        DockPanel.SetDock(connectRow, Dock.Right);
        headerDock.Children.Add(connectRow);

        _paramDeviceHeader.FontWeight = FontWeights.SemiBold;
        _paramDeviceHeader.FontSize = 12.5;
        _paramDeviceHeader.Foreground = ResBrush("TextBrush");
        _paramDeviceHeader.VerticalAlignment = VerticalAlignment.Center;
        headerDock.Children.Add(_paramDeviceHeader);
        header.Child = headerDock;
        stack.Children.Add(header);

        var form = new StackPanel { Margin = new Thickness(12, 10, 12, 12) };
        foreach (var protocol in Protocols) _protocol.Items.Add(protocol);
        _protocol.SelectionChanged += (_, _) => RefreshProtocolFields();

        _parity.Items.Add("无校验");
        _parity.Items.Add("偶校验");
        _parity.Items.Add("奇校验");
        _stopBits.Items.Add("1 位");
        _stopBits.Items.Add("2 位");

        form.Children.Add(TwoColRow(WrapField("设备名称", _name), WrapField("协议类型", _protocol), topMargin: 0));

        var hintBorder = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush"),
            BorderBrush = ResBrush("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(9, 5, 9, 5),
            Margin = new Thickness(0, 8, 0, 0)
        };
        _protocolHint.Foreground = ResBrush("MutedTextBrush");
        _protocolHint.FontSize = 11.5;
        _protocolHint.TextWrapping = TextWrapping.Wrap;
        hintBorder.Child = _protocolHint;
        form.Children.Add(hintBorder);

        form.Children.Add(TwoColRow(
            WrapField("目标 IP (客户端 / UDP)", _host),
            WrapField("端口号 (连接 / 监听 / 本地)", _port)));

        form.Children.Add(TwoColRow(
            WrapField("串口号 (如 COM1)", _serialPortName),
            WrapField("波特率", _baudRate)));

        form.Children.Add(TwoColRow(
            WrapField("数据位", _dataBits),
            WrapField("校验位", _parity)));

        form.Children.Add(TwoColRow(
            WrapField("停止位", _stopBits),
            new Border { Visibility = Visibility.Collapsed }));

        _autoReconnect.Content = "断线后自动尝试重连";
        _autoReconnect.MinHeight = 28;
        _autoReconnect.VerticalContentAlignment = VerticalAlignment.Center;
        form.Children.Add(TwoColRow(
            WrapField("接收结束符 (如 \\r\\n 或 \\n)", _terminator),
            WrapField("连接保持策略", _autoReconnect)));

        stack.Children.Add(form);
        card.Child = stack;
        RefreshProtocolFields();
        return card;
    }

    private Border BuildTerminalCard()
    {
        var card = new Border { Style = (Style)Application.Current.Resources["Card"] };
        var dock = new DockPanel();

        var topBar = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush"),
            BorderBrush = ResBrush("BorderBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 6, 10, 6)
        };
        var barGrid = new Grid();
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        barGrid.Children.Add(new TextBlock
        {
            Text = "报文收发联调",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(_sendText, 2);
        barGrid.Children.Add(_sendText);

        var sendBtn = ActionButton("发送", SendAsync);
        sendBtn.Margin = new Thickness(6, 0, 4, 0);
        Grid.SetColumn(sendBtn, 3);
        barGrid.Children.Add(sendBtn);

        var clearBtn = ActionButton("清空", () => { _receiveLog.Items.Clear(); return Task.CompletedTask; });
        Grid.SetColumn(clearBtn, 4);
        barGrid.Children.Add(clearBtn);

        topBar.Child = barGrid;
        DockPanel.SetDock(topBar, Dock.Top);
        dock.Children.Add(topBar);

        _receiveLog.FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
        _receiveLog.FontSize = 11.5;
        dock.Children.Add(_receiveLog);
        card.Child = dock;
        return card;
    }

    private StackPanel WrapField(string label, Control control)
    {
        var host = new StackPanel();
        host.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            Foreground = ResBrush("SecondaryTextBrush"),
            Margin = new Thickness(0, 0, 0, 4)
        });
        host.Children.Add(control);
        _fieldHosts[control] = host;
        return host;
    }

    private static Grid TwoColRow(UIElement left, UIElement right, double topMargin = 8)
    {
        var grid = new Grid { Margin = new Thickness(0, topMargin, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private void RefreshProtocolFields()
    {
        var protocol = _protocol.SelectedItem as string;
        var isSerial = string.Equals(protocol, "串口", StringComparison.Ordinal);
        var showHost = string.Equals(protocol, "TCP客户端", StringComparison.Ordinal) || string.Equals(protocol, "UDP", StringComparison.Ordinal);
        SetVisible([_host], showHost);
        SetVisible([_port], !isSerial);
        if (_fieldHosts.TryGetValue(_port, out var portHost))
        {
            Grid.SetColumn(portHost, showHost ? 2 : 0);
        }
        SetVisible([_serialPortName, _baudRate, _dataBits, _parity, _stopBits], isSerial);
        _protocolHint.Text = protocol switch
        {
            "TCP客户端" => "本机作为客户端主动连接「目标 IP : 端口」，对端须先启动监听；如需被对端主动接入请改选「TCP服务端」。",
            "TCP服务端" => "本机在指定端口监听（绑定 0.0.0.0 全部网卡），等待外部客户端接入。",
            "UDP" => "绑定本地端口收包；目标 IP 为发送目标（留空则回发给最近一次来包对端）。",
            "串口" => "打开本机物理或虚拟串口收发数据，请核对 COM 名称、波特率及校验参数。",
            null => "请选择通信协议类型。",
            _ => "ModBus 协议当前为扩展占位（待现场 PLC 品牌与寄存器规范确认）。",
        };
    }

    private void SetVisible(IReadOnlyList<Control> controls, bool visible)
    {
        foreach (var control in controls)
        {
            if (_fieldHosts.TryGetValue(control, out var host))
            {
                host.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (host.Parent is Grid rowGrid)
                {
                    var anyChildVisible = rowGrid.Children.Cast<UIElement>().Any(c => c.Visibility == Visibility.Visible);
                    rowGrid.Visibility = anyChildVisible ? Visibility.Visible : Visibility.Collapsed;
                }
            }
        }
    }

    private Button ActionButton(string text, Func<Task> action)
    {
        var button = new Button { Content = text, Margin = new Thickness(2, 0, 2, 0) };
        button.Click += async (_, _) =>
        {
            try { await action(); }
            catch (Exception ex)
            {
                _status.Text = ex.Message;
                _log($"[通信管理] {text}失败: {ex.Message}");
            }
        };
        return button;
    }

    private void RefreshDeviceList(CommDevice? selected)
    {
        _items = _devices.Select(d => new DeviceItem(d) { IsConnected = LinkOf(d) is not null }).ToList();
        _deviceList.ItemsSource = null;
        _deviceList.ItemsSource = _items;
        _deviceList.SelectedItem = selected is null ? null : _items.FirstOrDefault(i => ReferenceEquals(i.Device, selected));
        if (selected is null && _items.Count > 0) _deviceList.SelectedIndex = 0;
    }

    private void DeviceList_SelectionChanged(object sender, SelectionChangedEventArgs e) => LoadSelectedToFields();

    private CommDevice? SelectedDevice => (_deviceList.SelectedItem as DeviceItem)?.Device;

    private void UpdateParamDeviceHeader()
    {
        var device = SelectedDevice;
        _paramDeviceHeader.Text = device is null ? "当前编辑：（未选择设备）" : $"当前编辑：{device.Display}";
    }

    private void LoadSelectedToFields()
    {
        var device = SelectedDevice;
        UpdateParamDeviceHeader();
        if (device is null)
        {
            _name.Text = "";
            _host.Text = "";
            _port.Text = "";
            _serialPortName.Text = "";
            _baudRate.Text = "";
            _dataBits.Text = "";
            _terminator.Text = "";
            return;
        }

        _name.Text = device.Name;
        _protocol.SelectedIndex = Math.Max(0, Array.IndexOf(Protocols, device.Protocol));
        _host.Text = device.Host;
        _port.Text = device.Port.ToString(CultureInfo.InvariantCulture);
        _serialPortName.Text = device.SerialPortName;
        _baudRate.Text = device.BaudRate.ToString(CultureInfo.InvariantCulture);
        _dataBits.Text = device.DataBits.ToString(CultureInfo.InvariantCulture);
        _parity.SelectedItem = DisplayParity(device.Parity);
        _stopBits.SelectedItem = DisplayStopBits(device.StopBits);
        _autoReconnect.IsChecked = device.AutoReconnect;
        _terminator.Text = device.Terminator;
        RefreshProtocolFields();
    }

    private void FillDeviceFromFields(CommDevice device)
    {
        device.Name = string.IsNullOrWhiteSpace(_name.Text) ? "未命名设备" : _name.Text.Trim();
        device.Protocol = _protocol.SelectedItem as string ?? "TCP客户端";
        device.Host = _host.Text.Trim();
        device.Port = (int)Number(_port.Text, 502);
        device.SerialPortName = string.IsNullOrWhiteSpace(_serialPortName.Text) ? "COM1" : _serialPortName.Text.Trim().ToUpperInvariant();
        device.BaudRate = (int)Number(_baudRate.Text, 9600);
        device.DataBits = (int)Number(_dataBits.Text, 8);
        device.Parity = StoredParity(_parity.SelectedItem as string);
        device.StopBits = StoredStopBits(_stopBits.SelectedItem as string);
        device.AutoReconnect = _autoReconnect.IsChecked == true;
        device.Terminator = _terminator.Text;
    }

    private Task AddDeviceAsync()
    {
        var device = new CommDevice { Name = $"设备{_devices.Count + 1}" };
        _devices.Add(device);
        _store?.Save(_devices);
        RefreshDeviceList(device);
        _status.Text = $"已新建「{device.Name}」（默认 TCP客户端，请确认参数后保存或连接）";
        return Task.CompletedTask;
    }

    private Task DeleteDeviceAsync()
    {
        if (SelectedDevice is not { } device)
        {
            _status.Text = "请先在左侧列表选择要删除的设备";
            return Task.CompletedTask;
        }

        DisconnectDevice(device);
        _devices.Remove(device);
        _store?.Save(_devices);
        RefreshDeviceList(null);
        _status.Text = $"已删除设备：{device.Name}";
        return Task.CompletedTask;
    }

    private Task SaveDeviceAsync()
    {
        if (SelectedDevice is not { } device)
        {
            _status.Text = "请先选择设备";
            return Task.CompletedTask;
        }

        FillDeviceFromFields(device);
        UpdateParamDeviceHeader();
        _store?.Save(_devices);
        _status.Text = $"设备配置已保存：{device.Name}";
        _log($"[通信管理] 设备已保存: {device.Name} ({DescribeDevice(device)})");
        return Task.CompletedTask;
    }

    private Task ConnectAsync()
    {
        if (SelectedDevice is not { } device)
        {
            _status.Text = "请先选择设备";
            return Task.CompletedTask;
        }
        return ConnectDeviceCoreAsync(device);
    }

    private async Task ConnectDeviceCoreAsync(CommDevice device)
    {
        FillDeviceFromFields(device);
        UpdateParamDeviceHeader();
        _store?.Save(_devices);
        if (string.Equals(device.Protocol, "ModBus通信", StringComparison.Ordinal))
        {
            _status.Text = "ModBus通信 暂未启用（待现场 PLC 协议确认）";
            return;
        }
        if (string.Equals(device.Protocol, "TCP客户端", StringComparison.Ordinal) && string.IsNullOrWhiteSpace(device.Host))
        {
            _status.Text = "目标 IP 不能为空（TCP客户端 需指定对端地址）";
            return;
        }
        if (_commRuntime?.IsHeld(device.Name) == true)
        {
            _status.Text = $"设备「{device.Name}」正被流程中的发送/接收数据节点占用，请先停用对应节点";
            _log($"[通信管理] 拒绝连接 {device.Name}: 设备被方案的发送/接收数据节点占用");
            return;
        }

        DisconnectDevice(device);
        var link = CommLinkFactory.Create(device);
        link.TextReceived = text => AppendReceive($"<< {text}");
        link.StatusChanged = text =>
        {
            AppendReceive($"-- {text}");
            SetStatus($"{device.Name}: {text}");
        };
        link.LinkClosed = text =>
        {
            AppendReceive($"-- {text}");
            SetStatus($"{device.Name}: {text}");
        };
        link.SetTerminator(device.Terminator);
        SetStatus($"{device.Name}（{DescribeDevice(device)}）连接中…");
        try
        {
            await link.StartAsync(device);
        }
        catch (Exception ex)
        {
            link.Dispose();
            SetStatus($"{device.Name} 连接失败: {ex.Message}");
            throw;
        }

        _connected.Add((device, link));
        MarkConnected(device, true);
        _log($"[通信管理] {device.Name} 已启动（{DescribeDevice(device)}）");
    }

    private static string DescribeDevice(CommDevice device) => device.Protocol switch
    {
        "TCP服务端" => $"TCP服务端 监听:{device.Port}",
        "UDP" => $"UDP 本地:{device.Port} → {device.Host}:{device.Port}",
        "串口" => $"串口 {device.SerialPortName} @{device.BaudRate}",
        _ => $"TCP客户端 {device.Host}:{device.Port}",
    };

    private Task DisconnectAsync()
    {
        if (SelectedDevice is not { } device)
        {
            _status.Text = "请先选择设备";
            return Task.CompletedTask;
        }

        DisconnectDevice(device);
        _status.Text = $"{device.Name} 已断开";
        _log($"[通信管理] 通信设备已断开: {device.Name}");
        return Task.CompletedTask;
    }

    private async Task SendAsync()
    {
        if (SelectedDevice is not { } device)
        {
            _status.Text = "请先选择设备";
            return;
        }

        var link = LinkOf(device);
        if (link is null)
        {
            _status.Text = $"{device.Name} 未连接，请先开启设备连接";
            return;
        }

        await link.SendTextAsync(_sendText.Text);
        AppendReceive($">> {_sendText.Text}");
        _status.Text = $"已发送至 {device.Name}: {_sendText.Text}";
    }

    private void AppendReceive(string line)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => AppendReceive(line));
            return;
        }

        _receiveLog.Items.Add($"[{DateTime.Now:HH:mm:ss.fff}] {line}");
        while (_receiveLog.Items.Count > 200) _receiveLog.Items.RemoveAt(0);
        if (_receiveLog.Items.Count > 0) _receiveLog.ScrollIntoView(_receiveLog.Items[^1]);
    }

    private static string DisplayParity(string? stored) => stored?.Trim() switch
    {
        "Even" => "偶校验",
        "Odd" => "奇校验",
        _ => "无校验",
    };

    private static string StoredParity(string? display) => display switch
    {
        "偶校验" => "Even",
        "奇校验" => "Odd",
        _ => "None",
    };

    private static string DisplayStopBits(string? stored) =>
        string.Equals(stored, "Two", StringComparison.OrdinalIgnoreCase) ? "2 位" : "1 位";

    private static string StoredStopBits(string? display) =>
        string.Equals(display, "2 位", StringComparison.Ordinal) ? "Two" : "One";

    private static double Number(string? value, double fallback) =>
        double.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : fallback;

    protected override void OnClosed(EventArgs e)
    {
        DisposeAllLinks();
        base.OnClosed(e);
    }
}
