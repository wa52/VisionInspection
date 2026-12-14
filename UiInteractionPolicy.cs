using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace VisionInspection;

public static class UiInteractionPolicy
{
    private static bool _initialized;

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnLoaded));
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => ApplyTree((DependencyObject)sender)));
    }

    public static void ApplyTree(DependencyObject root)
    {
        if (root is FrameworkElement element) OnLoaded(element, new RoutedEventArgs());
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) ApplyTree(VisualTreeHelper.GetChild(root, i));
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element) return;
        ToolTipService.SetInitialShowDelay(element, 1500);
        ToolTipService.SetBetweenShowDelay(element, 1500);
        ToolTipService.SetShowDuration(element, 10000);
        if (element is Button button) ApplyButton(button);
        else if (element is MenuItem menu && menu.Header is string header)
        {
            menu.Icon ??= UiIcon.Create("Flow", 15);
            menu.ToolTip ??= header;
            AutomationProperties.SetName(menu, header);
        }
    }

    public static void ApplyButton(Button button)
    {
        var label = button.Content as string ?? (button.Content as TextBlock)?.Text;
        if (label == null)
        {
            if (button.ToolTip is string help && string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)))
                AutomationProperties.SetName(button, help);
            return;
        }

        var trimmed = label.Trim();
        var compactIcon = trimmed switch
        {
            "浏览" or "…" or "..." => "Open",
            "上移" => "Up",
            "下移" => "Down",
            "×" => "Close",
            _ => null
        };

        if (compactIcon != null)
        {
            button.ToolTip ??= label;
            AutomationProperties.SetName(button, label);
            button.Content = UiIcon.Create(compactIcon, 14);
            button.Width = 28;
            button.Height = 28;
            button.MinHeight = 28;
            button.Padding = new Thickness(5);
            if (trimmed == "×")
            {
                button.Background = Brushes.Transparent;
                button.BorderBrush = Brushes.Transparent;
                button.Foreground = Application.Current?.TryFindResource("MutedTextBrush") as Brush ?? Brushes.DimGray;
            }
            return;
        }

        (string Kind, string ShortText, string Role)? spec = trimmed switch
        {
            "+ 添加条件" => ("Plus", "添加条件", "normal"),
            "新建检测项" => ("Plus", "新建检测项", "normal"),
            "添加" => ("Plus", "添加", "normal"),
            "新建" => ("Plus", "新建", "normal"),
            "删除" => ("Delete", "删除", "danger"),
            "删除此节点" => ("Delete", "删除节点", "danger"),
            "删除选中字模" => ("Delete", "删除选中样本", "danger"),
            "确定" => ("Check", "确定", "primary"),
            "应用" => ("Check", "应用", "primary"),
            "保存" => ("Save", "保存", "primary"),
            "保存设备" => ("Save", "保存配置", "primary"),
            "保存模板" => ("Save", "保存模板", "primary"),
            "保存字模" => ("Save", "保存字模", "primary"),
            "应用采集/触发参数" => ("Check", "应用采集与触发参数", "primary"),
            "应用 IO 输出配置" => ("Sliders", "应用 IO 配置", "normal"),
            "刷新" => ("Loop", "刷新", "normal"),
            "刷新设备" => ("Loop", "刷新设备", "normal"),
            "刷新相机" => ("Loop", "刷新相机", "normal"),
            "连接" => ("Connect", "连接", "normal"),
            "连接选中" => ("Connect", "连接相机", "primary"),
            "断开" or "断开连接" => ("Close", "断开", "normal"),
            "开始预览" => ("Play", "开始预览", "normal"),
            "停止预览" => ("Stop", "停止预览", "normal"),
            "单次采集" => ("Camera", "单次采集", "normal"),
            "软触发" => ("Pulse", "软触发", "normal"),
            "取消" => ("Close", "取消", "normal"),
            "关闭" => ("Close", "关闭", "normal"),
            "执行" => ("Play", "执行", "primary"),
            "发送" => ("Play", "发送", "primary"),
            "提取预览" => ("Crosshair", "提取轮廓预览", "normal"),
            "加载" => ("Image", "加载图像", "normal"),
            "使用该节点图像" => ("Image", "载入节点图像", "normal"),
            "同步参数到节点" => ("Check", "同步到节点", "normal"),
            "撤销擦除" => ("Undo", "撤销擦除", "normal"),
            "测试输出脉冲（按当前参数）" => ("Pulse", "测试输出脉冲", "normal"),
            "对打分目录开始打分" => ("Play", "批量目录打分", "normal"),
            "清除本节点 ROI（全图检测）" => ("Clear", "清除 ROI", "normal"),
            "清空" => ("Clear", "清空", "normal"),
            "重绘选中项" => ("Region", "重绘区域", "normal"),
            "检测项管理（本节点）" => ("Sliders", "检测项管理", "normal"),
            "创建模板（轮廓建模）" => ("Crosshair", "轮廓模板建模", "normal"),
            "字符训练（建字模）" => ("Settings", "字符训练建模", "normal"),
            "创建基准" => ("Crosshair", "采集当前基准", "normal"),
            _ => null
        };

        if (spec is not { } s) return;

        button.ToolTip ??= label;
        AutomationProperties.SetName(button, label);

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var icon = UiIcon.Create(s.Kind, 14);
        icon.Margin = new Thickness(0, 0, 5, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(icon);
        var textBlock = new TextBlock
        {
            Text = s.ShortText,
            VerticalAlignment = VerticalAlignment.Center,
        };
        textBlock.SetBinding(TextBlock.ForegroundProperty,
            new System.Windows.Data.Binding("Foreground")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Control), 1)
            });
        row.Children.Add(textBlock);

        button.Content = row;
        button.Width = double.NaN;
        button.Height = double.NaN;
        button.MinHeight = 28;
        button.Padding = new Thickness(10, 4, 10, 4);

        if (s.Role == "danger" && Application.Current?.TryFindResource("DangerButton") is Style dangerStyle)
        {
            button.ClearValue(Control.BackgroundProperty);
            button.ClearValue(Control.ForegroundProperty);
            button.ClearValue(Control.BorderBrushProperty);
            button.Style = dangerStyle;
        }
        else if (s.Role == "primary" && Application.Current?.TryFindResource("PrimaryButton") is Style primaryStyle)
        {
            button.Style = primaryStyle;
        }
    }
}
