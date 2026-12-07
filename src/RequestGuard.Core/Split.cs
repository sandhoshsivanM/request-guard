namespace RequestGuard.Core;

public sealed record DataSplit(
    IReadOnlyList<RequestSample> Train,
    IReadOnlyList<RequestSample> Validation,
    IReadOnlyList<RequestSample> Test,
    int Rows,
    int DistinctRequests,
    int ConflictingRequestsDropped);

public static class Splitter
{
    /// <summary>
    /// 61% of the rows are exact copies of another row. A random row split would put copies of the
    /// same request in both training and test, and the test score would measure memory, not skill.
    /// So the data is first reduced to distinct requests (the method is ignored, as the model does),
    /// requests that appear with both labels are dropped, and each label is then split 70/15/15.
    /// Validation and test stay distinct, so each request counts once. Training gets its copies
    /// back: how often a request occurs is real information (the home page is requested far more
    /// often than any one attack), and copies inside the training part cannot leak into the test.
    /// </summary>
    public static DataSplit Split(IReadOnlyList<RequestSample> rows, int seed)
    {
        var groups = rows.GroupBy(r => (r.Path, r.Query, r.Body)).ToList();
        var distinct = groups.Where(g => g.All(r => r.IsAttack == g.First().IsAttack)).Select(g => g.First()).ToList();

        List<RequestSample> validation = [], test = [];
        var trainKeys = new HashSet<(string, string, string)>();
        foreach (var label in new[] { false, true })
        {
            // Ordinal sort first, so the shuffle does not depend on the order of the file.
            var part = distinct.Where(r => r.IsAttack == label)
                .OrderBy(r => r.Path, StringComparer.Ordinal).ThenBy(r => r.Query, StringComparer.Ordinal)
                .ThenBy(r => r.Body, StringComparer.Ordinal).ToArray();
            new Random(seed).Shuffle(part);
            var trainEnd = (int)(part.Length * 0.70);
            var validationEnd = (int)(part.Length * 0.85);
            foreach (var r in part[..trainEnd]) trainKeys.Add((r.Path, r.Query, r.Body));
            validation.AddRange(part[trainEnd..validationEnd]);
            test.AddRange(part[validationEnd..]);
        }
        var train = rows.Where(r => trainKeys.Contains((r.Path, r.Query, r.Body))).ToList();
        return new DataSplit(train, validation, test, rows.Count, groups.Count, groups.Count - distinct.Count);
    }
}
