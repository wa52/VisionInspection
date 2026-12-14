using System.Windows;
using System.Windows.Controls;
using VisionInspection.Detection;
using VisionInspection.Models;

namespace VisionInspection;

public partial class MainWindow
{
    private TrackingSetupWindow? _trackingWindow;
    private PipelineResult? _trackingPreview;
    private readonly object _trackingPreviewGate = new();
    private bool _trackingOwnsPreview;

    private async System.Threading.Tasks.Task ReleaseTrackingCameraAsync()
    {
        if (!_trackingOwnsPreview) return;
        _trackingOwnsPreview = false;
        try { if (_camera != null) await _camera.StopPreviewAsync(); }
        catch (Exception ex) { AppendLog("[实时监测] 停止相机预览失败：" + ex.Message); }
    }

    private void ShowTrackingEditor(RecipeNode node)
    {
        EditorPanel.Children.Add(new TextBlock
        {
            Text = "图像来源",
            FontSize = 12,
            Foreground = (System.Windows.Media.Brush)FindResource("SecondaryTextBrush"),
            Margin = new Thickness(0, 4, 0, 4)
        });
        ShowNodeSourceCombo(node, RealtimeTrackingNode.StaticParamDefs[0]);
        var button = TrackingSetupWindow.LabeledTool("\uE7B3", "打开实时监测与触发线配置工作台", "配置实时监测、绘制区域与触发线", () =>
        {
            if (_trackingWindow != null) { _trackingWindow.Activate(); return; }
            var source = node.Params.GetValueOrDefault("source", "");
            var image = _thumbImages.GetValueOrDefault(node.Name) ?? _thumbImages.GetValueOrDefault(source)
                ?? _thumbImages.Values.LastOrDefault();
            _trackingWindow = new TrackingSetupWindow(node, image, () => _execution.Invalidate(), () => !_execution.IsRunning && !IsTriggerDriven)
            { Owner = this };
            _trackingWindow.Closed += (_, _) => _trackingWindow = null;
            _trackingWindow.Show();
        });
        button.Margin = new Thickness(0, 10, 0, 0);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        EditorPanel.Children.Add(button);
    }

    private void ReceiveTrackingPreview(PipelineResult result)
    {
        lock (_trackingPreviewGate)
        {
            if (_trackingPreview != null) Production.RealtimeMonitoringRunner.Release(_trackingPreview);
            _trackingPreview = result;
        }
    }
    private void RenderTrackingPreview()
    {
        PipelineResult? result;
        lock (_trackingPreviewGate) { result = _trackingPreview; _trackingPreview = null; }
        if (result == null) return;
        try
        {
            if (result.DisplayImage == null) return;
            var image = UiExtensions.MatToBitmap(result.DisplayImage);
            if (image == null) return;
            var name = result.DisplayNodeName!;
            _thumbImages[name] = image;
            if (_trackingWindow?.NodeName == name && result.NodeValues[name].TryGetValue("tracks", out var tracks))
                _trackingWindow.Present(image, tracks);
        }
        finally { Production.RealtimeMonitoringRunner.Release(result); }
    }
}
