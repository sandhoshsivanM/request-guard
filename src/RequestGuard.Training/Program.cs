using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.ML;
using RequestGuard.Core;

// Trains the detector and writes model.zip, metrics.json and examples.json.
// Usage: dotnet run --project src/RequestGuard.Training [-- <output folder>]
const int Seed = 42;

var dataPath = Dataset.FindDefaultPath();
var output = args.Length > 0
    ? Path.GetFullPath(args[0])
    : Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(dataPath)!)!, "src", "RequestGuard.Api", "model");

var rows = Dataset.Load(dataPath);
Console.WriteLine($"{rows.Count:N0} rows. Attack rate {Explore.AttackRate(rows):P1}. Duplicate rows {Explore.DuplicateShare(rows):P1}.");

var ml = new MLContext(Seed);
var trained = ModelTrainer.Train(ml, rows, Seed, Console.WriteLine);

Directory.CreateDirectory(output);
ml.Model.Save(trained.Model, trained.InputSchema, Path.Combine(output, ModelTrainer.ModelFileName));
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    WriteIndented = true,
    NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
};
File.WriteAllText(Path.Combine(output, ModelTrainer.MetricsFileName), JsonSerializer.Serialize(trained.Report, json));
File.WriteAllText(Path.Combine(output, ModelTrainer.ExamplesFileName), JsonSerializer.Serialize(trained.Examples, json));

var r = trained.Report;
Console.WriteLine($"""

    Chosen: {r.Trainer}. Threshold {r.Threshold:F3} (at most {r.TargetFalsePositiveRate:P0} of normal requests flagged on validation).
    Test set: {r.Data.Test:N0} distinct requests the model never saw ({r.Data.TestAttacks:N0} attacks, {r.Data.TestNormal:N0} normal). AUC {r.TestAuc:F4}.

                     accuracy  precision  recall  false positives
      Model + rules  {r.Combined.Accuracy,8:P1}  {r.Combined.Precision,9:P1}  {r.Combined.Recall,6:P1}  {r.Combined.FalsePositiveRate,15:P1}
      Model alone    {r.Model.Accuracy,8:P1}  {r.Model.Precision,9:P1}  {r.Model.Recall,6:P1}  {r.Model.FalsePositiveRate,15:P1}
      Rules, no ML   {r.Rules.Accuracy,8:P1}  {r.Rules.Precision,9:P1}  {r.Rules.Recall,6:P1}  {r.Rules.FalsePositiveRate,15:P1}
      Always normal  {r.AlwaysNormalAccuracy,8:P1}

    Wrote {output}
    """);
