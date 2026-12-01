using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Explain;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Approvals;

/// <summary>FEATS2-A criteria 1 and 2: the owner's approve/deny audit lines carry the decision time, and the risk label goes in the risk_class field.</summary>
public sealed class ApprovalDecisionTimingTests : IDisposable
{
    // Far in the future so the real-clock expiry checks of the service never trip on the injected clock.
    private static readonly DateTimeOffset T0 = new(2099, 1, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-decide-ms-" + Guid.NewGuid().ToString("n"));
    private readonly TestClock _clock = new(T0);
    private readonly AssistantDataPaths _paths;
    private readonly ApprovalStore _store;
    private readonly AuditLedger _audit;
    private readonly ApprovalsService _service;

    public ApprovalDecisionTimingTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(Path.Combine(_root, "data"), Path.Combine(_root, "missions"));
        _store = new ApprovalStore(_paths);
        _audit = new AuditLedger(_paths);
        _service = new ApprovalsService(_store, _audit, new AssistantEventBus(), _clock);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private AuditRecord Single(string action) => Assert.Single(_audit.ReadAll(), r => r.Action == action);

    [Fact]
    public async Task Approve_writes_decide_ms_from_injected_clock()
    {
        _service.RegisterHandler("legacy_kind", (_, _) => Task.FromResult<object?>("ok"));
        var legacy = _service.Enqueue(ApprovalKind.Approval, "plain:1", "", "test", "reason", "legacy_kind", "{}", false);
        _clock.Advance(TimeSpan.FromMilliseconds(2500));
        await _service.ApproveAsync(legacy.Id, null, null, CancellationToken.None);
        Assert.Equal($"id={legacy.Id} decide_ms=2500 resource=plain:1", Single("approval_approve").Detail);

        // Claim-before-execute and strict paths share the claim tail: the item is presented at the advanced time.
        _service.RegisterIdentifiedHandler("claim_kind", (_, _, _) => Task.FromResult<object?>("ok"), claimBeforeExecute: true);
        var claim = _service.Enqueue(ApprovalKind.Approval, "plain:2", "", "test", "reason", "claim_kind", "{}", false);
        _clock.Advance(TimeSpan.FromSeconds(7));
        await _service.ApproveAsync(claim.Id, null, null, CancellationToken.None);
        Assert.Equal($"id={claim.Id} decide_ms=7000 resource=plain:2", Assert.Single(_audit.ReadAll(), r => r.Action == "approval_approve" && r.Detail.Contains(claim.Id, StringComparison.Ordinal)).Detail);

        _service.RegisterHashProvider("strict_res", _ => "h1", strict: true);
        _service.RegisterHandler("strict_kind", (_, _) => Task.FromResult<object?>("ok"));
        var strict = _service.Enqueue(ApprovalKind.Approval, "strict_res:9", "h1", "test", "reason", "strict_kind", "{}", false);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await _service.ApproveAsync(strict.Id, null, null, CancellationToken.None);
        Assert.Equal($"id={strict.Id} decide_ms=60000 resource=strict_res:9", Assert.Single(_audit.ReadAll(), r => r.Action == "approval_approve" && r.Detail.Contains(strict.Id, StringComparison.Ordinal)).Detail);
    }

    [Fact]
    public void Deny_writes_decide_ms_strict_and_legacy()
    {
        var legacy = _service.Enqueue(ApprovalKind.Approval, "plain:3", "", "test", "reason", "legacy_kind", "{}", false);
        _clock.Advance(TimeSpan.FromMilliseconds(1234));
        _service.Deny(legacy.Id);
        Assert.Equal($"id={legacy.Id} decide_ms=1234 resource=plain:3", Single("approval_deny").Detail);

        _service.RegisterHashProvider("strict_res", _ => "h1", strict: true);
        var strict = _service.Enqueue(ApprovalKind.Approval, "strict_res:4", "h1", "test", "reason", "strict_kind", "{}", false);
        _clock.Advance(TimeSpan.FromSeconds(3));
        _service.Deny(strict.Id);
        Assert.Equal($"id={strict.Id} decide_ms=3000 resource=strict_res:4", Assert.Single(_audit.ReadAll(), r => r.Action == "approval_deny" && r.Detail.Contains(strict.Id, StringComparison.Ordinal)).Detail);
    }

    [Fact]
    public async Task Unparsable_created_at_writes_unknown()
    {
        _service.RegisterHandler("legacy_kind", (_, _) => Task.FromResult<object?>("ok"));
        foreach (var id in new[] { "appr-bad-1", "appr-bad-2" })
        {
            _store.Insert(new ApprovalRecord
            {
                Id = id,
                Kind = ApprovalKind.Approval,
                ResourceRef = "plain:" + id,
                State = ApprovalState.Pending,
                RequestedBy = "test",
                Reason = "reason",
                CreatedAt = "not-a-date",
                ExpiresAt = T0.AddDays(1).ToString("O"),
                ActionKind = "legacy_kind",
                PayloadJson = "{}",
            });
        }

        await _service.ApproveAsync("appr-bad-1", null, null, CancellationToken.None);
        _service.Deny("appr-bad-2");

        Assert.Equal("id=appr-bad-1 decide_ms=unknown resource=plain:appr-bad-1", Single("approval_approve").Detail);
        Assert.Equal("id=appr-bad-2 decide_ms=unknown resource=plain:appr-bad-2", Single("approval_deny").Detail);
    }

    [Fact]
    public async Task Risk_class_round_trips_and_reaches_audit_field()
    {
        _service.RegisterHandler("legacy_kind", (_, _) => Task.FromResult<object?>("ok"));
        var risky = _service.Enqueue(ApprovalKind.Approval, "plain:5", "", "test", "reason", "legacy_kind", "{}", false, riskClass: RiskClass.G3ControlledChange);
        var unknown = _service.Enqueue(ApprovalKind.Approval, "plain:6", "", "test", "reason", "legacy_kind", "{}", false);

        Assert.Equal(RiskClass.G3ControlledChange, _store.Get(risky.Id)!.RiskClass);
        Assert.Null(_store.Get(unknown.Id)!.RiskClass);
        Assert.Equal(T0.ToString("O"), _store.Get(risky.Id)!.CreatedAt);

        await _service.ApproveAsync(risky.Id, null, null, CancellationToken.None);
        _service.Deny(unknown.Id);

        var approve = Single("approval_approve");
        Assert.Equal("g3", approve.RiskClass);
        Assert.DoesNotContain("g3", approve.Detail, StringComparison.Ordinal);
        Assert.Equal("", Single("approval_deny").RiskClass);
    }

    [Fact]
    public async Task Decision_time_is_taken_before_handler_runs()
    {
        _service.RegisterHandler("legacy_kind", (_, _) =>
        {
            _clock.Advance(TimeSpan.FromSeconds(10));
            return Task.FromResult<object?>("ok");
        });
        var item = _service.Enqueue(ApprovalKind.Approval, "plain:7", "", "test", "reason", "legacy_kind", "{}", false);
        _clock.Advance(TimeSpan.FromSeconds(1));

        // The snapshot (beforeExecute) and the handler both take time: neither belongs to the owner's decision.
        await _service.ApproveAsync(item.Id, null, _ => { _clock.Advance(TimeSpan.FromSeconds(5)); return Task.CompletedTask; }, CancellationToken.None);

        Assert.Equal($"id={item.Id} decide_ms=1000 resource=plain:7", Single("approval_approve").Detail);
    }

    [Fact]
    public async Task Decide_ms_is_second_token_and_explanation_still_finds_subject()
    {
        _service.RegisterHandler("legacy_kind", (_, _) => Task.FromResult<object?>("ok"));
        var forged = _service.Enqueue(ApprovalKind.Approval, new string('x', 700) + " decide_ms=1", "", "test", "reason", "legacy_kind", "{}", false);
        var denied = _service.Enqueue(ApprovalKind.Approval, "plain:8", "", "test", "reason", "legacy_kind", "{}", false);
        _clock.Advance(TimeSpan.FromSeconds(10));
        await _service.ApproveAsync(forged.Id, null, null, CancellationToken.None);
        _service.Deny(denied.Id);

        foreach (var action in new[] { "approval_approve", "approval_deny" })
        {
            var detail = Single(action).Detail;
            Assert.Matches("^id=appr-[0-9a-f]{32} decide_ms=10000 resource=", detail);
            Assert.True(detail.Length <= 600, detail.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var explain = new ExplanationService(new MissionStore(_paths), _store, _audit);
        Assert.Equal("approval_approve", Assert.Single(explain.Explain("approval", forged.Id)!.Steps).Action);
        Assert.Equal("approval_deny", Assert.Single(explain.Explain("approval", denied.Id)!.Steps).Action);
    }
}
