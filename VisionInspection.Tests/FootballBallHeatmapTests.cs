using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using VisionInspection.Modules.Football;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using System.Text.Json;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballBallHeatmapTests
{
    [Fact]
    public void BallBoxDoesNotMakePlayerIneligibleForAppearanceSampling()
    {
        using var image=new Mat(128,128,MatType.CV_8UC3,Scalar.Black);
        var people=new[] {new YoloDetection(0,"player",.9f,64,64,32,64),
            new YoloDetection(1,"ball",.9f,64,64,40,40)};
        Assert.Single(FootballIdentityModels.EligibleCandidates(image,people));
    }

    [Theory]
    [InlineData("player")]
    [InlineData("referee")]
    public void RealPersonOcclusionStillBlocksContaminatedAppearanceCrop(string role)
    {
        using var image=new Mat(128,128,MatType.CV_8UC3,Scalar.Black);
        var people=new[] {new YoloDetection(0,"player",.9f,64,64,32,64),
            new YoloDetection(1,role,.9f,64,64,40,64)};
        Assert.DoesNotContain(FootballIdentityModels.EligibleCandidates(image,people),x=>x.Index==0);
    }

    [Fact]
    public void NativeImageEncodingUsesRgbNormalizationAndReallocatesOnSizeChange()
    {
        float[]? buffer=null;
        using var image=new Mat(32,64,MatType.CV_8UC3,new Scalar(0,128,255));
        var encoded=FootballBallHeatmap.Encode(image,ref buffer);
        Assert.InRange(Math.Abs(encoded[0,0,0,0]-(1-.485)/.229),0,1e-6);
        Assert.InRange(Math.Abs(encoded[0,1,0,0]-(128/255d-.456)/.224),0,1e-6);
        Assert.InRange(Math.Abs(encoded[0,2,0,0]-(-.406)/.225),0,1e-6);
        var original=buffer;
        using var other=new Mat(64,64,MatType.CV_8UC3,Scalar.Black);
        FootballBallHeatmap.Encode(other,ref buffer);
        Assert.NotSame(original,buffer);Assert.Equal(64*64*3,buffer!.Length);
    }

    [Fact]
    public void RealHeatmapRefinerFindsFarBallWithoutChangingPersonnelCandidates()
    {
        var pack=Environment.GetEnvironmentVariable("VISION_HEATMAP_MODEL");
        if(string.IsNullOrWhiteSpace(pack))return;
        var settings=new Dictionary<string,string> {
            ["model_dir"]=@"D:\AiProjects\speaker-inspection\SpeakerVisionInspection\runs\football_model_comparison\memryx",
            ["execution_provider"]="DirectML",["cpu_threads"]="1",["ball_confidence"]="0.7" };
        using var original=new FootballDetectionNode("original",settings);
        settings=new(settings){["ball_refine"]="开启",["ball_model_dir"]=pack};
        using var candidate=new FootballDetectionNode("candidate",settings);
        original.Initialize(new(@"D:\codex",_=>{}));candidate.Initialize(new(@"D:\codex",_=>{}));
        using var image=Cv2.ImRead(@"D:\codex\football-node-qa\acceptance_20261116\inputs\cam3_2520.png");
        var before=original.Run(image,new PipelineRunContext(image));using var beforePreview=before.OutputImage;
        var after=candidate.Run(image,new PipelineRunContext(image));using var afterPreview=after.OutputImage;
        var a=JsonSerializer.Deserialize<List<YoloDetection>>(before.Values["detections_json"])!;
        var b=JsonSerializer.Deserialize<List<YoloDetection>>(after.Values["detections_json"])!;
        Assert.Equal(a.Where(d=>d.Class!="ball"),b.Where(d=>d.Class!="ball"));
        Assert.Contains(b,d=>d.Class=="ball"&&double.Hypot(d.Cx-217,d.Cy-94)<=12);
        Assert.Equal("2",after.Values["inference_passes"]);
        using(var tall=Cv2.ImRead(@"D:\codex\football-node-qa\acceptance_20261116\inputs\cam1_2520.png"))
        {
            Assert.Equal(1088,tall.Height);
            var changed=candidate.Run(tall,new PipelineRunContext(tall));using var changedPreview=changed.OutputImage;
            Assert.Equal("native_ball_heatmap",changed.Values["ball_refine_format"]);
        }
        candidate.Dispose();candidate.Initialize(new(@"D:\codex",_=>{}));
        var again=candidate.Run(image,new PipelineRunContext(image));using var againPreview=again.OutputImage;
        Assert.Equal(after.Values["detections_json"],again.Values["detections_json"]);
    }

    [Fact]
    public void AdjacentPeaksOfOneBallAreMergedButSeparateCandidatesAreRetained()
    {
        var map = new DenseTensor<float>(new[] {1, 1, 16, 16});
        map[0,0,5,5]=.9f; map[0,0,7,5]=.8f; map[0,0,13,13]=.7f;
        var result = FootballBallHeatmap.Decode(map, new Size(64,64), .1f);
        Assert.Equal(2,result.Count);
        Assert.Equal(21.5,result[0].Cx); Assert.Equal(21.5,result[0].Cy);
        Assert.Equal(53.5,result[1].Cx); Assert.Equal(40,result[0].W);
    }

    [Fact]
    public void InvalidShapeOrNonFiniteProbabilityIsRejected()
    {
        var map = new DenseTensor<float>(new[] {1,1,16,16});
        Assert.Throws<System.IO.InvalidDataException>(() => FootballBallHeatmap.Decode(map,new Size(128,64),.1f));
        map[0,0,0,0]=float.NaN;
        Assert.Throws<System.IO.InvalidDataException>(() => FootballBallHeatmap.Decode(map,new Size(64,64),.1f));
    }

    [Fact]
    public void FlatHighProbabilityPlateauProducesNoArbitraryBall()
    {
        var map = new DenseTensor<float>(Enumerable.Repeat(.9f,256).ToArray(),new[] {1,1,16,16});
        Assert.Empty(FootballBallHeatmap.Decode(map,new Size(64,64),.1f));
    }
}
