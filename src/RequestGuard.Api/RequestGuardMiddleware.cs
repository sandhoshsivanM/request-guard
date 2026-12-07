using System.Globalization;
using System.Text;

namespace RequestGuard.Api;

public enum GuardMode
{
    /// <summary>Score and add the response headers, but let every request through.</summary>
    Monitor,
    /// <summary>Answer 403 when the request is judged an attack.</summary>
    Block,
}

public sealed class RequestGuardOptions
{
    public GuardMode Mode { get; set; } = GuardMode.Monitor;
    /// <summary>Only requests under this path are inspected.</summary>
    public string PathPrefix { get; set; } = "/";
    /// <summary>Only this much of a form body is read and scored. The rest still reaches the application.</summary>
    public int MaxInspectedBodyBytes { get; set; } = 8192;
}

/// <summary>
/// Scores each request under <see cref="RequestGuardOptions.PathPrefix"/> with the model before
/// the application sees it. If scoring itself fails the request is let through and the failure is
/// logged: a broken model must not take the site down (fail open). A deployment that prefers to
/// fail closed would change the catch block.
/// </summary>
public sealed class RequestGuardMiddleware(RequestDelegate next, RequestScorer scorer, RequestGuardOptions options, ILogger<RequestGuardMiddleware> logger)
{
    public const string ScoreHeader = "X-RequestGuard-Score";
    public const string VerdictHeader = "X-RequestGuard-Verdict";

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments(options.PathPrefix))
        {
            await next(context);
            return;
        }

        double probability;
        bool isAttack;
        try
        {
            var query = context.Request.QueryString.HasValue ? context.Request.QueryString.Value![1..] : "";
            var body = await ReadFormBodyAsync(context.Request, options.MaxInspectedBodyBytes, context.RequestAborted);
            (probability, isAttack) = scorer.Evaluate(context.Request.Path.Value ?? "/", query, body);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The request content is never logged: it may hold passwords or card numbers.
            logger.LogWarning(ex, "Request Guard could not score a request; it was let through.");
            await next(context);
            return;
        }

        context.Response.Headers[ScoreHeader] = probability.ToString("F4", CultureInfo.InvariantCulture);
        context.Response.Headers[VerdictHeader] = isAttack ? "attack" : "normal";

        if (isAttack && options.Mode == GuardMode.Block)
        {
            logger.LogInformation("Request Guard blocked a {Method} request to {Path} (score {Score:F3}).",
                context.Request.Method, context.Request.Path.Value, probability);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                title = "Blocked by Request Guard",
                status = 403,
                detail = "This request looks like an attack.",
                score = Math.Round(probability, 4),
                threshold = Math.Round(scorer.Threshold, 4),
            }, context.RequestAborted);
            return;
        }

        await next(context);
    }

    /// <summary>Reads at most <paramref name="maxBytes"/> of a form body and rewinds it so the application can read it again.</summary>
    private static async Task<string> ReadFormBodyAsync(HttpRequest request, int maxBytes, CancellationToken ct)
    {
        if (request.ContentType is null ||
            !request.ContentType.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
        {
            return "";
        }

        request.EnableBuffering();
        var buffer = new byte[maxBytes];
        var total = 0;
        int read;
        while (total < maxBytes && (read = await request.Body.ReadAsync(buffer.AsMemory(total, maxBytes - total), ct)) > 0)
            total += read;
        request.Body.Position = 0;
        // Latin-1 maps every byte to one character, so no input can fail to decode.
        return Encoding.Latin1.GetString(buffer, 0, total);
    }
}
