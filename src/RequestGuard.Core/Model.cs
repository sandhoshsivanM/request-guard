using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Transforms.Text;

namespace RequestGuard.Core;

public sealed class ModelInput
{
    public string Text { get; set; } = "";
    public bool Label { get; set; }

    public static ModelInput From(RequestSample sample) => new() { Text = RequestText.ForModel(sample), Label = sample.IsAttack };
    public static ModelInput From(string path, string query, string body) => new() { Text = RequestText.ForModel(path, query, body) };
}

public sealed class ModelOutput
{
    public bool PredictedLabel { get; set; }
    public float Probability { get; set; }
    public float Score { get; set; }
}

public sealed record OperatingPoint(double Threshold, double Precision, double Recall, double FalsePositiveRate, double Accuracy, double F1);

public sealed record CandidateResult(string Trainer, double ValidationAuc, double TrainSeconds);

public sealed record TrainingReport(
    string ModelVersion,
    string Trainer,
    int Seed,
    DataFacts Data,
    IReadOnlyList<CandidateResult> Candidates,
    double Threshold,
    double TargetFalsePositiveRate,
    double TestAuc,
    Confusion TestAtThreshold,
    OperatingPoint Model,
    OperatingPoint Rules,
    OperatingPoint Combined,
    double AlwaysNormalAccuracy,
    IReadOnlyList<OperatingPoint> TradeOff);

public sealed record DataFacts(
    int Rows, int DistinctRequests, int ConflictingDropped, double DuplicateShare,
    int Train, int Validation, int Test, int TestAttacks, int TestNormal);

public sealed record ExampleRequest(string Method, string Path, string Query, string Body, bool IsAttack);

public sealed record TrainedModel(ITransformer Model, DataViewSchema InputSchema, TrainingReport Report, IReadOnlyList<ExampleRequest> Examples);

public static class ModelTrainer
{
    public const string ModelFileName = "model.zip";
    public const string MetricsFileName = "metrics.json";
    public const string ExamplesFileName = "examples.json";

    /// <summary>At most 1 normal request in 100 may be flagged. The threshold is chosen to meet this on validation data.</summary>
    public const double TargetFalsePositiveRate = 0.01;

    public static TrainedModel Train(MLContext ml, IReadOnlyList<RequestSample> rows, int seed, Action<string>? log = null)
    {
        var split = Splitter.Split(rows, seed);
        var train = ml.Data.LoadFromEnumerable(split.Train.Select(ModelInput.From));

        // Character n-grams of length 1 to 4 see attack fragments ("' or", "<scr", "../") wherever
        // they sit in a value; word tokens see whole "name=value" parts. Punctuation is kept: it is
        // the signal. These settings won on validation data against 3-grams only and stronger regularisation.
        var features = ml.Transforms.Text.FeaturizeText("Features", new TextFeaturizingEstimator.Options
        {
            CaseMode = TextNormalizingEstimator.CaseMode.Lower,
            KeepDiacritics = true,
            KeepPunctuations = true,
            KeepNumbers = true,
            StopWordsRemoverOptions = null,
            CharFeatureExtractor = new WordBagEstimator.Options { NgramLength = 4, UseAllLengths = true },
            WordFeatureExtractor = new WordBagEstimator.Options { NgramLength = 1, UseAllLengths = true },
            Norm = TextFeaturizingEstimator.NormFunction.L2,
        }, nameof(ModelInput.Text));

        // One thread each, so the same seed gives the same model on every machine.
        var candidates = new (string Name, IEstimator<ITransformer> Trainer)[]
        {
            ("Logistic regression (L-BFGS)", ml.BinaryClassification.Trainers.LbfgsLogisticRegression(
                new Microsoft.ML.Trainers.LbfgsLogisticRegressionBinaryTrainer.Options { NumberOfThreads = 1, L2Regularization = 0.001f, L1Regularization = 0.001f })),
            ("Logistic regression (SDCA)", ml.BinaryClassification.Trainers.SdcaLogisticRegression(
                new Microsoft.ML.Trainers.SdcaLogisticRegressionBinaryTrainer.Options { NumberOfThreads = 1 })),
        };

        var results = new List<CandidateResult>();
        (string Name, ITransformer Model, double Auc)? best = null;
        foreach (var (name, trainer) in candidates)
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            var model = features.Append(trainer).Fit(train);
            var auc = Metrics.RocAuc(Score(ml, model, split.Validation));
            results.Add(new CandidateResult(name, auc, Math.Round(started.Elapsed.TotalSeconds, 1)));
            log?.Invoke($"{name}: validation AUC {auc:F4} ({started.Elapsed.TotalSeconds:F1}s)");
            if (best is null || auc > best.Value.Auc) best = (name, model, auc);
        }

