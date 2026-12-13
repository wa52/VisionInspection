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
            menu.Icon ??= UiIcon.Create("Flow", 16);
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
        var kind = label.Trim() switch
        {
            "浏览" or "…" or "..." => "Open",
            "上移" => "Up", "下移" => "Down",
            "删除" or "删除此节点" => "Delete", "×" => "Close",
            "+ 添加条件" or "新建检测项" or "添加" or "新建" => "Plus",
            "确定" or "应用" or "保存" => "Check",
            "刷新" or "刷新设备" => "Loop",
            "连接" or "断开" or "断开连接" => "Connect",
            "开始预览" or "单次采集" or "软触发" => "Camera",
            "取消" or "关闭" => "Close",
            "执行" or "测试输出脉冲（按当前参数）" or "对打分目录开始打分" => "Play",
            "清除本节点 ROI（全图检测）" or "清空" => "Clear",
            "重绘选中项" => "Region",
            "检测项管理（本节点）" or "创建模板（轮廓建模）" or "字符训练（建字模）" or "创建基准" => "Settings",
            _ => null
        };
        if (kind == null) return;
        button.ToolTip ??= label;
        AutomationProperties.SetName(button, label);
        button.Content = UiIcon.Create(kind);
        button.Width = 34; button.Height = 32; button.MinHeight = 32;
        button.Padding = new Thickness(6);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        if (kind == "Delete")
        {
            button.Background = Brushes.Transparent;
            button.Foreground = Application.Current?.TryFindResource("NgBrush") as Brush ?? Brushes.Firebrick;
        }
    }
}
