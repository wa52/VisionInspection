using System.Text.Json;
using VisionInspection.Detection.Football;
using VisionInspection.Modules.Football;
using VisionInspection.Detection;
using OpenCvSharp;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballMultiCameraTests
{
    private static FootballCameraCalibration Camera(double x) => new(JsonSerializer.SerializeToElement(new {
        position_meters = new[] { x, 0, -10 }, rotation_matrix = new[] { new[] { 1, 0, 0 }, new[] { 0, 1, 0 }, new[] { 0, 0, 1 } },
        x_focal_length = 100, y_focal_length = 100, principal_point = new[] { 100, 100 } }));
    private static Dictionary<string, FootballCameraCalibration> Cameras() => new() { ["a"] = Camera(-5), ["b"] = Camera(5), ["c"] = Camera(10) };
    private static CameraObservation Observation(string camera, FootballCameraCalibration cal, int id, string role, double x, double y, double z = 0)
    { var p = cal.Project(x, y, z)!.Value; return new(camera, id, role, "Unknown", p.X, p.Y, .9); }
    [Theory]
    [InlineData("player")]
    [InlineData("referee")]
    [InlineData("ball")]
    public void ThreeViewsCountOneWithoutRosterCap(string role)
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        var result = fusion.Update("match", 0, cameras.Select((c, i) => Observation(c.Key, c.Value, i, role, 1, 2, role == "ball" ? -2 : 0)).ToArray(), cameras);
        Assert.Single(result.Targets); Assert.Equal(3, result.Targets[0].Members.Length); Assert.Empty(result.Unresolved);
        Assert.Equal(role == "ball" ? -2 : 0, result.Targets[0].Z, 5);
    }
    [Fact]
    public void DistinctPlayersAndRefereeNeverMerge()
    {
        var cameras = Cameras(); var obs = cameras.Take(2).SelectMany(c => new[] {
            Observation(c.Key, c.Value, 1, "player", 1, 2), Observation(c.Key, c.Value, 2, "player", 4, 2),
            Observation(c.Key, c.Value, 3, "referee", 1, 2) }).ToArray();
        var result = new FootballMultiCameraFusion().Update("m", 0, obs, cameras);
        Assert.Equal(3, result.Targets.Length); Assert.Equal(2, result.Targets.Count(t => t.Role == "player"));
    }
    [Fact]
    public void SameCameraDoesNotMergeEvenAtSamePosition()
    {
        var cameras = Cameras(); var result = new FootballMultiCameraFusion().Update("m", 0,
            [Observation("a", cameras["a"], 1, "player", 0, 0), Observation("a", cameras["a"], 2, "player", 0, 0)], cameras);
        Assert.Equal(2, result.Targets.Length);
    }
    [Fact]
    public void AmbiguousNearPlayersAreUnresolvedNotFalseConfirmedCounts()
    {
        var cameras = Cameras(); var result = new FootballMultiCameraFusion().Update("m", 0,
            [Observation("a", cameras["a"], 1, "player", 0, 0), Observation("a", cameras["a"], 2, "player", .1, 0),
             Observation("b", cameras["b"], 1, "player", .05, 0)], cameras);
        Assert.Empty(result.Targets); Assert.Equal(3, result.Unresolved.Length);
    }
    [Fact]
    public void MonocularBallNotInventedAsTriangulatedBall()
    {
        var cameras = Cameras(); var result = new FootballMultiCameraFusion().Update("m", 0,
            [Observation("a", cameras["a"], 1, "ball", 0, 0)], cameras);
        Assert.Empty(result.Targets); Assert.Single(result.Unresolved);
    }
    [Fact]
    public void CameraNamespacePreventsLocalIdCollisionAndKeepsTemporalIdentity()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        var observations = cameras.Take(2).Select(c => Observation(c.Key, c.Value, 1, "player", 2, 1)).ToArray();
        var first = fusion.Update("m", 0, observations, cameras);
        var second = fusion.Update("m", .04, observations, cameras);
        Assert.Equal(first.Targets[0].Id, second.Targets[0].Id); Assert.Equal(2, second.Targets[0].Members.Length);
    }
    [Fact]
    public void ReunitingSplitViewsKeepsOldestIdentityInsteadOfAllocatingThird()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        var first = fusion.Update("m", 0, [Observation("a", cameras["a"], 1, "player", 0, 0),
            Observation("b", cameras["b"], 1, "player", 1.3, 0)], cameras);
        Assert.Equal(2, first.Targets.Length);
        var next = fusion.Update("m", .04, [Observation("a", cameras["a"], 1, "player", 0, 0),
            Observation("b", cameras["b"], 1, "player", .1, 0)], cameras);
        Assert.Equal(first.Targets.Min(t => t.Id), Assert.Single(next.Targets).Id);
    }
    [Fact]
    public void TemporarilyAbsentCameraRetainsIdentityAmongNearbyPlayers()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        var first = fusion.Update("m", 0, new[] { "a", "b" }.SelectMany(c => new[] {
            Observation(c, cameras[c], 1, "player", 0, 0), Observation(c, cameras[c], 2, "player", 2.5, 0) }).ToArray(), cameras);
        var id = first.Targets.Single(t => t.X < 1).Id;
        fusion.Update("m", .1, [Observation("b", cameras["b"], 1, "player", 0, 0), Observation("b", cameras["b"], 2, "player", 2.5, 0)], cameras);
        var last = fusion.Update("m", .2, [Observation("a", cameras["a"], 1, "player", .5, 0), Observation("a", cameras["a"], 2, "player", 2.5, 0)], cameras);
        Assert.Equal(id, last.Targets.Single(t => t.X < 1).Id);
    }
    [Theory]
    [InlineData(31)]
    [InlineData(51)]
    public void HistoricalCameraAppearanceRecoversAfterFullOcclusion(int missingFrames)
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        var front = new float[] { 1, 0 }; var back = new float[] { .5f, (float)Math.Sqrt(.75) };
        var first = fusion.Update("m", 0, [Observation("a", cameras["a"], 1, "player", 0, 0) with { Appearance = front },
            Observation("b", cameras["b"], 1, "player", 0, 0) with { Appearance = back }], cameras);
        fusion.Update("m", .04, [Observation("b", cameras["b"], 1, "player", 0, 0) with { Appearance = back }], cameras);
        var result = fusion.Update("m", .04 + missingFrames / 25d,
            [Observation("a", cameras["a"], 99, "player", 0, 0) with { Appearance = front }], cameras);
        Assert.Equal(first.Targets[0].Id, Assert.Single(result.Targets).Id);
    }
    [Fact]
    public void EstablishedCrossViewPairsSurviveNearNeighborProjectionCrossing()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        fusion.Update("m", 0, new[] { "a", "b" }.SelectMany(c => new[] {
            Observation(c, cameras[c], 1, "player", 0, 0), Observation(c, cameras[c], 2, "player", 3, 0) }).ToArray(), cameras);
        var result = fusion.Update("m", .04, [Observation("a", cameras["a"], 1, "player", .8, 0),
            Observation("a", cameras["a"], 2, "player", 2, 0), Observation("b", cameras["b"], 1, "player", 1.6, 0),
            Observation("b", cameras["b"], 2, "player", 1, 0)], cameras);
        Assert.Equal(2, result.Targets.Length);
        Assert.All(result.Targets, t => Assert.Single(t.Members.Select(m => m.LocalId).Distinct()));
        Assert.Empty(fusion.IdentityAliases);
    }
    [Fact]
    public void PeoplePreviouslySeenTogetherCannotBeAliasedWhenOtherViewsDisappear()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        fusion.Update("m", 0, new[] { "a", "b" }.SelectMany(c => new[] {
            Observation(c, cameras[c], 1, "player", 0, 0), Observation(c, cameras[c], 2, "player", 3, 0) }).ToArray(), cameras);
        var result = fusion.Update("m", .04, [Observation("a", cameras["a"], 1, "player", 1, 0),
            Observation("b", cameras["b"], 2, "player", 1, 0)], cameras);
        Assert.Equal(2, result.Targets.Length); Assert.Empty(fusion.IdentityAliases);
        Assert.True(fusion.RecentSeparationRejections > 0);
    }
    [Fact]
    public void RecentSeparationDoesNotBecomePermanentIdentityExclusion()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        fusion.Update("m", 0, new[] { "a", "b" }.SelectMany(c => new[] {
            Observation(c, cameras[c], 1, "player", 0, 0), Observation(c, cameras[c], 2, "player", 3, 0) }).ToArray(), cameras);
        var result = fusion.Update("m", .5, [Observation("a", cameras["a"], 1, "player", 1, 0),
            Observation("b", cameras["b"], 2, "player", 1, 0)], cameras);
        Assert.Single(result.Targets); Assert.Equal(0, fusion.RecentSeparationRejections);
    }
    [Fact]
    public void NewTrackCannotStealIdentityFromVisibleContinuingTrack()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        var first = fusion.Update("m", 0, [Observation("a", cameras["a"], 1, "player", 0, 0)], cameras);
        var next = fusion.Update("m", .04, [Observation("a", cameras["a"], 99, "player", .1, 0),
            Observation("a", cameras["a"], 1, "player", 0, 0)], cameras);
        Assert.Equal(first.Targets[0].Id, next.Targets.Single(t => t.Members[0].LocalId == 1).Id);
        Assert.NotEqual(first.Targets[0].Id, next.Targets.Single(t => t.Members[0].LocalId == 99).Id);
    }
    [Fact]
    public void ReturningCameraUsesItsOwnGalleryBeforeOtherViewLookalikes()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        var front = new float[] { 1, 0 }; var back = new float[] { .65f, .76f };
        var first = fusion.Update("m", 0, [
            Observation("a", cameras["a"], 1, "player", 0, 0) with { Appearance = front },
            Observation("b", cameras["b"], 1, "player", 0, 0) with { Appearance = back },
            Observation("a", cameras["a"], 2, "player", 3, 0) with { Appearance = back },
            Observation("b", cameras["b"], 2, "player", 3, 0) with { Appearance = front }], cameras);
        var next = fusion.Update("m", 1, [Observation("a", cameras["a"], 99, "player", 1, 0) with { Appearance = front }], cameras);
        Assert.Equal(first.Targets.Single(t => t.X < 1).Id, Assert.Single(next.Targets).Id);
    }
    [Fact]
    public void RecentIdentityUsesCurrentAppearanceNotOutdatedLookalike()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        var front = new float[] { 1, 0 }; var back = new float[] { .65f, .76f };
        var first = fusion.Update("m", 0, [Observation("a", cameras["a"], 1, "player", 0, 0) with { Appearance = front },
            Observation("a", cameras["a"], 2, "player", 2.5, 0) with { Appearance = front }], cameras);
        fusion.Update("m", .04, [Observation("a", cameras["a"], 1, "player", 0, 0) with { Appearance = back },
            Observation("a", cameras["a"], 2, "player", 2.5, 0) with { Appearance = front }], cameras);
        var next = fusion.Update("m", .08, [Observation("a", cameras["a"], 99, "player", 1.3, 0) with { Appearance = front }], cameras);
        Assert.Equal(first.Targets.Single(t => t.X > 2).Id, Assert.Single(next.Targets).Id);
    }
    [Fact]
    public void MultiViewContinuationWinsOverConflictingSingleView()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        var first = fusion.Update("m", 0, [Observation("a", cameras["a"], 1, "player", 0, 0),
            Observation("b", cameras["b"], 1, "player", 0, 0)], cameras);
        var next = fusion.Update("m", .4, [Observation("a", cameras["a"], 1, "player", 4, 0),
            Observation("b", cameras["b"], 1, "player", 0, 0), Observation("c", cameras["c"], 1, "player", 0, 0)], cameras);
        Assert.Equal(first.Targets[0].Id, next.Targets.Single(t => t.Members.Length == 2).Id);
    }
    [Fact]
    public void DistinctAppearanceRecoversNewLocalIdsWithoutSwappingNearbyPlayers()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        CameraObservation[] Frame(int offset, double x, double y) => new[] { "a", "b" }.SelectMany(c => new[] {
            Observation(c, cameras[c], 1 + offset, "player", x, 0) with { Appearance = [1, 0] },
            Observation(c, cameras[c], 2 + offset, "player", y, 0) with { Appearance = [0, 1] } }).ToArray();
        var first = fusion.Update("m", 0, Frame(0, 0, 2.5), cameras);
        var next = fusion.Update("m", .1, Frame(30, .8, 1.7), cameras);
        Assert.Equal(first.Targets.Single(t => t.X < 1).Id, next.Targets.Single(t => t.X < 1).Id);
        Assert.Equal(first.Targets.Single(t => t.X > 1).Id, next.Targets.Single(t => t.X > 1).Id);
    }
    [Fact]
    public void ContradictingAppearanceRejectsReusedLocalIdentity()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        var first = fusion.Update("m", 0, [Observation("a", cameras["a"], 1, "player", 0, 0) with { Appearance = [1, 0] },
            Observation("a", cameras["a"], 2, "player", 1.5, 0) with { Appearance = [0, 1] }], cameras);
        var next = fusion.Update("m", .1, [Observation("a", cameras["a"], 1, "player", 1.5, 0) with { Appearance = [0, 1] },
            Observation("a", cameras["a"], 2, "player", 0, 0) with { Appearance = [1, 0] }], cameras);
        Assert.Equal(first.Targets.Single(t => t.X > 1).Id, next.Targets.Single(t => t.X > 1).Id);
    }
    [Fact]
    public void StrongContradictionCannotUseUniqueNearestFallback()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        var first = fusion.Update("m", 0, [Observation("a", cameras["a"], 1, "player", 0, 0) with { Appearance = [1, 0] }], cameras);
        var next = fusion.Update("m", .1, [Observation("a", cameras["a"], 1, "player", 0, 0) with { Appearance = [0, 1] }], cameras);
        Assert.NotEqual(first.Targets[0].Id, next.Targets[0].Id);
    }
    [Fact]
    public void AirborneBallAbovePenaltyMarkIsNotQuarantined()
    {
        var cameras = Cameras(); var result = new FootballMultiCameraFusion().Update("m", 0,
            cameras.Take(2).Select(c => Observation(c.Key, c.Value, 1, "ball", 41.5, 0, -1)).ToArray(), cameras);
        Assert.Single(result.Targets); Assert.Empty(result.Unresolved);
    }
    [Fact]
    public void DisabledMarkGuardAllowsStationaryBallReview()
    {
        var cameras = Cameras(); var result = new FootballMultiCameraFusion().Update("m", 0,
            cameras.Take(2).Select(c => Observation(c.Key, c.Value, 1, "ball", 41.5, 0)).ToArray(), cameras, guardFieldMarks: false);
        Assert.Single(result.Targets); Assert.Empty(result.Unresolved);
    }
    [Fact]
    public void PluginRegistersIndependentNode() => Assert.Contains(new FootballModule().Nodes, n => n.TypeId == "FootballMultiCamera");
    [Fact]
    public void ParallelFootballNodeHasIndependentDefaultsAndNoIndustrialChanges()
    {
        Assert.Contains(new FootballModule().Nodes, n => n.TypeId == "FootballCameraBatch");
        using var node = new FootballCameraBatchNode("batch");
        Assert.Equal("1", node.Params["cpu_threads"]);
        Assert.Equal("0", FootballDetectionNode.StaticParamDefs.Single(p => p.Key == "cpu_threads").Default);
        Assert.Equal("path", node.ParamDefs.Single(p => p.Key == "calibration").Kind);
        using var image = new Mat();
        Assert.Throws<System.IO.InvalidDataException>(() => node.Run(image, new PipelineRunContext(image)));
    }
    [Fact]
    public void NoArtificialTwentyTwoPlayerCap()
    {
        var cameras = Cameras(); var observations = Enumerable.Range(0, 25)
            .Select(i => Observation("a", cameras["a"], i, "player", i - 12, 0)).ToArray();
        Assert.Equal(25, new FootballMultiCameraFusion().Update("m", 0, observations, cameras).Targets.Length);
    }
    [Fact]
    public void DuplicateCameraLocalIdIsRejected()
    {
        var cameras = Cameras(); var o = Observation("a", cameras["a"], 1, "player", 0, 0);
        Assert.Throws<System.IO.InvalidDataException>(() => new FootballMultiCameraFusion().Update("m", 0, [o, o], cameras));
    }
    [Fact]
    public void UnassignedPersonRemainsExplicitlyUnresolved()
    {
        var cameras = Cameras(); var o = Observation("a", cameras["a"], 1, "unassigned", 0, 0);
        var result = new FootballMultiCameraFusion().Update("m", 0, [o], cameras);
        Assert.Empty(result.Targets); Assert.Equal(o, Assert.Single(result.Unresolved));
    }
    [Fact]
    public void MultipleDistinctBallsAreNotCappedAtOne()
    {
        var cameras = Cameras(); var observations = cameras.Take(2).SelectMany(c => new[] {
            Observation(c.Key, c.Value, 1, "ball", -5, -5, -1), Observation(c.Key, c.Value, 2, "ball", 5, 5, -1) }).ToArray();
        Assert.Equal(2, new FootballMultiCameraFusion().Update("m", 0, observations, cameras).Targets.Length);
    }
    [Fact]
    public void GroundPenaltyMarkIsQuarantinedWithoutDeletingObservation()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        var observations = cameras.Take(2).Select(c => Observation(c.Key, c.Value, 1, "ball", 41.5, 0)).ToArray();
        var result = fusion.Update("m", 0, observations, cameras);
        Assert.Empty(result.Targets); Assert.Equal(2, result.Unresolved.Length);
    }
    [Fact]
    public void MovingBallNearPenaltyMarkIsNotPermanentlyMasked()
    {
        var cameras = Cameras(); var fusion = new FootballMultiCameraFusion();
        fusion.Update("m", 0, cameras.Take(2).Select(c => Observation(c.Key, c.Value, 1, "ball", 41.5, 0)).ToArray(), cameras);
        var result = fusion.Update("m", .2, cameras.Take(2).Select(c => Observation(c.Key, c.Value, 1, "ball", 42.2, 0)).ToArray(), cameras);
        Assert.Single(result.Targets); Assert.Empty(result.Unresolved);
    }
    [Fact]
    public void ConsistentBodyTriangulationResolvesBiasedBoundingBoxFeet()
    {
        var cameras = Cameras(); var a = cameras["a"].Project(0, 0, -1)!.Value; var b = cameras["b"].Project(0, 0, -1)!.Value;
        var result = new FootballMultiCameraFusion().Update("m", 0,
            [Observation("a", cameras["a"], 1, "player", -1.4, 0) with { BodyX = a.X, BodyY = a.Y },
             Observation("b", cameras["b"], 1, "player", 1.4, 0) with { BodyX = b.X, BodyY = b.Y }], cameras);
        Assert.Single(result.Targets); Assert.Equal(2, result.Targets[0].Members.Length);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NodeKeepsUnconfirmedPeoplePendingUntilUpstreamConfirmation(bool classified)
    {
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);
        try
        {
            object Calibration(double x) => new { position_meters = new[] { x, 0, -10 },
                rotation_matrix = new[] { new[] { 1, 0, 0 }, new[] { 0, 1, 0 }, new[] { 0, 0, 1 } },
                x_focal_length = 100, y_focal_length = 100, principal_point = new[] { 100, 100 } };
            var path = System.IO.Path.Combine(directory, "calibration.json");
            System.IO.File.WriteAllText(path, JsonSerializer.Serialize(new { cam1 = Calibration(-5), cam2 = Calibration(5) }));
            using var image = new Mat(200, 200, MatType.CV_8UC3, Scalar.Black);
            using var node = new FootballMultiCameraNode("fusion", new() { ["source1"] = "a", ["source2"] = "b", ["calibration"] = path });
            for (var frame = 0; frame < 2; frame++)
            {
                var ctx = new PipelineRunContext(image);
                foreach (var source in new[] { "a", "b" })
                {
                    var input = new NodeResult();
                    input.Values[classified ? "football_tracks_json" : "tracks_json"] = JsonSerializer.Serialize(new[] {
                        new FootballTrack { Id = 1, ClassName = "player", Cx = source == "a" ? 150 : 50, Cy = 90,
                            Width = 20, Height = 20, Confidence = .9, Role = frame == 0 ? "person_observed" : classified ? "player" : "unassigned" } });
                    input.Values["stream_id"] = source; input.Values["timestamp_ms"] = (frame * 40).ToString();
                    ctx.Results[source] = input; ctx.Images[source] = image;
                }
                var result = node.Run(image, ctx); using var preview = result.OutputImage;
                Assert.Equal(frame == 0 ? "0" : "1", result.Values["global_player_count"]);
                using var pending = JsonDocument.Parse(result.Values["unresolved_observations_json"]);
                Assert.Equal(frame == 0 ? 2 : 0, pending.RootElement.GetArrayLength());
            }
        }
        finally { System.IO.Directory.Delete(directory, true); }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NodeRejectsUnsynchronizedOrDuplicateStreams(bool duplicate)
    {
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);
        try
        {
            var camera = new { position_meters = new[] { 0, 0, -10 }, rotation_matrix = new[] { new[] { 1, 0, 0 }, new[] { 0, 1, 0 }, new[] { 0, 0, 1 } },
                x_focal_length = 100, y_focal_length = 100, principal_point = new[] { 100, 100 } };
            var path = System.IO.Path.Combine(directory, "calibration.json");
            System.IO.File.WriteAllText(path, JsonSerializer.Serialize(new { cam1 = camera, cam2 = camera }));
            using var image = new Mat(200, 200, MatType.CV_8UC3, Scalar.Black);
            using var node = new FootballMultiCameraNode("fusion", new() { ["source1"] = "a", ["source2"] = "b", ["calibration"] = path });
            var ctx = new PipelineRunContext(image);
            foreach (var source in new[] { "a", "b" })
            {
                var input = new NodeResult(); input.Values["tracks_json"] = "[]";
                input.Values["stream_id"] = duplicate ? "same" : source;
                input.Values["timestamp_ms"] = source == "a" ? "0" : "40";
                ctx.Results[source] = input; ctx.Images[source] = image;
            }
            var error = Assert.Throws<System.IO.InvalidDataException>(() => node.Run(image, ctx));
            Assert.Contains(duplicate ? "同一视频流" : "不同步", error.Message);
        }
        finally { System.IO.Directory.Delete(directory, true); }
    }
}
