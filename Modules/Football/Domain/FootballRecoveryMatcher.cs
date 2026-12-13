namespace VisionInspection.Detection.Football;

// Recovery requires a mutual, distinctive best candidate, not a forced global permutation.
internal static class FootballRecoveryMatcher
{
    public static int[] Match(double[,] costs, double limit, double margin)
    {
        var rows = costs.GetLength(0); var columns = costs.GetLength(1);
        var matches = Enumerable.Repeat(-1, rows).ToArray();
        for (var i = 0; i < rows; i++)
        {
            var best = -1; var value = double.PositiveInfinity;
            for (var j = 0; j < columns; j++)
                if (double.IsFinite(costs[i, j]) && costs[i, j] < value) { value = costs[i, j]; best = j; }
            if (best < 0 || value > limit) continue;
            if (Enumerable.Range(0, columns).Any(j => j != best && costs[i, j] < value + margin)
                || Enumerable.Range(0, rows).Any(k => k != i && costs[k, best] < value + margin)) continue;
            matches[i] = best;
        }
        return matches;
    }
}