        // The threshold comes from validation data. Test data is touched once, below, to report.
        var chosen = best!.Value;
        var threshold = Metrics.ThresholdForFalsePositiveRate(Score(ml, chosen.Model, split.Validation), TargetFalsePositiveRate);
        var test = Score(ml, chosen.Model, split.Test);
        var atThreshold = Metrics.AtThreshold(test, threshold);
        var rules = Confusion.From(split.Test.Select(r => (RuleBaseline.IsAttack(r), r.IsAttack)));
        // What ships: flag when the model's score reaches the threshold or a signature rule matches.
        var combined = Confusion.From(split.Test.Select((r, i) => (test[i].Probability >= threshold || RuleBaseline.IsAttack(r), r.IsAttack)));

        var report = new TrainingReport(
            ModelVersion: $"{DateTime.UtcNow:yyyy.MM.dd}-seed{seed}",
            Trainer: chosen.Name,
            Seed: seed,
            Data: new DataFacts(split.Rows, split.DistinctRequests, split.ConflictingRequestsDropped, Explore.DuplicateShare(rows),
                split.Train.Count, split.Validation.Count, split.Test.Count, split.Test.Count(r => r.IsAttack), split.Test.Count(r => !r.IsAttack)),
            Candidates: results,
            Threshold: threshold,
            TargetFalsePositiveRate: TargetFalsePositiveRate,
            TestAuc: Metrics.RocAuc(test),
            TestAtThreshold: atThreshold,
            Model: Point(threshold, atThreshold),
            Rules: Point(double.NaN, rules),
            Combined: Point(threshold, combined),
            AlwaysNormalAccuracy: split.Test.Count(r => !r.IsAttack) / (double)split.Test.Count,
            TradeOff: new[] { 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 0.95, 0.99 }
                .Select(t => Point(t, Metrics.AtThreshold(test, t))).ToList());

        // Held-out requests for the demo's "try an example" buttons: the model never trained on them.
        var examples = new List<ExampleRequest>();
        foreach (var label in new[] { false, true })
        {
            // One request per page first, then a second round, so the examples are varied.
            var byPage = split.Test
                .Where(r => r.IsAttack == label && r.Path.StartsWith("/tienda1/", StringComparison.Ordinal) && (r.Query.Length > 0 || r.Body.Length > 0) && r.Query.Length + r.Body.Length < 300)
                .GroupBy(r => r.Path).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.ToList()).ToList();
            var picked = Enumerable.Range(0, 3).SelectMany(round => byPage.Where(g => g.Count > round).Select(g => g[round])).Take(8);
            examples.AddRange(picked.Select(r => new ExampleRequest(r.Method, r.Path, r.Query, r.Body, r.IsAttack)));
        }

        return new TrainedModel(chosen.Model, train.Schema, report, examples);
    }

    public static IReadOnlyList<(float Probability, bool Actual)> Score(MLContext ml, ITransformer model, IReadOnlyList<RequestSample> rows)
    {
        var scored = model.Transform(ml.Data.LoadFromEnumerable(rows.Select(ModelInput.From)));
        var probabilities = scored.GetColumn<float>(nameof(ModelOutput.Probability)).ToArray();
        return probabilities.Select((p, i) => (p, rows[i].IsAttack)).ToList();
    }

    private static OperatingPoint Point(double threshold, Confusion c) =>
        new(threshold, c.Precision, c.Recall, c.FalsePositiveRate, c.Accuracy, c.F1);
}
