using VisionInspection.Detection.Football;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballMetricTests
{
    [Fact]
    public void UnavailableStatistics_AreNullRatherThanFabricatedZero()
    {
        var snapshot = new MatchStatistics().Update("m", 0, [], new(), []);
        var metrics = FootballMetrics.Build(snapshot, [], 0, false, false);
        Assert.Equal(7, metrics.Count);
        Assert.All(metrics, metric => { Assert.Null(metric.A); Assert.Null(metric.B); });
        Assert.Equal("未标定", metrics.Single(m => m.Key == "possession").Status);
        Assert.Equal("待确认", metrics.Single(m => m.Key == "goal").Status);
        Assert.Equal("--", FootballResultView.Format(null, "%"));
        Assert.Equal("0.0%", FootballResultView.Format(0, "%"));
    }

    [Fact]
    public void Possession_RequiresCalibrationConfirmedTeamsAndEffectiveTime()
    {
        var initial = new MatchStatistics().Update("m", 0, [], new(), []);
        var timed = initial with { ASeconds = 6, BSeconds = 4, AAttacks = 2, ADangerous = 1 };
        Assert.Null(FootballMetrics.Build(timed, [], 10, true, false).Single(m => m.Key == "possession").A);
        Assert.Null(FootballMetrics.Build(timed, [], 10, false, true).Single(m => m.Key == "possession").A);
        Assert.Null(FootballMetrics.Build(initial, [], 0, true, true).Single(m => m.Key == "possession").A);
        var ready = FootballMetrics.Build(timed, [], 10, true, true);
        Assert.Equal(60, ready.Single(m => m.Key == "possession").A);
        Assert.Equal(40, ready.Single(m => m.Key == "possession").B);
        Assert.Equal(2, ready.Single(m => m.Key == "attacks").A);
    }

    [Fact]
    public void GoalsAndDiscipline_AreExplicitConfirmedRecordsNotAutomaticClaims()
    {
        List<MatchEvent> events = [new() { Id = "g", Type = "goal", Team = "A", Status = "confirmed" },
            new() { Id = "y1", Type = "yellow", Team = "A", PlayerId = "A7", Status = "confirmed" },
            new() { Id = "y2", Type = "yellow", Team = "A", PlayerId = "A7", Status = "confirmed" }];
        var snapshot = new MatchStatistics().Update("m", 1, [], new(), events);
        var metrics = FootballMetrics.Build(snapshot, events, 1, false, false);
        Assert.Equal(1, metrics.Single(m => m.Key == "goal").A);
        Assert.Equal("确认记录", metrics.Single(m => m.Key == "goal").Status);
        Assert.Equal(1, metrics.Single(m => m.Key == "red").A);
        Assert.Null(metrics.Single(m => m.Key == "corner").A);
    }
}
