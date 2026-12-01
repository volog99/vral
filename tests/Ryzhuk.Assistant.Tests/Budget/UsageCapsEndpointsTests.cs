using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Tests.Budget;

/// <summary>OBS1b: <c>GET /budget/usage</c> and <c>PUT /budget/usage-caps</c> on an in-process Kestrel host (ephemeral port, temp data root).</summary>
[Trait("Category", "Slow")]
public sealed class UsageCapsEndpointsTests : IDisposable
{
    private const string Caps = "/v1/assistant/budget/usage-caps";
    private const string Usage = "/v1/assistant/budget/usage";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-usagecaps-" + Guid.NewGuid().ToString("n"));

    public UsageCapsEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private async Task<(WebApplication App, Uri Address)> StartAsync(TimeProvider? clock = null)
    {
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: clock is null ? null : services => services.AddSingleton(clock));
        await app.StartAsync();
        return (app, new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()));
    }

    private static HttpClient Client(WebApplication app, Uri address, string? token, string? origin = "owner_command")
    {
        var client = new HttpClient { BaseAddress = address };
        if (token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (origin is not null)
        {
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        }

        return client;
    }

    /// <summary>Fixed clock whose local zone is UTC, so local "now" is the same on every machine.</summary>
    private sealed class FixedLocalClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    [Fact]
    public async Task Without_a_token_or_with_a_wrong_one_both_routes_answer_401()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var anonymous = Client(app, address, null);
        using var wrong = Client(app, address, "wrong-token");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Usage)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrong.PutAsync(Caps, Json("{\"mission_eur\":1,\"mission_tokens\":1,\"day_tokens\":1}"))).StatusCode);
    }

    [Fact]
    public async Task A_non_owner_origin_cannot_set_the_caps_and_nothing_changes()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken(), origin: "self_initiative");

        var response = await client.PutAsync(Caps, Json("{\"mission_eur\":5,\"mission_tokens\":100,\"day_tokens\":1000}"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(new UsageCaps(null, null, null), app.Services.GetRequiredService<UsageGuard>().GetCaps());
    }

    [Theory]
    [InlineData("{\"mission_eur\":1}")] // a missing key must not silently lift a cap
    [InlineData("{\"mission_eur\":-1,\"mission_tokens\":1,\"day_tokens\":1}")]
    [InlineData("{\"mission_eur\":\"x\",\"mission_tokens\":1,\"day_tokens\":1}")]
    [InlineData("{\"mission_eur\":1,\"mission_tokens\":1000000000001,\"day_tokens\":1}")] // above the 1e12 token bound
    [InlineData("{\"mission_eur\":1,\"mission_tokens\":1,\"day_tokens\":9223372036854775807}")]
    [InlineData("not json")]
    public async Task A_malformed_or_negative_body_is_a_400_and_nothing_is_stored(string body)
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());

        var response = await client.PutAsync(Caps, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(new UsageCaps(null, null, null), app.Services.GetRequiredService<UsageGuard>().GetCaps());
    }

    [Fact]
    public async Task The_owner_sets_the_caps_and_reads_them_back_with_the_alerts()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());

        var put = await client.PutAsync(Caps, Json("{\"mission_eur\":2.5,\"mission_tokens\":5000,\"day_tokens\":null}"));
        var read = await client.GetStringAsync(Usage);

        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        Assert.Equal(new UsageCaps(250, 5000, null), app.Services.GetRequiredService<UsageGuard>().GetCaps());
        Assert.Contains("\"mission_tokens\":5000", read, StringComparison.Ordinal);
        Assert.Contains("\"alerts\":[]", read, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Usage_keeps_its_fields_and_adds_by_model_for_the_current_month_in_euros()
    {
        var (app, address) = await StartAsync(new FixedLocalClock(new DateTimeOffset(2026, 5, 15, 12, 0, 0, TimeSpan.Zero)));
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
        var usage = app.Services.GetRequiredService<UsageGuard>();
        var today = new DateOnly(2026, 5, 15);
        usage.Record("model-a", 100, 50, 125, today, null, 0, 0);
        usage.Record("model-a", 10, 5, 25, today, null, 0, 0);
        usage.Record("local-llm", 7, 3, 0, today, null, 0, 0);
        usage.Record("old-model", 1, 1, 999, today.AddMonths(-2), null, 0, 0);

        using var doc = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync(Usage));

        Assert.True(doc.RootElement.TryGetProperty("caps", out var capsJson));
        Assert.True(doc.RootElement.TryGetProperty("alerts", out var alertsJson));
        var rows = doc.RootElement.GetProperty("by_model").EnumerateArray().ToList();
        Assert.Equal(["model-a", "local-llm"], rows.Select(r => r.GetProperty("source").GetString()));
        // Ids and numbers only: the row carries exactly these fields, so no prompt or answer text can ride along.
        Assert.All(rows, r => Assert.Equal(
            ["calls", "cost_eur", "source", "tokens_in", "tokens_out"],
            r.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray()));
        Assert.Equal(2, rows[0].GetProperty("calls").GetInt32());
        Assert.Equal(110, rows[0].GetProperty("tokens_in").GetInt64());
        Assert.Equal(55, rows[0].GetProperty("tokens_out").GetInt64());
        Assert.Equal(1.5m, rows[0].GetProperty("cost_eur").GetDecimal());
        Assert.Equal(0m, rows[1].GetProperty("cost_eur").GetDecimal());
    }

    [Fact]
    public async Task Usage_by_model_defaults_to_the_month_of_the_injected_clock()
    {
        var (app, address) = await StartAsync(new FixedLocalClock(new DateTimeOffset(2026, 5, 15, 12, 0, 0, TimeSpan.Zero)));
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
        var usage = app.Services.GetRequiredService<UsageGuard>();
        usage.Record("before", 1, 1, 100, new DateOnly(2026, 4, 30), null, 0, 0);
        usage.Record("first", 1, 1, 100, new DateOnly(2026, 5, 1), null, 0, 0);
        usage.Record("last", 1, 1, 100, new DateOnly(2026, 5, 31), null, 0, 0);
        usage.Record("after", 1, 1, 100, new DateOnly(2026, 6, 1), null, 0, 0);

        using var doc = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync(Usage));

        var sources = doc.RootElement.GetProperty("by_model").EnumerateArray().Select(r => r.GetProperty("source").GetString()).Order().ToList();
        Assert.Equal(["first", "last"], sources);
    }

    [Fact]
    public async Task Usage_by_model_honours_from_and_to_and_is_empty_when_nothing_is_booked()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
        app.Services.GetRequiredService<UsageGuard>().Record("old-model", 4, 2, 250, new DateOnly(2026, 3, 15), null, 0, 0);

        using var ranged = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync(Usage + "?from=2026-03-01&to=2026-03-15"));
        using var other = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync(Usage + "?from=2026-04-01&to=2026-04-30"));

        var row = Assert.Single(ranged.RootElement.GetProperty("by_model").EnumerateArray());
        Assert.Equal("old-model", row.GetProperty("source").GetString());
        Assert.Equal(2.5m, row.GetProperty("cost_eur").GetDecimal());
        Assert.Equal(0, other.RootElement.GetProperty("by_model").GetArrayLength());
    }

    [Theory]
    [InlineData("?from=nope")]
    [InlineData("?to=2026-13-40")]
    [InlineData("?from=2026-05-02&to=2026-05-01")]
    [InlineData("?from=2026-05-01%00&to=2026-05-02")]
    public async Task Usage_with_bad_dates_or_from_after_to_is_a_400(string query)
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Usage + query)).StatusCode);
    }

    [Fact]
    public async Task A_non_owner_origin_cannot_read_usage_by_model()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken(), origin: "self_initiative");

        var response = await client.GetAsync(Usage);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("by_model", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failing_audit_on_PUT_usage_caps_answers_503_without_paths_and_leaves_the_stored_caps_unchanged()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
        var guard = app.Services.GetRequiredService<UsageGuard>();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsync(Caps, Json("{\"mission_eur\":1,\"mission_tokens\":10,\"day_tokens\":100}"))).StatusCode);
        var before = guard.GetCaps();
        TestDirectories.ReplaceFileWithDirectory(new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(_dataRoot).AuditLogPath);

        var response = await client.PutAsync(Caps, Json("{\"mission_eur\":9,\"mission_tokens\":90,\"day_tokens\":900}"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(_dataRoot, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("audit.jsonl", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Exception", body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, guard.GetCaps());
    }
}
