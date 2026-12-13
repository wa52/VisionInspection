using OpenCvSharp;

namespace VisionInspection.Detection.Football;

internal readonly record struct CameraTransform(double A, double B, double Tx, double C, double D, double Ty)
{
    public FootballTrack Apply(FootballTrack t) => t with
    {
        Cx = A * t.Cx + B * t.Cy + Tx, Cy = C * t.Cx + D * t.Cy + Ty,
        Width = Math.Abs(A) * t.Width + Math.Abs(B) * t.Height, Height = Math.Abs(C) * t.Width + Math.Abs(D) * t.Height
    };
}

// Background LK + RANSAC, inspired by the GMC stage in BoT-SORT; not a full BoT-SORT tracker.
internal sealed class FootballCameraMotion : IDisposable
{
    private Mat? _previous, _mask;
    private string _stream = "";
    private long _frame = -1;
    private Size _size;
    private CameraTransform? _last;
    public string State { get; private set; } = "初始化";
    public int Inliers { get; private set; }

    public CameraTransform? Update(Mat image, IReadOnlyList<YoloDetection> detections, string stream, long frame)
    {
        if (stream != _stream || frame < _frame || image.Size() != _size || frame - _frame > 5) Dispose();
        if (frame == _frame) return _last;
        using var gray = new Mat();
        Cv2.CvtColor(image, gray, ColorConversionCodes.BGR2GRAY);
        var ratio = Math.Min(1, 640d / image.Width);
        using var small = new Mat(); Cv2.Resize(gray, small, new Size((int)Math.Round(image.Width * ratio), (int)Math.Round(image.Height * ratio)));
        using var mask = new Mat(small.Size(), MatType.CV_8UC1, Scalar.Black);
        Cv2.Rectangle(mask, new Rect(small.Width / 50, small.Height / 50, small.Width * 48 / 50, small.Height * 48 / 50), Scalar.White, -1);
        foreach (var d in detections)
        {
            var x1 = Math.Clamp((int)((d.Cx - d.W / 2 - 5) * ratio), 0, small.Width);
            var y1 = Math.Clamp((int)((d.Cy - d.H / 2 - 5) * ratio), 0, small.Height);
            var x2 = Math.Clamp((int)Math.Ceiling((d.Cx + d.W / 2 + 5) * ratio), 0, small.Width);
            var y2 = Math.Clamp((int)Math.Ceiling((d.Cy + d.H / 2 + 5) * ratio), 0, small.Height);
            if (x2 > x1 && y2 > y1) Cv2.Rectangle(mask, new Rect(x1, y1, x2 - x1, y2 - y1), Scalar.Black, -1);
        }
        _last = null; Inliers = 0;
        try
        {
            if (_previous == null) { State = "初始化"; return null; }
            var points = Cv2.GoodFeaturesToTrack(_previous, 300, .01, 8, _mask, 3, false, .04);
            if (points.Length < 12) { State = "背景特征不足"; return null; }
            var next = new Point2f[points.Length]; var back = new Point2f[points.Length];
            Cv2.CalcOpticalFlowPyrLK(_previous, small, points, ref next, out var status, out var errors, new Size(21, 21), 3);
            Cv2.CalcOpticalFlowPyrLK(small, _previous, next, ref back, out var backStatus, out _, new Size(21, 21), 3);
            var indices = Enumerable.Range(0, points.Length).Where(i => status[i] != 0 && backStatus[i] != 0 && errors[i] < 30
                && next[i].X >= 0 && next[i].Y >= 0 && next[i].X < small.Width && next[i].Y < small.Height
                && Math.Pow(back[i].X - points[i].X, 2) + Math.Pow(back[i].Y - points[i].Y, 2) < 2.25).ToArray();
            if (indices.Length < 12) { State = "有效光流不足"; return null; }
            using var from = InputArray.Create(indices.Select(i => points[i]).ToArray());
            using var to = InputArray.Create(indices.Select(i => next[i]).ToArray());
            using var inliers = new Mat();
            using var affine = Cv2.EstimateAffinePartial2D(from, to, inliers, RobustEstimationAlgorithms.RANSAC, 1.5);
            Inliers = inliers.Empty() ? 0 : Cv2.CountNonZero(inliers);
            if (affine.Empty() || Inliers < 12 || Inliers < indices.Length * .6) { State = "运动估计拒绝"; return null; }
            var accepted = Enumerable.Range(0, indices.Length).Where(i => inliers.At<byte>(i, 0) != 0).Select(i => points[indices[i]]).ToArray();
            if (accepted.Max(p => p.X) - accepted.Min(p => p.X) < small.Width * .15
                || accepted.Max(p => p.Y) - accepted.Min(p => p.Y) < small.Height * .1) { State = "背景覆盖不足"; return null; }
            var h = new CameraTransform(affine.At<double>(0, 0), affine.At<double>(0, 1), affine.At<double>(0, 2) / ratio,
                affine.At<double>(1, 0), affine.At<double>(1, 1), affine.At<double>(1, 2) / ratio);
            var scale = Math.Sqrt(h.A * h.A + h.C * h.C);
            if (!new[] { h.A, h.B, h.Tx, h.C, h.D, h.Ty }.All(double.IsFinite) || scale < .9 || scale > 1.1
                || Math.Abs(Math.Atan2(h.C, h.A)) > Math.PI / 36 || Math.Abs(h.Tx) > image.Width * .25 || Math.Abs(h.Ty) > image.Height * .25)
            { State = "运动范围拒绝"; return null; }
            State = "已估计"; _last = h; return h;
        }
        finally
        {
            _previous?.Dispose(); _mask?.Dispose(); _previous = small.Clone(); _mask = mask.Clone();
            _stream = stream; _frame = frame; _size = image.Size();
        }
    }

    public void Dispose()
    {
        _previous?.Dispose(); _mask?.Dispose(); _previous = _mask = null;
        _stream = ""; _frame = -1; _last = null; State = "初始化"; Inliers = 0;
    }
}
