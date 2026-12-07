namespace RequestGuard.Core;

/// <summary>Counts at one threshold. "Positive" means "attack".</summary>
public sealed record Confusion(int TruePositives, int FalsePositives, int TrueNegatives, int FalseNegatives)
{
    public int Total => TruePositives + FalsePositives + TrueNegatives + FalseNegatives;
    public double Accuracy => Ratio(TruePositives + TrueNegatives, Total);
    /// <summary>Of the requests flagged, the share that really were attacks.</summary>
    public double Precision => Ratio(TruePositives, TruePositives + FalsePositives);
    /// <summary>Of the real attacks, the share that was caught.</summary>
    public double Recall => Ratio(TruePositives, TruePositives + FalseNegatives);
    /// <summary>Of the normal requests, the share wrongly flagged. This is what real users feel.</summary>
    public double FalsePositiveRate => Ratio(FalsePositives, FalsePositives + TrueNegatives);
    public double F1 => Precision + Recall == 0 ? 0 : 2 * Precision * Recall / (Precision + Recall);

    private static double Ratio(int part, int whole) => whole == 0 ? 0 : part / (double)whole;

    public static Confusion From(IEnumerable<(bool Predicted, bool Actual)> results)
    {
        int tp = 0, fp = 0, tn = 0, fn = 0;
        foreach (var (predicted, actual) in results)
        {
            if (predicted && actual) tp++;
            else if (predicted) fp++;
            else if (actual) fn++;
            else tn++;
        }
        return new Confusion(tp, fp, tn, fn);
    }
}

public static class Metrics
{
    public static Confusion AtThreshold(IReadOnlyList<(float Probability, bool Actual)> scored, double threshold) =>
        Confusion.From(scored.Select(s => (s.Probability >= threshold, s.Actual)));

    /// <summary>
    /// Area under the ROC curve: the chance that a random attack gets a higher score than a random
    /// normal request. Computed from ranks, with ties sharing their average rank.
    /// </summary>
    public static double RocAuc(IReadOnlyList<(float Probability, bool Actual)> scored)
    {
        var positives = scored.Count(s => s.Actual);
        var negatives = scored.Count - positives;
        if (positives == 0 || negatives == 0) throw new ArgumentException("Both classes are needed.", nameof(scored));

        var ordered = scored.OrderBy(s => s.Probability).ToArray();
        double positiveRankSum = 0;
        for (var i = 0; i < ordered.Length;)
        {
            var j = i;
            while (j < ordered.Length && ordered[j].Probability == ordered[i].Probability) j++;
            var averageRank = (i + 1 + j) / 2.0; // ranks i+1 .. j
            for (var k = i; k < j; k++)
                if (ordered[k].Actual) positiveRankSum += averageRank;
            i = j;
        }
        return (positiveRankSum - positives * (positives + 1) / 2.0) / ((double)positives * negatives);
    }

    /// <summary>
    /// The lowest threshold whose false positive rate is at most <paramref name="maxFalsePositiveRate"/>.
    /// Lowest, because below that limit we want to catch as many attacks as possible.
    /// </summary>
    public static double ThresholdForFalsePositiveRate(IReadOnlyList<(float Probability, bool Actual)> scored, double maxFalsePositiveRate)
    {
        var normal = scored.Where(s => !s.Actual).Select(s => s.Probability).OrderDescending().ToArray();
        if (normal.Length == 0) throw new ArgumentException("No normal requests.", nameof(scored));
        var allowed = (int)Math.Floor(normal.Length * maxFalsePositiveRate);
        if (allowed >= normal.Length) return 0;
        // Flagging means score >= threshold, so the threshold sits just above the first normal score we may not flag.
        var threshold = Math.BitIncrement(normal[allowed]);
        return Math.Clamp(threshold, 0, 1);
    }
}
