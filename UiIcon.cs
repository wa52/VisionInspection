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
    public override object ProvideValue(IServiceProvider serviceProvider) => Create(Kind);
    public static FrameworkElement Create(string kind, double size = 18)
    {
        var path = new System.Windows.Shapes.Path
        {
            Width = size, Height = size, Stretch = Stretch.Uniform,
            StrokeThickness = 1.7, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, Data = Geometry.Parse(Data(kind)), IsHitTestVisible = false
        };
        path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
            new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1) });
        return path;
    }
    private static string Data(string kind) => kind switch
    {
        "New" => "M14,2 H5 V22 H21 V9 Z M14,2 V9 H21 M9,14 H17 M13,10 V18",
        "Open" => "M2,6 H9 L12,9 H22 L19,21 H2 Z M2,9 H22",
        "Save" => "M4,3 H17 L21,7 V21 H3 V3 Z M7,3 V9 H16 V3 M7,21 V14 H17 V21",
        "SaveAs" => "M9,3 H17 L21,7 V15 M3,8 H11 L15,12 V21 H3 Z M7,8 V13 H11 M6,21 V17 H12 V21",
        "Undo" => "M8,4 L3,9 L8,14 M3,9 H14 C20,9 22,13 21,20",
        "Redo" => "M16,4 L21,9 L16,14 M21,9 H10 C4,9 2,13 3,20",
        "Camera" => "M3,6 H7 L9,3 H15 L17,6 H21 V21 H3 Z M16,13 A4,4 0 1 0 8,13 A4,4 0 1 0 16,13",
        "Connect" => "M3,8 H9 V14 H3 Z M15,3 H21 V9 H15 Z M15,15 H21 V21 H15 Z M9,11 H12 V6 H15 M12,11 V18 H15",
        "Play" => "M6,3 L21,12 L6,21 Z",
        "Loop" => "M21,3 V9 H15 M3,21 V15 H9 M21,9 A9,9 0 0 0 5,6 M3,15 A9,9 0 0 0 19,18",
        "Plus" => "M12,3 V21 M3,12 H21",
        "Up" => "M4,13 L12,5 L20,13 M12,5 V21",
        "Down" => "M4,11 L12,19 L20,11 M12,3 V19",
        "Delete" => "M3,6 H21 M8,6 V3 H16 V6 M5,6 L6,21 H18 L19,6 M10,10 V17 M14,10 V17",
        "Clear" => "M4,14 L13,3 L22,11 L13,22 H10 Z M10,9 L18,17 M13,22 H23",
        "Check" => "M3,12 L9,18 L21,5",
        "Close" => "M4,4 L20,20 M20,4 L4,20",
        "Image" => "M3,3 H21 V21 H3 Z M3,17 L9,11 L14,16 L17,13 L21,17 M9,7 A1,1 0 1 0 7,7 A1,1 0 1 0 9,7",
        "Fit" => "M3,8 V3 H8 M16,3 H21 V8 M21,16 V21 H16 M8,21 H3 V16",
        "ZoomIn" => "M17,10 A7,7 0 1 0 3,10 A7,7 0 1 0 17,10 M15,15 L22,22 M6,10 H14 M10,6 V14",
        "ZoomOut" => "M17,10 A7,7 0 1 0 3,10 A7,7 0 1 0 17,10 M15,15 L22,22 M6,10 H14",
        "Lock" => "M5,10 H19 V22 H5 Z M8,10 V6 A4,4 0 0 1 16,6 V10 M12,14 V18",
        "Region" => "M3,3 H21 V21 H3 Z M1,1 H6 M1,1 V6 M18,23 H23 V18",
        "Settings" => "M9,2 H15 L16,6 L20,7 L22,12 L19,15 L19,19 L14,22 L10,20 L6,20 L2,15 L4,11 L4,7 Z M16,12 A4,4 0 1 0 8,12 A4,4 0 1 0 16,12",
        _ => "M3,3 H9 V9 H3 Z M15,15 H21 V21 H15 Z M9,6 H18 V15"
    };
}

public sealed class AvailableWidthConverter : IValueConverter
{
    public object Convert(object value, Type type, object parameter, CultureInfo culture) =>
        value is double width ? Math.Max(100, width - 48) : 160d;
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
