using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using VisionInspection.Plugins;

namespace VisionInspection;

internal static class FootballOverlayControls
{
    public static FrameworkElement Create(PluginEditorContext context)
    {
        var secondary = Application.Current?.TryFindResource("SecondaryTextBrush") as Brush ?? Brushes.DarkSlateGray;
        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
        panel.Children.Add(new TextBlock
        {
            Text = "画面识别框叠加开关",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = secondary,
            Margin = new Thickness(0, 2, 0, 6)
        });
        var switches = new WrapPanel();
        panel.Children.Add(switches);
        Add("show_ball_boxes", "足球", "FootballOverlayBall");
        Add("show_referee_boxes", "裁判", "FootballOverlayReferee");
        Add("show_team_a_boxes", context.Node.Params.GetValueOrDefault("team_a", "A队"), "FootballOverlayTeamA");
        Add("show_team_b_boxes", context.Node.Params.GetValueOrDefault("team_b", "B队"), "FootballOverlayTeamB");

        var setupBtn = FootballSetupWindow.LabeledTool("Settings", "打开场地标定、球衣取色与事件审核工作台",
            "球队与门将取色、球场筛选、四点标定及事件确认",
            () => context.ShowWindow(new FootballSetupWindow(context.Node, context.Image, context.ApplyParameter)));
        setupBtn.Margin = new Thickness(0, 8, 0, 0);
        setupBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        panel.Children.Add(setupBtn);
        return panel;

        void Add(string key, string name, string id)
        {
            var check = new CheckBox
            {
                Content = new TextBlock { Text = name + "识别框", FontSize = 12, TextWrapping = TextWrapping.Wrap },
                IsChecked = !context.Node.Params.TryGetValue(key, out var saved) || !bool.TryParse(saved, out var enabled) || enabled,
                MinHeight = 28,
                MaxWidth = 300,
                Padding = new Thickness(3, 2, 3, 2),
                Margin = new Thickness(0, 2, 12, 4),
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = $"显示或隐藏{name}的框与标签，仅影响画面叠加；停止执行后调整，下次运行当前节点生效"
            };
            AutomationProperties.SetName(check, name + "识别框");
            AutomationProperties.SetAutomationId(check, id);
            ToolTipService.SetInitialShowDelay(check, 1500);
            ToolTipService.SetBetweenShowDelay(check, 1500);
            check.Checked += (_, _) => Apply(true);
            check.Unchecked += (_, _) => Apply(false);
            switches.Children.Add(check);
            void Apply(bool value)
            {
                var text = value ? "true" : "false";
                context.Node.Params[key] = text;
                context.ApplyParameter(key, text);
            }
        }
    }
}
