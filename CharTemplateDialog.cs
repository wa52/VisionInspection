using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Models;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace VisionInspection;

/// <summary>
/// 字符训练建模工作台（字符识别节点专用）：
/// 样本图 → 拖框选中单个字符 → 调二值化/形态学预处理 → 32×48 归一化预览擦除修整 → 输入标签保存字模。
/// </summary>
public sealed class CharTemplateDialog : System.Windows.Window
{
    private readonly MainWindow _main;
    private readonly RecipeNode _node;
    private readonly NodeParamDialog? _hostDialog;

    private readonly TextBox _imagePathBox = new() { Width = 190 };
    private readonly Canvas _canvas = new()
    {
        Background = new SolidColorBrush(Color.FromRgb(22, 26, 32)),
        ClipToBounds = true
    };
    private readonly ComboBox _upstreamCombo = new() { Width = 170 };
    private readonly ComboBox _binMethodBox = new();
    private readonly TextBox _thresholdBox = new() { Text = "128" };
    private readonly ComboBox _polarityBox = new();
    private readonly TextBox _medianBox = new() { Text = "0" };
    private readonly TextBox _dilateBox = new() { Text = "0" };
    private readonly TextBox _erodeBox = new() { Text = "0" };
    private readonly TextBox _labelBox = new() { MaxLength = 16 };
    private readonly Image _previewImage = new()
    {
        Width = 96,
        Height = 144,
        Stretch = Stretch.Uniform,
        Cursor = Cursors.Cross,
        ToolTip = "归一化 32×48 字模预览（白=前景）。按住鼠标左键拖动可擦除边缘噪点",
    };
    private readonly TextBox _eraseRadiusBox = new() { Text = "1", ToolTip = "擦除笔半径（字模像素 0-8）" };
    private readonly TextBox _dirBox = new();
    private readonly ListBox _libList = new() { Height = 136 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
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
    private WpfRect? _charRect;
    private WpfPoint? _dragStart;
    private byte[]? _samplePixels;
    private readonly List<byte[]> _undoSamples = new();
    private bool _erasingSample;
    private List<(string Label, string Path)> _samples = new();

    private static Brush ResBrush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Black;

    private double CanvasW => _canvas.ActualWidth > 10 ? _canvas.ActualWidth : 540;
    private double CanvasH => _canvas.ActualHeight > 10 ? _canvas.ActualHeight : 400;

    public CharTemplateDialog(MainWindow main, RecipeNode node, NodeParamDialog? hostDialog)
    {
        _main = main;
        _node = node;
        _hostDialog = hostDialog;

        Title = $"字符训练建模 — {node.Name}";
        Width = 980;
        Height = 680;
        MinWidth = 860;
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
        titles.Children.Add(new TextBlock { Text = $"字符训练建模 · {node.Name}", FontSize = 14.5, FontWeight = FontWeights.SemiBold });
        titles.Children.Add(new TextBlock
        {
            Text = "在样本图上框选单个字符 → 实时预览二值化与形态学归一化字模 (32×48) → 修整噪点后存入字模库",
            FontSize = 11.5,
            Foreground = ResBrush("MutedTextBrush"),
            Margin = new Thickness(0, 2, 0, 0)
        });
        headerBar.Child = titles;
        root.Children.Add(headerBar);

        var body = new Grid { Margin = new Thickness(12, 10, 12, 10) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });

        var viewportCard = new Border { Style = (Style)Application.Current.Resources["Card"] };
        var viewportGrid = new Grid();
        viewportGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        viewportGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var sourceBar = new Border
        {
            Background = ResBrush("SurfaceRaisedBrush"),
            BorderBrush = ResBrush("BorderBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 6, 10, 6)
        };
        var sourceWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

        var nodeGroup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 12, 2) };
        nodeGroup.Children.Add(new TextBlock { Text = "节点图", FontSize = 12, Foreground = ResBrush("SecondaryTextBrush"), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        _upstreamCombo.ItemsSource = _main.GetUpstreamNodeNames(node);
        if (_upstreamCombo.Items.Count > 0) _upstreamCombo.SelectedIndex = _upstreamCombo.Items.Count - 1;
        nodeGroup.Children.Add(_upstreamCombo);
        var useNodeBtn = new Button { Content = "使用该节点图像", Margin = new Thickness(6, 0, 0, 0) };
        useNodeBtn.Click += (_, _) => UseUpstreamImage();
        nodeGroup.Children.Add(useNodeBtn);
        sourceWrap.Children.Add(nodeGroup);

        var fileGroup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) };
        fileGroup.Children.Add(new TextBlock { Text = "本地图", FontSize = 12, Foreground = ResBrush("SecondaryTextBrush"), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        fileGroup.Children.Add(_imagePathBox);
        var browseImgBtn = new Button { Content = "浏览", Margin = new Thickness(6, 0, 0, 0) };
        browseImgBtn.Click += (_, _) => BrowseImage();
        fileGroup.Children.Add(browseImgBtn);
        sourceWrap.Children.Add(fileGroup);

        sourceBar.Child = sourceWrap;
        viewportGrid.Children.Add(sourceBar);

        _emptyOverlay.Children.Add(new TextBlock
        {
            Text = "未载入字符样本图像",
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        _emptyOverlay.Children.Add(new TextBlock
        {
            Text = "请从上方载入上游节点执行图，或浏览本地图像文件",
            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            FontSize = 11.5,
            Margin = new Thickness(0, 4, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center
        });

        var canvasHost = new Grid { Background = new SolidColorBrush(Color.FromRgb(22, 26, 32)) };
        canvasHost.Children.Add(_canvas);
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

        var rightStack = new StackPanel();
        BuildRightPanels(rightStack);
        var rightScroll = new ScrollViewer
        {
            Content = rightStack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetColumn(rightScroll, 2);
        body.Children.Add(rightScroll);

        Grid.SetRow(body, 1);
        root.Children.Add(body);

        var footer = new Border { Style = (Style)Application.Current.Resources["DialogFooterBar"] };
        _status.Foreground = ResBrush("SecondaryTextBrush");
        _status.Text = "就绪：请先加载样本图像并在左侧视口拖拽框选单个字符";
        footer.Child = _status;
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        Content = root;

        void RefreshPreviewLive()
        {
            if (_image is not null && _charRect is { } cr) UpdatePreview(cr);
        }
        _binMethodBox.SelectionChanged += (_, _) => RefreshPreviewLive();
        _thresholdBox.TextChanged += (_, _) => RefreshPreviewLive();
        _polarityBox.SelectionChanged += (_, _) => RefreshPreviewLive();
        _medianBox.TextChanged += (_, _) => RefreshPreviewLive();
        _dilateBox.TextChanged += (_, _) => RefreshPreviewLive();
        _erodeBox.TextChanged += (_, _) => RefreshPreviewLive();

        _canvas.MouseLeftButtonDown += Canvas_MouseLeftButtonDown;
        _canvas.MouseMove += Canvas_MouseMove;
        _canvas.MouseLeftButtonUp += Canvas_MouseLeftButtonUp;
        _previewImage.MouseLeftButtonDown += Preview_MouseLeftButtonDown;
        _previewImage.MouseMove += Preview_MouseMove;
        _previewImage.MouseLeftButtonUp += Preview_MouseLeftButtonUp;
        Closed += (_, _) => _image?.Dispose();

        _binMethodBox.SelectedItem = node.Params.GetValueOrDefault("bin_method") is { Length: > 0 } bm && bm == "Otsu自动" ? "Otsu自动" : "固定阈值";
        _thresholdBox.Text = node.Params.GetValueOrDefault("threshold") is { Length: > 0 } th ? th : "128";
        _polarityBox.SelectedItem = node.Params.GetValueOrDefault("polarity") is { Length: > 0 } po && po == CharRecNode.PolarityDarkOnBright
            ? CharRecNode.PolarityDarkOnBright
            : CharRecNode.PolarityBrightOnDark;
        _medianBox.Text = node.Params.GetValueOrDefault("median") is { Length: > 0 } md ? md : "0";
        _dilateBox.Text = node.Params.GetValueOrDefault("dilate") is { Length: > 0 } dl ? dl : "0";
        _erodeBox.Text = node.Params.GetValueOrDefault("erode") is { Length: > 0 } er ? er : "0";
        _dirBox.Text = node.Params.GetValueOrDefault("model_dir") ?? "";
        if (string.IsNullOrWhiteSpace(_dirBox.Text))
        {
            var autoDir = _main.GetRecipeTemplateDir(node.Name);
            if (autoDir != null) _dirBox.Text = autoDir;
        }
        RefreshLibrary();
    }

    private void BuildRightPanels(StackPanel host)
    {
        _binMethodBox.ItemsSource = new[] { "固定阈值", "Otsu自动" };
        _polarityBox.ItemsSource = new[] { CharRecNode.PolarityBrightOnDark, CharRecNode.PolarityDarkOnBright };

        var preStack = new StackPanel();
        preStack.Children.Add(TwoColRow(WrapField("二值化方式", _binMethodBox), WrapField("固定阈值 (0-255)", _thresholdBox), top: 0));
        preStack.Children.Add(TwoColRow(WrapField("字符极性", _polarityBox), WrapField("中值滤波 (0-9)", _medianBox)));
        preStack.Children.Add(TwoColRow(WrapField("膨胀次数 (0-10)", _dilateBox), WrapField("腐蚀次数 (0-10)", _erodeBox)));
        var syncBtn = new Button
        {
            Content = "同步参数到节点",
            Margin = new Thickness(0, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            ToolTip = "把当前预处理参数热同步到字符识别节点，确保识别与训练一致"
        };
        syncBtn.Click += (_, _) => SyncParamsToNode();
        preStack.Children.Add(syncBtn);
        host.Children.Add(SectionCard("1. 图像预处理（与节点同步）", preStack));

        var sampleGrid = new Grid();
        sampleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sampleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        sampleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var previewFrame = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(22, 26, 32)),
            BorderBrush = ResBrush("BorderStrongBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(4),
            VerticalAlignment = VerticalAlignment.Top,
            Child = _previewImage
        };
        sampleGrid.Children.Add(previewFrame);

        var editCol = new StackPanel();
        editCol.Children.Add(WrapField("字符标签 (如 A / 0 / 扬)", _labelBox));
        var eraseField = WrapField("擦除笔半径 (字模像素)", _eraseRadiusBox);
        eraseField.Margin = new Thickness(0, 8, 0, 0);
        editCol.Children.Add(eraseField);
        var undoBtn = new Button { Content = "撤销擦除", Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
        undoBtn.Click += (_, _) => UndoErase();
        editCol.Children.Add(undoBtn);
        var saveBtn = new Button { Content = "保存字模", Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
        saveBtn.Click += (_, _) => SaveSample();
        editCol.Children.Add(saveBtn);
        Grid.SetColumn(editCol, 2);
        sampleGrid.Children.Add(editCol);
        host.Children.Add(SectionCard("2. 字模采样与像素修整 (32×48)", sampleGrid));

        var libStack = new StackPanel();
        libStack.Children.Add(new TextBlock { Text = "字模库目录", FontSize = 12, Foreground = ResBrush("SecondaryTextBrush"), Margin = new Thickness(0, 0, 0, 4) });
        var dirDock = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var browseDirBtn = new Button { Content = "浏览", Margin = new Thickness(6, 0, 0, 0) };
        browseDirBtn.Click += (_, _) => { BrowseDir(); RefreshLibrary(); };
        DockPanel.SetDock(browseDirBtn, Dock.Right);
        dirDock.Children.Add(browseDirBtn);
        dirDock.Children.Add(_dirBox);
        libStack.Children.Add(dirDock);

        libStack.Children.Add(new TextBlock { Text = "已存样本清单", FontSize = 12, Foreground = ResBrush("SecondaryTextBrush"), Margin = new Thickness(0, 0, 0, 4) });
        libStack.Children.Add(_libList);
        var delBtn = new Button { Content = "删除选中字模", Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        delBtn.Click += (_, _) => DeleteSelected();
        libStack.Children.Add(delBtn);
        host.Children.Add(SectionCard("3. 字模库管理", libStack, isLast: true));
    }

    private static StackPanel WrapField(string label, Control input)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = ResBrush("SecondaryTextBrush"), Margin = new Thickness(0, 0, 0, 4) });
        sp.Children.Add(input);
        return sp;
    }

    private static Grid TwoColRow(UIElement left, UIElement right, double top = 8)
    {
        var g = new Grid { Margin = new Thickness(0, top, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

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

    private void UseUpstreamImage()
    {
        if (_upstreamCombo.SelectedItem is not string name)
        {
            SetStatus("请先选择上游节点", true);
            return;
        }
        if (!_main.TryGetNodeThumb(name, out var bmp))
        {
            SetStatus($"节点「{name}」暂无执行图像，请先执行一次流程", true);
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
        _charRect = null;
        UpdatePreview(null);
        ComputeViewTransform();
        Redraw();
        SetStatus($"已载入节点「{name}」图像 ({mat.Width}×{mat.Height})，请拖拽框选单个字符");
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
            Title = "选择样本图像",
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
        var dlg = new OpenFolderDialog { Title = "选择字模库目录" };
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
            _charRect = null;
            UpdatePreview(null);
            ComputeViewTransform();
            Redraw();
            SetStatus($"已加载样本图 ({mat.Width}×{mat.Height})，请在视口框选单个字符");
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
        _dragStart = p;
        _canvas.CaptureMouse();
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is null || _image is null) return;
        var p = CanvasToImage(e.GetPosition(_canvas));
        if (p is null) return;
        _charRect = WpfRect.Inflate(new WpfRect(_dragStart.Value, p.Value), 0.5, 0.5);
        Redraw();
    }

    private void Canvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragStart is null) return;
        _canvas.ReleaseMouseCapture();
        _dragStart = null;
        if (_charRect is not { } cr) return;
        if (cr.Width < 3 || cr.Height < 3)
        {
            _charRect = null;
            UpdatePreview(null);
            Redraw();
            SetStatus("字符框选区域过小（至少 3×3 像素）", true);
            return;
        }
        UpdatePreview(cr);
        Redraw();
        SetStatus($"已提取字符区域 {cr.Width:F0}×{cr.Height:F0} → 归一化 {CharTemplateLibrary.NormW}×{CharTemplateLibrary.NormH}，请输入字符标签后点击「保存字模」");
    }

    private (double Threshold, bool Otsu, bool BrightOnDark, int Median, int Dilate, int Erode) ReadParams()
    {
        var otsu = (_binMethodBox.SelectedItem as string) == "Otsu自动";
        var bright = (_polarityBox.SelectedItem as string) != CharRecNode.PolarityDarkOnBright;
        var threshold = double.TryParse(_thresholdBox.Text, out var t) ? Math.Clamp(t, 0, 255) : 128;
        var median = int.TryParse(_medianBox.Text, out var m) ? Math.Clamp(m, 0, 9) : 0;
        var dilate = int.TryParse(_dilateBox.Text, out var d) ? Math.Clamp(d, 0, 10) : 0;
        var erode = int.TryParse(_erodeBox.Text, out var er) ? Math.Clamp(er, 0, 10) : 0;
        return (threshold, otsu, bright, median, dilate, erode);
    }

    private void SyncParamsToNode()
    {
        var (threshold, _, _, median, dilate, erode) = ReadParams();
        _node.Params["bin_method"] = (_binMethodBox.SelectedItem as string) ?? "固定阈值";
        _node.Params["threshold"] = threshold.ToString("0.#");
        _node.Params["polarity"] = (_polarityBox.SelectedItem as string) ?? CharRecNode.PolarityBrightOnDark;
        _node.Params["median"] = median.ToString();
        _node.Params["dilate"] = dilate.ToString();
        _node.Params["erode"] = erode.ToString();
        foreach (var (key, value) in _node.Params.Where(kv =>
                     kv.Key is "bin_method" or "threshold" or "polarity" or "median" or "dilate" or "erode"))
        {
            _main.HotApplyParam(_node, key, value);
        }
        _main.LogUi($"[字符训练] 节点 {_node.Name}: 预处理参数已同步（二值化={_node.Params["bin_method"]} 阈值={_node.Params["threshold"]} 极性={_node.Params["polarity"]} 中值={median} 膨胀={dilate} 腐蚀={erode}）");
        SetStatus("预处理参数已热同步至字符识别节点");
    }

    private void UpdatePreview(WpfRect? rect)
    {
        if (rect is null || _image is null)
        {
            _samplePixels = null;
            _previewImage.Source = null;
            return;
        }
        try
        {
            _samplePixels = ExtractSample(rect.Value);
            _undoSamples.Clear();
        }
        catch
        {
            _samplePixels = null;
        }
        RenderSample();
    }

    private void RenderSample()
    {
        if (_samplePixels is null) { _previewImage.Source = null; return; }
        using var mat = new Mat(CharTemplateLibrary.NormH, CharTemplateLibrary.NormW, MatType.CV_8UC1);
        mat.SetArray(_samplePixels);
        using var bgr = new Mat();
        Cv2.CvtColor(mat, bgr, ColorConversionCodes.GRAY2BGR);
        var src = BitmapSource.Create(
            bgr.Width, bgr.Height, 96.0, 96.0, PixelFormats.Bgr24, null,
            bgr.Data, bgr.Width * bgr.Height * 3, bgr.Width * 3);
        src.Freeze();
        _previewImage.Source = src;
    }

    private void Preview_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_samplePixels is null) return;
        PushUndoSample();
        _erasingSample = true;
        _previewImage.CaptureMouse();
        EraseAtSample(e.GetPosition(_previewImage));
    }

    private void Preview_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_erasingSample || _samplePixels is null) return;
        EraseAtSample(e.GetPosition(_previewImage));
    }

    private void Preview_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_erasingSample) return;
        _erasingSample = false;
        _previewImage.ReleaseMouseCapture();
    }

