using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VisionInspection.Detection;
using VisionInspection.Models;

namespace VisionInspection;

/// <summary>
/// 节点参数弹窗（非模态、单实例）：每个节点的参数内容弹出独立窗口编辑。
/// 绘制 ROI 始终作用于本弹窗对应的节点，与左侧树的选中状态无关。
/// </summary>
public sealed class NodeParamDialog : Window
{
    private readonly MainWindow _main;
    private readonly StackPanel _root;
    private readonly TextBlock _heading = new();
    private readonly TextBlock _typeTag = new();
    private Button? _drawRoiButton;
    private TextBlock? _roiStatus;

    public RecipeNode Node { get; }

    public NodeParamDialog(MainWindow main, RecipeNode rn)
    {
        _main = main;
        Node = rn;

        Title = $"节点参数 — {rn.Name}";
        Width = 440;
        Height = 700;
        MinWidth = 380;
        MinHeight = 440;
        ShowInTaskbar = false;
        Owner = main;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var work = SystemParameters.WorkArea;
        Left = Math.Clamp(main.Left + main.ActualWidth - Width - 14, work.Left, Math.Max(work.Left, work.Right - Width));
        Top = Math.Clamp(main.Top + 76, work.Top, Math.Max(work.Top, work.Bottom - Height));
        Background = (Brush)Application.Current.Resources["PanelBrush"];

        var layout = new DockPanel();

        var headerBar = new Border
        {
            Background = (Brush)Application.Current.Resources["SurfaceRaisedBrush"],
            BorderBrush = (Brush)Application.Current.Resources["BorderBrush"],
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 11, 16, 11)
        };
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _heading.Text = rn.Name;
        _heading.FontSize = 14.5;
        _heading.FontWeight = FontWeights.SemiBold;
        _heading.TextTrimming = TextTrimming.CharacterEllipsis;
        _heading.ToolTip = rn.Name;
        headerGrid.Children.Add(_heading);

        var badgeBorder = new Border
        {
            Background = (Brush)Application.Current.Resources["SurfaceMutedBrush"],
            BorderBrush = (Brush)Application.Current.Resources["BorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _typeTag
        };
        _typeTag.FontSize = 11;
        _typeTag.Foreground = (Brush)Application.Current.Resources["SecondaryTextBrush"];
        _typeTag.Text = rn.Type;
        Grid.SetColumn(badgeBorder, 1);
        headerGrid.Children.Add(badgeBorder);

        headerBar.Child = headerGrid;
        DockPanel.SetDock(headerBar, Dock.Top);
        layout.Children.Add(headerBar);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        _root = new StackPanel { Margin = new Thickness(16, 12, 16, 16) };
        scroll.Content = _root;
        layout.Children.Add(scroll);
        Content = layout;

        Rebuild();
        Closed += (_, _) => _main.OnParamDialogClosed(this);
    }

    /// <summary>重建内容（节点重命名/结构变化/ROI 变化后调用）。</summary>
    internal void Rebuild()
    {
        Title = $"节点参数 — {Node.Name}";
        _heading.Text = Node.Name;
        _heading.ToolTip = Node.Name;
        _typeTag.Text = Node.Type;
        _root.Children.Clear();
        _main.BuildNodeEditor(Node, _root, this);
        UiInteractionPolicy.ApplyTree(_root);
    }

    /// <summary>由 BuildNodeEditor（弹窗模式）注册 ROI 控件引用。</summary>
    internal void RegisterRoiControls(Button drawRoiButton, TextBlock roiStatus)
    {
        _drawRoiButton = drawRoiButton;
        _roiStatus = roiStatus;
        SyncRoiUi();
    }

    /// <summary>绘制模式开/关后刷新按钮高亮与状态文字。</summary>
    internal void NotifyRoiDrawChanged() => SyncRoiUi();

    /// <summary>ROI 参数被图像区写入/删除后刷新（重建以同步 roi 文本框与按钮可用性）。</summary>
    internal void NotifyRoiChanged() => Rebuild();

    private void SyncRoiUi()
    {
        if (_drawRoiButton is null || _roiStatus is null) return;
        var active = _main.IsRoiDrawActive(Node);
        _drawRoiButton.Background = (Brush)(Application.Current.TryFindResource(active ? "AccentSoftBrush" : "PanelBrush") ?? Brushes.Transparent);
        _drawRoiButton.BorderBrush = (Brush)(Application.Current.TryFindResource(active ? "AccentBrush" : "InputBorderBrush") ?? Brushes.Gray);
        _drawRoiButton.Foreground = (Brush)(Application.Current.TryFindResource(active ? "AccentHoverBrush" : "TextBrush") ?? Brushes.Black);
        if (active)
        {
            _roiStatus.Text = "正在绘制：请在主窗口图像区拖拽画框（可连续画多个私有框），完成后再次点击「绘制区域」退出。";
            _roiStatus.Foreground = (Brush)(Application.Current.TryFindResource("AccentHoverBrush") ?? Brushes.RoyalBlue);
            return;
        }
        _roiStatus.Foreground = (Brush)(Application.Current.TryFindResource("MutedTextBrush") ?? Brushes.DimGray);
        var own = Node.Type == "CircleFind"
            ? NodeRings.Parse(Node.Params.GetValueOrDefault("own_rings")).Select(r => r.Name).ToList()
            : NodeRois.ParseOwn(Node.Params.GetValueOrDefault("own_rois")).Select(r => r.Name).ToList();
        _roiStatus.Text = own.Count > 0
            ? $"当前区域：{string.Join("、", own)}（主视口点击选中可移动/缩放/旋转，右键删除）"
            : "当前未限定区域（默认全图检测；点击右上角按钮可在主图像区绘制 ROI）";
    }
}
