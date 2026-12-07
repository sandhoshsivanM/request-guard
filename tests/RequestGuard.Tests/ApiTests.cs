using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using RequestGuard.Api;

namespace RequestGuard.Tests;

[Collection(ModelCollection.Name)]
public class ApiTests(TrainedModelFixture fixture)
{
    private const string Login = "/tienda1/publico/autenticar.jsp";
    private const string NormalQuery = "modo=entrar&login=maria&pwd=secreto12&remember=off&B1=Entrar";
    private const string SqlInjectionQuery = "modo=entrar&login=ana%27+OR+%271%27%3D%271&pwd=x&remember=off&B1=Entrar";

    private ApiFactory Factory(int requestsPerMinute = 100_000, string mode = "Block") => new(fixture.Directory, requestsPerMinute, mode);

    private static async Task<JsonElement> Score(HttpClient client, string path, string query = "", string body = "")
    {
        var response = await client.PostAsJsonAsync("/api/score", new { method = "GET", path, query, body });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Health_reports_the_model_version()
    {
        using var factory = Factory();
        var body = await factory.CreateClient().GetFromJsonAsync<JsonElement>("/health");

        Assert.Equal("ok", body.GetProperty("status").GetString());
        Assert.Equal(fixture.Report.ModelVersion, body.GetProperty("modelVersion").GetString());
    }

    [Fact]
    public async Task The_page_and_its_assets_are_served_with_security_headers()
    {
        using var factory = Factory();
        var client = factory.CreateClient();

        var page = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("Request Guard", await page.Content.ReadAsStringAsync());
        Assert.Equal("nosniff", page.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", page.Headers.GetValues("X-Frame-Options").Single());
        var csp = page.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("script-src 'self'", csp);
        Assert.DoesNotContain("unsafe-inline", csp);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/app.js")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/styles.css")).StatusCode);
    }

    [Fact]
    public async Task Model_info_and_examples_are_served()
    {
        using var factory = Factory();
        var client = factory.CreateClient();

        var info = await client.GetFromJsonAsync<JsonElement>("/api/model-info");
        Assert.Equal("Block", info.GetProperty("guard").GetProperty("mode").GetString());
        Assert.True(info.GetProperty("report").GetProperty("combined").GetProperty("recall").GetDouble() > 0.9);

        var examples = await client.GetFromJsonAsync<JsonElement>("/api/examples");
        Assert.Contains(examples.EnumerateArray(), e => e.GetProperty("isAttack").GetBoolean());
        Assert.Contains(examples.EnumerateArray(), e => !e.GetProperty("isAttack").GetBoolean());
    }

    [Fact]
    public async Task An_ordinary_login_is_scored_normal()
    {
        using var factory = Factory();
        var result = await Score(factory.CreateClient(), Login, NormalQuery);

        Assert.False(result.GetProperty("isAttack").GetBoolean());
        Assert.True(result.GetProperty("probability").GetDouble() < 0.5);
    }

    [Theory]
    [InlineData("/tienda1/index.jsp", "")]
    [InlineData("/tienda1/imagenes/logo.gif", "")]
    [InlineData("/tienda1/publico/caracteristicas.jsp", "id=2")]
    public async Task Ordinary_pages_are_scored_normal(string path, string query)
    {
        using var factory = Factory();
        Assert.False((await Score(factory.CreateClient(), path, query)).GetProperty("isAttack").GetBoolean());
    }

    [Theory]
    [InlineData(SqlInjectionQuery)]
    [InlineData("modo=entrar&login=%3Cscript%3Ealert%281%29%3C%2Fscript%3E&pwd=x&remember=off&B1=Entrar")]
    [InlineData("modo=entrar&login=x%27%3B+DROP+TABLE+usuarios%3B--&pwd=x&remember=off&B1=Entrar")]
    public async Task Hand_written_attacks_are_flagged(string query)
    {
        using var factory = Factory();
        Assert.True((await Score(factory.CreateClient(), Login, query)).GetProperty("isAttack").GetBoolean());
    }

    [Fact]
    public async Task The_explanation_points_at_the_parameter_that_carries_the_attack()
    {
        using var factory = Factory();
        var result = await Score(factory.CreateClient(), Login, SqlInjectionQuery);

        var top = result.GetProperty("parameters")[0];
        Assert.Equal("login", top.GetProperty("name").GetString());
        Assert.Equal("ana' OR '1'='1", top.GetProperty("value").GetString());
        Assert.True(top.GetProperty("effect").GetDouble() > 0.3);
    }

    [Theory]
    [InlineData("", "", "path")]
    [InlineData("/a", "TOO_LONG", "query")]
    public async Task Bad_input_gets_a_400_that_names_the_field(string path, string query, string field)
    {
        using var factory = Factory();
        if (query == "TOO_LONG") query = new string('a', ApiLimits.MaxFieldLength + 1);

        var response = await factory.CreateClient().PostAsJsonAsync("/api/score", new { path, query });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task A_body_over_the_size_cap_is_rejected()
    {
        using var factory = Factory();
        var huge = new StringContent("{\"path\":\"/a\",\"body\":\"" + new string('a', 40_000) + "\"}", Encoding.UTF8, "application/json");

        var response = await factory.CreateClient().PostAsync("/api/score", huge);

        Assert.True(response.StatusCode is HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.BadRequest, response.StatusCode.ToString());
    }

    [Fact]
    public async Task Malformed_json_is_a_400_without_a_stack_trace()
    {
        using var factory = Factory();
        var response = await factory.CreateClient().PostAsync("/api/score", new StringContent("{not json", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("   at ", await response.Content.ReadAsStringAsync());
    }

    // The middleware, through the demo shop it protects.

    [Fact]
    public async Task The_middleware_lets_a_normal_request_reach_the_shop()
    {
        using var factory = Factory();
        var response = await factory.CreateClient().GetAsync($"{Login}?{NormalQuery}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("normal", response.Headers.GetValues(RequestGuardMiddleware.VerdictHeader).Single());
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("handled").GetBoolean());
    }

    [Fact]
    public async Task The_middleware_blocks_an_attack_in_the_query_string()
    {
        using var factory = Factory();
        var response = await factory.CreateClient().GetAsync($"{Login}?{SqlInjectionQuery}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("attack", response.Headers.GetValues(RequestGuardMiddleware.VerdictHeader).Single());
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("handled", body);
        Assert.DoesNotContain("ana", body); // the attacker's input is never echoed back
    }

    [Fact]
    public async Task The_middleware_blocks_an_attack_in_a_form_body()
    {
        using var factory = Factory();
        var form = new StringContent(SqlInjectionQuery, Encoding.Latin1, "application/x-www-form-urlencoded");

        var response = await factory.CreateClient().PostAsync(Login, form);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task In_monitor_mode_an_attack_is_marked_but_let_through()
    {
        using var factory = Factory(mode: "Monitor");
        var response = await factory.CreateClient().GetAsync($"{Login}?{SqlInjectionQuery}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("attack", response.Headers.GetValues(RequestGuardMiddleware.VerdictHeader).Single());
    }

    [Fact]
    public async Task Requests_outside_the_protected_path_are_not_inspected()
    {
        using var factory = Factory();
        var response = await factory.CreateClient().GetAsync("/health?x=%27+OR+%271%27%3D%271");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains(RequestGuardMiddleware.ScoreHeader));
    }

    [Fact]
    public async Task The_rate_limit_answers_429_with_retry_after()
    {
        using var factory = Factory(requestsPerMinute: 3);
        var client = factory.CreateClient();

        HttpResponseMessage? last = null;
        for (var i = 0; i < 4; i++) last = await client.GetAsync("/api/examples");

        Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
        Assert.Equal("60", last.Headers.GetValues("Retry-After").Single());
    }

    [Fact]
    public async Task Many_requests_at_once_are_scored_correctly()
    {
        // PredictionEngine is not thread-safe; the pool must keep parallel requests apart.
        using var factory = Factory();
        var client = factory.CreateClient();

        var results = await Task.WhenAll(Enumerable.Range(0, 40).Select(i =>
            Score(client, Login, i % 2 == 0 ? NormalQuery : SqlInjectionQuery)));

        for (var i = 0; i < results.Length; i++)
            Assert.Equal(i % 2 == 1, results[i].GetProperty("isAttack").GetBoolean());
    }
}