    private void PushUndoSample()
    {
        if (_samplePixels is null) return;
        _undoSamples.Add((byte[])_samplePixels.Clone());
        while (_undoSamples.Count > 50) _undoSamples.RemoveAt(0);
    }

    private void UndoErase()
    {
        if (_undoSamples.Count == 0) { SetStatus("没有可撤销的擦除步骤"); return; }
        _samplePixels = _undoSamples[^1];
        _undoSamples.RemoveAt(_undoSamples.Count - 1);
        RenderSample();
        SetStatus("已撤销上一次像素擦除");
    }

    private void EraseAtSample(WpfPoint pos)
    {
        var pixels = _samplePixels;
        if (pixels is null) return;
        var w = _previewImage.ActualWidth > 0 ? _previewImage.ActualWidth : _previewImage.Width;
        var h = _previewImage.ActualHeight > 0 ? _previewImage.ActualHeight : _previewImage.Height;
        var cx = (int)(pos.X / w * CharTemplateLibrary.NormW);
        var cy = (int)(pos.Y / h * CharTemplateLibrary.NormH);
        var r = int.TryParse(_eraseRadiusBox.Text, out var rr) ? Math.Clamp(rr, 0, 8) : 1;
        var removed = 0;
        for (var dy = -r; dy <= r; dy++)
        {
            for (var dx = -r; dx <= r; dx++)
            {
                if (dx * dx + dy * dy > r * r) continue;
                var px = cx + dx;
                var py = cy + dy;
                if (px < 0 || py < 0 || px >= CharTemplateLibrary.NormW || py >= CharTemplateLibrary.NormH) continue;
                var idx = py * CharTemplateLibrary.NormW + px;
                if (pixels[idx] != 0) { pixels[idx] = 0; removed++; }
            }
        }
        if (removed > 0)
        {
            RenderSample();
            SetStatus($"已擦除 {removed} 像素（可点「撤销擦除」恢复）");
        }
    }

