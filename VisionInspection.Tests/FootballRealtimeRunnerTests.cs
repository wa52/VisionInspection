using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using OpenCvSharp;
using VisionInspection.Modules.Football;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballRealtimeRunnerTests
{
    [Fact]
    public async Task ProducerFailurePropagatesAndPendingImageIsReleased()
    {
        var image = new Mat(8, 8, MatType.CV_8UC3);
        async IAsyncEnumerable<FootballLiveFrame> Frames()
        {
            yield return new(image, 0, 0, 25, "test", Stopwatch.GetTimestamp());
            await Task.Yield();
            throw new InvalidDataException("source failed");
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => new FootballRealtimeRunner()
            .RunAsync(Frames(), (_, _) => ValueTask.CompletedTask).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(image.IsDisposed);
    }

    [Fact]
    public async Task SlowConsumerGetsNewestFrameAndAllImagesAreReleased()
    {
        var images = new List<Mat>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async IAsyncEnumerable<FootballLiveFrame> Frames([EnumeratorCancellation] CancellationToken token = default)
        {
            for (var i = 0; i < 20; i++)
            {
                if (i == 1) await release.Task.WaitAsync(token);
                var image = new Mat(8, 8, MatType.CV_8UC3); images.Add(image);
                yield return new(image, i, i * 40, 25, "test", Stopwatch.GetTimestamp());
            }
            finished.SetResult();
        }
        var seen = new List<long>();
        var result = await new FootballRealtimeRunner().RunAsync(Frames(), async (frame, token) =>
        {
            seen.Add(frame.Index);
            if (frame.Index == 0) { release.SetResult(); await finished.Task.WaitAsync(token); }
        }).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new long[] { 0, 19 }, seen);
        Assert.Equal(20, result.Captured); Assert.Equal(2, result.Processed); Assert.Equal(18, result.Dropped);
        Assert.All(images, image => Assert.True(image.IsDisposed));
    }

    [Fact]
    public async Task CancellationStopsProducerAndRunnerCanRestart()
    {
        using var stop = new CancellationTokenSource();
        var disposed = false;
        async IAsyncEnumerable<FootballLiveFrame> Frames([EnumeratorCancellation] CancellationToken token = default)
        {
            try
            {
                yield return new(new Mat(8, 8, MatType.CV_8UC3), 0, 0, 25, "test", Stopwatch.GetTimestamp());
                await Task.Delay(Timeout.Infinite, token);
            }
            finally { disposed = true; }
        }
        var runner = new FootballRealtimeRunner();
        var result = await runner.RunAsync(Frames(), (_, _) => { stop.Cancel(); return ValueTask.CompletedTask; }, stop.Token).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(result.Cancelled); Assert.True(disposed);
        await Assert.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(Frames(), (_, _) => throw new InvalidDataException("test failure")).WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
