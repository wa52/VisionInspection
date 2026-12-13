using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using VisionInspection.Detection.Football;
using VisionInspection.Models;

namespace VisionInspection;

public sealed class GoalLineSetupWindow : Window
{
    private readonly FootballCalibrationCanvas _canvas = new() { MaximumPoints = 3, ConnectedPoints = 2, ClosePolygon = false };
    private readonly ComboBox _slot = new() { ItemsSource = new[] { "球门1", "球门2" }, SelectedIndex = 0, Width = 100, Margin = new Thickness(4) };
    private readonly ComboBox _team = new() { ItemsSource = new[] { "A", "B" }, SelectedIndex = 0, Width = 65, Margin = new Thickness(4) };
    private readonly CheckBox _enabled = new() { Content = "启用", IsChecked = true, Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8) };
    private readonly Dictionary<string, GoalLine> _lines = new();
    private readonly Action<string, string> _changed;
    private bool _loading;
    private string[] _slotIds = ["goal_1", "goal_2"];
    private string Id => _slotIds[Math.Clamp(_slot.SelectedIndex, 0, 1)];
    public GoalLineSetupWindow(RecipeNode node, BitmapSource? image, Action<string, string> changed)
    {
        _changed = changed; Title = "球门线候选设置"; Width = 1000; Height = 700; MinWidth = 800; MinHeight = 560;
        Background = Brushes.White; Foreground = Brushes.Black;
        _canvas.Image = image;
        var root = new DockPanel { Margin = new Thickness(12) }; Content = root;
        var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) }; DockPanel.SetDock(tools, Dock.Top); root.Children.Add(tools);
        tools.Children.Add(_slot);
        tools.Children.Add(new TextBlock { Text = "越线候选球队", VerticalAlignment = VerticalAlignment.Center }); tools.Children.Add(_team); tools.Children.Add(_enabled);
        tools.Children.Add(FootballSetupWindow.Tool("Region", "重绘当前球门：依次点两根门柱底部，再点场内一点确定方向；新绘制完成后才替换旧配置", () =>
        { _canvas.Points.Clear(); _canvas.Mode = "field"; _canvas.InvalidateVisual(); Status(); }));
        tools.Children.Add(FootballSetupWindow.Tool("Undo", "撤回本次绘制最后一点，已应用配置保持不变", () =>
        { if (_canvas.Points.Count > 0) _canvas.Points.RemoveAt(_canvas.Points.Count - 1); _canvas.Mode = "field"; _canvas.InvalidateVisual(); Status(); }));
        tools.Children.Add(FootballSetupWindow.Tool("Fit", "适配上游图像；滚轮缩放，中键平移", _canvas.Fit));
        tools.Children.Add(FootballSetupWindow.Tool("Open", "浏览导入球门线JSON", () => Guard(() =>
        {
            var picker = new OpenFileDialog { Filter = "球门线配置|*.json" };
            if (picker.ShowDialog(this) != true) return;
            var json = File.ReadAllText(picker.FileName);
            var value = JsonSerializer.Deserialize<GoalLineCalibration>(json) ?? throw new InvalidDataException("球门配置为空。");
            GoalLineCalibration.Parse(json, image?.PixelWidth ?? value.ImageWidth, image?.PixelHeight ?? value.ImageHeight);
            _lines.Clear(); LoadLines(value);
            _changed("goal_lines_json", JsonSerializer.Serialize(value)); LoadSlot();
        })));
        tools.Children.Add(FootballSetupWindow.Tool("SaveAs", "导出当前已应用球门线JSON", () => Guard(() =>
        {
            if (_lines.Count == 0 || _canvas.Image == null) throw new InvalidDataException("没有可导出的球门线或上游图像。");
            var json = JsonSerializer.Serialize(Configuration(), new JsonSerializerOptions { WriteIndented = true });
            var picker = new SaveFileDialog { Filter = "球门线配置|*.json", FileName = "goal-lines.json" };
            if (picker.ShowDialog(this) == true) File.WriteAllText(picker.FileName, json);
        })));
        DockPanel.SetDock(_status, Dock.Bottom); root.Children.Add(_status); root.Children.Add(_canvas);
        var saved = node.Params.GetValueOrDefault("goal_lines_json", "");
        if (!string.IsNullOrWhiteSpace(saved)) Guard(() =>
        {
            var config = JsonSerializer.Deserialize<GoalLineCalibration>(saved)!;
            GoalLineCalibration.Parse(saved, image?.PixelWidth ?? config.ImageWidth, image?.PixelHeight ?? config.ImageHeight);
            LoadLines(config);
        });
        _slot.SelectionChanged += (_, _) => LoadSlot();
        _team.SelectionChanged += (_, _) => ApplyDraft();
        _enabled.Click += (_, _) => ApplyDraft();
        _canvas.Picked += (_, _) => ApplyDraft();
        LoadSlot(); UiInteractionPolicy.ApplyTree(this);
    }
    private GoalLineCalibration Configuration() => new(1, _canvas.Image!.PixelWidth, _canvas.Image.PixelHeight, _lines.Values.OrderBy(l => l.Id).ToArray());
    private void LoadLines(GoalLineCalibration configuration)
    {
        foreach (var line in configuration.Lines) _lines[line.Id] = line;
        _slotIds = Enumerable.Range(0, 2).Select(i => i < configuration.Lines.Length ? configuration.Lines[i].Id : "goal_" + Guid.NewGuid().ToString("N")).ToArray();
    }
    private void LoadSlot()
    {
        _loading = true; _canvas.Points.Clear(); _canvas.Mode = "";
        if (_lines.TryGetValue(Id, out var line))
        { _canvas.Points.AddRange([line.Start, line.End, line.FieldSide]); _team.SelectedItem = line.ScoringTeam; _enabled.IsChecked = line.Enabled; }
        else { _team.SelectedItem = _slot.SelectedIndex == 0 ? "B" : "A"; _enabled.IsChecked = true; }
        _loading = false; _canvas.InvalidateVisual(); Status();
    }
    private void ApplyDraft()
    {
        if (_loading) return;
        if (_canvas.Points.Count != 3 || _canvas.Image == null) { Status(); return; }
        Guard(() =>
        {
            var line = new GoalLine(Id, _slot.SelectedItem?.ToString() ?? Id, _team.SelectedItem?.ToString() ?? "A",
                _canvas.Points[0], _canvas.Points[1], _canvas.Points[2], _enabled.IsChecked == true);
            var next = _lines.Values.Where(l => l.Id != Id).Append(line).ToArray();
            var config = new GoalLineCalibration(1, _canvas.Image.PixelWidth, _canvas.Image.PixelHeight, next);
            var json = JsonSerializer.Serialize(config); GoalLineCalibration.Parse(json, config.ImageWidth, config.ImageHeight);
            _changed("goal_lines_json", json); _lines[Id] = line; Status();
        });
    }
    private void Status() => _status.Text = _canvas.Image == null ? "上游图像：无" :
        $"{_slot.SelectedItem} · 手绘点 {_canvas.Points.Count}/3 · 已应用球门 {_lines.Count} · 仅二维越线候选，不代表裁判确认进球";
    private void Guard(Action action) { try { action(); } catch (Exception ex) { _status.Text = ex.Message; } }
}
