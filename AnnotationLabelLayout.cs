using System.Windows;

namespace VisionInspection;

public static class AnnotationLabelLayout
{
    public static Rect Place(Point anchor, Size desired, Rect imageBounds, IReadOnlyList<Rect> occupied)
    {
        if (imageBounds.IsEmpty || imageBounds.Width <= 0 || imageBounds.Height <= 0) return Rect.Empty;
        var width = Math.Min(desired.Width, imageBounds.Width);
        var height = Math.Min(desired.Height, imageBounds.Height);
        var best = Rect.Empty;
        var bestScore = double.PositiveInfinity;
        // Search only adjacent slots, so a crowded label cannot migrate to another target.
        foreach (var y in new[] { anchor.Y - height - 2, anchor.Y + 2, anchor.Y - 2 * height - 4 })
        foreach (var x in new[] { anchor.X, anchor.X - width })
        {
            var candidate = new Rect(Math.Clamp(x, imageBounds.Left, imageBounds.Right - width),
                Math.Clamp(y, imageBounds.Top, imageBounds.Bottom - height), width, height);
            var overlap = occupied.Sum(other =>
            {
                var intersection = Rect.Intersect(candidate, other);
                return intersection.IsEmpty ? 0 : intersection.Width * intersection.Height;
            });
            var dx = Math.Max(0, Math.Max(candidate.Left - anchor.X, anchor.X - candidate.Right));
            var dy = Math.Max(0, Math.Max(candidate.Top - anchor.Y, anchor.Y - candidate.Bottom));
            var score = overlap * 10 + dx * dx + dy * dy;
            if (score >= bestScore) continue;
            best = candidate;
            bestScore = score;
        }
        return best;
    }
}
