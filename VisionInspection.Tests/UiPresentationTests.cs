using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Xunit;

namespace VisionInspection.Tests;

public class UiPresentationTests
{
    [Fact]
    public void GoalLineEditor_UsesThreeMousePointsAndSharedIconTooltips() => OnSta(() =>
    {
        var image = System.Windows.Media.Imaging.BitmapSource.Create(1000, 600, 96, 96, System.Windows.Media.PixelFormats.Bgr24, null, new byte[1800000], 3000);
        var window = new GoalLineSetupWindow(new VisionInspection.Models.RecipeNode { Type = "FootballEvents" }, image, (_, _) => { });
        var root = Assert.IsType<DockPanel>(window.Content);
        root.Measure(new Size(776, 510)); root.Arrange(new Rect(0, 0, 776, 510)); root.UpdateLayout();
        var canvas = Assert.IsType<FootballCalibrationCanvas>(root.Children[^1]);
        Assert.Equal(3, canvas.MaximumPoints); Assert.Equal(2, canvas.ConnectedPoints); Assert.False(canvas.ClosePolygon);
        var tools = Assert.IsType<WrapPanel>(root.Children[0]);
        foreach (var button in tools.Children.OfType<Button>())
        {
            Assert.NotNull(button.ToolTip); Assert.IsNotType<string>(button.Content);
            Assert.Equal(1500, ToolTipService.GetInitialShowDelay(button)); Assert.Equal(1500, ToolTipService.GetBetweenShowDelay(button));
        }
        Assert.InRange(tools.DesiredSize.Width, 0, 776);
        window.Close();
    });

    [Fact]
    public void FootballResults_LongTeamNamesAndUnavailableMetricsFitNarrowInspector() => OnSta(() =>
    {
        var snapshot = new VisionInspection.Detection.Football.MatchStatistics().Update("m", 0, [], new(), []);
        var values = new Dictionary<string, string> { ["team_a_name"] = new string('甲', 30), ["team_b_name"] = new string('乙', 30),
            ["ball_state"] = "未检出", ["match_metrics_json"] = System.Text.Json.JsonSerializer.Serialize(
                VisionInspection.Detection.Football.FootballMetrics.Build(snapshot, [], 0, false, false)) };
        var view = new FootballResultView(values);
        view.Measure(new Size(250, 1000)); view.Arrange(new Rect(0, 0, 250, view.DesiredSize.Height)); view.UpdateLayout();
        Assert.InRange(view.DesiredSize.Width, 0, 250);
        var grid = Assert.IsType<Grid>(view.Children[^1]);
        Assert.Equal(8, grid.RowDefinitions.Count);
        Assert.Contains(grid.Children.OfType<TextBlock>(), t => t.Text == "待确认");
        Assert.Contains(grid.Children.OfType<TextBlock>(), t => t.Text == "未标定");
        Assert.DoesNotContain(grid.Children.OfType<TextBlock>(), t => t.Text == "0");
    });

    [Fact]
    public void DynamicallyAddedCommands_KeepHandlersNamesAndDelayedTooltips() => OnSta(() =>
    {
        var count = 0;
        var panel = new StackPanel();
        var add = new Button { Content = "+ 添加条件" };
        add.Click += (_, _) => count++;
        panel.Children.Add(add);
        UiInteractionPolicy.ApplyTree(panel);
        Assert.IsNotType<string>(add.Content);
        Assert.Equal("+ 添加条件", AutomationProperties.GetName(add));
        Assert.Equal(1500, ToolTipService.GetInitialShowDelay(add));
        Assert.Equal(1500, ToolTipService.GetBetweenShowDelay(add));
        add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(1, count);
        var browse = new Button { Content = "浏览" };
        panel.Children.Add(browse);
        UiInteractionPolicy.ApplyTree(panel);
        Assert.Equal("浏览", AutomationProperties.GetName(browse));
        Assert.Equal(1500, ToolTipService.GetBetweenShowDelay(browse));
        Assert.Equal(1, count);
    });

    [Fact]
    public void DataLabels_AreNotConvertedToCommandIcons() => OnSta(() =>
    {
        var value = new Button { Content = "工件 A-102" };
        UiInteractionPolicy.ApplyButton(value);
        Assert.Equal("工件 A-102", value.Content);
    });

    [Fact]
    public void CrowdedAnnotationLabels_StayInsideImageAndNearTheirTargets()
    {
        var imageBounds = new Rect(0, 100, 560, 315);
        var occupied = new List<Rect>();
        for (var i = 0; i < 24; i++)
        {
            var anchor = new Point(140 + i % 4 * 14, 240 + i / 4 * 12);
            var label = AnnotationLabelLayout.Place(anchor, new Size(58, 15), imageBounds, occupied);
            Assert.True(imageBounds.Contains(label));
            Assert.InRange(Math.Abs(label.Top - anchor.Y), 0, 34);
            occupied.Add(label);
        }
        var edge = AnnotationLabelLayout.Place(new Point(559, 414), new Size(120, 17), imageBounds, occupied);
        Assert.True(imageBounds.Contains(edge));
        Assert.Equal(440, edge.Left);
    }

    [Fact]
    public void AnnotationLabels_HandleEmptyAndVerySmallImageBounds()
    {
        Assert.True(AnnotationLabelLayout.Place(new Point(), new Size(30, 15), Rect.Empty, []).IsEmpty);
        var bounds = new Rect(5, 8, 10, 6);
        Assert.Equal(bounds, AnnotationLabelLayout.Place(new Point(20, 20), new Size(30, 15), bounds, []));
    }

    [Fact]
    public void MissingScoreAndLongTimestamp_AreReadable()
    {
        var converter = new InspectionCellConverter();
        Assert.Equal("-", converter.Convert(double.NaN, typeof(string), "score", CultureInfo.InvariantCulture));
        Assert.Equal("0.234", converter.Convert(.234, typeof(string), "score", CultureInfo.InvariantCulture));
        Assert.Equal("09:12:33.456", converter.Convert("2026-10-24T09:12:33.456", typeof(string), "time", CultureInfo.InvariantCulture));
    }

    private static void OnSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { action(); } catch (Exception ex) { error = ex; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
    }
}
