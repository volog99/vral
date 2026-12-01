using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;
using static Ryzhuk.Assistant.Tests.Autonomy.MissionLimitsTestSupport;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>
/// TASK-044b1 on the shipped configuration: a real Kestrel host, the real DI container, real options and the real clock (nothing
/// test-cheap but the temp data root). POST /missions must answer 4xx, never 500, when level 4 is denied or a limit is above the cap.
/// </summary>
[Trait("Category", "Slow")]
public sealed class MissionLimitsEndpointTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-mission-limits-api-" + Guid.NewGuid().ToString("n"));

    public MissionLimitsEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private async Task<(WebApplication App, HttpClient Client, string Token)> StartAsync()
    {
        var app = BuildHost(_dataRoot);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return (app, new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(60) }, token);
    }

    private static async Task<(HttpStatusCode Status, string Body)> PostMissionAsync(HttpClient client, string token, string json, bool bearer = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/missions");
        if (bearer)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static string Body(string extra = "", decimal budget = 5m) =>
        $$"""{"goal":"g","branch":"b","repository_id":"not-allowlisted","budget_cap_eur":{{budget.ToString(System.Globalization.CultureInfo.InvariantCulture)}}{{extra}}}""";

    [Fact]
    public async Task CreateWithUnavailableCapsIsA4xxNotA500()
    {
        var (app, client, token) = await StartAsync();
        try
        {
            var (status, body) = await PostMissionAsync(client, token, Body());

            Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
            Assert.Contains("level4_limits_unavailable", body);
        }
        finally
        {
            client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("", 100.01, "mission_limit_exceeds_cap")]
    [InlineData(",\"max_steps\":201", 5, "mission_limit_exceeds_cap")]
    [InlineData(",\"max_review_cycles\":4", 5, "mission_limit_exceeds_cap")]
    [InlineData(",\"max_steps\":0", 5, "mission_limit_invalid")]
    [InlineData(",\"max_steps\":-3", 5, "mission_limit_invalid")]
    [InlineData(",\"deadline_utc\":\"2001-01-01T00:00:00Z\"", 5, "mission_limit_invalid")]
    [InlineData(",\"deadline_utc\":\"2999-01-01T00:00:00Z\"", 5, "mission_limit_exceeds_cap")]
    public async Task CreateAboveTheCapOrInvalidIsRejectedWithAClosedCode(string extra, double budget, string expectedCode)
    {
        new MissionLimitsStore(new AssistantDataPaths(_dataRoot)).Save(ShippedExampleCaps); // 100 EUR / 24 h / 200 steps / 3 cycles
        var (app, client, token) = await StartAsync();
        try
        {
            var (status, body) = await PostMissionAsync(client, token, Body(extra, (decimal)budget));

            Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
            Assert.Contains(expectedCode, body);
        }
        finally
        {
            client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Theory]
    [InlineData(",\"max_steps\":99999999999999999999")] // integer overflow
    [InlineData(",\"deadline_utc\":\"not-a-date\"")]
    [InlineData(",\"max_review_cycles\":\"three\"")]
    [InlineData(",\"max_steps\":1.5")]
    public async Task MalformedLimitFieldsAre4xxNever500(string extra)
    {
        new MissionLimitsStore(new AssistantDataPaths(_dataRoot)).Save(ShippedExampleCaps);
        var (app, client, token) = await StartAsync();
        try
        {
            var (status, _) = await PostMissionAsync(client, token, Body(extra));

            Assert.InRange((int)status, 400, 499);
        }
        finally
        {
            client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task WrongTokenIsRejectedBeforeAnyLimitLogic()
    {
        new MissionLimitsStore(new AssistantDataPaths(_dataRoot)).Save(ShippedExampleCaps);
        var (app, client, token) = await StartAsync();
        try
        {
            var (noBearer, _) = await PostMissionAsync(client, token, Body(), bearer: false);
            var (wrong, _) = await PostMissionAsync(client, token + "x", Body());

            Assert.Equal(HttpStatusCode.Unauthorized, noBearer);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong);
        }
        finally
        {
            client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task ProductionDefaultsEndToEndRealClockPausesAMissionPastItsDefaultDeadline()
    {
        // Shipped options + the real clock + the example caps of the task contract (100 EUR / 24 h): a mission created 25 h ago
        // is past created_at + MaxDurationHours, the runner pauses it with limit_deadline and asks the owner.
        new MissionLimitsStore(new AssistantDataPaths(_dataRoot)).Save(ShippedExampleCaps);
        var (app, client, _) = await StartAsync();
        try
        {
            var store = app.Services.GetRequiredService<MissionStore>();
            var seeded = NewRecord(Iso(DateTimeOffset.UtcNow.AddHours(-25)));
            store.Save(seeded);

            var after = await app.Services.GetRequiredService<MissionRunner>().RunToCompletionAsync(seeded.Id, CancellationToken.None);

            Assert.Equal(MissionStatus.Paused, after.Status);
            Assert.Equal("limit_deadline", after.PauseReason);
            Assert.Equal(0, after.StepCount);
            var audit = app.Services.GetRequiredService<AuditLedger>().ReadAll().Where(r => r.Detail.Contains(seeded.Id, StringComparison.Ordinal)).ToList();
            Assert.Equal(1, AuditAssert.CountByAction(audit, "mission.limit_hit"));

            using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/approvals");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            using var response = await client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            Assert.Contains("mission:" + seeded.Id, text);
            Assert.Contains("mission.limit", text);
            Assert.DoesNotContain("SECRET", text, StringComparison.Ordinal);
            _ = JsonDocument.Parse(text);
        }
        finally
        {
            client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
