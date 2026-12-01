using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;
using static Ryzhuk.Assistant.Tests.Autonomy.MissionLimitsTestSupport;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>
/// TASK-044b2 on the shipped configuration: a real Kestrel host with the real DI container, real options, real clock and the real
/// queue worker (only the temp data root, the ephemeral port and the in-process model fake differ from production). The owner-only
/// routes <c>GET|PUT /autonomy/limits</c> and <c>PUT /missions/{id}/limits</c>, their audit, the history and the whole flow
/// caps -> mission -> limit hit -> raise -> resume.
/// </summary>
[Trait("Category", "Slow")]
public sealed class MissionLimitsApiTests : IAsyncLifetime
{
    private const string Marker = "SECRET-MARKER-123";
    private const string CapsRoute = "/v1/assistant/autonomy/limits";
    private const string HistoryRoute = "/v1/assistant/autonomy/history";
    private const string ShippedCapsBody = """{"max_budget_eur":100,"max_duration_hours":24,"max_steps":200,"max_review_cycles":3}""";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-mission-limits-api2-" + Guid.NewGuid().ToString("n"));
    private WebApplication _app = null!;
    private FakeRyzhukOsAdapterServer _model = null!;
    private HttpClient _client = null!;
    private string _token = "";

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dataRoot);
        const string peerToken = "test-peer-token-mission-limits-api";
        TestPeerToken.Write(Path.Combine(_dataRoot, "ryzhuk_os_peer.token"), peerToken);
        _model = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        _app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services => services.Replace(ServiceDescriptor.Singleton(sp => new RyzhukOsAdapterClient(
                sp.GetRequiredService<RyzhukOsPeerTokenStore>(),
                sp.GetRequiredService<RyzhukOsReachabilityTracker>(),
                new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan },
                baseUrl: _model.BaseUrl))));
        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        _token = _app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        _client = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(60) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        _model.Dispose();
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private T Service<T>() where T : notnull => _app.Services.GetRequiredService<T>();

    private int Count(string actionPrefix) => AuditAssert.CountByAction(Service<AuditLedger>().ReadAll(), actionPrefix);

    private HttpRequestMessage Request(HttpMethod method, string path, HttpContent? content = null, string? origin = "owner_command", bool bearer = true, string? token = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        if (bearer)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? _token);
        }

        if (origin is not null)
        {
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        }

        return request;
    }

    private static StringContent Json(string body, string mediaType = "application/json") => new(body, Encoding.UTF8, mediaType);

    private async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpMethod method, string path, string? body = null, string? origin = "owner_command", bool bearer = true, string? token = null)
    {
        using var request = Request(method, path, body is null ? null : Json(body), origin, bearer, token);
        using var response = await _client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private async Task<JsonElement> GetCapsAsync()
    {
        var (status, body) = await SendAsync(HttpMethod.Get, CapsRoute);
        Assert.Equal(HttpStatusCode.OK, status);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private async Task SetShippedCapsAsync()
    {
        var (status, body) = await SendAsync(HttpMethod.Put, CapsRoute, ShippedCapsBody);
        Assert.True(status == HttpStatusCode.OK, body);
    }

    private MissionRecord Seed(string suffix = "0123456789ab", Func<MissionRecord, MissionRecord>? edit = null)
    {
        var record = NewRecord(Iso(DateTimeOffset.UtcNow), "mission-" + suffix) with { BudgetCapEur = 10m };
        record = edit?.Invoke(record) ?? record;
        Service<MissionStore>().Save(record);
        return record;
    }

    // MissionRecord equality compares its list members by reference: compare the limit columns, status and timestamp.
    private void AssertUnchanged(MissionRecord before)
    {
        var after = Service<MissionStore>().Get(before.Id)!;
        Assert.Equal(
            (before.BudgetCapEur, before.DeadlineUtc, before.MaxSteps, before.MaxReviewCycles, before.Status, before.PauseReason, before.UpdatedAt),
            (after.BudgetCapEur, after.DeadlineUtc, after.MaxSteps, after.MaxReviewCycles, after.Status, after.PauseReason, after.UpdatedAt));
    }

    private static string MissionRoute(string id) => $"/v1/assistant/missions/{id}/limits";

    private static string Code(string body) => JsonDocument.Parse(body).RootElement.GetProperty("error").GetString()!;

    private async Task<T> WaitForAsync<T>(Func<T> read, Func<T, bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        var value = read();
        while (!done(value) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
            value = read();
        }

        Assert.True(done(value), "condition not reached in 30 s");
        return value;
    }

    // ---- 1. owner only, before the body ----

    [Fact]
    public async Task RequiresOwnerBeforeBody()
    {
        Seed();
        var routes = new[] { (HttpMethod.Put, CapsRoute), (HttpMethod.Put, MissionRoute("mission-0123456789ab")), (HttpMethod.Get, CapsRoute) };
        var denied = 0;
        foreach (var (method, path) in routes)
        {
            // No token and a wrong token: 401 from the bearer middleware, whatever the body.
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(method, path, "{not json", bearer: false)).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(method, path, ShippedCapsBody, token: "wrong-token")).Status);

            foreach (var origin in new[] { "untrusted_content", "self_initiative" })
            {
                // An unparsable body, and an oversize chunked one: neither is read, the origin check answers first.
                var (status, body) = await SendAsync(method, path, method == HttpMethod.Put ? "{not json" : null, origin);
                Assert.Equal(HttpStatusCode.Forbidden, status);
                Assert.Equal("forbidden", Code(body));
                denied++;

                if (method == HttpMethod.Put)
                {
                    using var chunked = Request(method, path, new ChunkedContent(64 * 1024), origin);
                    using var response = await _client.SendAsync(chunked);
                    Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
                    denied++;
                }
            }

            Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(method, path, method == HttpMethod.Put ? ShippedCapsBody : null, origin: null)).Status);
        }

        Assert.Equal(denied, Count("autonomy.denied"));
        Assert.Equal(0, Count("autonomy.limits_change"));
        Assert.False(Service<MissionLimitsStore>().TryRead(out _)); // no denied call wrote anything
    }

    // ---- 2. setting the caps enables level 4 ----

    [Fact]
    public async Task SettingCapsEnablesLevel4()
    {
        var before = await GetCapsAsync();
        Assert.False(before.GetProperty("available").GetBoolean());
        Assert.Equal(JsonValueKind.Null, before.GetProperty("caps").ValueKind);
        var createBody = """{"goal":"g","branch":"b","repository_id":"not-allowlisted","budget_cap_eur":5}""";
        var (blockedStatus, blocked) = await SendAsync(HttpMethod.Post, "/v1/assistant/missions", createBody);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blockedStatus);
        Assert.Contains("level4_limits_unavailable", blocked, StringComparison.Ordinal);

        var (putStatus, putBody) = await SendAsync(HttpMethod.Put, CapsRoute, ShippedCapsBody);

        Assert.Equal(HttpStatusCode.OK, putStatus);
        Assert.Equal(["available", "caps"], JsonDocument.Parse(putBody).RootElement.EnumerateObject().Select(p => p.Name));
        var after = await GetCapsAsync();
        Assert.True(after.GetProperty("available").GetBoolean());
        var caps = after.GetProperty("caps");
        Assert.Equal(100m, caps.GetProperty("max_budget_eur").GetDecimal());
        Assert.Equal(24, caps.GetProperty("max_duration_hours").GetInt32());
        Assert.Equal(200, caps.GetProperty("max_steps").GetInt32());
        Assert.Equal(3, caps.GetProperty("max_review_cycles").GetInt32());
        // The limits gate now lets the request through: it fails later, on the repository allowlist, not on level 4.
        var (passedStatus, passed) = await SendAsync(HttpMethod.Post, "/v1/assistant/missions", createBody);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, passedStatus);
        Assert.DoesNotContain("level4_limits_unavailable", passed, StringComparison.Ordinal);
        Assert.Contains("repository_id", passed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetCapsNeverReturnsPathsOrExceptionText_EvenWithACorruptFile()
    {
        await SetShippedCapsAsync();
        File.WriteAllText(Service<AssistantDataPaths>().MissionLimitsPath, "{ corrupt " + Marker);

        var (status, body) = await SendAsync(HttpMethod.Get, CapsRoute);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(JsonDocument.Parse(body).RootElement.GetProperty("available").GetBoolean());
        Assert.DoesNotContain(Marker, body, StringComparison.Ordinal);
        Assert.DoesNotContain(_dataRoot, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("mission-limits", body, StringComparison.Ordinal);
    }

    // ---- 3. invalid caps ----

    public static TheoryData<string, string> InvalidCapsBodies => new()
    {
        { """{"max_budget_eur":0,"max_duration_hours":24,"max_steps":200,"max_review_cycles":3}""", "caps_invalid" },
        { """{"max_budget_eur":-5,"max_duration_hours":24,"max_steps":200,"max_review_cycles":3}""", "caps_invalid" },
        { """{"max_budget_eur":100,"max_duration_hours":0,"max_steps":200,"max_review_cycles":3}""", "caps_invalid" },
        { """{"max_budget_eur":100,"max_duration_hours":24,"max_steps":-1,"max_review_cycles":3}""", "caps_invalid" },
        { """{"max_budget_eur":100,"max_duration_hours":24,"max_steps":200,"max_review_cycles":0}""", "caps_invalid" },
        { """{"max_duration_hours":24,"max_steps":200,"max_review_cycles":3}""", "caps_invalid" },
        { """{"max_budget_eur":100,"max_duration_hours":24,"max_steps":200}""", "caps_invalid" },
        { """{"max_budget_eur":null,"max_duration_hours":24,"max_steps":200,"max_review_cycles":3}""", "caps_invalid" },
        { """{}""", "caps_invalid" },
        { """{"max_budget_eur":1000000.01,"max_duration_hours":24,"max_steps":200,"max_review_cycles":3}""", "caps_out_of_range" },
        { """{"max_budget_eur":100,"max_duration_hours":8761,"max_steps":200,"max_review_cycles":3}""", "caps_out_of_range" },
        { """{"max_budget_eur":100,"max_duration_hours":24,"max_steps":100001,"max_review_cycles":3}""", "caps_out_of_range" },
        { """{"max_budget_eur":100,"max_duration_hours":24,"max_steps":200,"max_review_cycles":100001}""", "caps_out_of_range" },
        { """{"max_budget_eur":100,"max_duration_hours":24,"max_steps":2147483647,"max_review_cycles":3}""", "caps_out_of_range" },
        { """{"max_budget_eur":"abc","max_duration_hours":24,"max_steps":200,"max_review_cycles":3}""", "invalid_body" },
        { """{"max_budget_eur":"100","max_duration_hours":24,"max_steps":200,"max_review_cycles":3}""", "invalid_body" },
        { """{"max_budget_eur":100,"max_duration_hours":24.5,"max_steps":200,"max_review_cycles":3}""", "invalid_body" },
        { """{"max_budget_eur":100,"max_duration_hours":24,"max_steps":99999999999999999999,"max_review_cycles":3}""", "invalid_body" },
        { """{"max_budget_eur":1e400,"max_duration_hours":24,"max_steps":200,"max_review_cycles":3}""", "invalid_body" },
        { """{"max_budget_eur":true,"max_duration_hours":24,"max_steps":200,"max_review_cycles":3}""", "invalid_body" },
        { "[]", "invalid_body" },
        { "null", "invalid_body" },
        { "42", "invalid_body" },
        { "not json", "invalid_body" },
        { "", "invalid_body" },
        { "{\"max_budget_eur\":100,\"max_duration_hours\":24,\"max_steps\":200,\"max_review_cycles\":3", "invalid_body" },
        { "{\"max_budget_eur\":100,\"max_duration_hours\":24,\"max_steps\":200,\"max_review_cycles\":3,\"x\":\"\u0000\"", "invalid_body" },
    };

    [Theory]
    [MemberData(nameof(InvalidCapsBodies))]
    public async Task InvalidCapsAreRejected(string body, string expectedCode)
    {
        await SetShippedCapsAsync();
        var changesBefore = Count("autonomy.limits_change");

        var (status, text) = await SendAsync(HttpMethod.Put, CapsRoute, body);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(expectedCode, Code(text));
        await AssertCapsUnchangedAsync(changesBefore);
    }

    [Fact]
    public async Task InvalidCapsAreRejected_WrongContentType_Oversize_AndChunked()
    {
        await SetShippedCapsAsync();
        var changesBefore = Count("autonomy.limits_change");

        // Wrong or odd content types: 400, never 500 (a charset the framework does not know included).
        foreach (var mediaType in new[] { "text/plain", "application/xml", "application/json; charset=bogus" })
        {
            using var request = Request(HttpMethod.Put, CapsRoute, new StringContent(ShippedCapsBody, Encoding.UTF8));
            request.Content!.Headers.Remove("Content-Type");
            request.Content.Headers.TryAddWithoutValidation("Content-Type", mediaType);
            using var response = await _client.SendAsync(request);
            // A non-JSON media type is refused up front with 415; a JSON media type with a bad charset stays 400.
            var nonJson = !mediaType.StartsWith("application/json", StringComparison.Ordinal);
            Assert.Equal(nonJson ? HttpStatusCode.UnsupportedMediaType : HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(nonJson ? "unsupported_media_type" : "invalid_body", Code(await response.Content.ReadAsStringAsync()));
        }

        // No Content-Type at all.
        using (var noType = Request(HttpMethod.Put, CapsRoute, new ByteArrayContent(Encoding.UTF8.GetBytes(ShippedCapsBody))))
        {
            using var response = await _client.SendAsync(noType);
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        }

        // Oversize with a Content-Length, and oversize chunked (no Content-Length): 413 with a closed code.
        // The body is only just over the 8 KiB cap and goes out in one write: the server answers 413 and closes as soon as the cap is
        // crossed, and a client still writing then gets a connection reset instead of the response (a flaky transport error, not a
        // behaviour under test). Once the whole body is on the wire before the answer, the 413 is always readable.
        var padded = ShippedCapsBody[..^1] + ",\"pad\":\"" + new string('a', 12 * 1024) + "\"}";
        var (sizeStatus, sizeBody) = await SendAsync(HttpMethod.Put, CapsRoute, padded);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, sizeStatus);
        Assert.Equal("payload_too_large", Code(sizeBody));
        using (var chunked = Request(HttpMethod.Put, CapsRoute, new ChunkedContent(12 * 1024)))
        {
            using var response = await _client.SendAsync(chunked);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            Assert.Equal("payload_too_large", Code(await response.Content.ReadAsStringAsync()));
        }

        await AssertCapsUnchangedAsync(changesBefore);
    }

    [Fact]
    public async Task OddCharset_BomAndCrlfAreHandled_NeverA500()
    {
        // A UTF-8 BOM and CRLF around a valid body, then UTF-16 and a NUL byte: each is either accepted or a 4xx, never a 5xx.
        var bom = new ByteArrayContent([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("\r\n" + ShippedCapsBody + "\r\n")]);
        bom.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using (var request = Request(HttpMethod.Put, CapsRoute, bom))
        {
            using var response = await _client.SendAsync(request);
            Assert.True((int)response.StatusCode < 500, $"BOM body: {(int)response.StatusCode}");
        }

        foreach (var bytes in new[] { Encoding.Unicode.GetBytes(ShippedCapsBody), [.. Encoding.UTF8.GetBytes(ShippedCapsBody), 0], [0xFF, 0xFE, 0x00] })
        {
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var request = Request(HttpMethod.Put, CapsRoute, content);
            using var response = await _client.SendAsync(request);
            Assert.True((int)response.StatusCode < 500, $"odd body: {(int)response.StatusCode}");
        }
    }

    private async Task AssertCapsUnchangedAsync(int changesBefore)
    {
        var caps = (await GetCapsAsync()).GetProperty("caps");
        Assert.Equal(100m, caps.GetProperty("max_budget_eur").GetDecimal());
        Assert.Equal(200, caps.GetProperty("max_steps").GetInt32());
        Assert.Equal(changesBefore, Count("autonomy.limits_change"));
    }

    // ---- 4. per-mission limits ----

    [Fact]
    public async Task MissionLimitsValidation()
    {
        var mission = Seed();
        var route = MissionRoute(mission.Id);

        // Level 4 denied: no caps yet.
        var (unavailableStatus, unavailable) = await SendAsync(HttpMethod.Put, route, """{"budget_cap_eur":5}""");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unavailableStatus);
        Assert.Equal("level4_limits_unavailable", Code(unavailable));

        await SetShippedCapsAsync();
        foreach (var body in new[] { """{"budget_cap_eur":100.01}""", """{"max_steps":201}""", """{"max_review_cycles":4}""", """{"deadline_utc":"2999-01-01T00:00:00Z"}""" })
        {
            var (status, text) = await SendAsync(HttpMethod.Put, route, body);
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal("mission_limit_exceeds_cap", Code(text));
        }

        foreach (var body in new[] { "{}", """{"budget_cap_eur":0}""", """{"max_steps":-1}""", """{"max_review_cycles":0}""", """{"deadline_utc":"2001-01-01T00:00:00Z"}""" })
        {
            var (status, text) = await SendAsync(HttpMethod.Put, route, body);
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal("mission_limit_invalid", Code(text));
        }

        foreach (var body in new[] { """{"budget_cap_eur":"x"}""", """{"max_steps":1.5}""", """{"deadline_utc":"not-a-date"}""", "[]", "null", "not json", """{"max_steps":99999999999999999999}""", "" })
        {
            var (status, text) = await SendAsync(HttpMethod.Put, route, body);
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal("invalid_body", Code(text));
        }

        AssertUnchanged(mission);
        Assert.Equal(0, Count("autonomy.limits_change") - 1); // only the caps change of SetShippedCapsAsync

        // Equal to the cap: accepted.
        var deadline = DateTimeOffset.UtcNow.AddHours(23).ToString("O");
        var (okStatus, _) = await SendAsync(HttpMethod.Put, route, $$"""{"budget_cap_eur":100,"max_steps":200,"max_review_cycles":3,"deadline_utc":"{{deadline}}"}""");
        Assert.Equal(HttpStatusCode.OK, okStatus);
        var stored = Service<MissionStore>().Get(mission.Id)!;
        Assert.Equal((100m, 200, 3), (stored.BudgetCapEur, stored.MaxSteps, stored.MaxReviewCycles));

        // Unknown mission, hostile ids and terminal missions.
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Put, MissionRoute("mission-ffffffffffff"), """{"budget_cap_eur":5}""")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Put, MissionRoute(Marker), """{"budget_cap_eur":5}""")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Put, MissionRoute("..%2f..%2fetc"), """{"budget_cap_eur":5}""")).Status);
        foreach (var status in new[] { MissionStatus.Completed, MissionStatus.Failed, MissionStatus.Cancelled })
        {
            var terminal = Seed("00000000000" + (int)status, m => m with { Status = status });
            var (code, text) = await SendAsync(HttpMethod.Put, MissionRoute(terminal.Id), """{"budget_cap_eur":5}""");
            Assert.Equal(HttpStatusCode.Conflict, code);
            Assert.Equal("mission_terminal", Code(text));
            AssertUnchanged(terminal);
        }
    }

    [Fact]
    public async Task LoweringTheGlobalCapBelowAMissionValue_DoesNotBreakAnything()
    {
        await SetShippedCapsAsync();
        var mission = Seed(edit: m => m with { BudgetCapEur = 80m, SpentEur = 30m, MaxSteps = 150 });

        var (lowered, _) = await SendAsync(HttpMethod.Put, CapsRoute, """{"max_budget_eur":25,"max_duration_hours":4,"max_steps":40,"max_review_cycles":1}""");

        Assert.Equal(HttpStatusCode.OK, lowered);
        Assert.Equal(80m, Service<MissionStore>().Get(mission.Id)!.BudgetCapEur); // the row is untouched
        // The engine runs the mission against the clamped value: 30 EUR spent >= the 25 EUR cap, so the budget limit is hit.
        await Service<IMissionQueue>().EnqueueAsync(mission.Id, CancellationToken.None);
        var paused = await WaitForAsync(() => Service<MissionStore>().Get(mission.Id)!, m => m.Status == MissionStatus.Paused);
        Assert.Equal("limit_budget", paused.PauseReason);
        // And the owner cannot put the mission back above the lowered cap.
        var (status, body) = await SendAsync(HttpMethod.Put, MissionRoute(mission.Id), """{"budget_cap_eur":80}""");
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("mission_limit_exceeds_cap", Code(body));
    }

    // ---- 5. raising does not resume ----

    [Fact]
    public async Task RaiseDoesNotAutoResume()
    {
        await SetShippedCapsAsync();
        var mission = Seed(edit: m => m with { Status = MissionStatus.Paused, PauseReason = "limit_budget", SpentEur = 10m });

        var (raised, _) = await SendAsync(HttpMethod.Put, MissionRoute(mission.Id), """{"budget_cap_eur":20}""");

        Assert.Equal(HttpStatusCode.OK, raised);
        // One full worker lap after the raise: the queue is FIFO and the shipped worker takes one item at a time (concurrency 1), so once a sentinel
        // enqueued AFTER the raise has been run to its limit pause, any item the raise wrongly queued has been taken and run before it.
        var sentinel = Seed("0123456789ff", m => m with { Status = MissionStatus.Running, SpentEur = 10m });
        await Service<IMissionQueue>().EnqueueAsync(sentinel.Id, CancellationToken.None);
        var lapped = await WaitForAsync(() => Service<MissionStore>().Get(sentinel.Id)!, m => m.Status == MissionStatus.Paused);
        Assert.True(lapped.Status == MissionStatus.Paused, $"the worker lap did not finish: sentinel is {lapped.Status}");
        var stored = Service<MissionStore>().Get(mission.Id)!;
        Assert.Equal(MissionStatus.Paused, stored.Status);
        Assert.Equal("limit_budget", stored.PauseReason);
        Assert.Equal(20m, stored.BudgetCapEur);
        Assert.Equal(0, _model.ChatCallCount);
    }

    [Fact]
    public async Task ResumeWithoutRaisingStaysLimited_ResumeAfterRaisingProceeds()
    {
        await SetShippedCapsAsync();
        var mission = Seed(edit: m => m with { Status = MissionStatus.Paused, PauseReason = "limit_budget", SpentEur = 10m });
        string HitCount() => Service<AuditLedger>().ReadAll().Count(r => r.Action == "mission.limit_hit" && r.Detail.Contains(mission.Id, StringComparison.Ordinal)).ToString();

        // Resume without raising: the engine hits the same limit again before any step.
        var (resumed, _) = await SendAsync(HttpMethod.Post, $"/v1/assistant/missions/{mission.Id}/resume");
        Assert.Equal(HttpStatusCode.OK, resumed);
        await WaitForAsync(HitCount, count => count == "1");
        var stillLimited = await WaitForAsync(() => Service<MissionStore>().Get(mission.Id)!, m => m.Status == MissionStatus.Paused);
        Assert.Equal("limit_budget", stillLimited.PauseReason);
        Assert.Equal(0, _model.ChatCallCount);

        // Raise within the cap, then resume: now the engine goes on (the model is called) and no second hit is recorded.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, MissionRoute(mission.Id), """{"budget_cap_eur":20}""")).Status);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, $"/v1/assistant/missions/{mission.Id}/resume")).Status);
        await WaitForAsync(() => Service<MissionStore>().Get(mission.Id)!, m => m.Status != MissionStatus.Paused || m.PauseReason != "limit_budget");
        Assert.Equal("1", HitCount());
    }

    // ---- 6. audit: one line per change, no free text, no secrets ----

    [Fact]
    public async Task LimitsChangeAudit_NoFreeTextOrSecrets()
    {
        var mission = Seed();
        var ledger = Service<AuditLedger>();

        // Hostile extra properties in both bodies: they must go nowhere.
        var hostileCaps = ShippedCapsBody[..^1] + $",\"reason\":\"{Marker}\",\"detail\":\"{Marker}\",\"token\":\"{_token}\"}}";
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, CapsRoute, hostileCaps)).Status);
        Assert.Equal(1, Count("autonomy.limits_change"));
        var hostileMission = $$"""{"budget_cap_eur":50,"reason":"{{Marker}}","note":"{{_token}}"}""";
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, MissionRoute(mission.Id), hostileMission)).Status);
        Assert.Equal(2, Count("autonomy.limits_change"));

        // A refused change writes autonomy.denied and no limits_change; a hostile mission id is never echoed.
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Put, MissionRoute(Marker), hostileMission, "untrusted_content")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Put, CapsRoute, hostileCaps, "self_initiative")).Status);
        var (notFoundStatus, notFound) = await SendAsync(HttpMethod.Put, MissionRoute(Marker), hostileMission);
        Assert.Equal(HttpStatusCode.NotFound, notFoundStatus);
        Assert.DoesNotContain(Marker, notFound, StringComparison.Ordinal);
        Assert.Equal(2, Count("autonomy.limits_change"));
        Assert.Equal(2, Count("autonomy.denied"));

        var lines = ledger.ReadAll().Where(r => r.Action.StartsWith("autonomy.limits_change", StringComparison.Ordinal)).ToList();
        Assert.StartsWith("kind=caps old=none new=budget:", lines[0].Detail, StringComparison.Ordinal);
        Assert.StartsWith($"kind=mission id={mission.Id} old=budget:", lines[1].Detail, StringComparison.Ordinal);
        Assert.Equal(2, lines.Count);
        var everything = TestDirectories.ReadSharedText(Service<AssistantDataPaths>().AuditLogPath) + await HistoryBodyAsync() + JsonSerializer.Serialize(ledger.ReadAll());
        Assert.DoesNotContain(Marker, everything, StringComparison.Ordinal);
        Assert.DoesNotContain(_token, everything, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheLedgerCannotBeWritten_TheChangeIsRolledBackAndAnswersA503()
    {
        await _app.StopAsync(); // the shared host above is not used: this one swaps the ledger
        await _app.DisposeAsync();
        _app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<AuditLedger>(sp => new RefusingLimitsLedger(sp.GetRequiredService<AssistantDataPaths>()))));
        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        _client.Dispose();
        _client = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(60) };
        _token = _app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();

        var (status, body) = await SendAsync(HttpMethod.Put, CapsRoute, ShippedCapsBody);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("audit_unavailable", Code(body));
        Assert.False((await GetCapsAsync()).GetProperty("available").GetBoolean()); // fail closed: level 4 stays denied
    }

    // ---- 8. history over HTTP ----

    private async Task<string> HistoryBodyAsync()
    {
        var (status, body) = await SendAsync(HttpMethod.Get, HistoryRoute + "?limit=100");
        Assert.Equal(HttpStatusCode.OK, status);
        return body;
    }

    // ---- 11. the whole flow on the shipped options ----

    [Fact]
    public async Task FullFlow_CapsMissionHitsBudget_HistoryShowsIt_OwnerRaises_Resume()
    {
        // Caps -> the limits gate of mission creation opens (the request then fails on the repository allowlist only).
        await SetShippedCapsAsync();
        var (createStatus, create) = await SendAsync(HttpMethod.Post, "/v1/assistant/missions", """{"goal":"g","branch":"b","repository_id":"not-allowlisted","budget_cap_eur":5}""");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, createStatus);
        Assert.DoesNotContain("level4_limits_unavailable", create, StringComparison.Ordinal);

        // A mission that has spent its whole budget is picked up by the real queue worker and paused by the engine.
        var mission = Seed(edit: m => m with { SpentEur = 10m });
        await Service<IMissionQueue>().EnqueueAsync(mission.Id, CancellationToken.None);
        var paused = await WaitForAsync(() => Service<MissionStore>().Get(mission.Id)!, m => m.Status == MissionStatus.Paused);
        Assert.Equal("limit_budget", paused.PauseReason);

        // The history lists both the caps change and the limit hit, as closed-set entries.
        var history = JsonDocument.Parse(await HistoryBodyAsync()).RootElement;
        var events = history.GetProperty("limits").EnumerateArray().ToList();
        Assert.Equal(
            [("limit_hit", "mission", mission.Id, "budget"), ("limits_change", "caps", null, null)],
            events.Select(e => (e.GetProperty("kind").GetString()!, e.GetProperty("scope").GetString()!, e.TryGetProperty("mission_id", out var id) ? id.GetString() : null, e.TryGetProperty("limit_kind", out var kind) ? kind.GetString() : null)));

        // The owner raises the mission limit within the cap: audited, shown in the history, and the mission stays paused.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, MissionRoute(mission.Id), """{"budget_cap_eur":20}""")).Status);
        Assert.Equal(MissionStatus.Paused, Service<MissionStore>().Get(mission.Id)!.Status);
        Assert.Contains($"\"mission_id\":\"{mission.Id}\"", await HistoryBodyAsync(), StringComparison.Ordinal);

        // Resume: the engine gets past the limit gate (no second limit hit).
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, $"/v1/assistant/missions/{mission.Id}/resume")).Status);
        await WaitForAsync(() => Service<MissionStore>().Get(mission.Id)!, m => m.Status != MissionStatus.Paused || m.PauseReason != "limit_budget");
        Assert.Equal(1, Service<AuditLedger>().ReadAll().Count(r => r.Action == "mission.limit_hit" && r.Detail.Contains(mission.Id, StringComparison.Ordinal)));
    }

    // ---- 10. the dashboard ----

    [Fact]
    public async Task Dashboard_HasTheLimitsBlock_WithNoUnreplacedPlaceholder()
    {
        using var response = await _client.GetAsync("/assistant");
        var page = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("id=\"permLimits\"", page, StringComparison.Ordinal);
        Assert.Contains("Limiti livello 4", page, StringComparison.Ordinal);
        Assert.Contains("non impostati: livello 4 negato", page, StringComparison.Ordinal);
        Assert.DoesNotContain("PERMESSI_", page, StringComparison.Ordinal);
        // The limits script (from its marker to its last statement) renders with textContent only, never markup.
        var start = page.IndexOf("// Limiti livello 4", StringComparison.Ordinal);
        var end = page.IndexOf("addEventListener(\"click\",permSaveCaps);", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        var script = page[start..end];
        Assert.DoesNotContain("innerHTML", script, StringComparison.Ordinal);
        Assert.DoesNotContain("insertAdjacentHTML", script, StringComparison.Ordinal);
        Assert.DoesNotContain("document.write", script, StringComparison.Ordinal);
        Assert.Contains("textContent", script, StringComparison.Ordinal);
    }

    private sealed class ChunkedContent : HttpContent
    {
        private readonly int _bytes;

        public ChunkedContent(int bytes)
        {
            _bytes = bytes;
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            // One write (one chunk): the whole body is on the wire before the server can answer, so its early 413 + close cannot
            // reset a client that is still sending.
            var chunk = new byte[_bytes];
            Array.Fill(chunk, (byte)' ');
            await stream.WriteAsync(chunk);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = -1;
            return false; // no Content-Length: the request goes out chunked
        }
    }

    private sealed class RefusingLimitsLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            action == "autonomy.limits_change" ? throw new IOException("disk full") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }
}
