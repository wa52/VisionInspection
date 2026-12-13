using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Detection.Football;
using VisionInspection.Modules.Football;
using Xunit;

namespace VisionInspection.Tests;

public sealed class FootballIndependentModelTests
{
    [Fact]
    public void HalfPrecisionBallRefinerRunsThroughPublicFootballInterface()
    {
        var pack = Environment.GetEnvironmentVariable("VISION_FP16_BALL_MODEL");
        if (string.IsNullOrWhiteSpace(pack)) return;
        using var node = new FootballDetectionNode("half precision", new() {
            ["model_dir"] = @"D:\AiProjects\speaker-inspection\SpeakerVisionInspection\runs\football_model_comparison\memryx",
            ["ball_model_dir"] = pack, ["ball_refine"] = "开启", ["ball_search_mode"] = "原分辨率分块",
            ["execution_provider"] = "DirectML", ["cpu_threads"] = "1" });
        node.Initialize(new(@"D:\codex", _ => { }));
        using var image = Cv2.ImRead(@"D:\codex\football-node-qa\acceptance_20261116\inputs\cam3_2520.png");
        var result = node.Run(image, new PipelineRunContext(image));
        using var preview = result.OutputImage;
        var boxes = JsonSerializer.Deserialize<List<YoloDetection>>(result.Values["detections_json"])!;
        Assert.Contains(boxes, box => FootballData.IsBall(box.Class));
        Assert.All(boxes, box => Assert.True(float.IsFinite(box.Conf) && double.IsFinite(box.Cx)
            && double.IsFinite(box.Cy) && box.W > 0 && box.H > 0));
        Assert.Equal("yolo", result.Values["ball_refine_format"]);
        Assert.Equal("2", result.Values["ball_search_tiles"]);
        Assert.NotNull(preview);
        Assert.Equal(image.Size(), preview!.Size());
    }

    [Fact]
    public void StaticBatchReidPreservesActualPlayerFeaturesAndRequestOrder()
    {
        var root=Environment.GetEnvironmentVariable("VISION_STATIC_REID_MODELS");
        if(string.IsNullOrWhiteSpace(root))return;
        const string data=@"D:\codex\football-node-qa";
        using var a=Cv2.ImRead(Path.Combine(data,"acceptance_20261116/inputs/cam3_2005.png"));
        using var b=Cv2.ImRead(Path.Combine(data,"acceptance_20261116/inputs/cam4_2005.png"));
        IReadOnlyList<YoloDetection> left=[new(0,"player",.9f,579,851,60,120)];
        IReadOnlyList<YoloDetection> right=[new(0,"player",.9f,1157,86,32,70)];
        using var baseline=new FootballIdentityModels(Path.Combine(data,"reid_models/osnet_soccernet"),null,"DirectML");
        var reference=baseline.ObserveAppearanceBatch([(a,left),(b,right)]);
        var requests=Enumerable.Range(0,33).Select(i=>i%2==0 ? (a,left) : (b,right)).ToArray();
        foreach(var batch in new[] {8,16,32})
        {
            using var model=new FootballIdentityModels(Path.Combine(root,"reid_fixed"+batch),null,"DirectML");
            var output=model.ObserveAppearanceBatch(requests);
            Assert.Equal(33,model.EmbeddedCount);Assert.Equal(33,output.Length);
            Assert.Equal((33+batch-1)/batch,model.AppearanceInferenceCalls);
            for(var i=0;i<output.Length;i++)
                Assert.InRange(FootballTrackContinuity.Cosine(reference[i%2][0]!.Embedding!,output[i][0]!.Embedding!),0,1e-5);
        }
    }

    [Fact]
    public void ExplicitPostNmsModelUsesXyxyRowsEvenWhenArchitectureIsNotEndToEnd()
    {
        var pack=Environment.GetEnvironmentVariable("VISION_RECO_MODEL");
        if(string.IsNullOrWhiteSpace(pack))return;
        using var node=new FootballDetectionNode("candidate",new() {
            ["model_dir"]=pack,["execution_provider"]="DirectML",["cpu_threads"]="1"});
        node.Initialize(new(@"D:\codex",_=>{}));
        using var image=Cv2.ImRead(@"D:\codex\football-node-qa\acceptance_20261116\inputs\cam3_2520.png");
        var result=node.Run(image,new PipelineRunContext(image));using var preview=result.OutputImage;
        var boxes=JsonSerializer.Deserialize<List<YoloDetection>>(result.Values["detections_json"])!;
        Assert.NotEmpty(boxes);
        Assert.All(boxes,b=>Assert.True(float.IsFinite(b.Conf)&&double.IsFinite(b.Cx)&&b.W>0&&b.H>0));
        Assert.Equal("1920x1920",result.Values["input_size"]);
    }
}
