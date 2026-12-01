using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>
/// Broker/UIA plan S1: <c>POST /v1/assistant/autonomy/plans/{id}/steps/{step}/undo</c> on an in-process Kestrel host built like production
/// (real DI container, real PlanSummary, rule service and audit ledger); only the step executor is a fake.
/// </summary>
[Trait("Category", "Slow")]
public sealed class PlanSummaryEndpointTests : IDisposable
{
    private const int RequestTimeoutSeconds = 60;
    private const string UndoRoute = "/v1/assistant/autonomy/plans/plan-1/steps/s1/undo";
    private const string CommandText = "Remove-Item -Recurse C:\\Users\\owner\\Documents";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-plan-undo-api-" + Guid.NewGuid().ToString("n"));

    public PlanSummaryEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private sealed class CountingExecutor : IStepExecutor
    {
        private int _rollbacks;

        public int Rollbacks => Volatile.Read(ref _rollbacks);

        public Task<StepSnapshot?> SnapshotAsync(ActionStep step, CancellationToken ct) => Task.FromResult<StepSnapshot?>(null);

        public Task<StepOutcome> ExecuteAsync(ActionStep step, CancellationToken ct) => Task.FromResult(new StepOutcome(true, "ok"));

        public Task<bool> VerifyAsync(ActionStep step, StepOutcome outcome, CancellationToken ct) => Task.FromResult(true);

        public Task RollbackAsync(ActionStep step, StepSnapshot snapshot, CancellationToken ct)
        {
            Interlocked.Increment(ref _rollbacks);
            return Task.CompletedTask;
        }
    }

    private static CountingExecutor RecordPlan(UndoHost host)
    {
        var executor = new CountingExecutor();
        var step = new ActionStep("s1", "run_process", new Dictionary<string, string> { ["command"] = CommandText }, RiskClass.G1SafeOptimization, CommandRiskFlags.None, StepTaint.None, Reversible: true);
        var plan = new ActionPlan("plan-1", "broker", [step], TrustLabel.Trusted);
        var snapshots = new Dictionary<string, StepSnapshot> { ["s1"] = new("s1", new Dictionary<string, string> { ["before"] = "x" }) };
        host.Summary.Record(plan, new PlanRunReport([new StepReport("s1", StepStatus.Done, true)], true), snapshots, executor);
        return executor;
    }

