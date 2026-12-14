using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VisionInspection.Detection.Tracking;

namespace VisionInspection;

public sealed class TrackingImageCanvas : FrameworkElement
{
    public BitmapSource? Image { get; private set; }
    public TriggerGeometry Region { get; set; } = new(0, 0, 1, 1);
    public TriggerGeometry Line { get; set; } = new(.5, .1, .5, .9);
    public IReadOnlyList<TrackedObject> Tracks { get; set; } = [];
    public string DrawMode { get; set; } = "";
    public bool Reverse { get; set; }
    public bool Editable { get; set; } = true;
    public event Action<string, TriggerGeometry>? GeometryChanged;
    private double _zoom = 1;
    private Vector _pan;
    private Point? _start;
    private Point _current, _panStart;
    private Vector _panOrigin;
    private bool _panning;

    public TrackingImageCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
        MinWidth = 280;
        MinHeight = 240;
        SizeChanged += (_, _) => InvalidateVisual();
        MouseWheel += (_, e) =>
        {
            if (Image == null) return;
            var mouse = e.GetPosition(this);
            var before = ToNormalized(mouse);
            _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.2 : 1 / 1.2), 1, 20);
            var after = ToView(before);
            _pan += mouse - after;
            InvalidateVisual();
            e.Handled = true;
        };
        MouseDown += (_, e) =>
        {
            Focus();
            if (Image == null) return;
            if (e.ChangedButton == MouseButton.Middle)
            {
                _panning = true;
                _panStart = e.GetPosition(this);
                _panOrigin = _pan;
                CaptureMouse();
            }
            else if (Editable && e.ChangedButton == MouseButton.Left && DrawMode != "")
            {
                _start = ToNormalized(e.GetPosition(this));
                _current = _start.Value;
                CaptureMouse();
            }
        };
        MouseMove += (_, e) =>
        {
            if (_panning) _pan = _panOrigin + (e.GetPosition(this) - _panStart);
            else if (_start != null) _current = ToNormalized(e.GetPosition(this));
            InvalidateVisual();
        };
        MouseUp += (_, e) =>
        {
            if (_panning && e.ChangedButton == MouseButton.Middle) _panning = false;
            else if (_start is { } a && e.ChangedButton == MouseButton.Left)
            {
                var b = ToNormalized(e.GetPosition(this));
                var geometry = DrawMode == "roi"
                    ? new TriggerGeometry(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y))
                    : new TriggerGeometry(a.X, a.Y, b.X, b.Y);
                try { geometry.Validate(DrawMode == "roi"); GeometryChanged?.Invoke(DrawMode, geometry); }
                catch (ArgumentException) { }
                _start = null;
            }
            ReleaseMouseCapture();
            InvalidateVisual();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                _start = null;
                DrawMode = "";
                ReleaseMouseCapture();
                InvalidateVisual();
            }
        };
        LostMouseCapture += (_, _) => { _start = null; _panning = false; };
    }

    public void Present(BitmapSource image, IReadOnlyList<TrackedObject>? tracks = null)
    {
        if (Image != null && (Image.PixelWidth != image.PixelWidth || Image.PixelHeight != image.PixelHeight)) Fit();
        Image = image;
        Tracks = tracks ?? [];
        InvalidateVisual();
    }

    public void Fit() { _zoom = 1; _pan = new(); InvalidateVisual(); }

    private Rect ImageRect()
    {
        if (Image == null) return Rect.Empty;
        var scale = Math.Min(ActualWidth / Image.PixelWidth, ActualHeight / Image.PixelHeight) * _zoom;
        var w = Image.PixelWidth * scale;
        var h = Image.PixelHeight * scale;
        return new((ActualWidth - w) / 2 + _pan.X, (ActualHeight - h) / 2 + _pan.Y, w, h);
    }

    internal Point ToNormalized(Point view)
    {
        var r = ImageRect();
        return r.IsEmpty ? new() : new(Math.Clamp((view.X - r.X) / r.Width, 0, 1), Math.Clamp((view.Y - r.Y) / r.Height, 0, 1));
    }

    internal Point ToView(Point normalized)
    {
        var r = ImageRect();
        return new(r.X + normalized.X * r.Width, r.Y + normalized.Y * r.Height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(22, 26, 32)), null, new Rect(RenderSize));
        if (Image == null)
        {
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var title = new FormattedText("未载入预览画面", CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                new Typeface("Segoe UI, Microsoft YaHei UI"), 13.5, new SolidColorBrush(Color.FromRgb(148, 163, 184)), dpi);
            var sub = new FormattedText("点击上方「加载测试图」以绘制监测有效区与穿线触发线", CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                new Typeface("Segoe UI, Microsoft YaHei UI"), 11.5, new SolidColorBrush(Color.FromRgb(100, 116, 139)), dpi);
            dc.DrawText(title, new Point(Math.Max(16, (ActualWidth - title.Width) / 2), Math.Max(20, ActualHeight / 2 - 18)));
            dc.DrawText(sub, new Point(Math.Max(16, (ActualWidth - sub.Width) / 2), Math.Max(42, ActualHeight / 2 + 4)));
            return;
        }
        dc.DrawImage(Image, ImageRect());
        DrawRegion(dc, Region, new Pen(new SolidColorBrush(Color.FromRgb(56, 189, 248)), 1.6),
            new SolidColorBrush(Color.FromArgb(18, 56, 189, 248)));
        DrawLine(dc, Line, new Pen(new SolidColorBrush(Color.FromRgb(34, 197, 94)), 2.0));
        var labels = new List<Rect>();
        foreach (var t in Tracks)
        {
            var p = ToView(new(t.X - t.Width / 2, t.Y - t.Height / 2));
            var q = ToView(new(t.X + t.Width / 2, t.Y + t.Height / 2));
            var color = t.Submitted ? Brushes.LimeGreen : t.Pending ? Brushes.Orange : Brushes.DeepSkyBlue;
            dc.DrawRectangle(null, new Pen(color, 1.6), new Rect(p, q));
            var trail = t.Trail.Select(v => ToView(new(v.X, v.Y))).ToArray();
            for (var i = 1; i < trail.Length; i++) dc.DrawLine(new(color, 1.1), trail[i - 1], trail[i]);
            var label = new Point(Math.Clamp(p.X, 0, Math.Max(0, ActualWidth - 180)), Math.Max(0, p.Y - 24));
            while (labels.Any(r => r.IntersectsWith(new Rect(label, new Size(180, 23)))) && label.Y + 46 < ActualHeight) label.Y += 23;
            labels.Add(new Rect(label, new Size(180, 23)));
            Text(dc, $"#{t.Id}  {(t.Submitted ? "已提交" : t.Pending ? "待提交" : t.Armed ? "已布防" : "待确认")}  {t.Confidence:F2}", label, color);
        }
        if (_start is { } a)
        {
            var g = new TriggerGeometry(a.X, a.Y, _current.X, _current.Y);
            if (DrawMode == "roi") DrawRegion(dc, g, new Pen(Brushes.Gold, 1.8), new SolidColorBrush(Color.FromArgb(24, 250, 204, 21)));
            else DrawLine(dc, g, new Pen(Brushes.Gold, 2.0));
        }
    }

    private void DrawRegion(DrawingContext dc, TriggerGeometry g, Pen pen, Brush? fill = null) =>
        dc.DrawRectangle(fill, pen, new Rect(ToView(new(g.X1, g.Y1)), ToView(new(g.X2, g.Y2))));

    private void DrawLine(DrawingContext dc, TriggerGeometry g, Pen pen)
    {
        var a = ToView(new(g.X1, g.Y1));
        var b = ToView(new(g.X2, g.Y2));
        dc.DrawLine(pen, a, b);
        var vector = b - a;
        if (vector.Length < 1) return;
        vector.Normalize();
        var normal = new Vector(vector.Y, -vector.X) * (Reverse ? -1 : 1);
        var center = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        var tip = center + normal * 26;
        dc.DrawLine(pen, center, tip);
        dc.DrawLine(pen, tip, tip - normal * 8 + vector * 5);
        dc.DrawLine(pen, tip, tip - normal * 8 - vector * 5);
    }

    private void Text(DrawingContext dc, string text, Point point, Brush color)
    {
        var formatted = new FormattedText(text, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
            new Typeface("Segoe UI, Microsoft YaHei UI"), 11.5, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(224, 15, 23, 42)), null,
            new Rect(point, new Size(formatted.Width + 10, formatted.Height + 4)), 2, 2);
        dc.DrawText(formatted, point + new Vector(5, 2));
    }
}
