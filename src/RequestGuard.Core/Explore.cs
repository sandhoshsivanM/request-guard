namespace RequestGuard.Core;

/// <summary>The data checks that were run before any model was trained. The README quotes their results.</summary>
public static class Explore
{
    public static double AttackRate(IReadOnlyList<RequestSample> rows)
    {
        if (rows.Count == 0) throw new ArgumentException("No rows.", nameof(rows));
        return rows.Count(r => r.IsAttack) / (double)rows.Count;
    }

    /// <summary>The accuracy of answering "normal" every time: the number any model has to beat.</summary>
    public static double AccuracyOfAlwaysNormal(IReadOnlyList<RequestSample> rows) => 1 - AttackRate(rows);

    public static IReadOnlyDictionary<string, double> AttackRateByMethod(IReadOnlyList<RequestSample> rows) =>
        rows.GroupBy(r => r.Method).ToDictionary(g => g.Key, g => g.Count(r => r.IsAttack) / (double)g.Count());

    /// <summary>The share of rows whose request appears more than once. High here, so the split must be by distinct request.</summary>
    public static double DuplicateShare(IReadOnlyList<RequestSample> rows)
    {
        if (rows.Count == 0) throw new ArgumentException("No rows.", nameof(rows));
        return rows.GroupBy(r => (r.Method, r.Path, r.Query, r.Body)).Where(g => g.Count() > 1).Sum(g => g.Count())
               / (double)rows.Count;
    }
}
