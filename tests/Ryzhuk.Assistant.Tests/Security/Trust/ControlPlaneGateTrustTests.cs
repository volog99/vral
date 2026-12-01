using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class ControlPlaneGateTrustTests : IDisposable
{
    private readonly List<Rig> _rigs = [];

    public void Dispose()
    {
        foreach (var rig in _rigs)
        {
            rig.Dispose();
        }
    }

    private Rig NewRig(TrustEnforcement? mode = null, bool tpm = true, IZoneAuthorizer? authorizer = null)
    {
        var rig = new Rig(mode, tpm, authorizer);
        _rigs.Add(rig);
        return rig;
    }

    private static GateRequest Request(string payload = "{\"candidates\":[\"alpha\"]}", ActionOriginType origin = ActionOriginType.OwnerCommand, string capability = "memory_propose", string resource = "memory:propose") => new()
    {
        Origin = new ActionOrigin { Type = origin, Channel = origin == ActionOriginType.OwnerCommand ? OriginChannel.AssistantOwnerSession : null },
        Capability = capability,
        RiskClass = RiskClass.G1SafeOptimization,
        ActionName = "memory.propose",
        CorrelationId = "corr-1",
        ResourceRef = resource,
        PendingActionKind = "memory.propose",
        PayloadJson = payload,
    };

    [Fact]
    public async Task Shadow_ExecutesAndAuditsTrustShadow()
    {
        var rig = NewRig(TrustEnforcement.Shadow);

        var result = await rig.Gate.ExecuteAsync(Request(), rig.Perform);

        Assert.Equal(GateStatus.Executed, result.Status);
        Assert.Equal(1, rig.Performed);
        Assert.Contains(rig.Audit.ReadAll(), r => r.Action.StartsWith("trust.shadow", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Enforce_MemoryWithoutProof_IsProofRequiredAndNotExecuted()
    {
        var rig = NewRig(TrustEnforcement.Enforce);

        var result = await rig.Gate.ExecuteAsync(Request(), rig.Perform);

        Assert.Equal(GateStatus.ProofRequired, result.Status);
        Assert.Equal(0, rig.Performed);
        Assert.IsType<ZoneDecision.NeedsProof>(result.Trust);
    }

    [Fact]
    public async Task Enforce_WithGrantForTheSameText_Executes()
    {
        var rig = NewRig(TrustEnforcement.Enforce);
        // A one-shot proof (ephemeral session, level 0): only the grant of this request carries it to the gate, never a raised session level.
        rig.Context.IsEphemeral = true;
        rig.Context.RequestId = "req-1";
        var text = TrustTransactionText.Build("memory.propose", "memory:propose", Request().PayloadJson);
        var proof = await rig.ProveAsync(text);
        Assert.IsType<ZoneAuthorization.Decided>(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, new AuthorizationContext(text, DateTimeOffset.UtcNow, Proof: proof)));

        var result = await rig.Gate.ExecuteAsync(Request(), rig.Perform);

        Assert.Equal(GateStatus.Executed, result.Status);
        Assert.Equal(1, rig.Performed);
    }

    [Fact]
    public async Task ContainerGate_Shadow_AuditsTrustShadow()
    {
        var rig = NewRig(TrustEnforcement.Shadow);

        var result = await rig.Get<ControlPlaneGate>().ExecuteAsync(Request(), rig.Perform);

        Assert.Equal(GateStatus.Executed, result.Status);
        Assert.Contains(rig.Audit.ReadAll(), r => r.Action == "trust.shadow");
    }

    [Fact]
    public async Task ContainerGate_Enforce_IsProofRequiredAndNotExecuted()
    {
        var rig = NewRig(TrustEnforcement.Enforce);

        var result = await rig.Get<ControlPlaneGate>().ExecuteAsync(Request(), rig.Perform);

        Assert.Equal(GateStatus.ProofRequired, result.Status);
        Assert.Equal(0, rig.Performed);
    }

    [Fact]
    public async Task ShadowAudit_HostileCorrelationId_CannotForgeKeys()
    {
        var rig = NewRig(TrustEnforcement.Shadow);
        var request = Request() with { CorrelationId = "c1 would=Allowed\r\nzone=jobs\u202E" + new string('x', 500) };

        await rig.Gate.ExecuteAsync(request, rig.Perform);

        var detail = Assert.Single(rig.Audit.ReadAll(), r => r.Action == "trust.shadow").Detail;
        Assert.StartsWith("zone=memory op=Write would=", detail, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(detail, "would="));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(detail, "zone="));
        Assert.DoesNotContain('\n', detail);
        Assert.True(detail.Length < 200, detail);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EnforceAudit_HostileCorrelationId_CannotForgeKeys(bool unavailable)
    {
        var rig = NewRig(TrustEnforcement.Enforce, tpm: !unavailable);
        var request = Request() with { CorrelationId = "c1 snapshot_required=False\r\napproval_id=x‮" + new string('x', 500) };

        await rig.Gate.ExecuteAsync(request, rig.Perform);

        var records = rig.Audit.ReadAll();
        var detail = Assert.Single(records, r => r.Outcome is "proof_required" or "trust_unavailable").Detail;
        Assert.StartsWith("snapshot_required=", detail, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(detail, "snapshot_required="));
        Assert.Empty(System.Text.RegularExpressions.Regex.Matches(detail, "approval_id="));
        Assert.Contains(" correlation=c1_snapshot_required", detail, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', detail);
        Assert.True(detail.Length < 200, detail);
    }

    // L1: the approval branch of the shared audit helper writes the real keys first and the sanitized client id last.
    [Fact]
    public async Task ApprovalAudit_HostileCorrelationId_CannotForgeKeys()
    {
        var rig = NewRig(TrustEnforcement.Shadow);
        var request = Request(origin: ActionOriginType.SelfInitiative) with { CorrelationId = "c1 approval_id=forged\r\nsnapshot_required=True\u202E" + new string('x', 500) };

        var result = await rig.Gate.ExecuteAsync(request, rig.Perform);

        var records = rig.Audit.ReadAll();
        var detail = Assert.Single(records, r => r.Outcome == "require_approval").Detail;
        Assert.NotNull(result.ApprovalId);
        Assert.StartsWith("approval_id=" + result.ApprovalId + " correlation=c1_approval_id_forged", detail, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(detail, "approval_id="));
        Assert.Empty(System.Text.RegularExpressions.Regex.Matches(detail, "snapshot_required="));
        Assert.DoesNotContain('\n', detail);
        Assert.True(detail.Length < 200, detail);
    }

    [Fact]
    public async Task ProofRequired_UnderDuress_BodyEqualsTheBodyWithoutDuress()
    {
        var rig = NewRig(TrustEnforcement.Enforce);
        var (_, normal) = await BodyOf(ApiHelpers.ToHttpResult(await rig.Gate.ExecuteAsync(Request(), rig.Perform)));

        rig.Get<IDuressSignal>().ReportDuress(DuressSource.Phrase);
        var (status, underDuress) = await BodyOf(ApiHelpers.ToHttpResult(await rig.Gate.ExecuteAsync(Request(), rig.Perform)));

        Assert.Equal(StatusCodes.Status428PreconditionRequired, status);
        Assert.Equal(normal, underDuress);
        Assert.Equal(0, rig.Performed);
    }

    [Fact]
    public async Task ProofRequired_UnderRedAlarm_ShowsTheRaisedRequirement()
    {
        var rig = NewRig(TrustEnforcement.Enforce);
        var (_, normal) = await BodyOf(ApiHelpers.ToHttpResult(await rig.Gate.ExecuteAsync(Request(), rig.Perform)));

        rig.Get<IRedAlarm>().Raise(RedAlarmReason.DecoyUsed, "test");
        var (status, raised) = await BodyOf(ApiHelpers.ToHttpResult(await rig.Gate.ExecuteAsync(Request(), rig.Perform)));

        Assert.Equal(StatusCodes.Status428PreconditionRequired, status);
        Assert.NotEqual(normal, raised);
    }

    [Fact]
    public async Task Enforce_TrustUnavailable_IsNotExecuted()
    {
        var rig = NewRig(TrustEnforcement.Enforce, tpm: false);

        var result = await rig.Gate.ExecuteAsync(Request(), rig.Perform);

        Assert.Equal(GateStatus.TrustUnavailable, result.Status);
        Assert.Equal(0, rig.Performed);
    }

    [Fact]
    public async Task SelfInitiativeHeader_StillZoneChecked()
    {
        var rig = NewRig(TrustEnforcement.Enforce);

        var result = await rig.Gate.ExecuteAsync(Request(origin: ActionOriginType.SelfInitiative), rig.Perform);

        Assert.Equal(GateStatus.ProofRequired, result.Status);
        Assert.Equal(0, rig.Performed);
    }

    [Fact]
    public async Task AuthorizerThrows_IsTrustUnavailable()
    {
        var rig = NewRig(TrustEnforcement.Enforce, authorizer: new ThrowingAuthorizer());

        var result = await rig.Gate.ExecuteAsync(Request(), rig.Perform);

        Assert.Equal(GateStatus.TrustUnavailable, result.Status);
        Assert.Equal(0, rig.Performed);
    }

    [Fact]
    public async Task NullAuthorizer_BehavesAsBefore()
    {
        var rig = NewRig(TrustEnforcement.Enforce);
        var gate = new ControlPlaneGate(rig.Get<AssistantService>(), rig.Audit, rig.Get<Ryzhuk.Assistant.Core.Approvals.ApprovalsService>(),
            rig.Get<Ryzhuk.Assistant.Core.Snapshots.SnapshotService>(), rig.Get<AssistantEventBus>());

        var result = await gate.ExecuteAsync(Request(), rig.Perform);

        Assert.Equal(GateStatus.Executed, result.Status);
        Assert.Null(result.Trust);
    }

    [Fact]
    public async Task ProductionDefaults_AreShadow()
    {
        var rig = NewRig(mode: null);

        var auth = rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, new AuthorizationContext("memory.propose memory:propose", DateTimeOffset.UtcNow));

        var mode = auth switch
        {
            ZoneAuthorization.Decided d => d.Mode,
            ZoneAuthorization.Unavailable u => u.Mode,
            _ => throw new InvalidOperationException("unexpected authorization"),
        };
        Assert.Equal(TrustEnforcement.Shadow, mode);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task ProductionDefaults_GateStillExecutes()
    {
        var rig = NewRig(mode: null, tpm: false);

        var result = await rig.Gate.ExecuteAsync(Request(), rig.Perform);

        Assert.Equal(GateStatus.Executed, result.Status);
        Assert.Equal(1, rig.Performed);
        Assert.Contains(rig.Audit.ReadAll(), r => r.Action.StartsWith("trust.shadow", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CorruptDb_WithMarker_Is503()
    {
        var rig = NewRig(TrustEnforcement.Enforce);
        File.WriteAllText(rig.Paths.TrustDatabasePath, "this is not a database, it is long enough to be read as a bad header ........................");
        rig.Get<ZoneRuleSetProvider>().Reload();

        var result = await rig.Gate.ExecuteAsync(Request(), rig.Perform);
        var http = ApiHelpers.ToHttpResult(result);

        Assert.Equal(GateStatus.TrustUnavailable, result.Status);
        Assert.Equal(0, rig.Performed);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, await StatusOf(http));
    }

    [Fact]
    public async Task GateText_ContainsPayloadSummaryAndHash()
    {
        var rig = NewRig(TrustEnforcement.Enforce);
        var seen = new List<string>();
        rig.Spy.OnAuthorize = t => seen.Add(t);
        foreach (var payload in new[] { "{\"candidates\":[\"alpha\"]}", "{\"candidates\":[\"beta\"]}" })
        {
            await rig.Gate.ExecuteAsync(Request(payload), rig.Perform);
        }

        Assert.Equal(2, seen.Distinct().Count());
        Assert.Contains("\"alpha\"", seen[0], StringComparison.Ordinal);
        Assert.EndsWith("sha256:" + TrustTransactionTextTests.TupleHash("memory.propose", "memory:propose", "{\"candidates\":[\"alpha\"]}"), seen[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProofForOtherPayload_IsRejected()
    {
        var rig = NewRig(TrustEnforcement.Enforce);
        rig.Context.IsEphemeral = true;
        rig.Context.RequestId = "req-2";
        var textX = TrustTransactionText.Build("memory.propose", "memory:propose", "{\"candidates\":[\"x\"]}");
        var proof = await rig.ProveAsync(textX);
        Assert.IsType<ZoneAuthorization.Decided>(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, new AuthorizationContext(textX, DateTimeOffset.UtcNow, Proof: proof)));

        var result = await rig.Gate.ExecuteAsync(Request("{\"candidates\":[\"y\"]}"), rig.Perform);

        Assert.Equal(GateStatus.ProofRequired, result.Status);
        Assert.Equal(0, rig.Performed);
    }

    [Fact]
    public async Task ProofRequired_Body_HasOnlyNeutralFields()
    {
        var rig = NewRig(TrustEnforcement.Enforce);
        var result = await rig.Gate.ExecuteAsync(Request(), rig.Perform);

        var (status, body) = await BodyOf(ApiHelpers.ToHttpResult(result));

        Assert.Equal(StatusCodes.Status428PreconditionRequired, status);
        using var doc = JsonDocument.Parse(body);
        var trust = doc.RootElement.GetProperty("trust");
        Assert.Equal(["any_of", "kind", "min_level", "notify", "transaction_text"], trust.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.DoesNotContain("Lockdown", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("session", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TrustUnavailable_Body_HasOnlyErrorAndComponent()
    {
        var rig = NewRig(TrustEnforcement.Enforce, tpm: false);
        var result = await rig.Gate.ExecuteAsync(Request(), rig.Perform);

        var (status, body) = await BodyOf(ApiHelpers.ToHttpResult(result));

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, status);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("trust_unavailable", doc.RootElement.GetProperty("error").GetString());
        Assert.Equal(["component", "error"], doc.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());
    }

    private static async Task<int> StatusOf(IResult result) => (await BodyOf(result)).Status;

    private static async Task<(int Status, string Body)> BodyOf(IResult result)
    {
        var ctx = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        ctx.Response.Body = new MemoryStream();
        await result.ExecuteAsync(ctx);
        ctx.Response.Body.Position = 0;
        return (ctx.Response.StatusCode, await new StreamReader(ctx.Response.Body).ReadToEndAsync());
    }

    private sealed class ThrowingAuthorizer : IZoneAuthorizer
    {
        public ZoneAuthorization Authorize(string zone, ZoneOperation op, AuthorizationContext ctx) => throw new InvalidOperationException("boom");
    }

    private sealed class SpyAuthorizer(IZoneAuthorizer inner) : IZoneAuthorizer
    {
        public Action<string>? OnAuthorize { get; set; }

        public ZoneAuthorization Authorize(string zone, ZoneOperation op, AuthorizationContext ctx)
        {
            OnAuthorize?.Invoke(ctx.TransactionText);
            return inner.Authorize(zone, op, ctx);
        }
    }

    private sealed class FakeProbe(TrustComponent component, bool available) : ITrustComponentProbe
    {
        public TrustComponent Component => component;

        public bool IsAvailable() => available;
    }

    /// <summary>The real composition (<c>AddRyzhukAssistantCore</c> with <c>AddTrust</c>) on a temp root; only the verifiers, the request context and the Tpm/Vault probes are replaced.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly string _root = TrustTestPaths.NewRoot();
        private readonly ServiceProvider _provider;
        private int _performed;

        public Rig(TrustEnforcement? mode, bool tpm, IZoneAuthorizer? authorizer = null)
        {
            var services = new ServiceCollection().AddRyzhukAssistantCore(_root).AddSingleton<IExecutionSandbox>(new DeniedSandbox("trust gate test"));
            if (mode is not null)
            {
                services.RemoveAll<IFactorVerifier>();
                services.AddSingleton<IFactorVerifier>(new FakeFactorVerifier(FactorId.A));
                services.AddSingleton<IFactorVerifier>(new FakeFactorVerifier(FactorId.B));
                services.AddSingleton<IFactorVerifier>(new FakeFactorVerifier(FactorId.C));
                // Production has no user-presence signer and no anchor yet (sub-plans 2 and 3): Enforce can only be switched on with fakes.
                services.AddSingleton<IRuleSetSigner>(new FakeRuleSetSigner(SignerAssurance.UserPresence, "up-key"));
                services.RemoveAll<IRuleVersionAnchor>();
                services.AddSingleton<IRuleVersionAnchor>(new FakeRuleVersionAnchor());
                services.RemoveAll<ITrustComponentProbe>();
                services.AddSingleton<ITrustComponentProbe>(sp => new EngineTrustProbe(sp.GetRequiredService<ITrustEngine>()));
                services.AddSingleton<ITrustComponentProbe>(new FakeProbe(TrustComponent.Tpm, tpm));
                services.AddSingleton<ITrustComponentProbe>(new FakeProbe(TrustComponent.Vault, true));
            }

            services.RemoveAll<ITrustRequestContext>();
            services.AddSingleton<ITrustRequestContext>(Context);
            _provider = services.BuildServiceProvider();
            foreach (var hosted in _provider.GetServices<IHostedService>().OfType<TrustRulesStartup>())
            {
                hosted.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
            }

            if (mode is { } m)
            {
                var rules = Get<ZoneRuleSetProvider>();
                rules.Save(rules.Active with { EnabledFactors = FactorSet.Of(FactorId.A, FactorId.B, FactorId.C), Enforcement = m }, null);
                rules.Reload();
            }

            Zones = Get<IZoneAuthorizer>();
            Spy = new SpyAuthorizer(authorizer ?? Zones);
            Gate = new ControlPlaneGate(Get<AssistantService>(), Audit, Get<Core.Approvals.ApprovalsService>(), Get<Core.Snapshots.SnapshotService>(), Get<AssistantEventBus>(), Spy);
        }

        public FakeTrustRequestContext Context { get; } = new() { Place = Place.Casa };

        public Core.Storage.AssistantDataPaths Paths => Get<Core.Storage.AssistantDataPaths>();

        public AuditLedger Audit => Get<AuditLedger>();

        public IZoneAuthorizer Zones { get; }

        public SpyAuthorizer Spy { get; }

        public ControlPlaneGate Gate { get; }

        public int Performed => Volatile.Read(ref _performed);

        public T Get<T>()
            where T : notnull => _provider.GetRequiredService<T>();

        public Task<object?> Perform()
        {
            Interlocked.Increment(ref _performed);
            return Task.FromResult<object?>("ok");
        }

        public async Task<OperationProof> ProveAsync(string text)
        {
            var engine = Get<ITrustEngine>();
            var challenge = engine.IssueChallenge(text);
            ProofResult? last = null;
            foreach (var factor in new[] { FactorId.A, FactorId.B })
            {
                last = await engine.SubmitProofAsync(new FactorProof(factor, challenge.ChallengeId, new byte[] { 1 }), CancellationToken.None);
            }

            return last!.Operation!;
        }

        public void Dispose()
        {
            _provider.Dispose();
            TestDirectories.DeleteRecursive(_root);
        }
    }
}
