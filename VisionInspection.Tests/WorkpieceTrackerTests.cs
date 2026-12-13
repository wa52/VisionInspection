using VisionInspection.Detection;
using VisionInspection.Detection.Tracking;
using Xunit;

namespace VisionInspection.Tests;

public class WorkpieceTrackerTests
{
    private static WorkpieceTracker Create(bool reverse = false, double endY = .9) => new(new TrackingOptions(
        2, 10, .01, reverse, new(.5, .1, .5, endY), new(0, 0, 1, 1)));
    private static YoloDetection Box(double x, double y = 200) => new(0, "part", .95f, x, y, 160, 100);

    [Fact]
    public void ContinuousCrossing_SubmitsOnlyOnce_EvenAfterReturnAndRecross()
    {
        var tracker = Create();
        var accepted = new List<int>();
        foreach (var x in Enumerable.Range(0, 50).Select(i => 300 + i * 10)
            .Concat(Enumerable.Range(0, 50).Select(i => 790 - i * 10))
            .Concat(Enumerable.Range(0, 50).Select(i => 300 + i * 10)))
        {
            var pending = tracker.Update([Box(x)], 1000, 500).Where(t => t.Pending).Select(t => t.Id).ToArray();
            accepted.AddRange(pending); tracker.Accept(pending);
        }
        Assert.Single(accepted);
    }

    [Fact]
    public void ShortOcclusion_PreservesIdAndSubmittedFlag()
    {
        var tracker = Create();
        TrackedObject? last = null;
        for (var x = 300; x <= 600; x += 10)
        {
            last = Assert.Single(tracker.Update([Box(x)], 1000, 500));
            if (last.Pending) tracker.Accept([last.Id]);
        }
        for (var i = 0; i < 3; i++) tracker.Update([], 1000, 500);
        var recovered = Assert.Single(tracker.Update([Box(640)], 1000, 500));
        Assert.Equal(last!.Id, recovered.Id);
        Assert.True(recovered.Submitted);
        Assert.False(recovered.Pending);
    }

    [Fact]
    public void TwoWorkpieces_EachReceivesOneIndependentTrigger()
    {
        var tracker = Create();
        var ids = new List<int>();
        for (var x = 300; x <= 750; x += 10)
        {
            var pending = tracker.Update([Box(x, 130), Box(x - 50, 370)], 1000, 500).Where(t => t.Pending).Select(t => t.Id).ToArray();
            ids.AddRange(pending); tracker.Accept(pending);
        }
        Assert.Equal(2, ids.Count);
        Assert.Equal(2, ids.Distinct().Count());
    }

    [Fact]
    public void StartupPastLineAndLineJitter_DoNotTrigger()
    {
        var startup = Create();
        for (var x = 550; x <= 700; x += 10) Assert.DoesNotContain(startup.Update([Box(x)], 1000, 500), t => t.Pending);
        var jitter = Create();
        for (var i = 0; i < 50; i++) Assert.DoesNotContain(jitter.Update([Box(i % 2 == 0 ? 494 : 506)], 1000, 500), t => t.Pending);
    }

    [Fact]
    public void ReverseDirectionAndFiniteSegment_AreEnforced()
    {
        var reverse = Create(true);
        var outside = Create(endY: .5);
        var triggers = 0;
        for (var x = 700; x >= 300; x -= 10)
        {
            var pending = reverse.Update([Box(x)], 1000, 500).Where(t => t.Pending).Select(t => t.Id).ToArray();
            triggers += pending.Length; reverse.Accept(pending);
            Assert.DoesNotContain(outside.Update([Box(1000 - x, 400)], 1000, 500), t => t.Pending);
        }
        Assert.Equal(1, triggers);
    }

    [Fact]
    public void UnacceptedCrossing_RemainsPendingUntilAccepted()
    {
        var tracker = Create();
        for (var x = 300; x <= 650; x += 10) tracker.Update([Box(x)], 1000, 500);
        var pending = Assert.Single(tracker.Update([Box(650)], 1000, 500));
        Assert.True(pending.Pending);
        tracker.Accept([pending.Id]);
        var accepted = Assert.Single(tracker.Update([Box(650)], 1000, 500));
        Assert.True(accepted.Submitted); Assert.False(accepted.Pending);
    }

    [Fact]
    public void ConfirmationRequiresConsecutiveObservations()
    {
        var tracker = new WorkpieceTracker(new TrackingOptions(3, 10, .01, false, new(.5, .1, .5, .9), new(0, 0, 1, 1)));
        tracker.Update([Box(350)], 1000, 500);
        tracker.Update([Box(360)], 1000, 500);
        tracker.Update([], 1000, 500);
        var returned = Assert.Single(tracker.Update([Box(380)], 1000, 500));
        Assert.False(returned.Confirmed);
        tracker.Update([Box(390)], 1000, 500);
        Assert.True(Assert.Single(tracker.Update([Box(400)], 1000, 500)).Confirmed);
    }
}
