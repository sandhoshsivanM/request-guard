using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.ML;
using RequestGuard.Api;
using RequestGuard.Core;

// A published app has wwwroot and the model next to its binaries. Anchor the content root there
// so the app works whatever folder it is started from.
var publishedLayout = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot"));
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = publishedLayout ? AppContext.BaseDirectory : null,
});

var limits = builder.Configuration.GetSection("Limits").Get<ApiLimits>() ?? new ApiLimits();
var guardOptions = builder.Configuration.GetSection("Guard").Get<RequestGuardOptions>() ?? new RequestGuardOptions();

var modelDirectory = builder.Configuration["Model:Directory"] is { Length: > 0 } configured
    ? configured
    : new[] { builder.Environment.ContentRootPath, AppContext.BaseDirectory }
        .Select(root => Path.Combine(root, "model"))
        .FirstOrDefault(Directory.Exists) ?? Path.Combine(builder.Environment.ContentRootPath, "model");
var modelPath = Path.Combine(modelDirectory, ModelTrainer.ModelFileName);
var metricsPath = Path.Combine(modelDirectory, ModelTrainer.MetricsFileName);
var examplesPath = Path.Combine(modelDirectory, ModelTrainer.ExamplesFileName);
if (!File.Exists(modelPath) || !File.Exists(metricsPath) || !File.Exists(examplesPath))
{
    // Fail at start-up, not on the first request: a guard without its model is not "up".
    throw new InvalidOperationException(
        $"No trained model in '{modelDirectory}'. Run: dotnet run --project src/RequestGuard.Training");
}

using var metricsDocument = JsonDocument.Parse(File.ReadAllText(metricsPath));
var report = metricsDocument.RootElement.Clone();
var modelInfo = new ModelInfo(
    report.GetProperty("modelVersion").GetString() ?? "unknown",
    report.GetProperty("threshold").GetDouble(),
    report);
using var examplesDocument = JsonDocument.Parse(File.ReadAllText(examplesPath));
var examples = examplesDocument.RootElement.Clone();

builder.Services.AddSingleton(limits);
builder.Services.AddSingleton(guardOptions);
builder.Services.AddSingleton(modelInfo);
builder.Services.AddSingleton<RequestScorer>();
builder.Services.AddPredictionEnginePool<ModelInput, ModelOutput>().FromFile(modelPath, watchForChanges: false);
builder.Services.AddProblemDetails();
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = limits.MaxBodyBytes);

// Behind a hosting proxy every visitor would otherwise share the proxy's IP and one rate-limit
// bucket. Only the last hop is trusted, which is the one the platform itself appends.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.Services.AddRateLimiter(o =>
{
    o.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.Headers.RetryAfter = "60";
        await context.HttpContext.Response.WriteAsJsonAsync(
            new { title = "Too many requests", status = 429, detail = "Try again in a minute." }, ct);
    };
    o.AddPolicy("per-client", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limits.RequestsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));
});

var app = builder.Build();

// The first prediction loads the model and compiles its pipeline (tens of milliseconds). Pay
// that at start-up, so the first visitor's request is as fast as every later one.
app.Services.GetRequiredService<RequestScorer>().Probability("/", "", "");

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers.XFrameOptions = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers.ContentSecurityPolicy =
        "default-src 'self'; style-src 'self'; script-src 'self'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();
app.UseMiddleware<RequestGuardMiddleware>();

app.MapGet("/health", () => Results.Ok(new { status = "ok", modelVersion = modelInfo.Version }));

var api = app.MapGroup("/api").RequireRateLimiting("per-client");

api.MapGet("/model-info", () => Results.Json(new { guard = new { mode = guardOptions.Mode.ToString(), pathPrefix = guardOptions.PathPrefix }, report = modelInfo.Report }));
api.MapGet("/examples", () => Results.Json(examples));

api.MapPost("/score", (ScoreRequest request, RequestScorer scorer) =>
{
    var errors = new Dictionary<string, string[]>();
    if (string.IsNullOrWhiteSpace(request.Path)) errors["path"] = ["Required."];
    else if (request.Path.Length > ApiLimits.MaxPathLength) errors["path"] = [$"At most {ApiLimits.MaxPathLength} characters."];
    if (request.Query?.Length > ApiLimits.MaxFieldLength) errors["query"] = [$"At most {ApiLimits.MaxFieldLength} characters."];
    if (request.Body?.Length > ApiLimits.MaxFieldLength) errors["body"] = [$"At most {ApiLimits.MaxFieldLength} characters."];
    return errors.Count > 0
        ? Results.ValidationProblem(errors)
        : Results.Ok(scorer.Score(request.Path!, request.Query ?? "", request.Body ?? "", explain: true));
});

// The demo application that the middleware protects. It accepts anything under /tienda1 (the
// shop the model was trained on) and only reports that the request arrived. It never echoes input.
app.Map("/tienda1/{**rest}", () => Results.Ok(new { handled = true, message = "The shop received the request." }))
    .RequireRateLimiting("per-client");

app.Run();

public sealed record ScoreRequest(string? Method, string? Path, string? Query, string? Body);

public sealed class ApiLimits
{
    public const int MaxPathLength = 512;
    public const int MaxFieldLength = 8192;
    public int RequestsPerMinute { get; set; } = 120;
    public int MaxBodyBytes { get; set; } = 32768;
}

public partial class Program;
