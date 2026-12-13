using VisionInspection.Detection;
using VisionInspection.Production;

namespace VisionInspection;

public sealed partial class RecipeExecutionService
{
    private RealtimeMonitoringRunner? _monitoring;
    private volatile bool _monitoringStarting;
    private volatile bool _monitorStartCanceled;
    private TaskCompletionSource _monitoringReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public event Action<PipelineResult>? Monitored;

    private async Task StartMonitoringAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsRunning) { _log("[实时监测] 请先停止当前执行"); return; }
        var recipe = _getRecipe();
        if (recipe == null) return;
        var provider = _frameProviderFactory();
        var io = _cameraIoFactory();
        var comm = _commRuntimeFactory();
        var baseDir = recipe.BaseDir;
        recipe = System.Text.Json.JsonSerializer.Deserialize<VisionInspection.Models.Recipe>(System.Text.Json.JsonSerializer.Serialize(recipe))!;
        recipe.BaseDir = baseDir;
        _monitoringStarting = true;
        _monitorStartCanceled = false;
        _monitoringReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        StateChanged?.Invoke(true);
        try
        {
            _monitoring?.Dispose();
            _monitoring = await Task.Run(() => new RealtimeMonitoringRunner(recipe, provider, _log, io, comm)).ConfigureAwait(false);
            if (_monitorStartCanceled) return;
            _monitoring.Completed += r => { if (Completed is { } c) c(r); else RealtimeMonitoringRunner.Release(r); };
            _monitoring.Monitored += r => { if (Monitored is { } p) p(r); else RealtimeMonitoringRunner.Release(r); };
            _monitoring.Failed += message => Failed?.Invoke(message);
            _monitoring.StateChanged += state => StateChanged?.Invoke(state);
            _monitoring.Start();
            _log("[实时监测] 已启动；过线工件逐个入队，队列满时报警停止；停止时等待已接受任务完成");
        }
        catch (Exception ex) { _log("[实时监测] 启动失败: " + ex.Message); Failed?.Invoke(ex.Message); }
        finally
        {
            _monitoringStarting = false;
            _monitoringReady.TrySetResult();
            StateChanged?.Invoke(IsRunning);
        }
    }
}
