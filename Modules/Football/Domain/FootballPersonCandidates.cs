namespace VisionInspection.Detection.Football;

internal static class FootballPersonCandidates
{
    public static List<YoloDetection> SuppressDuplicates(IEnumerable<YoloDetection> candidates)
    {
        var kept = new List<YoloDetection>();
        foreach (var candidate in candidates.OrderByDescending(d => d.Conf))
        {
            if (!IsPerson(candidate) || !kept.Any(other => IsPerson(other) && IsDuplicate(other, candidate)))
                kept.Add(candidate);
        }
        return kept;
    }

    private static bool IsPerson(YoloDetection d) => FootballData.IsPlayer(d.Class) || FootballData.IsReferee(d.Class);

    private static bool IsDuplicate(YoloDetection a, YoloDetection b)
    {
        if (Math.Min(a.W, b.W) <= 0 || Math.Min(a.H, b.H) <= 0) return false;
        if (Math.Abs(a.Cx - b.Cx) > .15 * Math.Min(a.W, b.W)
            || Math.Abs(a.Cy - b.Cy) > .15 * Math.Min(a.H, b.H)
            || Math.Max(a.W, b.W) / Math.Min(a.W, b.W) > 1.25
            || Math.Max(a.H, b.H) / Math.Min(a.H, b.H) > 1.25) return false;
        var w = Math.Max(0, Math.Min(a.Cx + a.W / 2, b.Cx + b.W / 2) - Math.Max(a.Cx - a.W / 2, b.Cx - b.W / 2));
        var h = Math.Max(0, Math.Min(a.Cy + a.H / 2, b.Cy + b.H / 2) - Math.Max(a.Cy - a.H / 2, b.Cy - b.H / 2));
        var intersection = w * h;
        return intersection / (a.W * a.H + b.W * b.H - intersection) >= .8;
    }
}
