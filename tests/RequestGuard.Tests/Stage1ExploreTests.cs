using RequestGuard.Core;

namespace RequestGuard.Tests;

/// <summary>
/// Stage 1. These fail until you write the four methods in src/RequestGuard.Core/Explore.cs.
/// Run only this stage with: dotnet test --filter Stage1
/// </summary>
public class Stage1ExploreTests
{
    private static RequestSample Get(string path, bool attack, string query = "") => new("GET", path, query, "", attack);
    private static RequestSample Post(string path, string body, bool attack) => new("POST", path, "", body, attack);

    private static readonly RequestSample[] Small =
    [
        Get("/index.jsp", attack: false),
        Get("/index.jsp", attack: false),                    // same request again
        Get("/search.jsp", attack: true, query: "q=%27+OR+1%3D1"),
        Post("/login.jsp", "user=ana&pwd=secret", attack: false),
        Post("/login.jsp", "user=ana%27--&pwd=x", attack: true),
    ];

    [Fact]
    public void AttackRate_is_the_share_of_attack_rows() =>
        Assert.Equal(0.4, Explore.AttackRate(Small), precision: 10);

    [Fact]
    public void AttackRate_of_no_rows_is_an_error_not_zero() =>
        Assert.Throws<ArgumentException>(() => Explore.AttackRate([]));

    [Fact]
    public void AccuracyOfAlwaysNormal_is_the_share_of_normal_rows() =>
        Assert.Equal(0.6, Explore.AccuracyOfAlwaysNormal(Small), precision: 10);

    [Fact]
    public void AccuracyOfAlwaysNormal_of_no_rows_is_an_error() =>
        Assert.Throws<ArgumentException>(() => Explore.AccuracyOfAlwaysNormal([]));

    [Fact]
    public void AttackRateByMethod_gives_one_rate_per_method()
    {
        var rates = Explore.AttackRateByMethod(Small);

        Assert.Equal(2, rates.Count);
        Assert.Equal(1.0 / 3, rates["GET"], precision: 10);
        Assert.Equal(0.5, rates["POST"], precision: 10);
    }

    [Fact]
    public void DuplicateShare_counts_every_row_that_has_a_twin()
    {
        // Rows 1 and 2 are identical, so 2 of the 5 rows have a twin.
        Assert.Equal(0.4, Explore.DuplicateShare(Small), precision: 10);
    }

    [Fact]
    public void DuplicateShare_compares_the_request_not_the_label()
    {
        RequestSample[] rows = [Get("/a", attack: false), Get("/a", attack: true), Get("/b", attack: false)];

        Assert.Equal(2.0 / 3, Explore.DuplicateShare(rows), precision: 10);
    }

    [Fact]
    public void DuplicateShare_is_zero_when_every_request_is_different()
    {
        RequestSample[] rows = [Get("/a", false), Get("/a", false, query: "x=1"), Post("/a", "x=1", false)];

        Assert.Equal(0.0, Explore.DuplicateShare(rows), precision: 10);
    }

    // The same four methods on the real dataset. The expected numbers were measured once and
    // pinned here, so they also prove your data file is the same one everybody else has.
    private static readonly Lazy<IReadOnlyList<RequestSample>> Real = new(() => Dataset.Load(Dataset.FindDefaultPath()));

    [Fact]
    public void Real_data_attack_rate() =>
        Assert.Equal(0.4105, Explore.AttackRate(Real.Value), precision: 4);

    [Fact]
    public void Real_data_accuracy_of_always_normal() =>
        Assert.Equal(0.5895, Explore.AccuracyOfAlwaysNormal(Real.Value), precision: 4);

    [Fact]
    public void Real_data_attack_rate_by_method()
    {
        var rates = Explore.AttackRateByMethod(Real.Value);

        Assert.Equal(["GET", "POST", "PUT"], rates.Keys.Order());
        Assert.Equal(0.3502, rates["GET"], precision: 4);
        Assert.Equal(0.5449, rates["POST"], precision: 4);
        Assert.Equal(1.0, rates["PUT"], precision: 4);
    }

    [Fact]
    public void Real_data_duplicate_share() =>
        Assert.Equal(0.6118, Explore.DuplicateShare(Real.Value), precision: 4);
}
