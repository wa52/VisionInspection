using System.Diagnostics;
using System.Threading.Channels;
using OpenCvSharp;

namespace VisionInspection.Modules.Football;

public sealed record FootballLiveFrame(Mat Image, long Index, double TimestampMs, double Fps, string StreamId, long CapturedTicks) : IDisposable
{
    public void Dispose() => Image.Dispose();
    public double AgeMs => Stopwatch.GetElapsedTime(CapturedTicks).TotalMilliseconds;
}

public sealed record FootballRealtimeSummary(long Captured, long Processed, long Dropped, double ElapsedMs, bool Cancelled);

/// <summary>Owns incoming frames; handlers must clone images they retain after returning.</summary>
public sealed class FootballRealtimeRunner
{
    private int _running;
    public async Task<FootballRealtimeSummary> RunAsync(IAsyncEnumerable<FootballLiveFrame> source,
        Func<FootballLiveFrame, CancellationToken, ValueTask> process, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(process);
        if (Interlocked.Exchange(ref _running, 1) != 0) throw new InvalidOperationException("实时会话已运行。");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var queue = Channel.CreateBounded<FootballLiveFrame>(new BoundedChannelOptions(1)
        { SingleWriter = true, SingleReader = false, FullMode = BoundedChannelFullMode.Wait });
        long captured = 0, processed = 0, dropped = 0;
        var clock = Stopwatch.StartNew();
        var producer = Task.Run(async () =>
        {
            Exception? failure = null;
            try
            {
                await foreach (var frame in source.WithCancellation(stop.Token).ConfigureAwait(false))
                {
                    Interlocked.Increment(ref captured);
                    var published = false;
                    try
                    {
                        while (!queue.Writer.TryWrite(frame))
                        {
                            stop.Token.ThrowIfCancellationRequested();
                            if (queue.Reader.TryRead(out var old)) { old.Dispose(); Interlocked.Increment(ref dropped); }
                        }
                        published = true;
                    }
                    finally { if (!published) { frame.Dispose(); Interlocked.Increment(ref dropped); } }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception error) { failure = error; }
            finally { queue.Writer.TryComplete(failure); }
        }, CancellationToken.None);
        try
        {
            await foreach (var frame in queue.Reader.ReadAllAsync(stop.Token).ConfigureAwait(false))
            {
                using (frame)
                {
                    try { await process(frame, stop.Token).ConfigureAwait(false); Interlocked.Increment(ref processed); }
                    catch { Interlocked.Increment(ref dropped); throw; }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        finally
        {
            stop.Cancel();
            await producer.ConfigureAwait(false);
            while (queue.Reader.TryRead(out var pending)) { pending.Dispose(); Interlocked.Increment(ref dropped); }
            Volatile.Write(ref _running, 0);
        }
        return new(captured, processed, dropped, clock.Elapsed.TotalMilliseconds, cancellationToken.IsCancellationRequested);
    }
}
