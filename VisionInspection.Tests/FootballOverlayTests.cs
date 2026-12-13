using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using VisionInspection.Models;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballOverlayTests
{
    [Fact]
    public void RefereeSwitchIsIndependentAndPreservesRecognition()
    {
        using var image = new Mat(200, 300, MatType.CV_8UC3, new Scalar(30, 140, 30));
        using var node = new FootballAnalysisNode("stats", new() { ["source"] = "track", ["show_non_players"] = "显示" });
        var ctx = new PipelineRunContext(image); ctx.Images["track"] = image;
        var input = new NodeResult(); ctx.Results["track"] = input;
        input.Values["stream_id"] = "ref-test"; input.Values["timestamp_ms"] = "0";
        input.Values["tracks_json"] = JsonSerializer.Serialize(new[] { new FootballTrack {
            Id = 1, ClassName = "referee", Confidence = .9, Cx = 100, Cy = 100, Width = 30, Height = 60 } });
        foreach (var enabled in new[] { true, false, true })
        {
            node.SetParam("show_referee_boxes", enabled ? "true" : "false");
            var result = node.Run(image, ctx); using var output = result.OutputImage;
            Assert.Equal("1", result.Values["referee_count"]);
            Assert.Equal(enabled, result.Annotations.Any(s => s.Box.HasValue && s.Label.Contains("裁判")));
        }
    }

    [Fact]
    public void ControlsHaveIndependentCallbacksChineseNamesTooltipsAndWrappedLongNames()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var node = new RecipeNode { Name = "stats", Type = "FootballAnalysis", Params = new() {
                    ["team_a"] = new string('红', 50), ["team_b"] = new string('白', 50) } };
                var calls = new List<string>();
                var editor = (System.Windows.Controls.StackPanel)FootballOverlayControls.Create(new(node, null,
                    (key, _) => calls.Add(key), _ => { }));
                var row = Assert.Single(editor.Children.OfType<System.Windows.Controls.WrapPanel>());
                var checks = row.Children.OfType<System.Windows.Controls.CheckBox>().ToArray();
                Assert.Equal(4, checks.Length); Assert.Empty(calls);
                editor.Measure(new System.Windows.Size(310, double.PositiveInfinity));
                editor.Arrange(new System.Windows.Rect(0, 0, 310, editor.DesiredSize.Height)); editor.UpdateLayout();
                foreach (var check in checks)
                {
                    Assert.True(check.IsChecked);
                    Assert.Equal(1500, System.Windows.Controls.ToolTipService.GetInitialShowDelay(check));
                    Assert.Equal(1500, System.Windows.Controls.ToolTipService.GetBetweenShowDelay(check));
                    Assert.Contains("识别框", System.Windows.Automation.AutomationProperties.GetName(check));
                    Assert.InRange(check.ActualWidth, 1, 310); Assert.True(check.ActualHeight >= 28);
                    check.IsChecked = false;
                }
                Assert.Equal(new[] { "show_ball_boxes", "show_referee_boxes", "show_team_a_boxes", "show_team_b_boxes" }, calls);
                Assert.All(calls, key => Assert.Equal("false", node.Params[key]));
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    public void SwitchesOnlyFilterBoxesAndLabels_NotImagesCountsOrStatistics(bool ball, bool a, bool b)
    {
        using var image = new Mat(250, 400, MatType.CV_8UC3, new Scalar(30, 140, 30));
        Cv2.Rectangle(image, new Rect(40, 60, 40, 100), new Scalar(57, 73, 155), -1);
        Cv2.Rectangle(image, new Rect(240, 60, 40, 100), new Scalar(206, 223, 231), -1);
        Dictionary<string, string> parameters = new() { ["source"] = "track", ["team_a"] = "红队", ["team_b"] = "白队",
            ["team_a_color"] = "#9B4939", ["team_b_color"] = "#E7DFCE", ["team_colors_confirmed"] = "true",
            ["possession_mode"] = "画面近邻估计", ["confirm_seconds"] = "0" };
        using var reference = new FootballAnalysisNode("reference", parameters);
        using var node = new FootballAnalysisNode("test", parameters);
        var ctx = new PipelineRunContext(image); ctx.Images["track"] = image;
        var input = new NodeResult(); ctx.Results["track"] = input;
        input.Values["stream_id"] = "overlay-test";
        input.Values["tracks_json"] = JsonSerializer.Serialize(new FootballTrack[] {
            new() { Id = 1, ClassName = "player", Confidence = .9, Cx = 60, Cy = 110, Width = 40, Height = 100 },
            new() { Id = 2, ClassName = "player", Confidence = .9, Cx = 260, Cy = 110, Width = 40, Height = 100 },
            new() { Id = 3, ClassName = "ball", Confidence = .9, Cx = 60, Cy = 170, Width = 10, Height = 10 } });
        for (var frame = 0; frame < 3; frame++)
        {
            input.Values["timestamp_ms"] = (frame * 100).ToString();
            var baseline = reference.Run(image, ctx); using var bi = baseline.OutputImage;
            node.SetParam("show_ball_boxes", ball.ToString().ToLowerInvariant());
            node.SetParam("show_team_a_boxes", a.ToString().ToLowerInvariant());
            node.SetParam("show_team_b_boxes", b.ToString().ToLowerInvariant());
            var actual = node.Run(image, ctx); using var ai = actual.OutputImage;
            Assert.Equal("1", actual.Values["team_a_count"]); Assert.Equal("1", actual.Values["team_b_count"]);
            Assert.Equal(baseline.Values.OrderBy(p => p.Key), actual.Values.OrderBy(p => p.Key));
            Assert.Equal(0, Cv2.Norm(bi!, ai!, NormTypes.INF));
            var boxes = actual.Annotations.Where(s => s.Box.HasValue).ToArray();
            Assert.Equal((ball ? 1 : 0) + (a ? 1 : 0) + (b ? 1 : 0), boxes.Length);
            Assert.Equal(ball, boxes.Any(s => s.Label.StartsWith("足球")));
            Assert.Equal(a, boxes.Any(s => s.Label.Contains("红队")));
            Assert.Equal(b, boxes.Any(s => s.Label.Contains("白队")));
        }
        node.SetParam("show_ball_boxes", "true"); node.SetParam("show_team_a_boxes", "true"); node.SetParam("show_team_b_boxes", "true");
        var restored = node.Run(image, ctx); using var ri = restored.OutputImage;
        Assert.Equal(3, restored.Annotations.Count(s => s.Box.HasValue));
    }

    [Fact]
    public void OldRecipesDefaultVisible_AndSavedFlagsRoundTrip()
    {
        using var old = new FootballAnalysisNode("old");
        foreach (var key in new[] { "show_ball_boxes", "show_team_a_boxes", "show_team_b_boxes" })
        { Assert.Equal("true", old.Params[key]); Assert.Equal("hidden", old.ParamDefs.Single(p => p.Key == key).Kind); }
        var recipe = new Recipe { Nodes = [new() { Name = "stats", Type = "FootballAnalysis", Params = new() {
            ["show_ball_boxes"] = "false", ["show_team_a_boxes"] = "true", ["show_team_b_boxes"] = "false" } }] };
        var saved = JsonSerializer.Deserialize<Recipe>(JsonSerializer.Serialize(recipe))!;
        using var node = new FootballAnalysisNode("restored", saved.Nodes[0].Params);
        Assert.Equal("false", node.Params["show_ball_boxes"]); Assert.Equal("true", node.Params["show_team_a_boxes"]);
        Assert.Equal("false", node.Params["show_team_b_boxes"]);
    }
}
