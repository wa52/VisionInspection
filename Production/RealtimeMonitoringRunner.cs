using System.Diagnostics;
using System.Text.Json;
using System.Threading.Channels;
using OpenCvSharp;
using VisionInspection.Camera;
using VisionInspection.Comm;
using VisionInspection.Detection;
using VisionInspection.Detection.Tracking;
using VisionInspection.Models;

namespace VisionInspection.Production;

/// <summary>Separate pipeline instances keep monitoring alive while inspections run serially.</summary>
public sealed class RealtimeMonitoringRunner : IDisposable
{
    private sealed record Job(int TrackId, string EventId, PipelineResult Snapshot, long EnqueuedAt);
    private readonly Pipeline _monitoring;
    private readonly Pipeline _inspection;
    private readonly RealtimeTrackingNode _tracking;
    private readonly Channel<Job> _jobs;
    private readonly CancellationTokenSource _stop = new();
    private readonly Action<string> _log;
    private readonly Action<IoCommunicationSettings>? _io;
    private readonly ICommRuntime? _comm;
    private readonly string _session = Guid.NewGuid().ToString("N")[..8];
    private Task? _task;
    private int _disposed;
    public bool IsRunning => _task is { IsCompleted: false };
    public event Action<PipelineResult>? Monitored;
    public event Action<PipelineResult>? Completed;
    public event Action<string>? Failed;
    public event Action<bool>? StateChanged;

