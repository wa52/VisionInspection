using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;

namespace VisionInspection;

public sealed class UiIcon : MarkupExtension
{
    public UiIcon() { }
    public UiIcon(string kind) => Kind = kind;
    public string Kind { get; set; } = "Settings";
    public double Size { get; set; } = 16;
    public override object ProvideValue(IServiceProvider serviceProvider) => Create(Kind, Size);

    public static FrameworkElement Create(string kind, double size = 16)
    {
        var path = new System.Windows.Shapes.Path
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Data = Geometry.Parse(Data(kind)),
            IsHitTestVisible = false,
            SnapsToDevicePixels = true
        };
        path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
            new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1) });
        return path;
    }

    private static string Data(string kind) => kind switch
    {
        "New" => "M14,2 H6 V22 H20 V8 Z M14,2 V8 H20 M10,14 H16 M13,11 V17",
        "Open" => "M3,6 H9 L11.5,8.5 H21 L19,20 H3 Z M3,9 H21",
        "Save" => "M4,3 H17 L21,7 V21 H3 V3 Z M7,3 V9 H15 V3 M7,21 V14 H17 V21",
        "SaveAs" => "M9,3 H17 L21,7 V15 M3,8 H11 L15,12 V21 H3 Z M7,8 V13 H11 M6,21 V17 H12 V21",
        "Undo" => "M8,5 L3,10 L8,15 M3,10 H14 C18.5,10 21,12.5 21,17.5",
        "Redo" => "M16,5 L21,10 L16,15 M21,10 H10 C5.5,10 3,12.5 3,17.5",
        "Camera" => "M3,7 H7 L9,4 H15 L17,7 H21 V20 H3 Z M15.5,13.5 A3.5,3.5 0 1 0 8.5,13.5 A3.5,3.5 0 1 0 15.5,13.5",
        "Connect" => "M3,8 H9 V14 H3 Z M15,4 H21 V10 H15 Z M15,14 H21 V20 H15 Z M9,11 H12 V7 H15 M12,11 V17 H15",
        "Play" => "M7,4 L20,12 L7,20 Z",
        "Stop" => "M6,6 H18 V18 H6 Z",
        "Loop" => "M20,4 V9 H15 M4,20 V15 H9 M20,9 A8.5,8.5 0 0 0 5.5,6.5 M4,15 A8.5,8.5 0 0 0 18.5,17.5",
        "Plus" => "M12,4 V20 M4,12 H20",
        "Up" => "M6,13 L12,7 L18,13 M12,7 V20",
        "Down" => "M6,11 L12,17 L18,11 M12,4 V17",
        "Delete" => "M4,6 H20 M9,6 V3.5 H15 V6 M6,6 L7,20 H17 L18,6 M10,10 V16 M14,10 V16",
        "Clear" => "M4,14 L13,4 L21,11 L12,21 H8 Z M9.5,9.5 L16.5,16.5 M12,21 H21",
        "Check" => "M4,12.5 L9.5,18 L20,6.5",
        "Close" => "M5,5 L19,19 M19,5 L5,19",
        "Image" => "M3,4 H21 V20 H3 Z M3,16.5 L8.5,11 L13.5,15.5 L16.5,12.5 L21,16.5 M9,8.5 A1.2,1.2 0 1 0 6.6,8.5 A1.2,1.2 0 1 0 9,8.5",
        "Fit" => "M3,8 V3 H8 M16,3 H21 V8 M21,16 V21 H16 M8,21 H3 V16",
        "ZoomIn" => "M16.5,10 A6.5,6.5 0 1 0 3.5,10 A6.5,6.5 0 1 0 16.5,10 M14.8,14.8 L21,21 M7,10 H13 M10,7 V13",
        "ZoomOut" => "M16.5,10 A6.5,6.5 0 1 0 3.5,10 A6.5,6.5 0 1 0 16.5,10 M14.8,14.8 L21,21 M7,10 H13",
        "Lock" => "M5,10 H19 V21 H5 Z M8,10 V6.5 A4,4 0 0 1 16,6.5 V10 M12,14 V17",
        "Region" => "M4,4 H20 V20 H4 Z M2,2 H6 M2,2 V6 M18,22 H22 V18",
        "Crosshair" => "M12,3 V8 M12,16 V21 M3,12 H8 M16,12 H21 M15,12 A3,3 0 1 0 9,12 A3,3 0 1 0 15,12",
        "Pulse" => "M2,12 H6 L9,5 L14,19 L17,12 H22",
        "Sliders" => "M4,6 H20 M4,12 H20 M4,18 H20 M9,4 V8 M15,10 V14 M11,16 V20",
        "Aperture" => "M12,3 L20,7.5 V16.5 L12,21 L4,16.5 V7.5 Z M15,12 A3,3 0 1 0 9,12 A3,3 0 1 0 15,12",
        "Settings" => "M9.5,2.5 H14.5 L15.5,5.8 L19,7 L21,11.5 L18.5,14.5 L18.5,18.5 L14,21.5 L10,19.5 L6,19.5 L2.5,15 L4.5,11.2 L4.5,7 Z M15.2,12 A3.2,3.2 0 1 0 8.8,12 A3.2,3.2 0 1 0 15.2,12",
        _ => "M3,4 H9 V10 H3 Z M15,14 H21 V20 H15 Z M9,7 H18 V14"
    };
}

public sealed class AvailableWidthConverter : IValueConverter
{
    public object Convert(object value, Type type, object parameter, CultureInfo culture) =>
        value is double width ? Math.Max(100, width - 32) : 160d;
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class InspectionCellConverter : IValueConverter
{
    public object Convert(object value, Type type, object parameter, CultureInfo culture)
    {
        if (parameter as string == "score")
            return value is double score && double.IsFinite(score) ? score.ToString("F3", culture) : "-";
        return DateTime.TryParse(value?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time.ToString("HH:mm:ss.fff", culture) : value?.ToString() ?? "-";
    }
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => Binding.DoNothing;
}
