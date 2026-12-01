using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Goals;

/// <summary>
/// TASK-041b: the owner-only <c>/v1/assistant/goals*</c> routes on an in-process Kestrel host (ephemeral port, temp data root) built
/// exactly like production (real DI container, shipped defaults, real audit ledger).
/// </summary>
[Trait("Category", "Slow")]
public sealed class GoalsEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/goals";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-goals-api-" + Guid.NewGuid().ToString("n"));

    public GoalsEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work"); // the default coding work root: a sibling of the data directory
    }

    [Fact]
    public async Task Owner_CreateListGetPatchDelete_RoundTrip()
    {
        await using var host = await StartAsync();

        using var created = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { title = "Ricavi", metric = "euro", unit = "EUR", target = 200, current = 50, criteria = new[] { "primo cliente" } }));
        var goal = await ReadJsonAsync(created);
        var id = goal.GetProperty("id").GetString()!;

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(25d, goal.GetProperty("progress_percent").GetDouble());
        Assert.Equal("active", goal.GetProperty("status").GetString());

        var listed = await GetAsync(host, Route);
        Assert.Equal(id, Assert.Single(listed.EnumerateArray()).GetProperty("id").GetString());

        var fetched = await GetAsync(host, $"{Route}/{id}");
        Assert.Equal(25d, fetched.GetProperty("progress_percent").GetDouble());
        Assert.Equal("primo cliente", fetched.GetProperty("criteria")[0].GetString());

        using var patched = await host.SendAsync(host.Request(HttpMethod.Patch, $"{Route}/{id}", new { current = 150 }));
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal(75d, (await ReadJsonAsync(patched)).GetProperty("progress_percent").GetDouble());
        Assert.Equal("Ricavi", (await GetAsync(host, $"{Route}/{id}")).GetProperty("title").GetString());

        using var deleted = await host.SendAsync(host.Request(HttpMethod.Delete, $"{Route}/{id}"));
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var gone = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
        using var deletedAgain = await host.SendAsync(host.Request(HttpMethod.Delete, $"{Route}/{id}"));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deletedAgain.StatusCode);
    }

    [Fact]
    public async Task NonOwner_AllRoutes_Forbidden()
    {
        await using var host = await StartAsync();
        var goalId = await CreateGoalAsync(host, new { title = "Originale", target = 10 });
        var activityId = await CreateActivityAsync(host, goalId, new { title = "Passo" });

        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            foreach (var (method, path, body) in AllRoutes(goalId, activityId))
            {
                using var response = await host.SendAsync(host.Request(method, path, body, origin: origin));
                Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {path} as {origin}: {(int)response.StatusCode}");
            }
        }

        using var missingOrigin = await host.SendAsync(host.Request(HttpMethod.Get, Route, origin: null));
        Assert.Equal(HttpStatusCode.BadRequest, missingOrigin.StatusCode);

        var goals = await GetAsync(host, Route);
        Assert.Equal("Originale", Assert.Single(goals.EnumerateArray()).GetProperty("title").GetString());
        Assert.Equal("todo", Assert.Single((await GetAsync(host, $"{Route}/{goalId}/activities")).EnumerateArray()).GetProperty("status").GetString());
        Assert.Equal(2 * AllRoutes(goalId, activityId).Length, host.GoalAudit.Count(r => r.Action == "goal.denied" && r.Outcome == "deny"));
        Assert.Equal(0, AuditAssert.CountByAction(host.GoalAudit, "goal.delete"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Unauthenticated_AllRoutes_Unauthorized_AndNothingIsCreated(string? token)
    {
        await using var host = await StartAsync();

        foreach (var (method, path, body) in AllRoutes("gol-0123456789ab", "act-0123456789ab"))
        {
            using var request = host.Request(method, path, body, bearer: false);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await host.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        Assert.Equal(0, (await GetAsync(host, Route)).GetArrayLength());
        Assert.Empty(host.GoalAudit);
    }

    [Theory]
    [InlineData("""{"title":"","target":10}""")]
    [InlineData("""{"title":"   ","target":10}""")]
    [InlineData("""{"target":10}""")]
    [InlineData("""{"title":"x","target":0}""")]
    [InlineData("""{"title":"x"}""")]
    [InlineData("""{"title":"x","target":-1}""")]
    [InlineData("""{"title":"x","target":10,"parent_id":"gol-ffffffffffff"}""")]
    [InlineData("""{"title":"x","target":10,"status":"nonsense"}""")]
    public async Task Validation_Returns400_AndNothingIsStored(string json)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(Raw(host, HttpMethod.Post, Route, json));
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(string.IsNullOrEmpty(body.GetProperty("message").GetString()));
        Assert.Equal(0, (await GetAsync(host, Route)).GetArrayLength());
    }

    [Fact]
    public async Task Validation_Returns400_NotFound_Returns404()
    {
        await using var host = await StartAsync();
        var goalId = await CreateGoalAsync(host, new { title = "G", target = 10 });
        const string unknown = "gol-ffffffffffff";

        var notFound = new (HttpMethod Method, string Path, object? Body)[]
        {
            (HttpMethod.Get, $"{Route}/{unknown}", null),
            (HttpMethod.Patch, $"{Route}/{unknown}", new { current = 1 }),
            (HttpMethod.Delete, $"{Route}/{unknown}", null),
            (HttpMethod.Get, $"{Route}/{unknown}/activities", null),
            (HttpMethod.Post, $"{Route}/{unknown}/activities", new { title = "x" }),
            (HttpMethod.Patch, $"{Route}/activities/act-ffffffffffff", new { status = "doing" }),
            (HttpMethod.Get, $"{Route}/..%2F..%2Fetc", null),
        };
        foreach (var (method, path, body) in notFound)
        {
            using var response = await host.SendAsync(host.Request(method, path, body));
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{method} {path}: {(int)response.StatusCode}");
        }

        using var emptyTitle = await host.SendAsync(host.Request(HttpMethod.Patch, $"{Route}/{goalId}", new { title = "" }));
        using var badStatus = await host.SendAsync(host.Request(HttpMethod.Patch, $"{Route}/{goalId}", new { status = "nonsense" }));
        using var zeroTarget = await host.SendAsync(host.Request(HttpMethod.Patch, $"{Route}/{goalId}", new { target = 0 }));
        using var badFilter = await host.SendAsync(host.Request(HttpMethod.Get, Route + "?status=nonsense"));
        using var emptyActivity = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{goalId}/activities", new { title = "" }));
        Assert.All(new[] { emptyTitle, badStatus, zeroTarget, badFilter, emptyActivity }, r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
        Assert.Equal("G", (await GetAsync(host, $"{Route}/{goalId}")).GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"title":"x","target":"ten"}""")]
    [InlineData("""{"title":"x","target":10,"deadline":"not-a-date"}""")]
    [InlineData("null")]
    [InlineData("")]
    public async Task MalformedBody_Returns400_WithoutEchoingTheInput(string json)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(Raw(host, HttpMethod.Post, Route, json));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("not json", text, StringComparison.Ordinal);
        Assert.DoesNotContain("not-a-date", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", text, StringComparison.Ordinal);
        Assert.Equal(0, (await GetAsync(host, Route)).GetArrayLength());
    }

    [Fact]
    public async Task OversizeBody_Returns413()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(Raw(host, HttpMethod.Post, Route, "{\"title\":\"" + new string('a', 70 * 1024) + "\",\"target\":1}"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, (await GetAsync(host, Route)).GetArrayLength());
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/json; charset=bogus")]
    public async Task WrongContentTypeOrCharset_Returns400_WithoutEchoing_AndNothingIsCreated(string contentType)
    {
        await using var host = await StartAsync();
        const string payload = """{"title":"TITOLO-SEGRETO-7731","target":10}""";

        var request = host.Request(HttpMethod.Post, Route);
        request.Content = new StringContent(payload, Encoding.UTF8);
        request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
        using var response = await host.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();

        // A non-JSON media type is refused up front with 415; a JSON media type with a bad charset stays 400.
        Assert.Equal(contentType == "text/plain" ? HttpStatusCode.UnsupportedMediaType : HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("TITOLO-SEGRETO-7731", text, StringComparison.Ordinal);
        Assert.DoesNotContain("bogus", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", text, StringComparison.Ordinal);
        Assert.Equal(0, (await GetAsync(host, Route)).GetArrayLength());
    }

    [Fact]
    public async Task OversizeChunkedBody_WithoutContentLength_IsRefused_Never500_AndNothingIsCreated()
    {
        await using var host = await StartAsync();

        var request = host.Request(HttpMethod.Post, Route);
        request.Content = new UnknownLengthJsonContent("{\"title\":\"" + new string('a', 200 * 1024) + "\",\"target\":1}");
        request.Headers.TransferEncodingChunked = true;
        using var response = await host.SendAsync(request);

        Assert.True(response.StatusCode is HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.BadRequest, $"status {(int)response.StatusCode}");
        Assert.Equal(0, (await GetAsync(host, Route)).GetArrayLength());
    }

    [Fact]
    public async Task Activities_Dependencies_ThroughApi()
    {
        await using var host = await StartAsync();
        var goalId = await CreateGoalAsync(host, new { title = "G", target = 10 });
        var first = await CreateActivityAsync(host, goalId, new { title = "Primo", next_action = "Chiamare" });
        var second = await CreateActivityAsync(host, goalId, new { title = "Secondo", depends_on = new[] { first } });

        using var cycle = await host.SendAsync(host.Request(HttpMethod.Patch, $"{Route}/activities/{first}", new { depends_on = new[] { second } }));
        using var selfDependency = await host.SendAsync(host.Request(HttpMethod.Patch, $"{Route}/activities/{first}", new { depends_on = new[] { first } }));
        using var blockedStart = await host.SendAsync(host.Request(HttpMethod.Patch, $"{Route}/activities/{second}", new { status = "doing" }));
        Assert.Equal(HttpStatusCode.BadRequest, cycle.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, selfDependency.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, blockedStart.StatusCode);

        var next = await GetAsync(host, $"{Route}/next-actions");
        Assert.Equal(first, Assert.Single(next.EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal("Chiamare", next[0].GetProperty("next_action").GetString());

        using var done = await host.SendAsync(host.Request(HttpMethod.Patch, $"{Route}/activities/{first}", new { status = "done" }));
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Equal(second, Assert.Single((await GetAsync(host, $"{Route}/next-actions")).EnumerateArray()).GetProperty("id").GetString());

        using var pause = await host.SendAsync(host.Request(HttpMethod.Patch, $"{Route}/{goalId}", new { status = "paused" }));
        Assert.Equal(HttpStatusCode.OK, pause.StatusCode);
        Assert.Empty((await GetAsync(host, $"{Route}/next-actions")).EnumerateArray());
        Assert.Equal(2, (await GetAsync(host, $"{Route}/{goalId}/activities")).GetArrayLength());
    }

    [Fact]
    public async Task TopLevelFilter_ParentIdOmitted_ReturnsOnlyTopLevel()
    {
        await using var host = await StartAsync();
        var parent = await CreateGoalAsync(host, new { title = "Padre", target = 10 });
        var child = await CreateGoalAsync(host, new { title = "Figlio", target = 10, parent_id = parent });
        var other = await CreateGoalAsync(host, new { title = "Altro", target = 10, status = "paused" });

        var topLevel = await GetAsync(host, Route);
        var children = await GetAsync(host, $"{Route}?parent_id={parent}");
        var paused = await GetAsync(host, $"{Route}?status=paused");

        Assert.Equal(new[] { parent, other }, topLevel.EnumerateArray().Select(g => g.GetProperty("id").GetString()).ToArray());
        Assert.Equal(child, Assert.Single(children.EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal(other, Assert.Single(paused.EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal(child, Assert.Single((await GetAsync(host, $"{Route}/{parent}")).GetProperty("child_ids").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task Panel_ContainsObiettiviSectionAndNoInnerHtmlOfApiText()
    {
        await using var host = await StartAsync();

        var html = await host.AnonymousGetStringAsync("/assistant");

        Assert.Contains("<section class=\"card\" id=\"goals\">", html, StringComparison.Ordinal);
        Assert.Equal("lavori", Panel.PanelHtml.LensOf(html, "goals"));
        Assert.Contains("id=\"goalNext\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"goalList\"", html, StringComparison.Ordinal);
        Assert.Contains(",goalLoad(),", html, StringComparison.Ordinal); // goals load on connect, wherever other panels sit in the list
        Assert.DoesNotContain("GOALS_", html, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "createContextualFragment", "DOMParser", "document.write", "eval(", "new Function", "alert(", "prompt(" })
        {
            Assert.DoesNotContain(forbidden, GoalsPanel.Script, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("onclick", GoalsPanel.SectionHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/goals/next-actions", GoalsPanel.Script, StringComparison.Ordinal);
        Assert.Contains("X-Ryzhuk-Origin-Type", GoalsPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Panel_DelegateButtonAndAgentRegistry_UseTextContent_AndConfirmBeforePost()
    {
        var script = GoalsPanel.Script;

        // TASK-046b: the registry list and the delegate button are built with the same createElement/textContent helpers as the rest.
        Assert.Contains("Registro agenti", script, StringComparison.Ordinal);
        Assert.Contains("/agent-messages?project=\"+encodeURIComponent(", script, StringComparison.Ordinal);
        Assert.Contains("&limit=50", script, StringComparison.Ordinal);
        Assert.Contains("goalBtn(\"Delega\"", script, StringComparison.Ordinal);
        Assert.Contains("a.status===\"todo\"||a.status===\"blocked\"", script, StringComparison.Ordinal);
        Assert.Contains("\"/delegate\"", script, StringComparison.Ordinal);
        var confirm = script.IndexOf("confirm(\"Delegare questa attività a un esecutore? Può avere un costo.\")", StringComparison.Ordinal);
        var post = script.IndexOf("goalCall(\"POST\",", script.IndexOf("function goalDelegate", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.True(confirm > 0 && post > confirm, "the confirmation must come before the POST");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(script, @"\bconfirm\(")); // one dialog, only for the delegation
        foreach (var field in new[] { "m.summary", "m.sender", "m.recipient", "m.certainty", "m.kind", "m.created_at" })
        {
            Assert.Contains(field, script, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("innerHTML", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Audit_NoFreeText_ThroughApi()
    {
        await using var host = await StartAsync();
        var goalId = await CreateGoalAsync(host, new { title = "G", target = 10, criteria = new[] { "CRITERIO-SEGRETO-7731" } });
        var activityId = await CreateActivityAsync(host, goalId, new { title = "A", next_action = "AZIONE-SEGRETA-9942" });
        using var patched = await host.SendAsync(host.Request(HttpMethod.Patch, $"{Route}/activities/{activityId}", new { next_action = "AZIONE-SEGRETA-5518", status = "doing" }));
        using var goalPatched = await host.SendAsync(host.Request(HttpMethod.Patch, $"{Route}/{goalId}", new { criteria = new[] { "CRITERIO-SEGRETO-0042" } }));
        using var denied = await host.SendAsync(Raw(host, HttpMethod.Post, Route, """{"title":"x","target":10,"criteria":["CRITERIO-SEGRETO-8800"]}""", origin: "untrusted_content"));
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal(HttpStatusCode.OK, goalPatched.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var records = host.GoalAudit;
        Assert.True(AuditAssert.CountByAction(records, "goal.") >= 5);
        var serialized = JsonSerializer.Serialize(records);
        Assert.DoesNotContain("CRITERIO-SEGRETO", serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("AZIONE-SEGRETA", serialized, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ helpers

    private static (HttpMethod Method, string Path, object? Body)[] AllRoutes(string goalId, string activityId) =>
    [
        (HttpMethod.Get, Route, null),
        (HttpMethod.Post, Route, new { title = "Intruso", target = 1 }),
        (HttpMethod.Get, $"{Route}/{goalId}", null),
        (HttpMethod.Patch, $"{Route}/{goalId}", new { title = "Manomesso" }),
        (HttpMethod.Delete, $"{Route}/{goalId}", null),
        (HttpMethod.Get, $"{Route}/{goalId}/activities", null),
        (HttpMethod.Post, $"{Route}/{goalId}/activities", new { title = "Intruso" }),
        (HttpMethod.Patch, $"{Route}/activities/{activityId}", new { status = "done" }),
        (HttpMethod.Get, $"{Route}/next-actions", null),
    ];

    private static async Task<string> CreateGoalAsync(GoalsHost host, object body)
    {
        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, body));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    }

    private static async Task<string> CreateActivityAsync(GoalsHost host, string goalId, object body)
    {
        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{goalId}/activities", body));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    }

    private static async Task<JsonElement> GetAsync(GoalsHost host, string path)
    {
        using var response = await host.SendAsync(host.Request(HttpMethod.Get, path));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static HttpRequestMessage Raw(GoalsHost host, HttpMethod method, string path, string json, string? origin = "owner_command")
    {
        var request = host.Request(method, path, origin: origin);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task<GoalsHost> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new GoalsHost(app, new Uri(address), token);
    }

    /// <summary>A JSON body that reports no length, so HttpClient sends it chunked without a Content-Length.</summary>
    private sealed class UnknownLengthJsonContent : HttpContent
    {
        private readonly byte[] _bytes;

        public UnknownLengthJsonContent(string json)
        {
            _bytes = Encoding.UTF8.GetBytes(json);
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            for (var offset = 0; offset < _bytes.Length; offset += 8192)
            {
                await stream.WriteAsync(_bytes.AsMemory(offset, Math.Min(8192, _bytes.Length - offset)));
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class GoalsHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        public GoalsHost(WebApplication app, Uri baseAddress, string token)
        {
            _app = app;
            Token = token;
            _client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public string Token { get; }

        public IReadOnlyList<AuditRecord> GoalAudit =>
            _app.Services.GetRequiredService<AuditLedger>().ReadAll().Where(r => r.Action.StartsWith("goal.", StringComparison.Ordinal)).ToList();

        public HttpRequestMessage Request(HttpMethod method, string path, object? json = null, string? origin = "owner_command", bool bearer = true)
        {
            var request = new HttpRequestMessage(method, path);
            if (bearer)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            }

            if (origin is not null)
            {
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            }

            if (json is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(json), Encoding.UTF8, "application/json");
            }

            return request;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            using (request)
            {
                return await _client.SendAsync(request, cts.Token);
            }
        }

        public Task<string> AnonymousGetStringAsync(string path) => _client.GetStringAsync(path);

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
