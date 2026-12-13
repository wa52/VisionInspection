using System.IO;
using System.Text.Json;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballPersonCandidatesTests
{
    [Fact]
    public void ActualFrame177_CrossRoleDuplicateKeepsStrongerReferee()
    {
        YoloDetection[] raw = [
            new(3, "referee", .8599927f, 1703.69165, 860.52228, 41.99707, 90.74158),
            new(2, "player", .3972358f, 1703.87402, 860.20166, 41.66071, 91.03143)];
        Assert.Equal(raw[0], Assert.Single(FootballPersonCandidates.SuppressDuplicates(raw)));
    }

    [Fact]
    public void NearbyPlayersAndBallRemain_IdenticalPlayerIsNotDoubled()
    {
        var a = new YoloDetection(2, "player", .9f, 100, 100, 30, 60);
        var b = a with { Cx = 108, Conf = .8f };
        var ball = new YoloDetection(0, "ball", .5f, 100, 100, 10, 10);
        var kept = FootballPersonCandidates.SuppressDuplicates([a, a with { Conf = .3f }, b, ball]);
        Assert.Equal(3, kept.Count);
        Assert.Contains(b, kept); Assert.Contains(ball, kept);
    }

    [Fact]
    public void RealVideo_DuplicateAudit()
    {
        var output = Environment.GetEnvironmentVariable("VISION_PERSON_AUDIT");
        if (string.IsNullOrWhiteSpace(output)) return;
        using var audit = JsonDocument.Parse(File.ReadAllText(@"D:\codex\football-node-qa\crossing\inference650\audit.json"));
        var rows = new List<object>(); var removed = 0; var changedFrames = 0;
        foreach (var frame in audit.RootElement.GetProperty("frames").EnumerateArray())
        {
            var raw = JsonSerializer.Deserialize<List<YoloDetection>>(frame.GetProperty("detections").GetProperty("detections_json").GetString()!)!;
            var kept = FootballPersonCandidates.SuppressDuplicates(raw);
            var count = raw.Count - kept.Count; removed += count;
            if (count > 0) changedFrames++;
            Assert.Equal(raw.Where(d => FootballData.IsBall(d.Class)).Count(), kept.Count(d => FootballData.IsBall(d.Class)));
            rows.Add(new { frame = frame.GetProperty("frame").GetInt32(), removed = count });
        }
        File.WriteAllText(output, JsonSerializer.Serialize(new { changedFrames, removed, rows }, new JsonSerializerOptions { WriteIndented = true }));
        Assert.True(removed > 0);
    }
}
