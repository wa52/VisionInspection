using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Automation;
using VisionInspection.Detection.Tracking;
using Xunit;

namespace VisionInspection.Tests;

public class TrackingCanvasTests
{
    [Fact]
    public void CoordinateMapping_RoundtripsUnderZoomPanAndResize() => OnSta(() =>
    {
        var canvas = new TrackingImageCanvas();
        var bitmap = BitmapSource.Create(1000, 500, 96, 96, PixelFormats.Bgr24, null, new byte[1500000], 3000);
        canvas.Present(bitmap);
        foreach (var size in new[] { new Size(640, 360), new Size(1000, 600) })
        {
            canvas.Measure(size); canvas.Arrange(new Rect(size));
            typeof(TrackingImageCanvas).GetField("_zoom", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(canvas, 2.5);
            typeof(TrackingImageCanvas).GetField("_pan", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(canvas, new Vector(100, -70));
            var original = new Point(.35, .65);
            var restored = canvas.ToNormalized(canvas.ToView(original));
            Assert.Equal(original.X, restored.X, 6); Assert.Equal(original.Y, restored.Y, 6);
            var rendered = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
            rendered.Render(canvas);
            var pixels = new byte[(int)size.Width * (int)size.Height * 4];
            rendered.CopyPixels(pixels, (int)size.Width * 4, 0);
            Assert.Contains(pixels, value => value != 0);
        }
    });

    [Fact]
    public void NewTools_HaveChineseNamesAndConsistentTooltipDelay() => OnSta(() =>
    {
        var tool = TrackingSetupWindow.Tool("\uE003", "绘制监测区域", () => { });
        Assert.Equal("绘制监测区域", AutomationProperties.GetName(tool));
        Assert.Equal(1500, ToolTipService.GetInitialShowDelay(tool));
        Assert.Equal(1500, ToolTipService.GetBetweenShowDelay(tool));
    });

    [Fact]
    public void SerializedTracks_RetainTrailCoordinates()
    {
        var track = new TrackedObject(1, 0, .5, .5, .1, .2, .9, true, true, false, true, [new(.2, .3)]);
        var restored = System.Text.Json.JsonSerializer.Deserialize<TrackedObject>(System.Text.Json.JsonSerializer.Serialize(track));
        Assert.Equal(.2, restored!.Trail[0].X);
        Assert.True(restored.Submitted);
    }

    private static void OnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception ex) { failure = ex; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "WPF test timed out");
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
