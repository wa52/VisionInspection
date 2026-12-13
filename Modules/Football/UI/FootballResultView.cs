using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VisionInspection.Detection.Football;

namespace VisionInspection;

public sealed class FootballResultView : StackPanel
{
    public FootballResultView(IReadOnlyDictionary<string, string> values)
    {
        Margin = new Thickness(0, 4, 0, 10);
        var muted = new SolidColorBrush(Color.FromRgb(91, 101, 112));
        var teams = new WrapPanel();
        Team("a", Brushes.SeaGreen); Team("b", Brushes.DarkGoldenrod); Children.Add(teams);
        Children.Add(new TextBlock { Text = values.GetValueOrDefault("team_assignment_state", "球队未确认"),
            Foreground = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 4), FontSize = 11 });
        if (values.TryGetValue("goal_candidate_count", out var candidates))
            Children.Add(new TextBlock { Text = $"越线候选累计：{candidates} · 待审核：{values.GetValueOrDefault("goal_pending_count", "-")} · {values.GetValueOrDefault("goal_event_state", "待确认")}",
                Foreground = Brushes.DarkGoldenrod, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6), FontSize = 11 });
        var ball = values.GetValueOrDefault("ball_state", "未检出");
        Children.Add(new TextBlock { Text = "足球：" + ball + (ball == "已检出" ? " · 置信度 " + values.GetValueOrDefault("ball_confidence", "-") : ""),
            Foreground = ball == "已检出" ? Brushes.SeaGreen : Brushes.DarkGoldenrod,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), FontSize = 12 });
        if (values.ContainsKey("possession_method")) Children.Add(new TextBlock
        {
            Text = $"{values["possession_method"]} · 有效球权覆盖 {values.GetValueOrDefault("possession_coverage_pct", "0")}%",
            Foreground = muted, TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 0, 0, 6)
        });
        if (values.TryGetValue("ball_tracking_state", out var ballTrackState)) Children.Add(new TextBlock
        {
            Text = ballTrackState, Foreground = muted, TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 0, 0, 6)
        });
        var metrics = JsonSerializer.Deserialize<List<FootballMetric>>(values.GetValueOrDefault("match_metrics_json", "[]")) ?? [];
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(68) });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(48) });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(48) });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        Row("指标", values.GetValueOrDefault("team_a_name", "A队"), values.GetValueOrDefault("team_b_name", "B队"), "数据状态", "");
        foreach (var metric in metrics) Row(metric.Name, Format(metric.A, metric.Unit), Format(metric.B, metric.Unit), metric.Status, metric.Source);
        Children.Add(grid); UiInteractionPolicy.ApplyTree(this);
        void Team(string suffix, Brush brush)
        {
            teams.Children.Add(new TextBlock { Text = $"{values.GetValueOrDefault($"team_{suffix}_name", suffix.ToUpperInvariant() + "队")}：{values.GetValueOrDefault($"team_{suffix}_count", "-")} 人",
                Foreground = brush, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0), FontSize = 12 });
        }
        void Row(string name, string a, string b, string status, string source)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto, MinHeight = 28 });
            var cells = new[] { name, a, b, status };
            for (var column = 0; column < cells.Length; column++)
            {
                var text = new TextBlock { Text = cells[column], FontSize = 11, Margin = new Thickness(0, 4, 5, 4),
                    TextWrapping = column is 0 or 3 ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = source.Length == 0 ? cells[column] : cells[column] + "：" + source,
                    Foreground = column == 3 ? muted : Brushes.Black };
                Grid.SetRow(text, row); Grid.SetColumn(text, column); grid.Children.Add(text);
            }
        }
    }
    internal static string Format(double? value, string unit) => value.HasValue
        ? value.Value.ToString(unit == "%" ? "0.0" : "0", CultureInfo.InvariantCulture) + (unit == "%" ? "%" : "") : "--";
}
