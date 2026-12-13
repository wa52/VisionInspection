using VisionInspection.Detection.Football;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballRecoveryMatcherTests
{
    [Fact]
    public void ActualRecoveryCostMatrix_SelectsDistinctInRangeCandidate()
    {
        var costs = new double[,] { { .3444866321, .2256448790, 10, 10, 10, 10, 10 } };
        var match = FootballRecoveryMatcher.Match(costs, .25, .08);
        Assert.Equal(1, Assert.Single(match));
    }
    [Fact]
    public void AmbiguousOrConflictingCandidatesRemainUnmatched()
    {
        Assert.Equal(-1, Assert.Single(FootballRecoveryMatcher.Match(new double[,] { { .2, .22 } }, .25, .08)));
        Assert.All(FootballRecoveryMatcher.Match(new double[,] { { .2 }, { .22 } }, .25, .08), j => Assert.Equal(-1, j));
        Assert.Equal(-1, Assert.Single(FootballRecoveryMatcher.Match(new double[,] { { .26 } }, .25, .08)));
        Assert.Equal(new[] { 0, 1 }, FootballRecoveryMatcher.Match(new double[,] { { .2, 10 }, { 10, .21 } }, .25, .08));
    }
}
