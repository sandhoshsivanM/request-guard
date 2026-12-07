namespace RequestGuard.Core;

/// <summary>
/// Stage 1: know your data before you train anything.
/// You write the four methods below. Read lessons/01-know-your-data.md first.
/// Check your work with: dotnet test --filter Stage1
/// </summary>
public static class Explore
{
    /// <summary>
    /// The share of rows that are attacks, between 0 and 1.
    /// An empty list has no rate: throw ArgumentException, do not return 0 or NaN.
    /// </summary>
    /// <remarks>Hint: count the attack rows and divide. Watch out for integer division.</remarks>
    public static double AttackRate(IReadOnlyList<RequestSample> rows)
    {
        // TODO(you): stage 1, task 1
        throw new NotImplementedException();
    }

    /// <summary>
    /// The accuracy of a "model" that answers "normal" for every request, without looking at it.
    /// This is the number any real model has to beat. An empty list is an error, as above.
    /// </summary>
    /// <remarks>Hint: when is "normal" the right answer? You can reuse AttackRate.</remarks>
    public static double AccuracyOfAlwaysNormal(IReadOnlyList<RequestSample> rows)
    {
        // TODO(you): stage 1, task 2
        throw new NotImplementedException();
    }

    /// <summary>The attack rate for each HTTP method that appears in the rows (key: the method).</summary>
    /// <remarks>Hint: LINQ GroupBy, then ToDictionary.</remarks>
    public static IReadOnlyDictionary<string, double> AttackRateByMethod(IReadOnlyList<RequestSample> rows)
    {
        // TODO(you): stage 1, task 3
        throw new NotImplementedException();
    }

    /// <summary>
    /// The share of rows whose request (Method, Path, Query and Body together) appears more than
    /// once. If a request appears 3 times, all 3 rows count. The label is not part of the comparison.
    /// An empty list is an error, as above.
    /// </summary>
    /// <remarks>
    /// Hint: group by a tuple of the four fields, keep the groups with more than one row, and add
    /// up their sizes. Stage 2 depends on this number, so think about why it matters.
    /// </remarks>
    public static double DuplicateShare(IReadOnlyList<RequestSample> rows)
    {
        // TODO(you): stage 1, task 4
        throw new NotImplementedException();
    }
}
