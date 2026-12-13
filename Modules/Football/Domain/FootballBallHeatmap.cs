using System.IO;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using VisionInspection.Detection;

namespace VisionInspection.Modules.Football;

internal static class FootballBallHeatmap
{
    internal const string Format = "footandball_ball_heatmap_v1";

    internal static DenseTensor<float> Encode(Mat image, ref float[]? buffer)
    {
        if (image.Type()!=MatType.CV_8UC3 || image.Width<32 || image.Height<32
            || image.Width>4096 || image.Height>4096 || image.Total()>9_000_000)
            throw new InvalidDataException("足球热图模型需要32至4096边长、最多900万像素的三通道图像。");
        var area=checked(image.Width*image.Height);
        if (buffer?.Length!=area*3) buffer=new float[checked(area*3)];
        using var rgb=new Mat();Cv2.CvtColor(image,rgb,ColorConversionCodes.BGR2RGB);
        Cv2.Split(rgb,out var planes);
        var mean=new[] {.485,.456,.406};var std=new[] {.229,.224,.225};
        try
        {
            for(var c=0;c<3;c++)
            {
                using var normalized=new Mat();
                planes[c].ConvertTo(normalized,MatType.CV_32FC1,1/(255*std[c]),-mean[c]/std[c]);
                Marshal.Copy(normalized.Data,buffer,c*area,area);
            }
        }
        finally {foreach(var plane in planes)plane.Dispose();}
        return new DenseTensor<float>(buffer,new[] {1,3,image.Height,image.Width});
    }

    internal static List<YoloDetection> Decode(Tensor<float> map,Size image,float threshold)
    {
        if(!float.IsFinite(threshold)||threshold<0||threshold>1)
            throw new ArgumentOutOfRangeException(nameof(threshold));
        var dims=map.Dimensions;
        if(image.Width<4||image.Height<4||dims.Length!=4||dims[0]!=1||dims[1]!=1
            ||dims[2]!=image.Height/4||dims[3]!=image.Width/4)
            throw new InvalidDataException("足球热图输出尺寸需要[1,1,H/4,W/4]。");
        var values=map.ToArray();var h=dims[2];var w=dims[3];
        if(values.Any(v=>!float.IsFinite(v)||v<0||v>1))
            throw new InvalidDataException("足球热图概率包含无效值。");
        var peaks=new List<YoloDetection>();
        for(var y=0;y<h;y++)for(var x=0;x<w;x++)
        {
            var score=values[y*w+x];if(score<threshold)continue;
            var maximum=true;
            for(var yy=Math.Max(0,y-1);yy<=Math.Min(h-1,y+1)&&maximum;yy++)
                for(var xx=Math.Max(0,x-1);xx<=Math.Min(w-1,x+1);xx++)
                    if((xx!=x||yy!=y)&&values[yy*w+xx]>=score){maximum=false;break;}
            if(maximum)peaks.Add(new(0,"ball",score,x*4+1.5,y*4+1.5,40,40));
        }
        var result=new List<YoloDetection>();
        foreach(var peak in peaks.OrderByDescending(p=>p.Conf))
        {
            // A single ball may create two distinct local maxima a few cells apart.
            if(result.Any(p=>double.Hypot(p.Cx-peak.Cx,p.Cy-peak.Cy)<=12))continue;
            result.Add(peak);if(result.Count==100)break;
        }
        return result;
    }
}