    private byte[] ExtractSample(WpfRect rect)
    {
        var (threshold, otsu, bright, median, dilate, erode) = ReadParams();
        using var gray = CharRecNode.ToGray(_image!);
        var x = Math.Clamp((int)rect.X, 0, Math.Max(0, gray.Width - 2));
        var y = Math.Clamp((int)rect.Y, 0, Math.Max(0, gray.Height - 2));
        var w = Math.Clamp((int)rect.Width, 2, Math.Max(2, gray.Width - x));
        var h = Math.Clamp((int)rect.Height, 2, Math.Max(2, gray.Height - y));
        using var crop = new Mat(gray, new OpenCvSharp.Rect(x, y, w, h));
        using var medianMat = CharRecNode.ApplyMedian(crop, median);
        var binSrc = medianMat ?? crop;
        using var bin = CharRecognizer.Binarize(binSrc, threshold, otsu, bright);
        CharRecognizer.MorphApply(bin, dilate, erode);
        return CharRecognizer.NormalizeSample(bin, new OpenCvSharp.Rect(0, 0, bin.Width, bin.Height));
    }

    private void SaveSample()
    {
        if (_image is null) { SetStatus("请先加载样本图", true); return; }
        if (_charRect is not { } rect || rect.Width < 3 || rect.Height < 3) { SetStatus("请先框选单个字符", true); return; }
        var label = _labelBox.Text.Trim();
        if (label.Length == 0) { SetStatus("请输入字符标签", true); return; }
        var dir = _dirBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(dir)) { SetStatus("字模库目录不能为空", true); return; }
        try
        {
            var pixels = _samplePixels ?? ExtractSample(rect);
            var path = CharTemplateLibrary.SaveSample(dir, label, pixels);
            SyncParamsToNode();
            if (!string.Equals(_node.Params.GetValueOrDefault("model_dir"), dir, StringComparison.Ordinal))
            {
                _node.Params["model_dir"] = dir;
                _main.HotApplyParam(_node, "model_dir", dir);
            }
            RefreshLibrary();
            _main.LogUi($"[字符训练] 节点 {_node.Name}: 字模「{label}」已保存 → {path}");
            SetStatus($"字模「{label}」已保存（可继续框选同字符追加多形态样本）");
        }
        catch (Exception ex)
        {
            SetStatus($"保存失败: {ex.Message}", true);
        }
    }

    private void RefreshLibrary()
    {
        var dir = _dirBox.Text.Trim();
        _samples = CharTemplateLibrary.ListSamples(dir);
        _libList.Items.Clear();
        foreach (var group in _samples.GroupBy(s => s.Label, StringComparer.Ordinal)
                     .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var count = group.Count();
            var i = 0;
            foreach (var (label, path) in group)
            {
                i++;
                _libList.Items.Add($"[{label}]   样本 {i}/{count}   ({Path.GetFileName(path)})");
            }
        }
    }

    private void DeleteSelected()
    {
        var index = _libList.SelectedIndex;
        if (index < 0 || index >= _samples.Count)
        {
            SetStatus("请先在清单中选择一个字模样本", true);
            return;
        }
        try
        {
            var (label, path) = _samples[index];
            CharTemplateLibrary.DeleteSample(path);
            RefreshLibrary();
            _main.LogUi($"[字符训练] 节点 {_node.Name}: 字模「{label}」样本已删除 → {path}");
            SetStatus($"已删除字模「{label}」样本 {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            SetStatus($"删除失败: {ex.Message}", true);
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

        if (_charRect is { } rect)
        {
            var tl = ImageToCanvas(new WpfPoint(rect.X, rect.Y));
            var box = new System.Windows.Shapes.Rectangle
            {
                Width = rect.Width * _viewScale,
                Height = rect.Height * _viewScale,
                Stroke = Brushes.LimeGreen,
                StrokeThickness = 1.6,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(box, tl.X);
            Canvas.SetTop(box, tl.Y);
            _canvas.Children.Add(box);
        }
    }

    private static BitmapSource MatToBitmapSource(Mat mat) =>
        UiExtensions.MatToBitmap(mat) ?? throw new InvalidDataException("图像位图转换失败");

    private void SetStatus(string text, bool isError = false)
    {
        _status.Text = text;
        _status.Foreground = isError ? ResBrush("NgBrush") : ResBrush("SecondaryTextBrush");
    }
}
