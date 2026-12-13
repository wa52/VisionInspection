using System.Collections.Concurrent;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Tracking;
using VisionInspection.Models;
using VisionInspection.Production;
using Xunit;

namespace VisionInspection.Tests;

public sealed class RealtimeMonitoringTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tracking_" + Guid.NewGuid().ToString("N"));
    // A tiny deterministic ONNX fixture: image mean determines X. Runs the real inference and postprocessing path.
    private const string Fixture = "CAg6pQIKOQoGaW1hZ2VzEgFtIgpSZWR1Y2VNZWFuKg8KBGF4ZXNAAUACQAOgAQcqDwoIa2VlcGRpbXMYAKABAgoTCgFtCgVzY2FsZRICY3giA011bAoYCgJjeAoEYXhlcxIBeCIJVW5zcXVlZXplCiQKAXgKBHJlc3QSBHByZWQiBkNvbmNhdCoLCgRheGlzGAGgAQISEHRyYWNraW5nX2ZpeHR1cmUqEQgBEAEiBAAAgEJCBXNjYWxlKg4IAhAHOgIBAkIEYXhlcyogCAEIBAgBEAEiEAAAAEIAAOBBAADgQTMzcz9CBHJlc3RaIAoGaW1hZ2VzEhYKFAgBEhAKAggBCgIIAwoCCEAKAghAYhoKBHByZWQSEgoQCAESDAoCCAEKAggFCgIIAUIECgAQDQ==";
    public RealtimeMonitoringTests()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(Path.Combine(_dir, "best.onnx"), Convert.FromBase64String(Fixture));
        File.WriteAllText(Path.Combine(_dir, "classes.txt"), "part");
    }
    public void Dispose() => Directory.Delete(_dir, true);
    private Recipe Recipe(int queue = 8) => new()
    {
        Nodes = [new() { Name = "source", Type = "ImageSource", Params = new() { ["source_kind"] = "相机" } },
            new() { Name = "tracking", Type = "RealtimeTracking", Params = new()
                { ["source"] = "source", ["model_dir"] = _dir, ["confirm_frames"] = "2", ["interval_ms"] = "2", ["lost_frames"] = "3",
                  ["queue_capacity"] = queue.ToString(), ["monitor_roi"] = JsonSerializer.Serialize(new TriggerGeometry(.05, .05, .95, .95)) } },
            new() { Name = "display", Type = "Geometry", Params = new() { ["source"] = "source", ["op"] = "resize", ["scale"] = "1" } }]
    };

    [Fact]
    public async Task ActualOnnxAndPipeline_UsesCrossingFrameOnce_WhileMonitoringContinues()
    {
        var frame = 0; var monitored = 0;
        var inspections = new ConcurrentQueue<PipelineResult>();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var runner = new RealtimeMonitoringRunner(Recipe(), _ =>
            new Mat(64, 64, MatType.CV_8UC3, Scalar.All(Math.Min(220, 40 + Interlocked.Increment(ref frame) * 4))), _ => { });
        runner.Monitored += r => { RealtimeMonitoringRunner.Release(r); if (Interlocked.Increment(ref monitored) >= 65) ready.TrySetResult(); };
        runner.Completed += inspections.Enqueue;
        runner.Start();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await runner.StopAsync();
        var result = Assert.Single(inspections);
        try
        {
            Assert.Equal("OK", result.Decision);
            Assert.StartsWith("TRACK_", result.Image);
            Assert.True(double.Parse(result.NodeValues["tracking"]["queue_wait_ms"]) >= 0);
            var mean = Cv2.Mean(result.NodeImages["display"]).Val0;
            Assert.InRange(mean, 128, 180); // Must be the crossing frame, not the later frame at X=220.
            Assert.False(runner.IsRunning);
        }
        finally { RealtimeMonitoringRunner.Release(result); }
    }

    [Fact]
    public async Task VideoMonitoring_EofDrainsOneFrozenTrigger_AndRestartUsesNewSession()
    {
        var path = Path.Combine(_dir, "crossing.avi");
        using (var writer = new VideoWriter(path, FourCC.MJPG, 100, new Size(64, 64)))
        {
            Assert.True(writer.IsOpened());
            for (var i = 0; i < 65; i++)
            {
                using var frame = new Mat(64, 64, MatType.CV_8UC3, Scalar.All(Math.Min(220, 40 + i * 4)));
                writer.Write(frame);
            }
        }
        var recipe = Recipe();
        recipe.Nodes[0].Type = "VideoSource";
        recipe.Nodes[0].Params = new() { ["path"] = path };
        var eventIds = new List<string>();
        for (var session = 0; session < 2; session++)
        {
            var previews = 0;
            var failures = new ConcurrentQueue<string>();
            var inspections = new ConcurrentQueue<PipelineResult>();
            var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var runner = new RealtimeMonitoringRunner(recipe, _ => null, _ => { });
            runner.Monitored += r => { Interlocked.Increment(ref previews); RealtimeMonitoringRunner.Release(r); };
            runner.Completed += inspections.Enqueue;
            runner.Failed += failures.Enqueue;
            runner.StateChanged += running => { if (!running) ended.TrySetResult(); };
            runner.Start();
            await ended.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await runner.StopAsync();
            try
            {
                Assert.Empty(failures);
                Assert.Equal(65, previews);
                Assert.False(runner.IsRunning);
                var result = Assert.Single(inspections);
                Assert.Equal("OK", result.Decision);
                Assert.InRange(Cv2.Mean(result.NodeImages["display"]).Val0, 128, 180);
                var sourceIndex = int.Parse(result.NodeValues["source"]["frame_index"]);
                Assert.InRange(sourceIndex, 22, 35);
                foreach (var key in new[] { "stream_id", "frame_index", "timestamp_ms", "fps" })
                    Assert.Equal(result.NodeValues["source"][key], result.NodeValues["tracking"][key]);
                eventIds.Add(result.NodeValues["tracking"]["event_id"]);
            }
            finally { foreach (var result in inspections) RealtimeMonitoringRunner.Release(result); }
        }
        Assert.Equal(2, eventIds.Distinct().Count());
    }

    [Theory]
    [InlineData("VideoSource", false)]
    [InlineData("ReceiveData", true)]
    public void Monitoring_RejectsSourcesAfterGate_AndExternalReadsBeforeGate(string type, bool beforeGate)
    {
        var recipe = Recipe();
        recipe.Nodes.Insert(beforeGate ? 1 : 2, new RecipeNode { Name = "invalid", Type = type });
        Assert.Throws<ArgumentException>(() => new RealtimeMonitoringRunner(recipe, _ => null, _ => { }));
    }

    [Fact]
    public void Node_RegionAndCategoryFilter_ExcludeTargets_AndGeometryRoundtrips()
    {
        var definition = Recipe().Nodes[1];
        definition.Params["monitor_roi"] = JsonSerializer.Serialize(new TriggerGeometry(.7, .1, .9, .9));
        using var node = new RealtimeTrackingNode("track", definition.Params);
        node.EnsureLoaded(_dir);
        using var image = new Mat(64, 64, MatType.CV_8UC3, Scalar.All(60));
        var context = new PipelineRunContext(image);
        context.Images["source"] = image;
        var result = node.Run(image, context);
        try { Assert.Equal("0", result.Values["track_count"]); }
        finally { result.OutputImage?.Dispose(); }
        definition.Params["classes"] = "unmatched";
        definition.Params["monitor_roi"] = JsonSerializer.Serialize(new TriggerGeometry(0, 0, 1, 1));
        var restored = JsonSerializer.Deserialize<RecipeNode>(JsonSerializer.Serialize(definition))!;
        Assert.Equal(definition.Params, restored.Params);
        using var filtered = new RealtimeTrackingNode("track", restored.Params);
        filtered.EnsureLoaded(_dir);
        var filteredResult = filtered.Run(image, context);
        try { Assert.Equal("0", filteredResult.Values["track_count"]); }
        finally { filteredResult.OutputImage?.Dispose(); }
    }

    [Fact]
    public async Task QueueOverflow_ReportsFailure_AndDrainsAlreadyAcceptedJobs()
    {
        var results = 0; var frame = -1;
        var errors = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var inspectionGate = new ManualResetEventSlim();
        var type = "SlowTrackingInspection_" + Guid.NewGuid().ToString("N");
        NodeFactory.Register(type, (name, _) => new SlowInspection(name, inspectionGate));
        var recipe = Recipe(1);
        recipe.Nodes.Add(new RecipeNode { Type = type, Name = "slow" });
        using var runner = new RealtimeMonitoringRunner(recipe, _ =>
        {
            var index = Interlocked.Increment(ref frame) % 26;
            return new Mat(64, 64, MatType.CV_8UC3, Scalar.All(index < 14 ? 35 + index * 14 : 0));
        }, _ => { });
        runner.Failed += message => errors.TrySetResult(message);
        runner.Completed += r => { Interlocked.Increment(ref results); RealtimeMonitoringRunner.Release(r); };
        runner.Start();
        string message;
        try { message = await errors.Task.WaitAsync(TimeSpan.FromSeconds(20)); }
        finally { inspectionGate.Set(); await runner.StopAsync(); }
        Assert.Contains("队列已满", message);
        Assert.InRange(results, 1, 2);
        Assert.False(runner.IsRunning);
    }

    [Fact]
    public void InvalidModelAndGeometry_FailExplicitly()
    {
        var bad = Recipe(); bad.Nodes[1].Params["model_dir"] = Path.Combine(_dir, "missing");
        Assert.ThrowsAny<Exception>(() => new RealtimeMonitoringRunner(bad, _ => null, _ => { }));
        Assert.Throws<ArgumentException>(() => new TriggerGeometry(.5, .5, .5, .5).Validate(false));
    }

    [Fact]
    public async Task ExecutionService_RepeatedStartStop_EndsAllMonitoringCallbacks()
    {
        var frame = 0; var callbacks = 0;
        var recipe = Recipe();
        using var service = new RecipeExecutionService(() => recipe, _ => { },
            () => _ => new Mat(64, 64, MatType.CV_8UC3, Scalar.All(Math.Min(220, 40 + Interlocked.Increment(ref frame) * 4))), () => null);
        service.Completed += RealtimeMonitoringRunner.Release;
        for (var session = 0; session < 3; session++)
        {
            frame = 0;
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Preview(PipelineResult r)
            {
                RealtimeMonitoringRunner.Release(r);
                if (Interlocked.Increment(ref callbacks) > 10) ready.TrySetResult();
            }
            callbacks = 0; service.Monitored += Preview;
            await service.ToggleContinuousAsync();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await service.StopAsync();
            Assert.False(service.IsRunning);
            var stoppedCount = callbacks;
            await Task.Delay(30);
            Assert.Equal(stoppedCount, callbacks);
            service.Monitored -= Preview;
        }
    }

    private sealed class SlowInspection(string name, ManualResetEventSlim gate) : IModelNode
    {
        public string Name { get; set; } = name;
        public string Type => "SlowTrackingInspection";
        public bool Enabled { get; set; } = true;
        public IReadOnlyList<ParamDef> ParamDefs => [];
        public IReadOnlyDictionary<string, string> Params { get; } = new Dictionary<string, string>();
        public void SetParam(string key, string value) { }
        public NodeResult Run(Mat bgr, PipelineRunContext ctx)
        {
            if (!gate.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("测试检测任务等待释放超时");
            return new();
        }
        public void Dispose() { }
    }
}
