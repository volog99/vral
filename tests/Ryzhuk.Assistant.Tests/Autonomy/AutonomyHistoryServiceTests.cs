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
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>
/// TASK-044a: the autonomy history is read from the audit ledger and carries structured fields only. The first group runs the
/// real PATCH /config on an in-process host (shipped defaults, temp data root); the second feeds the reader hostile ledger lines.
/// </summary>
[Trait("Category", "Slow")]
public sealed class AutonomyHistoryServiceTests : IDisposable
{
    private const string Marker = "SECRET-MARKER-123";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-autonomy-hist-" + Guid.NewGuid().ToString("n"));

    public AutonomyHistoryServiceTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    [Fact]
    public async Task RecordsModeChange()
    {
        await using var host = await StartAsync();
        var before = host.Service.GetConfig().AutonomyMode;
        var target = before == AutonomyMode.Mission ? AutonomyMode.Sandbox : AutonomyMode.Mission;

        using var response = await host.PatchConfigAsync($$"""{"autonomy_mode":"{{RyzhukJson.EnumLabel(target)}}"}""");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var entry = Assert.Single(host.History.Recent(100));
        Assert.Equal(before, entry.FromMode);
        Assert.Equal(target, entry.ToMode);
        Assert.Equal(AutonomyLevels.ForMode(before).Number, entry.FromLevel);
        Assert.Equal(AutonomyLevels.ForMode(target).Number, entry.ToLevel);
        Assert.Equal("owner", entry.Actor);
        Assert.Equal(AutonomyHistoryService.OutcomeApplied, entry.Outcome);
        Assert.True(DateTimeOffset.TryParse(entry.At, out _));
    }

    [Fact]
    public async Task ResumeAfterEmergencyStop_RecordsAnAppliedEntry()
    {
        await using var host = await StartAsync();
        var prior = host.Service.GetConfig().AutonomyMode;
        using var stop = await host.PatchConfigAsync("""{"autonomy_mode":"emergency_stop"}""");
        Assert.Equal(HttpStatusCode.OK, stop.StatusCode);

        using var resume = await host.PostAsync("/v1/assistant/resume");

        Assert.Equal(HttpStatusCode.OK, resume.StatusCode);
        Assert.Equal(prior, host.Service.GetConfig().AutonomyMode);
        var last = host.History.Recent(100)[0];
        Assert.Equal(AutonomyMode.EmergencyStop, last.FromMode);
        Assert.Equal(prior, last.ToMode);
        Assert.Equal(AutonomyHistoryService.OutcomeApplied, last.Outcome);
        Assert.Equal("owner", last.Actor);
    }

    [Fact]
    public void TornLedgerLine_FailsClosedWithAnEmptyHistory()
    {
        var ledger = new AuditLedger(new AssistantDataPaths(_dataRoot));
        var history = new AutonomyHistoryService(ledger);
        ledger.Write("owner", AutonomyHistoryService.ModeChangeAction, AutonomyHistoryService.OutcomeApplied, detail: "from=locked to=sandbox");
        File.AppendAllText(new AssistantDataPaths(_dataRoot).AuditLogPath, "{\"seq\":99,\"action\":\"autonomy.mod");

        Assert.Empty(history.Recent(100));
    }

