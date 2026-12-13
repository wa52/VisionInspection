using OpenCvSharp;
using VisionInspection.Detection.Football;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballAppearanceSamplerTests
{
    private static FootballTrack Person(int id = 1) => new() { Id = id, ClassName = "player", Confidence = .9, Cx = 100, Cy = 100, Width = 40, Height = 80 };
    [Fact]
    public void MultipleCamerasShareOneAppearanceRequestAndRetainTheirOwnCache()
    {
        using var red = new Mat(200, 200, MatType.CV_8UC3, new Scalar(30, 40, 220));
        using var blue = new Mat(200, 200, MatType.CV_8UC3, new Scalar(220, 40, 30));
        var sampler = new FootballAppearanceSampler(); var calls = 0;
        IdentityEvidence?[][] Observe(IReadOnlyList<(Mat Image, IReadOnlyList<VisionInspection.Detection.YoloDetection> People)> requests)
        {
            calls++;
            return requests.Select(r => r.People.Select(_ => (IdentityEvidence?)new IdentityEvidence(r.Image == red ? [1, 0] : [0, 1])).ToArray()).ToArray();
        }
        var first = sampler.SampleMany([new("a", "sa", 0, red, [Person()]), new("b", "sb", 0, blue, [Person()])], 400, Observe);
        Assert.Equal(1, calls); Assert.All(first, s => Assert.Equal(1, s.Fresh));
        var next = sampler.SampleMany([new("a", "sa", 40, red, [Person()]), new("b", "sb", 40, blue, [Person()])], 400, Observe);
        Assert.Equal(1, calls); Assert.All(next, s => Assert.Equal(1, s.Cached));
        Assert.Equal(new float[] { 1, 0 }, next[0].Evidence[0]!.Embedding);
        Assert.Equal(new float[] { 0, 1 }, next[1].Evidence[0]!.Embedding);
    }
    [Fact]
    public void MalformedBatchDoesNotPartiallyCommitCameraCaches()
    {
        using var image = new Mat(200, 200, MatType.CV_8UC3, new Scalar(30, 40, 220));
        var sampler = new FootballAppearanceSampler();
        FootballAppearanceSampler.Frame[] frames = [new("a", "sa", 0, image, [Person()]), new("b", "sb", 0, image, [Person()])];
        Assert.Throws<System.IO.InvalidDataException>(() => sampler.SampleMany(frames, 400,
            _ => [new IdentityEvidence?[] { new([1, 0]) }, Array.Empty<IdentityEvidence?>()]));
        var next = sampler.SampleMany(frames, 400, requests => requests.Select(r => r.People.Select(_ => (IdentityEvidence?)new IdentityEvidence([1, 0])).ToArray()).ToArray());
        Assert.All(next, s => { Assert.Equal(1, s.Fresh); Assert.Equal(0, s.Cached); });
    }
    [Fact]
    public void RepeatedCameraWithinBatchIsRejectedBeforeInference()
    {
        using var image = new Mat(200, 200, MatType.CV_8UC3, Scalar.White);
        var sampler = new FootballAppearanceSampler(); var calls = 0;
        Assert.Throws<System.IO.InvalidDataException>(() => sampler.SampleMany(
            [new("a", "sa", 0, image, [Person()]), new("a", "sb", 0, image, [Person()])], 400,
            _ => { calls++; return []; }));
        Assert.Equal(0, calls);
    }
    [Fact]
    public void StableVisibleTrackDoesNotRepeatInferenceEveryFrame()
    {
        using var image = new Mat(200, 200, MatType.CV_8UC3, new Scalar(30, 40, 220));
        var sampler = new FootballAppearanceSampler(); var calls = 0;
        IdentityEvidence?[] Observe(Mat _, IReadOnlyList<VisionInspection.Detection.YoloDetection> people)
        { calls++; return people.Select(_ => (IdentityEvidence?)new IdentityEvidence([1, 0])).ToArray(); }
        sampler.Sample("a", "s", 0, image, [Person()], 400, Observe);
        var next = sampler.Sample("a", "s", 40, image, [Person()], 400, Observe);
        Assert.Equal(1, calls); Assert.Equal(1, next.Cached); Assert.Equal(0, next.Fresh);
    }
    [Fact]
    public void OccludedPeopleNeverReuseOrGenerateAppearance()
    {
        using var image = new Mat(200, 200, MatType.CV_8UC3, new Scalar(30, 40, 220));
        var sampler = new FootballAppearanceSampler(); var calls = 0;
        IdentityEvidence?[] Observe(Mat _, IReadOnlyList<VisionInspection.Detection.YoloDetection> people)
        { calls++; return people.Select(_ => (IdentityEvidence?)new IdentityEvidence([1, 0])).ToArray(); }
        var result = sampler.Sample("a", "s", 0, image, [Person(), Person(2)], 400, Observe);
        Assert.Equal(0, calls); Assert.All(result.Evidence, e => Assert.Null(e));
    }
    [Fact]
    public void ExistingCachedFeatureIsWithheldDuringOcclusion()
    {
        using var image = new Mat(200, 200, MatType.CV_8UC3, new Scalar(30, 40, 220));
        var sampler = new FootballAppearanceSampler(); var calls = 0;
        IdentityEvidence?[] Observe(Mat _, IReadOnlyList<VisionInspection.Detection.YoloDetection> people)
        { calls++; return people.Select(_ => (IdentityEvidence?)new IdentityEvidence([1, 0])).ToArray(); }
        sampler.Sample("a", "s", 0, image, [Person()], 400, Observe);
        var result = sampler.Sample("a", "s", 40, image, [Person(), Person(2)], 400, Observe);
        Assert.Equal(1, calls); Assert.Equal(0, result.Cached); Assert.All(result.Evidence, e => Assert.Null(e));
    }
    [Fact]
    public void TentativeLocalIdentityIsNeverReusedFromCache()
    {
        using var image = new Mat(200, 200, MatType.CV_8UC3, new Scalar(30, 40, 220));
        var sampler = new FootballAppearanceSampler(); var calls = 0;
        IdentityEvidence?[] Observe(Mat _, IReadOnlyList<VisionInspection.Detection.YoloDetection> people)
        { calls++; return people.Select(_ => (IdentityEvidence?)new IdentityEvidence([1, 0])).ToArray(); }
        sampler.Sample("a", "s", 0, image, [Person()], 400, Observe);
        Assert.Equal(1, sampler.Sample("a", "s", 40, image, [Person() with { Role = "person_observed" }], 400, Observe).Fresh);
        Assert.Equal(1, sampler.Sample("a", "s", 80, image, [Person()], 400, Observe).Fresh);
        Assert.Equal(3, calls);
    }
    [Fact]
    public void ExpiryColorStreamClockAndSizeChangesRefreshEvidence()
    {
        using var red = new Mat(200, 200, MatType.CV_8UC3, new Scalar(30, 40, 220));
        using var blue = new Mat(200, 200, MatType.CV_8UC3, new Scalar(220, 40, 30));
        using var bigger = new Mat(400, 400, MatType.CV_8UC3, new Scalar(220, 40, 30));
        var sampler = new FootballAppearanceSampler(); var calls = 0;
        IdentityEvidence?[] Observe(Mat _, IReadOnlyList<VisionInspection.Detection.YoloDetection> people)
        { calls++; return people.Select(_ => (IdentityEvidence?)new IdentityEvidence([1, 0])).ToArray(); }
        sampler.Sample("a", "s", 0, red, [Person()], 400, Observe);
        Assert.Equal(1, sampler.Sample("a", "s", 400, red, [Person()], 400, Observe).Fresh);
        Assert.Equal(1, sampler.Sample("a", "s", 440, blue, [Person()], 400, Observe).Fresh);
        Assert.Equal(1, sampler.Sample("a", "new", 480, blue, [Person()], 400, Observe).Fresh);
        Assert.Equal(1, sampler.Sample("a", "new", 10, blue, [Person()], 400, Observe).Fresh);
        Assert.Equal(1, sampler.Sample("a", "new", 40, bigger, [Person()], 400, Observe).Fresh);
        Assert.Equal(1, sampler.Sample("a", "new", 80, bigger, [Person()], 0, Observe).Fresh);
        Assert.Equal(7, calls);
    }
}
