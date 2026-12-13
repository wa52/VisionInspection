using System.Reflection;
using VisionInspection.Modules.Football;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballBallParameterStateTests
{
    [Theory]
    [InlineData("ball_confidence", "0.2")]
    [InlineData("confidence", "0.4")]
    [InlineData("iou", "0.5")]
    [InlineData("ball_search_interval", "1")]
    [InlineData("ball_max_step", "200")]
    [InlineData("ball_refine", "开启")]
    [InlineData("source", "another-camera")]
    public void CandidateParameterChangeInvalidatesPreviousFrameSearch(string key, string value)
    {
        using var node = new FootballDetectionNode("test");
        Field("_searchFrame").SetValue(node, 51L);
        Field("_frame").SetValue(node, 51L);
        node.SetParam(key, value);
        Assert.Equal(-100L, Field("_searchFrame").GetValue(node));
        Assert.Equal(-1L, Field("_frame").GetValue(node));
    }

    [Fact]
    public void UnchangedParameterPreservesSearchState()
    {
        using var node = new FootballDetectionNode("test");
        Field("_searchFrame").SetValue(node, 51L);
        node.SetParam("ball_confidence", node.Params["ball_confidence"]);
        Assert.Equal(51L, Field("_searchFrame").GetValue(node));
    }

    private static FieldInfo Field(string name) => typeof(FootballDetectionNode)
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
}