    [Fact]
    public async Task AuditWriteFailure_AfterTheCommit_DoesNotFailTheAppliedChange_AndTheNoticeStillFires()
    {
        var failing = new FailingAuditLedger(new AssistantDataPaths(_dataRoot));
        await using var host = await StartAsync(services =>
        {
            services.RemoveAll<AuditLedger>();
            services.AddSingleton<AuditLedger>(failing);
        });
        var target = host.Service.GetConfig().AutonomyMode == AutonomyMode.Mission ? AutonomyMode.Sandbox : AutonomyMode.Mission;
        var events = host.Events;
        var before = events.GetRecent().Count(e => e.Type == "rz.assistant.config_changed");

        using var response = await host.PatchConfigAsync($$"""{"autonomy_mode":"{{RyzhukJson.EnumLabel(target)}}"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(failing.Attempts > 0);
        Assert.Equal(target, host.Service.GetConfig().AutonomyMode);
        Assert.Equal(before + 1, events.GetRecent().Count(e => e.Type == "rz.assistant.config_changed"));
    }

    private sealed class FailingAuditLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public int Attempts { get; private set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            if (string.Equals(action, AutonomyHistoryService.ModeChangeAction, StringComparison.Ordinal))
            {
                Attempts++;
                throw new IOException("audit disk is gone");
            }

            return base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
        }
    }

    [Fact]
    public async Task NoChange_NoEntry()
    {
        await using var host = await StartAsync();
        var current = host.Service.GetConfig().AutonomyMode;

        using var same = await host.PatchConfigAsync($$"""{"autonomy_mode":"{{RyzhukJson.EnumLabel(current)}}"}""");
        using var other = await host.PatchConfigAsync("""{"presence_mode":"focus"}""");

        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.Empty(host.History.Recent(100));
    }

    [Theory]
    [InlineData("self_initiative", AutonomyHistoryService.OutcomePending)]
    [InlineData("untrusted_content", AutonomyHistoryService.OutcomeDenied)]
    public async Task NonOwnerChange_IsRecordedButNotApplied(string origin, string outcome)
    {
        await using var host = await StartAsync();
        var before = host.Service.GetConfig().AutonomyMode;
        var target = before == AutonomyMode.Mission ? AutonomyMode.Sandbox : AutonomyMode.Mission;

        using var response = await host.PatchConfigAsync($$"""{"autonomy_mode":"{{RyzhukJson.EnumLabel(target)}}"}""", origin);

        // A pending change is a 202; a denied one is a 200 whose decision is deny and which carries no result.
        Assert.Equal(outcome == AutonomyHistoryService.OutcomePending ? HttpStatusCode.Accepted : HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(before, host.Service.GetConfig().AutonomyMode);
        var entry = Assert.Single(host.History.Recent(100));
        Assert.Equal(outcome, entry.Outcome);
        Assert.NotEqual(AutonomyHistoryService.OutcomeApplied, entry.Outcome);
        Assert.Equal(before, entry.FromMode);
        Assert.Equal(target, entry.ToMode);
    }

    [Fact]
    public async Task PendingChange_ApprovedByOwner_AddsAnAppliedEntry()
    {
        await using var host = await StartAsync();
        var before = host.Service.GetConfig().AutonomyMode;
        var target = before == AutonomyMode.Mission ? AutonomyMode.Sandbox : AutonomyMode.Mission;
        using var pending = await host.PatchConfigAsync($$"""{"autonomy_mode":"{{RyzhukJson.EnumLabel(target)}}"}""", "self_initiative");
        var approvalId = JsonDocument.Parse(await pending.Content.ReadAsStringAsync()).RootElement.GetProperty("approval_id").GetString();

        using var approved = await host.PostAsync($"/v1/assistant/approvals/{approvalId}/approve");

        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal(target, host.Service.GetConfig().AutonomyMode);
        var entries = host.History.Recent(100);
        Assert.Equal([AutonomyHistoryService.OutcomeApplied, AutonomyHistoryService.OutcomePending], entries.Select(e => e.Outcome));
        Assert.All(entries, e => Assert.Equal((before, target), (e.FromMode, e.ToMode)));
    }

    [Fact]
    public async Task NoFreeTextOrSecrets()
    {
        await using var host = await StartAsync();
        var target = host.Service.GetConfig().AutonomyMode == AutonomyMode.Mission ? AutonomyMode.Sandbox : AutonomyMode.Mission;

        // Unknown properties carrying the marker must go nowhere, whatever the binder does with them.
        using var response = await host.PatchConfigAsync($$"""{"autonomy_mode":"{{RyzhukJson.EnumLabel(target)}}","reason":"{{Marker}}","detail":"{{Marker}}","token":"{{host.Token}}"}""");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = JsonSerializer.Serialize(host.History.Recent(100), RyzhukJson.Options);
        Assert.DoesNotContain(Marker, json, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Token, json, StringComparison.Ordinal);
        var entry = Assert.Single(host.History.Recent(100));
        Assert.Equal(["at", "actor", "from_mode", "to_mode", "from_level", "to_level", "outcome"], JsonDocument.Parse(JsonSerializer.Serialize(entry, RyzhukJson.Options)).RootElement.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void HostileLedgerLines_AreSkipped_AndFreeTextNeverSurfaces()
    {
        var ledger = new AuditLedger(new AssistantDataPaths(_dataRoot));
        var history = new AutonomyHistoryService(ledger);
        ledger.Write("owner", AutonomyHistoryService.ModeChangeAction, AutonomyHistoryService.OutcomeApplied, reason: Marker, detail: $"from=locked to=mission {Marker}");
        ledger.Write("owner", AutonomyHistoryService.ModeChangeAction, AutonomyHistoryService.OutcomeApplied, detail: $"from=locked to={Marker}");
        ledger.Write("owner", AutonomyHistoryService.ModeChangeAction, AutonomyHistoryService.OutcomeApplied, detail: "from=sandbox");
        ledger.Write("owner", AutonomyHistoryService.ModeChangeAction, AutonomyHistoryService.OutcomeApplied, detail: "from=999 to=-1");
        ledger.Write("owner", AutonomyHistoryService.ModeChangeAction, Marker, detail: "from=locked to=sandbox");
        ledger.Write("owner", AutonomyHistoryService.ModeChangeAction + "_x", AutonomyHistoryService.OutcomeApplied, detail: "from=locked to=sandbox");
        ledger.Write(Marker, AutonomyHistoryService.ModeChangeAction, AutonomyHistoryService.OutcomeApplied, detail: "from=locked to=sandbox");
        ledger.Write("owner", AutonomyHistoryService.ModeChangeAction, AutonomyHistoryService.OutcomeApplied, detail: "from=locked to=sandbox");
        ledger.Write("ryzhuk-assistant", AutonomyHistoryService.ModeChangeAction, AutonomyHistoryService.OutcomePending, detail: "from=locked to=sandbox");

        var entries = history.Recent(100);

        // Only the well-formed lines survive; an unknown outcome or actor is dropped (not echoed), never trusted.
        Assert.Equal(2, entries.Count);
        Assert.DoesNotContain(Marker, JsonSerializer.Serialize(entries, RyzhukJson.Options), StringComparison.Ordinal);
        Assert.All(entries, e => Assert.Equal((AutonomyMode.Locked, AutonomyMode.Sandbox), (e.FromMode, e.ToMode)));
    }

    [Fact]
    public void Recent_IsNewestFirst_AndLimitIsClamped()
    {
        var ledger = new AuditLedger(new AssistantDataPaths(_dataRoot));
        var history = new AutonomyHistoryService(ledger);
        for (var i = 0; i < 130; i++)
        {
            var (from, to) = i % 2 == 0 ? ("locked", "sandbox") : ("sandbox", "locked");
            ledger.Write("owner", AutonomyHistoryService.ModeChangeAction, AutonomyHistoryService.OutcomeApplied, detail: $"from={from} to={to}");
        }

        var all = history.Recent(100_000);
        var one = history.Recent(0);

        Assert.Equal(AutonomyHistoryService.MaxLimit, all.Count);
        Assert.Single(one);
        Assert.Equal(AutonomyMode.Locked, all[0].ToMode); // i = 129 is the newest and goes sandbox -> locked
        Assert.True(string.CompareOrdinal(all[0].At, all[^1].At) >= 0);
        Assert.Single(history.Recent(-5));
    }

    // ---- TASK-044b2: limits changes and limit hits ----

    private const string MissionId = "mission-0123456789ab";

    [Fact]
    public void LimitEvents_ListCapsChanges_MissionChanges_AndLimitHits_NewestFirst()
    {
        var ledger = new AuditLedger(new AssistantDataPaths(_dataRoot));
        var history = new AutonomyHistoryService(ledger);
        AutonomyHistoryService.RecordCapsChange(ledger, previousAvailable: false);
        AutonomyHistoryService.RecordMissionLimitsChange(ledger, MissionId);
        ledger.Write($"assistant:mission:{MissionId}", MissionLimitCodes.LimitHitAuditAction, "deny", detail: $"kind=budget mission={MissionId}");
        ledger.Write($"assistant:mission:{MissionId}", MissionLimitCodes.LimitHitAuditAction, "deny", detail: $"kind=level4_limits_unavailable mission={MissionId}");
        AutonomyHistoryService.RecordCapsChange(ledger, previousAvailable: true);

        var events = history.RecentLimits(100);

        Assert.Equal(
            [("limits_change", "caps", (string?)null, (string?)null), ("limit_hit", "mission", MissionId, "level4_limits_unavailable"), ("limit_hit", "mission", MissionId, "budget"), ("limits_change", "mission", MissionId, null), ("limits_change", "caps", null, null)],
            events.Select(e => (e.Kind, e.Scope, e.MissionId, e.LimitKind)));
        Assert.All(events, e => Assert.True(DateTimeOffset.TryParse(e.At, out _)));
        Assert.Equal(["at", "kind", "scope"], JsonDocument.Parse(JsonSerializer.Serialize(events[0], RyzhukJson.Options)).RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["at", "kind", "scope", "mission_id", "limit_kind"], JsonDocument.Parse(JsonSerializer.Serialize(events[1], RyzhukJson.Options)).RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Empty(history.Recent(100)); // the mode-change list is unchanged by limit lines
    }

    [Theory]
    [InlineData("budget")]
    [InlineData("deadline")]
    [InlineData("steps")]
    [InlineData("review_cycles")]
    [InlineData("level4_limits_unavailable")]
    public void LimitHit_EveryClosedKindIsListed(string kind)
    {
        var ledger = new AuditLedger(new AssistantDataPaths(_dataRoot));
        ledger.Write($"assistant:mission:{MissionId}", "mission.limit_hit", "deny", detail: $"kind={kind} mission={MissionId}");

        var hit = Assert.Single(new AutonomyHistoryService(ledger).RecentLimits(10));

        Assert.Equal(kind, hit.LimitKind);
    }

    [Fact]
    public void ForgedLimitLines_AreSkipped_AndFreeTextNeverSurfaces()
    {
        var ledger = new AuditLedger(new AssistantDataPaths(_dataRoot));
        var history = new AutonomyHistoryService(ledger);
        var actor = $"assistant:mission:{MissionId}";
        // limits_change forgeries: unknown actor/outcome, extra token, unknown scope, bad id, injected marker, wrong order.
        ledger.Write(Marker, "autonomy.limits_change", "allow", detail: "kind=caps old=ok new=ok");
        ledger.Write("owner", "autonomy.limits_change", Marker, detail: "kind=caps old=ok new=ok");
        ledger.Write("owner", "autonomy.limits_change", "allow", detail: $"kind=caps old=ok new=ok {Marker}");
        ledger.Write("owner", "autonomy.limits_change", "allow", detail: $"kind=caps old={Marker} new=ok");
        ledger.Write("owner", "autonomy.limits_change", "allow", detail: "kind=caps old=ok new=unavailable");
        ledger.Write("owner", "autonomy.limits_change", "allow", detail: $"kind={Marker} id={MissionId}");
        ledger.Write("owner", "autonomy.limits_change", "allow", detail: $"kind=mission id={MissionId}-x");
        ledger.Write("owner", "autonomy.limits_change", "allow", detail: $"kind=mission id=mission-{Marker}");
        ledger.Write("owner", "autonomy.limits_change", "allow", detail: "kind=mission id=mission-0123456789AB");
        ledger.Write("owner", "autonomy.limits_change", "allow", detail: $"id={MissionId} kind=mission");
        ledger.Write("owner", "autonomy.limits_change", "allow", detail: "kind=caps");
        ledger.Write("owner", "autonomy.limits_change", "allow", reason: Marker, detail: "");
        ledger.Write("owner", "autonomy.limits_changeX", "allow", detail: "kind=caps old=ok new=ok");
        // limit_hit forgeries: unknown kind, actor/mission mismatch, wrong outcome, extra token, injected marker.
        ledger.Write(actor, "mission.limit_hit", "deny", detail: $"kind={Marker} mission={MissionId}");
        ledger.Write(actor, "mission.limit_hit", "deny", detail: $"kind=budget mission={MissionId} {Marker}");
        ledger.Write(actor, "mission.limit_hit", "deny", detail: "kind=budget mission=mission-ffffffffffff");
        ledger.Write(Marker, "mission.limit_hit", "deny", detail: $"kind=budget mission={MissionId}");
        ledger.Write(actor, "mission.limit_hit", "allow", detail: $"kind=budget mission={MissionId}");
        ledger.Write(actor, "mission.limit_hit", "deny", detail: $"mission={MissionId} kind=budget");
        ledger.Write(actor, "mission.limit_approval_failed", "error", detail: $"kind=budget mission={MissionId}");
        // The only well-formed lines.
        AutonomyHistoryService.RecordCapsChange(ledger, previousAvailable: true);
        ledger.Write(actor, "mission.limit_hit", "deny", detail: $"kind=steps mission={MissionId}");

        var events = history.RecentLimits(100);

        Assert.Equal(2, events.Count);
        Assert.DoesNotContain(Marker, JsonSerializer.Serialize(events, RyzhukJson.Options), StringComparison.Ordinal);
    }

    [Fact]
    public void LimitEvents_WithATornLedgerLine_AreAnEmptyList()
    {
        var ledger = new AuditLedger(new AssistantDataPaths(_dataRoot));
        AutonomyHistoryService.RecordCapsChange(ledger, previousAvailable: true);
        File.AppendAllText(new AssistantDataPaths(_dataRoot).AuditLogPath, "{\"seq\":99,\"action\":\"autonomy.lim");

        Assert.Empty(new AutonomyHistoryService(ledger).RecentLimits(10));
    }

    [Fact]
    public void LimitEvents_LimitIsClamped_AndCapsWriterRejectsAnInvalidMissionId()
    {
        var ledger = new AuditLedger(new AssistantDataPaths(_dataRoot));
        for (var i = 0; i < 130; i++)
        {
            AutonomyHistoryService.RecordCapsChange(ledger, previousAvailable: i % 2 == 0);
        }

        var history = new AutonomyHistoryService(ledger);
        Assert.Equal(AutonomyHistoryService.MaxLimit, history.RecentLimits(100_000).Count);
        Assert.Single(history.RecentLimits(0));
        Assert.Throws<ArgumentException>(() => AutonomyHistoryService.RecordMissionLimitsChange(ledger, $"mission-{Marker}"));
        Assert.Throws<ArgumentException>(() => AutonomyHistoryService.RecordMissionLimitsChange(ledger, "x\nkind=caps"));
    }

    private async Task<HistoryHost> StartAsync(Action<IServiceCollection>? configureServices = null)
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0, configureServices: configureServices);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new HistoryHost(app, new Uri(address), token);
    }

    private sealed class HistoryHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        public HistoryHost(WebApplication app, Uri baseAddress, string token)
        {
            _app = app;
            Token = token;
            _client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public string Token { get; }

        public AssistantService Service => _app.Services.GetRequiredService<AssistantService>();

        public AutonomyHistoryService History => _app.Services.GetRequiredService<AutonomyHistoryService>();

        public AssistantEventBus Events => _app.Services.GetRequiredService<AssistantEventBus>();

        public Task<HttpResponseMessage> PatchConfigAsync(string json, string origin = "owner_command")
        {
            var request = new HttpRequestMessage(HttpMethod.Patch, "/v1/assistant/config")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            return _client.SendAsync(request);
        }

        public Task<HttpResponseMessage> PostAsync(string path)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            return _client.SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
