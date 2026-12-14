using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Models;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace VisionInspection;

/// <summary>
/// 轮廓模板建模工作台（独立于主图像区）：
/// 选模板图 → 拖拽框选模板区域 → 设基准点（默认区域中心，可切换模式点击指定）
/// → 调 sigma/对比度 → 提取预览（轮廓点覆盖）→ 橡皮擦除噪点 → 保存到模板目录。
/// </summary>
public sealed class ContourTemplateDialog : System.Windows.Window
{
    private readonly MainWindow _main;
    private readonly RecipeNode _node;
    private readonly NodeParamDialog? _hostDialog;

    private readonly TextBox _imagePathBox = new();
    private readonly Canvas _canvas = new()
    {
        Background = new SolidColorBrush(Color.FromRgb(22, 26, 32)),
        ClipToBounds = true
    };
    private readonly TextBox _sigmaBox = new() { Text = "1.0" };
    private readonly TextBox _contrastBox = new() { Text = "30" };
    private readonly TextBox _levelsBox = new() { Text = "0" };
    private readonly TextBox _dirBox = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
    private readonly RadioButton _roiMode = new() { GroupName = "ctm", IsChecked = true };
    private readonly RadioButton _refMode = new() { GroupName = "ctm" };
    private readonly RadioButton _eraseMode = new() { GroupName = "ctm" };
    private readonly ComboBox _upstreamCombo = new();
    private readonly TextBox _eraseRadiusBox = new() { Text = "20", Width = 54 };

    private readonly List<(WpfRect? Roi, WpfPoint? Ref, ShapeTemplate? Preview)> _undo = new();
    private readonly List<(WpfRect? Roi, WpfPoint? Ref, ShapeTemplate? Preview)> _redo = new();
    private bool _erasing;

    private readonly Ellipse _eraseCursor = new()
    {
        Stroke = Brushes.Gold,
        StrokeThickness = 1.2,
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };

    private readonly List<Polyline> _eraseTrails = new();
    private Polyline? _activeTrail;
    private System.Windows.Point _lastMouseCanvas;
    private readonly StackPanel _emptyOverlay = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false
    };

    private Mat? _image;
    private BitmapSource? _displayBitmap;
    private double _viewScale = 1.0;
    private double _offsetX;
    private double _offsetY;
    private WpfRect? _roi;
    private WpfPoint? _ref;
    private WpfPoint? _dragStart;
    private ShapeTemplate? _preview;
    private bool _previewDirty;

    private static Brush ResBrush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Black;

    private double CanvasW => _canvas.ActualWidth > 10 ? _canvas.ActualWidth : 560;
    private double CanvasH => _canvas.ActualHeight > 10 ? _canvas.ActualHeight : 420;

    public ContourTemplateDialog(MainWindow main, RecipeNode node, NodeParamDialog? hostDialog)
    {
        _main = main;
        _node = node;
        _hostDialog = hostDialog;

        Title = $"轮廓模板建模 — {node.Name}";
        Width = 960;
        Height = 660;
        MinWidth = 840;
        MinHeight = 560;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ResBrush("BgBrush");

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var headerBar = new Border { Style = (Style)Application.Current.Resources["DialogHeaderBar"] };
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = $"轮廓模板建模 · {node.Name}", FontSize = 14.5, FontWeight = FontWeights.SemiBold });
        titles.Children.Add(new TextBlock
        {
            Text = "框选目标轮廓区域 → 校验或调整匹配基准点 → 提取金字塔边缘并擦除背景干扰点",
            FontSize = 11.5,
            Foreground = ResBrush("MutedTextBrush"),
            Margin = new Thickness(0, 2, 0, 0)
        });
        headerBar.Child = titles;
        root.Children.Add(headerBar);

        var body = new Grid { Margin = new Thickness(12, 10, 12, 10) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });

        var viewportCard = new Border { Style = (Style)Application.Current.Resources["Card"] };
        var viewportGrid = new Grid();
        viewportGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        viewportGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var toolBar = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush"),
            BorderBrush = ResBrush("BorderBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 6, 10, 6)
        };
        var toolDock = new DockPanel();
        var rightTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        rightTools.Children.Add(new TextBlock { Text = "擦除半径", FontSize = 11.5, Foreground = ResBrush("SecondaryTextBrush"), Margin = new Thickness(0, 0, 6, 0) });
        rightTools.Children.Add(_eraseRadiusBox);
        rightTools.Children.Add(new Border { Width = 1, Height = 18, Background = ResBrush("BorderBrush"), Margin = new Thickness(8, 0, 6, 0) });
        rightTools.Children.Add(IconToolButton("Undo", "撤销上一步（支持 50 步回退）", UndoStep));
        rightTools.Children.Add(IconToolButton("Redo", "重做", RedoStep));
        DockPanel.SetDock(rightTools, Dock.Right);
        toolDock.Children.Add(rightTools);

        var modeRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        ConfigureModeRadio(_roiMode, "Region", "框选区域");
        ConfigureModeRadio(_refMode, "Crosshair", "设定基准点");
        ConfigureModeRadio(_eraseMode, "Clear", "擦除干扰点");
        modeRow.Children.Add(_roiMode);
        modeRow.Children.Add(_refMode);
        modeRow.Children.Add(_eraseMode);
        toolDock.Children.Add(modeRow);
        toolBar.Child = toolDock;
        viewportGrid.Children.Add(toolBar);

        var canvasHost = new Grid { Background = new SolidColorBrush(Color.FromRgb(22, 26, 32)) };
        canvasHost.Children.Add(_canvas);
        _emptyOverlay.Children.Add(new TextBlock
        {
            Text = "未载入建模图像",
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        _emptyOverlay.Children.Add(new TextBlock
        {
            Text = "请在右侧选择上游节点执行图，或浏览本地样本图像",
            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            FontSize = 11.5,
            Margin = new Thickness(0, 4, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center
        });
        canvasHost.Children.Add(_emptyOverlay);
        _canvas.SizeChanged += (_, _) =>
        {
            if (_image != null)
            {
                ComputeViewTransform();
                Redraw();
            }
        };
        Grid.SetRow(canvasHost, 1);
        viewportGrid.Children.Add(canvasHost);
        viewportCard.Child = viewportGrid;
        body.Children.Add(viewportCard);

        var sidePanel = new StackPanel();
        BuildRightInspector(sidePanel);
        var sideScroll = new ScrollViewer
        {
            Content = sidePanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetColumn(sideScroll, 2);
        body.Children.Add(sideScroll);

        Grid.SetRow(body, 1);
        root.Children.Add(body);

        var footer = new Border { Style = (Style)Application.Current.Resources["DialogFooterBar"] };
        _status.Foreground = ResBrush("SecondaryTextBrush");
        _status.Text = "就绪：请先载入模板图像并框选目标轮廓区域";
        footer.Child = _status;
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        Content = root;

        _canvas.MouseLeftButtonDown += Canvas_MouseLeftButtonDown;
        _canvas.MouseMove += Canvas_MouseMove;
        _canvas.MouseLeftButtonUp += Canvas_MouseLeftButtonUp;
        _canvas.MouseLeave += (_, _) => _eraseCursor.Visibility = Visibility.Collapsed;
        _eraseRadiusBox.TextChanged += (_, _) => UpdateEraseCursor(_lastMouseCanvas);
        _sigmaBox.TextChanged += (_, _) => _previewDirty = true;
        _contrastBox.TextChanged += (_, _) => _previewDirty = true;
        _levelsBox.TextChanged += (_, _) => _previewDirty = true;

        _dirBox.Text = node.Params.GetValueOrDefault("model_dir") ?? "";
        if (string.IsNullOrWhiteSpace(_dirBox.Text))
        {
            var autoDir = _main.GetRecipeTemplateDir(node.Name);
            if (autoDir != null) _dirBox.Text = autoDir;
        }
        TryRestoreExistingTemplate();
        Redraw();
        Closed += (_, _) => _image?.Dispose();

        void BuildRightInspector(StackPanel host)
        {
            var sourceStack = new StackPanel();
            sourceStack.Children.Add(FieldLabel("上游节点执行图像", top: 0));
            _upstreamCombo.ItemsSource = _main.GetUpstreamNodeNames(node);
            if (_upstreamCombo.Items.Count > 0) _upstreamCombo.SelectedIndex = _upstreamCombo.Items.Count - 1;
            sourceStack.Children.Add(_upstreamCombo);
            var btnUpstream = new Button { Content = "使用该节点图像", Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            btnUpstream.Click += (_, _) => UseUpstreamImage();
            sourceStack.Children.Add(btnUpstream);

            sourceStack.Children.Add(new Border { Height = 1, Background = ResBrush("BorderSubtleBrush"), Margin = new Thickness(0, 10, 0, 8) });
            sourceStack.Children.Add(FieldLabel("或加载本地模板图", top: 0));
            var fileDock = new DockPanel();
            var browseImgBtn = new Button { Content = "浏览", Margin = new Thickness(6, 0, 0, 0) };
            browseImgBtn.Click += (_, _) => BrowseImage();
            DockPanel.SetDock(browseImgBtn, Dock.Right);
            fileDock.Children.Add(browseImgBtn);
            fileDock.Children.Add(_imagePathBox);
            sourceStack.Children.Add(fileDock);
            var loadImgBtn = new Button { Content = "加载", Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            loadImgBtn.Click += (_, _) => LoadImage();
            sourceStack.Children.Add(loadImgBtn);
            host.Children.Add(SectionCard("1. 模板图像来源", sourceStack));

            var paramStack = new StackPanel();
            var twoCol = new Grid();
            twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var c1 = new StackPanel();
            c1.Children.Add(FieldLabel("高斯滤波 Sigma", top: 0));
            c1.Children.Add(_sigmaBox);
            var c2 = new StackPanel();
            c2.Children.Add(FieldLabel("建模边缘阈值", top: 0));
            c2.Children.Add(_contrastBox);
            Grid.SetColumn(c2, 2);
            twoCol.Children.Add(c1);
            twoCol.Children.Add(c2);
            paramStack.Children.Add(twoCol);

            paramStack.Children.Add(FieldLabel("金字塔层数 (0 = 自动计算)", top: 8));
            paramStack.Children.Add(_levelsBox);

            var extractBtn = new Button { Content = "提取预览", Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            extractBtn.Click += (_, _) => ExtractPreview();
            paramStack.Children.Add(extractBtn);
            host.Children.Add(SectionCard("2. 边缘提取参数", paramStack));

            var saveStack = new StackPanel();
            saveStack.Children.Add(FieldLabel("模板保存目录 (默认随方案自动管理)", top: 0));
            var dirDock = new DockPanel();
            var browseDirBtn = new Button { Content = "浏览", Margin = new Thickness(6, 0, 0, 0) };
            browseDirBtn.Click += (_, _) => BrowseDir();
            DockPanel.SetDock(browseDirBtn, Dock.Right);
            dirDock.Children.Add(browseDirBtn);
            dirDock.Children.Add(_dirBox);
            saveStack.Children.Add(dirDock);

            var saveBtn = new Button { Content = "保存模板", Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            saveBtn.Click += (_, _) => SaveTemplate();
            saveStack.Children.Add(saveBtn);
            host.Children.Add(SectionCard("3. 保存并应用模板", saveStack, isLast: true));
        }
    }

    private static TextBlock FieldLabel(string text, double top = 8) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = ResBrush("SecondaryTextBrush"),
        Margin = new Thickness(0, top, 0, 4)
    };

    private static Border SectionCard(string title, UIElement content, bool isLast = false)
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
            Padding = new Thickness(11, 6, 11, 6),
            Child = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 12.5 }
        });
        stack.Children.Add(new Border { Padding = new Thickness(11, 9, 11, 11), Child = content });
        card.Child = stack;
        return card;
    }

    private static Button IconToolButton(string iconKind, string tooltip, Action onClick)
    {
        var btn = new Button
        {
            Style = (Style)Application.Current.Resources["IconButton"],
            Content = UiIcon.Create(iconKind, 15),
            Width = 28,
            Height = 28,
            MinHeight = 28,
            Margin = new Thickness(2, 0, 0, 0),
            ToolTip = tooltip
        };
        System.Windows.Automation.AutomationProperties.SetName(btn, tooltip);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static void ConfigureModeRadio(RadioButton rb, string iconKind, string label)
    {
        rb.Style = (Style)Application.Current.Resources["SegmentedRadio"];
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = UiIcon.Create(iconKind, 14);
        icon.Margin = new Thickness(0, 0, 5, 0);
        sp.Children.Add(icon);
        sp.Children.Add(new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        rb.Content = sp;
    }

    private void TryRestoreExistingTemplate()
    {
        var dir = _main.ResolveModelDir(_dirBox.Text.Trim());
        if (dir is null || !File.Exists(System.IO.Path.Combine(dir, "shape_template.json"))) return;
        try
        {
            var template = ShapeTemplate.Load(dir);
            _sigmaBox.Text = template.Sigma.ToString("0.###");
            _contrastBox.Text = template.MinContrast.ToString("0.###");
            var sourcePath = System.IO.Path.Combine(dir, "source_image.png");
            if (!File.Exists(sourcePath))
            {
                SetStatus($"已回填现有模板参数（Sigma={template.Sigma:0.###} / 边缘阈值={template.MinContrast:0.###}），如需重提轮廓请重新载入来源图");
                return;
            }
            var mat = Cv2.ImDecode(File.ReadAllBytes(sourcePath), ImreadModes.Color);
            if (mat.Empty()) { mat.Dispose(); return; }
            _image?.Dispose();
            _image = mat;
            _displayBitmap = MatToBitmapSource(mat);
            if (template.RoiW >= 2 && template.RoiH >= 2)
                _roi = new WpfRect(template.RoiX, template.RoiY, template.RoiW, template.RoiH);
            _ref = new WpfPoint(template.RoiX + template.ReferenceX, template.RoiY + template.ReferenceY);
            _preview = template;
            _previewDirty = false;
            ClearEraseTrails();
            ComputeViewTransform();
            Redraw();
            SetStatus($"已加载现有模板（{template.Levels} 层 / {template.LevelPoints.FirstOrDefault()?.Count ?? 0} 点）：可直接调参 → 提取预览 → 保存模板");
        }
        catch (Exception ex)
        {
            SetStatus($"加载现有模板失败: {ex.Message}", true);
        }
    }

    private void UseUpstreamImage()
    {
        if (_upstreamCombo.SelectedItem is not string name)
        {
            SetStatus("请先选择上游节点（需排在本节点之前）", true);
            return;
        }
        if (!_main.TryGetNodeThumb(name, out var bmp))
        {
            SetStatus($"节点「{name}」暂无执行图像，请先在主窗口执行一次流程", true);
            return;
        }
        var mat = BitmapSourceToMat(bmp);
        if (mat is null)
        {
            SetStatus("节点图像转换失败", true);
            return;
        }
        _image?.Dispose();
        _image = mat;
        _displayBitmap = MatToBitmapSource(mat);
        _roi = null;
        _ref = null;
        _preview = null;
        ClearEraseTrails();
        ComputeViewTransform();
        Redraw();
        SetStatus($"已载入节点「{name}」图像 ({mat.Width}×{mat.Height})，请在左侧视口拖拽框选模板区域");
    }

    private static Mat? BitmapSourceToMat(BitmapSource bmp)
    {
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            var mat = Cv2.ImDecode(ms.ToArray(), ImreadModes.Color);
            return mat.Empty() ? null : mat;
        }
        catch { return null; }
    }

    private void BrowseImage()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择模板图像",
            Filter = "图像文件|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|全部文件|*.*",
        };
        if (dlg.ShowDialog(this) == true)
        {
            _imagePathBox.Text = dlg.FileName;
            LoadImage();
        }
    }

    private void BrowseDir()
    {
        var dlg = new OpenFolderDialog { Title = "选择模板保存目录" };
        if (dlg.ShowDialog(this) == true) _dirBox.Text = dlg.FolderName;
    }

    private void LoadImage()
    {
        var path = _imagePathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            SetStatus("图像文件不存在", true);
            return;
        }
        try
        {
            var bytes = File.ReadAllBytes(path);
            var mat = Cv2.ImDecode(bytes, ImreadModes.Color);
            if (mat.Empty()) { mat.Dispose(); SetStatus("图像解码失败", true); return; }
            _image?.Dispose();
            _image = mat;
            _displayBitmap = MatToBitmapSource(mat);
            _roi = null;
            _ref = null;
            _preview = null;
            ClearEraseTrails();
            ComputeViewTransform();
            Redraw();
            SetStatus($"已加载图像 ({mat.Width}×{mat.Height})，请在视口拖拽框选模板区域");
        }
        catch (Exception ex)
        {
            SetStatus($"加载失败: {ex.Message}", true);
        }
    }

    private void ComputeViewTransform()
    {
        if (_image is null) return;
        var cw = Math.Max(64, CanvasW - 16);
        var ch = Math.Max(64, CanvasH - 16);
        _viewScale = Math.Min(cw / _image.Width, ch / _image.Height);
        _offsetX = (CanvasW - _image.Width * _viewScale) / 2.0;
        _offsetY = (CanvasH - _image.Height * _viewScale) / 2.0;
    }

    private WpfPoint? CanvasToImage(WpfPoint p)
    {
        if (_image is null) return null;
        var x = (p.X - _offsetX) / _viewScale;
        var y = (p.Y - _offsetY) / _viewScale;
        if (x < 0 || y < 0 || x >= _image.Width || y >= _image.Height) return null;
        return new WpfPoint(x, y);
    }

    private WpfPoint ImageToCanvas(WpfPoint p) =>
        new(_offsetX + p.X * _viewScale, _offsetY + p.Y * _viewScale);

    private void Canvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_image is null) return;
        var p = CanvasToImage(e.GetPosition(_canvas));
        if (p is null) return;
        if (_eraseMode.IsChecked == true)
        {
            if (_preview is null || _ref is null)
            {
                SetStatus("请先点击「提取轮廓预览」再使用擦除工具", true);
                return;
            }
            PushUndo();
            _erasing = true;
            _canvas.CaptureMouse();
            _activeTrail = new Polyline
            {
                Stroke = new SolidColorBrush(Color.FromArgb(110, 239, 68, 68)),
                StrokeThickness = Math.Max(2, 2 * EraseRadius() * _viewScale),
                IsHitTestVisible = false,
            };
            _activeTrail.Points.Add(e.GetPosition(_canvas));
            EraseAt(p.Value);
            return;
        }
        if (_refMode.IsChecked == true)
        {
            PushUndo();
            _ref = p;
            _preview = null;
            Redraw();
            SetStatus($"基准点已更新至 ({p.Value.X:F0}, {p.Value.Y:F0})，请点击「提取轮廓预览」");
            return;
        }
        PushUndo();
        _dragStart = p;
        _canvas.CaptureMouse();
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        _lastMouseCanvas = e.GetPosition(_canvas);
        UpdateEraseCursor(_lastMouseCanvas);
        if (_erasing)
        {
            var ep = CanvasToImage(_lastMouseCanvas);
            if (ep is not null)
            {
                _activeTrail?.Points.Add(_lastMouseCanvas);
                EraseAt(ep.Value);
            }
            return;
        }
        if (_dragStart is null || _image is null) return;
        var p = CanvasToImage(e.GetPosition(_canvas));
        if (p is null) return;
        _roi = WpfRect.Inflate(new WpfRect(_dragStart.Value, p.Value), 0.5, 0.5);
        Redraw();
    }

    private void Canvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_erasing)
        {
            _erasing = false;
            _canvas.ReleaseMouseCapture();
            if (_activeTrail is not null)
            {
                _eraseTrails.Add(_activeTrail);
                _activeTrail = null;
            }
            return;
        }
        if (_dragStart is null) return;
        _canvas.ReleaseMouseCapture();
        var start = _dragStart.Value;
        _dragStart = null;
        var p = CanvasToImage(e.GetPosition(_canvas));
        if (p is null) { Redraw(); return; }
        var roi = new WpfRect(start, p.Value);
        if (roi.Width < 4 || roi.Height < 4)
        {
            _roi = null;
            Redraw();
            SetStatus("模板区域过小（至少 4×4 像素）", true);
            return;
        }
        _roi = roi;
        _ref = new WpfPoint(roi.X + roi.Width / 2, roi.Y + roi.Height / 2);
        _preview = null;
        Redraw();
        SetStatus($"已选定模板区域 {_roi.Value.Width:F0}×{_roi.Value.Height:F0}，基准点默认居中（可切「设定基准点」调整，或点「提取轮廓预览」）");
    }

    private void ExtractPreview()
    {
        if (_image is null || _roi is null || _ref is null)
        {
            SetStatus("请先载入图像并框选模板区域", true);
            return;
        }
        try
        {
            PushUndo();
            _preview = BuildTemplate();
            _previewDirty = false;
            ClearEraseTrails();
            var perLevel = string.Join("/", _preview.LevelPoints.Select(l => l.Count));
            Redraw();
            SetStatus($"轮廓提取完成：各层点数 {perLevel}。{DescribeTemplateQuality(_preview)}可切「擦除干扰点」修整后保存。");
        }
        catch (Exception ex)
        {
            SetStatus($"提取失败: {ex.Message}", true);
        }
    }

    private void ClearEraseTrails()
    {
        _eraseTrails.Clear();
        _activeTrail = null;
    }

    private double EraseRadius() => double.TryParse(_eraseRadiusBox.Text, out var r) && r > 0 ? r : 20;

    private void UpdateEraseCursor(System.Windows.Point pos)
    {
        if (_eraseMode.IsChecked != true || _image is null)
        {
            _eraseCursor.Visibility = Visibility.Collapsed;
            return;
        }
        var d = 2 * EraseRadius() * _viewScale;
        _eraseCursor.Width = d;
        _eraseCursor.Height = d;
        Canvas.SetLeft(_eraseCursor, pos.X - d / 2);
        Canvas.SetTop(_eraseCursor, pos.Y - d / 2);
        _eraseCursor.Visibility = Visibility.Visible;
    }

    private void EraseAt(WpfPoint imgPoint)
    {
        var preview = _preview!;
        var radius = EraseRadius();
        var r2 = radius * radius;
        var removed = 0;
        var refX = _ref!.Value.X;
        var refY = _ref!.Value.Y;
        for (var level = 0; level < preview.LevelPoints.Count; level++)
        {
            var scale = Math.Pow(2, level);
            preview.LevelPoints[level].RemoveAll(pt =>
            {
                var dx = refX + pt.X * scale - imgPoint.X;
                var dy = refY + pt.Y * scale - imgPoint.Y;
                if (dx * dx + dy * dy <= r2) { removed++; return true; }
                return false;
            });
        }
        if (removed > 0)
        {
            Redraw();
            SetStatus($"已擦除 {removed} 点（首层剩余 {preview.LevelPoints[0].Count} 点）；可按撤销恢复，确认后点「保存模板」");
        }
    }

    private (WpfRect? Roi, WpfPoint? Ref, ShapeTemplate? Preview) Snapshot() =>
        (_roi, _ref, _preview is null ? null : CloneTemplate(_preview));

    private void PushUndo()
    {
        _undo.Add(Snapshot());
        if (_undo.Count > 50) _undo.RemoveAt(0);
        _redo.Clear();
    }

    private void UndoStep()
    {
        if (_undo.Count == 0) { SetStatus("没有可撤销的操作"); return; }
        var current = Snapshot();
        var (roi, refPt, preview) = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(current);
        _roi = roi;
        _ref = refPt;
        _preview = preview;
        ClearEraseTrails();
        Redraw();
        SetStatus("已撤销上一步");
    }

    private void RedoStep()
    {
        if (_redo.Count == 0) { SetStatus("没有可重做的操作"); return; }
        var current = Snapshot();
        var (roi, refPt, preview) = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(current);
        _roi = roi;
        _ref = refPt;
        _preview = preview;
        ClearEraseTrails();
        Redraw();
        SetStatus("已重做");
    }

    private static ShapeTemplate CloneTemplate(ShapeTemplate t) => new()
    {
        ReferenceX = t.ReferenceX,
        ReferenceY = t.ReferenceY,
        Sigma = t.Sigma,
        MinContrast = t.MinContrast,
        MaxPointsPerLevel = t.MaxPointsPerLevel,
        RoiX = t.RoiX,
        RoiY = t.RoiY,
        RoiW = t.RoiW,
        RoiH = t.RoiH,
        LevelPoints = t.LevelPoints.Select(l => l.ToList()).ToList(),
    };

    private ShapeTemplate BuildTemplate()
    {
        var roi = _roi!.Value;
        var refAbs = _ref!.Value;
        if (!roi.Contains(refAbs)) throw new ArgumentException("基准点必须位于模板框选区域内");
        using var gray = new Mat();
        Cv2.CvtColor(_image!, gray, ColorConversionCodes.BGR2GRAY);
        var x = Math.Clamp((int)roi.X, 0, gray.Width - 2);
        var y = Math.Clamp((int)roi.Y, 0, gray.Height - 2);
        var w = Math.Clamp((int)roi.Width, 2, gray.Width - x);
        var h = Math.Clamp((int)roi.Height, 2, gray.Height - y);
        using var roiView = new Mat(gray, new OpenCvSharp.Rect(x, y, w, h));
        using var patch = roiView.Clone();
        var levels = int.TryParse(_levelsBox.Text, out var n) && n > 0 ? n : 8;
        var sigma = double.TryParse(_sigmaBox.Text, out var s) && s >= 0 ? s : 1.0;
        var contrast = double.TryParse(_contrastBox.Text, out var c) && c >= 0 ? c : 30;
        var template = ShapeTemplateBuilder.Build(
            patch, refAbs.X - x, refAbs.Y - y, sigma, contrast, levels, ShapeTemplateBuilder.DefaultMaxPoints);
        template.RoiX = x;
        template.RoiY = y;
        template.RoiW = w;
        template.RoiH = h;
        return template;
    }

    private static string DescribeTemplateQuality(ShapeTemplate template)
    {
        var points = template.LevelPoints.FirstOrDefault() ?? [];
        var cells = new HashSet<(int X, int Y)>();
        var width = Math.Max(1, template.RoiW);
        var height = Math.Max(1, template.RoiH);
        foreach (var point in points)
        {
            var x = Math.Clamp((int)Math.Floor((point.X + template.ReferenceX) / width * 4), 0, 3);
            var y = Math.Clamp((int)Math.Floor((point.Y + template.ReferenceY) / height * 4), 0, 3);
            cells.Add((x, y));
        }

        var coverage = cells.Count / 16.0;
        if (points.Count < 30) return $"质量提示：有效点仅 {points.Count} 个，建议调低建模边缘阈值。";
        if (coverage < 0.25) return $"质量提示：空间覆盖率 {coverage:P0}，建议扩大框选范围。";
        return $"质量良好：有效点 {points.Count} 个，空间覆盖率 {coverage:P0}。";
    }

    private void SaveTemplate()
    {
        var dir = _dirBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(dir))
        {
            SetStatus("请先填写模板保存目录", true);
            return;
        }
        try
        {
            var template = _preview is null || _previewDirty ? BuildTemplate() : _preview;
            if (template.LevelPoints.Count == 0 || template.LevelPoints.All(l => l.Count == 0))
                throw new InvalidDataException("模板无有效轮廓点，请降低边缘阈值或重新框选区域");
            template.Save(dir);
            _ = ShapeTemplate.Load(dir);
            if (_image is not null)
            {
                var bmpSource = MatToBitmapSource(_image);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bmpSource));
                using var ms = new MemoryStream();
                encoder.Save(ms);
                File.WriteAllBytes(System.IO.Path.Combine(dir, "source_image.png"), ms.ToArray());
            }
            _node.Params["model_dir"] = dir;
            _main.HotApplyParam(_node, "model_dir", dir);
            _preview = template;
            _previewDirty = false;
            _main.LogUi($"[轮廓匹配] 节点 {_node.Name}: 模板已保存 → {dir}（{template.LevelPoints.FirstOrDefault()?.Count ?? 0} 点/{template.Levels} 层），基准点 ({template.ReferenceX:F0},{template.ReferenceY:F0})");
            _hostDialog?.NotifyRoiChanged();
            SetStatus("模板已保存并同步至节点参数「模板目录」");
        }
        catch (Exception ex)
        {
            SetStatus($"保存失败: {ex.Message}", true);
        }
    }

    private void Redraw()
    {
        _canvas.Children.Clear();
        _emptyOverlay.Visibility = _image is null ? Visibility.Visible : Visibility.Collapsed;
        if (_image is null) return;
        _displayBitmap ??= MatToBitmapSource(_image);

        var imageElement = new Image
        {
            Source = _displayBitmap,
            Width = Math.Max(1, _image.Width * _viewScale),
            Height = Math.Max(1, _image.Height * _viewScale),
            Stretch = Stretch.Fill
        };
        _canvas.Children.Add(imageElement);
        Canvas.SetLeft(imageElement, _offsetX);
        Canvas.SetTop(imageElement, _offsetY);

        if (_roi is { } roi)
        {
            var tl = ImageToCanvas(new WpfPoint(roi.X, roi.Y));
            var rectElement = new Rectangle
            {
                Width = roi.Width * _viewScale,
                Height = roi.Height * _viewScale,
                Stroke = Brushes.LimeGreen,
                StrokeThickness = 1.6,
                IsHitTestVisible = false,
            };
            _canvas.Children.Add(rectElement);
            Canvas.SetLeft(rectElement, tl.X);
            Canvas.SetTop(rectElement, tl.Y);
        }

        if (_ref is { } reference)
        {
            var c = ImageToCanvas(reference);
            _canvas.Children.Add(new Line
            {
                X1 = c.X - 7, Y1 = c.Y, X2 = c.X + 7, Y2 = c.Y,
                Stroke = Brushes.Tomato, StrokeThickness = 1.6, IsHitTestVisible = false,
            });
            _canvas.Children.Add(new Line
            {
                X1 = c.X, Y1 = c.Y - 7, X2 = c.X, Y2 = c.Y + 7,
                Stroke = Brushes.Tomato, StrokeThickness = 1.6, IsHitTestVisible = false,
            });
        }

        if (_preview is { } preview && _ref is not null && preview.LevelPoints.Count > 0)
        {
            foreach (var p in preview.LevelPoints[0])
            {
                var c = ImageToCanvas(new WpfPoint(_ref.Value.X + p.X, _ref.Value.Y + p.Y));
                var dot = new Ellipse
                {
                    Width = 2,
                    Height = 2,
                    Fill = Brushes.Lime,
                    IsHitTestVisible = false,
                };
                _canvas.Children.Add(dot);
                Canvas.SetLeft(dot, c.X - 1);
                Canvas.SetTop(dot, c.Y - 1);
            }
        }

        foreach (var trail in _eraseTrails) _canvas.Children.Add(trail);
        if (_activeTrail is not null) _canvas.Children.Add(_activeTrail);
        _canvas.Children.Add(_eraseCursor);
    }

    private static BitmapSource MatToBitmapSource(Mat mat) =>
        UiExtensions.MatToBitmap(mat) ?? throw new InvalidDataException("图像位图转换失败");

    private void SetStatus(string text, bool isError = false)
    {
        _status.Text = text;
        _status.Foreground = isError ? ResBrush("NgBrush") : ResBrush("SecondaryTextBrush");
    }
}
