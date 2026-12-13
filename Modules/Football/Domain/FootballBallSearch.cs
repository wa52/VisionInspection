using OpenCvSharp;

namespace VisionInspection.Detection.Football;

internal static class FootballBallSearch
{
    public static IReadOnlyList<Rect> Tiles(Size image, int edge = 640, int overlap = 128)
    {
        if (image.Width <= 0 || image.Height <= 0 || edge < 1 || overlap < 0 || overlap >= edge)
            throw new ArgumentOutOfRangeException(nameof(overlap), "足球搜索图块尺寸或重叠无效。");
        static List<int> Starts(int length, int span, int step)
        {
            var result = new List<int>();
            for (var p = 0; ; p += step)
            {
                var start = Math.Min(p, length - span); result.Add(start);
                if (start + span == length) return result;
            }
        }
        var width = Math.Min(edge, image.Width); var height = Math.Min(edge, image.Height);
        return (from y in Starts(image.Height, height, edge - overlap)
                from x in Starts(image.Width, width, edge - overlap)
                select new Rect(x, y, width, height)).ToArray();
    }
}
