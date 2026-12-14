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
        Margin = new Thickness(0, 4, 0, 8);
        var ink = Application.Current?.TryFindResource("TextBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(15, 23, 42));
        var secondary = Application.Current?.TryFindResource("SecondaryTextBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(51, 65, 85));
        var muted = Application.Current?.TryFindResource("MutedTextBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(91, 103, 119));
        var ok = Application.Current?.TryFindResource("OkBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(21, 128, 61));
        var accent = Application.Current?.TryFindResource("AccentBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(29, 78, 216));
        var warn = Application.Current?.TryFindResource("WarnBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(180, 83, 9));
        var rowAlt = Application.Current?.TryFindResource("SurfaceRaisedBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(248, 250, 252));
        var border = Application.Current?.TryFindResource("BorderSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(230, 235, 241));

        var teams = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
        Team("a", accent);
        Team("b", warn);
        Children.Add(teams);

        Children.Add(new TextBlock
        {
            Text = values.GetValueOrDefault("team_assignment_state", "球队未确认"),
            Foreground = muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 4),
            FontSize = 11
        });

        if (values.TryGetValue("goal_candidate_count", out var candidates))
        {
            Children.Add(new TextBlock
            {
                Text = $"越线候选：{candidates} · 待复核：{values.GetValueOrDefault("goal_pending_count", "-")} · {values.GetValueOrDefault("goal_event_state", "待确认")}",
                Foreground = warn,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 5),
                FontSize = 11
            });
        }

        var ball = values.GetValueOrDefault("ball_state", "未检出");
        Children.Add(new TextBlock
        {
            Text = "足球状态：" + ball + (ball == "已检出" ? " · 置信度 " + values.GetValueOrDefault("ball_confidence", "-") : ""),
            Foreground = ball == "已检出" ? ok : warn,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
            FontSize = 11.5
        });

        if (values.ContainsKey("possession_method"))
        {
            Children.Add(new TextBlock
            {
                Text = $"{values["possession_method"]} · 有效球权覆盖 {values.GetValueOrDefault("possession_coverage_pct", "0")}%",
                Foreground = muted,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Margin = new Thickness(0, 0, 0, 5)
            });
        }

        if (values.TryGetValue("ball_tracking_state", out var ballTrackState))
        {
            Children.Add(new TextBlock
            {
                Text = ballTrackState,
                Foreground = muted,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Margin = new Thickness(0, 0, 0, 6)
            });
        }

        // Keep Grid as Children[^1] with exact 8 rows and TextBlock cells (verified by UiPresentationTests).
        var metrics = JsonSerializer.Deserialize<List<FootballMetric>>(values.GetValueOrDefault("match_metrics_json", "[]")) ?? [];
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(66) });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(46) });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(46) });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        Row("指标", values.GetValueOrDefault("team_a_name", "A队"), values.GetValueOrDefault("team_b_name", "B队"), "状态", "", isHeader: true);
        foreach (var metric in metrics)
        {
            Row(metric.Name, Format(metric.A, metric.Unit), Format(metric.B, metric.Unit), metric.Status, metric.Source, isHeader: false);
        }
        Children.Add(grid);
        UiInteractionPolicy.ApplyTree(this);

        void Team(string suffix, Brush brush)
        {
            teams.Children.Add(new TextBlock
            {
                Text = $"{values.GetValueOrDefault($"team_{suffix}_name", suffix.ToUpperInvariant() + "队")}：{values.GetValueOrDefault($"team_{suffix}_count", "-")} 人",
                Foreground = brush,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 12, 2),
                FontSize = 12
            });
        }

        void Row(string name, string a, string b, string status, string source, bool isHeader)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto, MinHeight = 26 });

            var bg = new Border
            {
                Background = isHeader || row % 2 == 0 ? rowAlt : Brushes.Transparent,
                BorderBrush = border,
                BorderThickness = new Thickness(0, isHeader ? 1 : 0, 0, 1)
            };
            Grid.SetRow(bg, row);
            Grid.SetColumnSpan(bg, 4);
            grid.Children.Add(bg);

            var cells = new[] { name, a, b, status };
            for (var column = 0; column < cells.Length; column++)
            {
                var text = new TextBlock
                {
                    Text = cells[column],
                    FontSize = 11,
                    FontWeight = isHeader ? FontWeights.SemiBold : FontWeights.Normal,
                    Margin = new Thickness(column == 0 ? 4 : 0, 4, 4, 4),
                    TextWrapping = column is 0 or 3 ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = source.Length == 0 ? cells[column] : cells[column] + "：" + source,
                    Foreground = isHeader ? secondary : column == 3 ? muted : ink
                };
                Grid.SetRow(text, row);
                Grid.SetColumn(text, column);
                grid.Children.Add(text);
            }
        }
    }

    internal static string Format(double? value, string unit) => value.HasValue
        ? value.Value.ToString(unit == "%" ? "0.0" : "0", CultureInfo.InvariantCulture) + (unit == "%" ? "%" : "")
        : "--";
}