    public RealtimeMonitoringRunner(Recipe recipe, Func<int, Mat?> provider, Action<string> log,
        Action<IoCommunicationSettings>? io = null, ICommRuntime? comm = null)
    {
        var copy = JsonSerializer.Deserialize<Recipe>(JsonSerializer.Serialize(recipe))!;
        copy.BaseDir = recipe.BaseDir;
        var gates = copy.Nodes.Where(n => n.Enabled && n.Type == "RealtimeTracking").ToArray();
        if (gates.Length != 1) throw new ArgumentException("一个流程须且只能启用一个实时监测节点");
        var index = copy.Nodes.IndexOf(gates[0]);
        if (copy.Nodes.Take(index).Any(n => n.Enabled && n.Type is "SaveImage" or "CameraIo" or "SendData" or "ReceiveData" or "Decision"))
            throw new ArgumentException("存图、通信与条件判断节点须放在实时监测节点之后");
        if (copy.Nodes.Skip(index + 1).Any(n => n.Enabled && n.Type is "ImageSource" or "ImageLoad" or "VideoSource"))
            throw new ArgumentException("图像源须放在实时监测节点之前，检测使用触发帧");
        if (!copy.Nodes.Skip(index + 1).Any(n => n.Enabled)) throw new ArgumentException("请在实时监测节点之后添加检测节点");
        _log = log; _io = io; _comm = comm;
        var before = new Recipe { Nodes = copy.Nodes.Take(index + 1).ToList(), BaseDir = copy.BaseDir, Rois = copy.Rois };
        var after = new Recipe { Nodes = copy.Nodes.Skip(index + 1).ToList(), BaseDir = copy.BaseDir, Rois = copy.Rois };
        _monitoring = new Pipeline(before, _ => { });
        try
        {
            _tracking = _monitoring.Nodes.OfType<RealtimeTrackingNode>().Single();
            _tracking.EnsureLoaded(recipe.BaseDir);
            foreach (var source in _monitoring.Nodes.OfType<ImageSourceNode>()) source.FrameProvider = provider;
            _inspection = new Pipeline(after, log);
            _jobs = Channel.CreateBounded<Job>(new BoundedChannelOptions(
                TrackingOptions.Int(_tracking.Params, "queue_capacity", 8, 1, 128)) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
        }
        catch { _monitoring.Dispose(); throw; }
    }

    public void Start()
    {
        if (_task != null) throw new InvalidOperationException("监测不可重复启动，请创建新会话");
        _task = Task.Run(RunAsync);
        StateChanged?.Invoke(true);
    }

    private async Task RunAsync()
    {
        var worker = Task.Run(InspectAsync);
        try
        {
            var interval = TrackingOptions.Int(_tracking.Params, "interval_ms", 33, 1, 10000);
            while (!_stop.IsCancellationRequested)
            {
                var started = Stopwatch.GetTimestamp();
                using var empty = new Mat();
                var snapshot = _monitoring.Run(empty, "MONITOR", acceptTracking: false);
                try
                {
                    if (snapshot.EndOfStream)
                    {
                        _log("[实时监测] 视频播放结束，停止取帧并等待已接受的检测任务完成");
                        break;
                    }
                    if (snapshot.Decision == "ERROR" || snapshot.DisplayImage == null)
                        throw new InvalidOperationException(snapshot.Error ?? "监测输入为空或节点执行失败");
                    foreach (var id in _tracking.PendingIds)
                    {
                        var captured = Clone(snapshot);
                        var job = new Job(id, $"TRACK_{_session}_{id}", captured, Stopwatch.GetTimestamp());
                        if (!_jobs.Writer.TryWrite(job))
                        {
                            Release(captured);
                            throw new InvalidOperationException($"检测队列已满，工件 {id} 未提交，监测已停止；请检查检测节拍后重新启动");
                        }
                        _tracking.Accept([id]);
                        _log($"[实时监测] 工件 {id} 穿线，已提交 {job.EventId}");
                    }
                    snapshot.NodeValues[_tracking.Name]["tracks"] = JsonSerializer.Serialize(_tracking.Tracks);
                    if (Monitored is { } preview) { preview(snapshot); snapshot = null!; }
                }
                finally { if (snapshot != null) Release(snapshot); }
                var delay = interval - Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (delay > 0) await Task.Delay((int)delay, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception ex) { _log("[实时监测] " + ex.Message); Failed?.Invoke(ex.Message); }
        finally
        {
            _jobs.Writer.TryComplete();
            await worker.ConfigureAwait(false);
            StateChanged?.Invoke(false);
        }
    }

    private async Task InspectAsync()
    {
        await foreach (var job in _jobs.Reader.ReadAllAsync())
        {
            try
            {
                using var input = job.Snapshot.DisplayImage!.Clone();
                var images = job.Snapshot.NodeImages.ToDictionary(kv => kv.Key, kv => kv.Value.Clone());
                var result = _inspection.Run(input, job.EventId, cameraIoOutput: _io, sourceOverrides: images, commRuntime: _comm,
                    initialNodeValues: job.Snapshot.NodeValues);
                foreach (var (name, original) in job.Snapshot.NodeImages) result.NodeImages[name] = original.Clone();
                foreach (var (name, annotations) in job.Snapshot.NodeAnnotations) result.NodeAnnotations[name] = annotations;
                if (result.DisplayImage == null)
                {
                    result.DisplayNodeName = _tracking.Name;
                    result.DisplayImage = result.NodeImages[_tracking.Name];
                }
                result.NodeValues[_tracking.Name] = new(job.Snapshot.NodeValues[_tracking.Name])
                {
                    ["track_id"] = job.TrackId.ToString(), ["event_id"] = job.EventId,
                    ["queue_wait_ms"] = Stopwatch.GetElapsedTime(job.EnqueuedAt).TotalMilliseconds.ToString("F1")
                };
                if (Completed is { } completed) completed(result); else Release(result);
                _log($"[实时检测] {job.EventId} → {result.Decision}");
                if (result.Decision == "ERROR")
                {
                    Failed?.Invoke(result.Error ?? "检测节点失败");
                    _stop.Cancel();
                }
            }
            catch (Exception ex)
            {
                _log($"[实时检测] {job.EventId} 失败: {ex.Message}，保留已提交状态");
                Failed?.Invoke(ex.Message);
                _stop.Cancel();
            }
            finally { Release(job.Snapshot); }
        }
    }

    private static PipelineResult Clone(PipelineResult source)
    {
        var copy = new PipelineResult { DisplayNodeName = source.DisplayNodeName };
        foreach (var (key, image) in source.NodeImages) copy.NodeImages[key] = image.Clone();
        foreach (var (key, values) in source.NodeValues) copy.NodeValues[key] = new(values);
        foreach (var (key, annotations) in source.NodeAnnotations) copy.NodeAnnotations[key] = annotations;
        copy.DisplayImage = copy.NodeImages[source.DisplayNodeName!];
        return copy;
    }
    public static void Release(PipelineResult result)
    {
        foreach (var mat in result.NodeImages.Values.Distinct()) mat.Dispose();
    }
    public async Task StopAsync()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        _stop.Cancel();
        if (_task != null) await _task.ConfigureAwait(false);
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Cancel();
        _task?.GetAwaiter().GetResult();
        _monitoring.Dispose(); _inspection.Dispose(); _stop.Dispose();
    }
}