    [Fact]
    public async Task Undo_WithoutBearer_Is401_AndRollsNothingBack()
    {
        await using var host = await StartAsync();
        var executor = RecordPlan(host);

        using var response = await host.SendAsync(host.Request(UndoRoute, bearer: false));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, executor.Rollbacks);
    }

    [Fact]
    public async Task Undo_WithWrongBearer_Is401_AndRollsNothingBack()
    {
        await using var host = await StartAsync();
        var executor = RecordPlan(host);
        var request = host.Request(UndoRoute, bearer: false);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");

        using var response = await host.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, executor.Rollbacks);
    }

    [Fact]
    public async Task Undo_FromANonOwnerOrigin_Is403_AndRollsNothingBack()
    {
        await using var host = await StartAsync();
        var executor = RecordPlan(host);

        using var response = await host.SendAsync(host.Request(UndoRoute, origin: "untrusted_content"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, executor.Rollbacks);
    }

    [Fact]
    public async Task Undo_OwnerOnKnownStep_RollsBackOnce_ProposesAnAskRule_AndAReplayIs409()
    {
        await using var host = await StartAsync();
        var executor = RecordPlan(host);

        using var response = await host.SendAsync(host.Request(UndoRoute));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, executor.Rollbacks);
        Assert.DoesNotContain(host.Token, text, StringComparison.Ordinal);
        Assert.DoesNotContain(CommandText, text, StringComparison.Ordinal);
        using var body = JsonDocument.Parse(text);
        Assert.Equal("rolled_back", body.RootElement.GetProperty("status").GetString());
        var rule = host.Rules.Get(body.RootElement.GetProperty("proposed_rule_id").GetString()!)!;
        Assert.Equal(OwnerRuleStatuses.Proposed, rule.Status);
        Assert.Equal(OwnerRuleEffects.Ask, rule.Effect);

        using var replay = await host.SendAsync(host.Request(UndoRoute));
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        Assert.Equal(1, executor.Rollbacks);
        Assert.Equal(1, host.Audit.Count(r => r.Action.StartsWith(PlanSummary.UndoAction, StringComparison.Ordinal) && r.Outcome == "undone"));
        Assert.Equal(1, host.Audit.Count(r => r.Action.StartsWith(PlanSummary.UndoAction, StringComparison.Ordinal) && r.Outcome == "already_undone"));
    }

    [Fact]
    public async Task Undo_UnknownStep_Is404()
    {
        await using var host = await StartAsync();
        var executor = RecordPlan(host);

        using var response = await host.SendAsync(host.Request("/v1/assistant/autonomy/plans/plan-1/steps/s9/undo"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, executor.Rollbacks);
    }

    [Theory]
    [InlineData("/v1/assistant/autonomy/plans/..%2Fplan-1/steps/s1/undo")]
    [InlineData("/v1/assistant/autonomy/plans/plan-1/steps/s1%0D%0AX-Injected:%201/undo")]
    [InlineData("/v1/assistant/autonomy/plans/plan-1/steps/s1%C3%A9/undo")]
    public async Task Undo_HostileId_Is400_AndRollsNothingBack(string path)
    {
        await using var host = await StartAsync();
        var executor = RecordPlan(host);

        using var response = await host.SendAsync(host.Request(path));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, executor.Rollbacks);
        Assert.Contains(host.Audit, r => r.Action.StartsWith(PlanSummary.UndoAction, StringComparison.Ordinal) && r.Outcome == "invalid_id");
    }

    [Fact]
    public async Task Undo_NulInId_Is400_AndRollsNothingBack()
    {
        await using var host = await StartAsync();
        var executor = RecordPlan(host);

        // Kestrel refuses a decoded NUL in the path before routing, so no undo audit is written here; PlanSummaryTests covers the id grammar.
        using var response = await host.SendAsync(host.Request("/v1/assistant/autonomy/plans/plan-1/steps/s1%00/undo"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, executor.Rollbacks);
    }

    [Fact]
    public async Task Undo_OverlongId_Is400()
    {
        await using var host = await StartAsync();
        var executor = RecordPlan(host);

        using var response = await host.SendAsync(host.Request($"/v1/assistant/autonomy/plans/{new string('p', AutonomyGuard.MaxIdLength + 1)}/steps/s1/undo"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, executor.Rollbacks);
    }

    [Fact]
    public async Task Undo_WhileEmergencyStopIsActive_IsRefused_AndRollsNothingBack()
    {
        await using var host = await StartAsync();
        var executor = RecordPlan(host);
        using (var stop = await host.SendAsync(host.Request("/v1/assistant/emergency-stop")))
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);

        using var response = await host.SendAsync(host.Request(UndoRoute));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("emergency_stop", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, executor.Rollbacks);
        Assert.Contains(host.Audit, r => r.Action.StartsWith(PlanSummary.UndoAction, StringComparison.Ordinal) && r.Outcome == "stopped");
    }

    private async Task<UndoHost> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new UndoHost(app, new Uri(address), token);
    }

    private sealed class UndoHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        public UndoHost(WebApplication app, Uri baseAddress, string token)
        {
            _app = app;
            Token = token;
            _client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(RequestTimeoutSeconds) };
        }

        public string Token { get; }

        public PlanSummary Summary => _app.Services.GetRequiredService<PlanSummary>();

        public OwnerRuleService Rules => _app.Services.GetRequiredService<OwnerRuleService>();

        public IReadOnlyList<AuditRecord> Audit => _app.Services.GetRequiredService<AuditLedger>().ReadAll();

        public HttpRequestMessage Request(string path, string? origin = "owner_command", bool bearer = true)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, path);
            if (bearer)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            }

            if (origin is not null)
            {
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            }

            return request;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(RequestTimeoutSeconds));
            using (request)
            {
                return await _client.SendAsync(request, cts.Token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
