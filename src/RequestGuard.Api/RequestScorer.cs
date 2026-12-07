using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.ML;
using RequestGuard.Core;

namespace RequestGuard.Api;

public sealed record ModelInfo(string Version, double Threshold, JsonElement Report);

public sealed record ParameterEffect(string Where, string Name, string Value, double Effect);

public sealed record ScoreResult(
    double Probability, double Threshold, bool IsAttack, bool ModelSaysAttack, bool RulesSayAttack,
    IReadOnlyList<ParameterEffect> Parameters, double ScoringMilliseconds, string ModelVersion);

/// <summary>Scores requests with the trained model. Safe to call from many requests at once.</summary>
public sealed class RequestScorer(PredictionEnginePool<ModelInput, ModelOutput> pool, ModelInfo info)
{
    private const int MaxExplainedParameters = 25;
    private const int MaxShownValueLength = 120;

    public double Threshold => info.Threshold;

    /// <summary>The verdict that ships: the model's score reaches the threshold, or a signature rule matches.</summary>
    public (double Probability, bool IsAttack) Evaluate(string path, string query, string body)
    {
        var probability = Probability(path, query, body);
        return (probability, probability >= info.Threshold || RuleBaseline.IsAttack(path, query, body));
    }

    public double Probability(string path, string query, string body) =>
        pool.Predict(ModelInput.From(path, query, body)).Probability;

    public ScoreResult Score(string path, string query, string body, bool explain)
    {
        var started = Stopwatch.GetTimestamp();
        var probability = Probability(path, query, body);
        var milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        var rules = RuleBaseline.IsAttack(path, query, body);
        var model = probability >= info.Threshold;
        return new ScoreResult(
            probability, info.Threshold, model || rules, model, rules,
            explain ? Explain(path, query, body, probability) : [],
            Math.Round(milliseconds, 3), info.Version);
    }

    /// <summary>
    /// For each parameter: how much the score drops when that parameter is removed. A large drop
    /// means "this parameter is why the request looks like an attack". It costs one extra scoring
    /// per parameter, so it is only run for the demo, never in the middleware.
    /// </summary>
    private List<ParameterEffect> Explain(string path, string query, string body, double full)
    {
        var effects = new List<ParameterEffect>();
        foreach (var (where, encoded) in new[] { ("query", query), ("body", body) })
        {
            var parameters = RequestText.Parameters(encoded);
            for (var i = 0; i < parameters.Count && effects.Count < MaxExplainedParameters; i++)
            {
                var without = string.Join('&', parameters.Where((_, n) => n != i).Select(p => $"{p.Name}={p.Value}"));
                var probability = where == "query" ? Probability(path, without, body) : Probability(path, query, without);
                var value = RequestText.Decode(parameters[i].Value);
                effects.Add(new ParameterEffect(where, RequestText.Decode(parameters[i].Name),
                    value.Length <= MaxShownValueLength ? value : value[..MaxShownValueLength] + "…",
                    Math.Round(full - probability, 4)));
            }
        }
        return effects.OrderByDescending(e => e.Effect).ToList();
    }
}
