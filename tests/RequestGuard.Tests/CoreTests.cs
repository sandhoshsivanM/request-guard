using RequestGuard.Core;

namespace RequestGuard.Tests;

public class RequestTextTests
{
    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a+b", "a b")]
    [InlineData("%27+OR+%271%27%3D%271", "' OR '1'='1")]
    [InlineData("Jam%F3n", "Jamón")]            // Latin-1, as the shop sends it
    [InlineData("%253Cscript", "%3Cscript")]     // decoded once only
    [InlineData("100%", "100%")]                 // a lone % is kept
    [InlineData("%zz%2", "%zz%2")]               // malformed escapes are kept
    public void Decode_handles_escapes_once(string encoded, string expected) =>
        Assert.Equal(expected, RequestText.Decode(encoded));

    [Fact]
    public void Parameters_splits_names_and_values()
    {
        Assert.Equal([("a", "1"), ("b", ""), ("c", "x=y")], RequestText.Parameters("a=1&b&c=x=y"));
        Assert.Empty(RequestText.Parameters(""));
    }

    [Fact]
    public void ForModel_is_capped_so_a_huge_request_cannot_slow_scoring()
    {
        var text = RequestText.ForModel("/a", new string('x', 50_000), "");

        Assert.Equal(RequestText.MaxLength, text.Length);
    }

    [Fact]
    public void ForModel_does_not_include_the_http_method()
    {
        // Every PUT in the dataset is an attack. The model must not be able to learn that.
        var get = RequestText.ForModel(new RequestSample("GET", "/a", "x=1", "", false));
        var put = RequestText.ForModel(new RequestSample("PUT", "/a", "x=1", "", true));

        Assert.Equal(get, put);
    }
}

public class SplitterTests
{
    private static readonly IReadOnlyList<RequestSample> Rows = Dataset.Load(Dataset.FindDefaultPath());
    private static (string, string, string) Key(RequestSample r) => (r.Path, r.Query, r.Body);

    [Fact]
    public void No_request_is_in_more_than_one_part()
    {
        var split = Splitter.Split(Rows, seed: 42);
        var train = split.Train.Select(Key).ToHashSet();
        var validation = split.Validation.Select(Key).ToHashSet();
        var test = split.Test.Select(Key).ToHashSet();

        Assert.Empty(train.Intersect(validation));
        Assert.Empty(train.Intersect(test));
        Assert.Empty(validation.Intersect(test));
        Assert.Equal(split.Validation.Count, validation.Count); // validation and test hold each request once
        Assert.Equal(split.Test.Count, test.Count);
    }

    [Fact]
    public void Requests_seen_with_both_labels_are_dropped()
    {
        var split = Splitter.Split(Rows, seed: 42);
        var kept = split.Train.Concat(split.Validation).Concat(split.Test).GroupBy(Key);

        Assert.Equal(27, split.ConflictingRequestsDropped);
        Assert.All(kept, g => Assert.Single(g.Select(r => r.IsAttack).Distinct()));
    }

    [Fact]
    public void The_same_seed_gives_the_same_split_whatever_the_row_order()
    {
        var a = Splitter.Split(Rows, seed: 42);
        var b = Splitter.Split(Rows.Reverse().ToList(), seed: 42);

        Assert.Equal(a.Test.Select(Key).Order(), b.Test.Select(Key).Order());
    }

    [Fact]
    public void Both_labels_are_in_every_part()
    {
        var split = Splitter.Split(Rows, seed: 42);

        foreach (var part in new[] { split.Train, split.Validation, split.Test })
        {
            Assert.Contains(part, r => r.IsAttack);
            Assert.Contains(part, r => !r.IsAttack);
        }
    }
}

public class MetricsTests
{
    private static List<(float, bool)> Scored(params (double p, bool a)[] items) => items.Select(i => ((float)i.p, i.a)).ToList();

    [Fact]
    public void Confusion_ratios()
    {
        var c = new Confusion(TruePositives: 8, FalsePositives: 2, TrueNegatives: 88, FalseNegatives: 2);

        Assert.Equal(0.96, c.Accuracy, 10);
        Assert.Equal(0.8, c.Precision, 10);
        Assert.Equal(0.8, c.Recall, 10);
        Assert.Equal(2 / 90.0, c.FalsePositiveRate, 10);
    }

    [Fact]
    public void Ratios_are_zero_not_NaN_when_nothing_was_flagged()
    {
        var c = new Confusion(0, 0, 10, 5);

        Assert.Equal(0, c.Precision);
        Assert.Equal(0, c.F1);
    }

    [Fact]
    public void Auc_is_1_when_every_attack_outscores_every_normal_request() =>
        Assert.Equal(1.0, Metrics.RocAuc(Scored((0.9, true), (0.8, true), (0.2, false), (0.1, false))), 10);

    [Fact]
    public void Auc_is_half_when_all_scores_are_tied() =>
        Assert.Equal(0.5, Metrics.RocAuc(Scored((0.5, true), (0.5, false), (0.5, true), (0.5, false))), 10);

    [Fact]
    public void Auc_counts_the_share_of_correctly_ordered_pairs() =>
        // Pairs (attack, normal): 0.8>0.6 yes, 0.8>0.3 yes, 0.4>0.6 no, 0.4>0.3 yes = 3 of 4.
        Assert.Equal(0.75, Metrics.RocAuc(Scored((0.8, true), (0.4, true), (0.6, false), (0.3, false))), 10);

    [Fact]
    public void Auc_needs_both_classes() =>
        Assert.Throws<ArgumentException>(() => Metrics.RocAuc(Scored((0.8, true))));

    [Fact]
    public void Threshold_keeps_false_positives_within_the_limit()
    {
        // 100 normal requests with scores 0.00 .. 0.99, and one attack.
        var scored = Enumerable.Range(0, 100).Select(i => (i / 100f, false)).Append((0.95f, true)).ToList();

        var threshold = Metrics.ThresholdForFalsePositiveRate(scored, 0.05);
        var confusion = Metrics.AtThreshold(scored, threshold);

        Assert.Equal(5, confusion.FalsePositives);   // exactly the 5% allowed, no more
        Assert.Equal(1, confusion.TruePositives);
    }
}

public class RuleBaselineTests
{
    [Theory]
    [InlineData("login=ana%27+OR+%271%27%3D%271")]
    [InlineData("id=2+UNION+SELECT+login%2Cpwd+FROM+usuarios")]
    [InlineData("q=%3Cscript%3Ealert(1)%3C/script%3E")]
    [InlineData("file=..%2F..%2Fetc%2Fpasswd")]
    [InlineData("id=2%3B+cat+/etc/passwd")]
    public void Known_attack_signatures_are_flagged(string query) =>
        Assert.True(RuleBaseline.IsAttack("/tienda1/publico/caracteristicas.jsp", query, ""));

    [Theory]
    [InlineData("/tienda1/index.jsp", "", "")]
    [InlineData("/tienda1/publico/autenticar.jsp", "modo=entrar&login=maria&pwd=secreto12&remember=off&B1=Entrar", "")]
    [InlineData("/tienda1/publico/anadir.jsp", "", "id=2&nombre=Queso+Manchego&precio=85&cantidad=3&B1=A%F1adir+al+carrito")]
    public void Ordinary_requests_are_not_flagged(string path, string query, string body) =>
        Assert.False(RuleBaseline.IsAttack(path, query, body));

    [Fact]
    public void A_backup_file_probe_in_the_path_is_flagged() =>
        Assert.True(RuleBaseline.IsAttack("/tienda1/index.jsp.bak", "", ""));
}
