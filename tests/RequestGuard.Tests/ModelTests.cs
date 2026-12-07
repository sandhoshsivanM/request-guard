using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.ML;
using RequestGuard.Core;

namespace RequestGuard.Tests;

/// <summary>Trains the real model once per test run, with the same code and seed the training console uses.</summary>
public sealed class TrainedModelFixture : IDisposable
{
    public const int Seed = 42;

    public TrainedModelFixture()
    {
        var ml = new MLContext(Seed);
        var trained = ModelTrainer.Train(ml, Dataset.Load(Dataset.FindDefaultPath()), Seed);
        Report = trained.Report;
        Directory = Path.Combine(Path.GetTempPath(), "requestguard-tests-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Directory);
        ml.Model.Save(trained.Model, trained.InputSchema, Path.Combine(Directory, ModelTrainer.ModelFileName));
        var json = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
        {
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };
        File.WriteAllText(Path.Combine(Directory, ModelTrainer.MetricsFileName), System.Text.Json.JsonSerializer.Serialize(trained.Report, json));
        File.WriteAllText(Path.Combine(Directory, ModelTrainer.ExamplesFileName), System.Text.Json.JsonSerializer.Serialize(trained.Examples, json));
    }

    public string Directory { get; }
    public TrainingReport Report { get; }

    public void Dispose()
    {
        try { System.IO.Directory.Delete(Directory, recursive: true); } catch (IOException) { }
    }
}

[CollectionDefinition(Name)]
public sealed class ModelCollection : ICollectionFixture<TrainedModelFixture>
{
    public const string Name = "trained model";
}

public sealed class ApiFactory(string modelDirectory, int requestsPerMinute = 100_000, string mode = "Block") : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production"); // test what ships: no developer exception pages
        builder.UseSetting("Model:Directory", modelDirectory);
        builder.UseSetting("Limits:RequestsPerMinute", requestsPerMinute.ToString());
        builder.UseSetting("Guard:Mode", mode);
    }
}

/// <summary>
/// The quality gate. If a change to the features, the split or the trainer makes the model
/// worse than these floors, the build fails. The floors sit a little under the measured numbers.
/// </summary>
[Collection(ModelCollection.Name)]
public class ModelQualityTests(TrainedModelFixture fixture)
{
    private TrainingReport Report => fixture.Report;

    [Fact]
    public void The_model_catches_most_held_out_attacks() =>
        Assert.True(Report.Model.Recall >= 0.94, $"Recall {Report.Model.Recall:P1}");

    [Fact]
    public void Few_held_out_normal_requests_are_flagged() =>
        Assert.True(Report.Combined.FalsePositiveRate <= 0.02, $"False positive rate {Report.Combined.FalsePositiveRate:P1}");

    [Fact]
    public void The_model_ranks_attacks_above_normal_requests() =>
        Assert.True(Report.TestAuc >= 0.99, $"AUC {Report.TestAuc:F4}");

    [Fact]
    public void The_model_beats_the_hand_written_rules_by_a_wide_margin() =>
        Assert.True(Report.Model.Recall >= Report.Rules.Recall + 0.5,
            $"Model recall {Report.Model.Recall:P1}, rules recall {Report.Rules.Recall:P1}");

    [Fact]
    public void Adding_the_rules_never_catches_fewer_attacks_than_the_model_alone() =>
        Assert.True(Report.Combined.Recall >= Report.Model.Recall);

    [Fact]
    public void The_model_beats_always_answering_normal() =>
        Assert.True(Report.Model.Accuracy >= Report.AlwaysNormalAccuracy + 0.5);

    [Fact]
    public void The_report_describes_the_data_honestly()
    {
        Assert.Equal(61_065, Report.Data.Rows);
        Assert.Equal(27, Report.Data.ConflictingDropped);
        Assert.Equal(Report.Data.Test, Report.Data.TestAttacks + Report.Data.TestNormal);
        Assert.InRange(Report.Threshold, 0.5, 0.99);
    }
}
