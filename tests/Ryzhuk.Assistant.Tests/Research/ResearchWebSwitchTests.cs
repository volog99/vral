using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Storage;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Tests.Research;

/// <summary>
/// TASK-045c slice 1: the owner's research.web switch over the real file approval store, the real policy and the real fetcher
/// decision (<see cref="SafeWebFetcher.IsResearchAllowed"/>). Nothing here fetches a page.
/// </summary>
public sealed class ResearchWebSwitchTests : IDisposable
{
    private const string Other = "ryzhuk-assistant";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-research-switch-" + Guid.NewGuid().ToString("N"));
    private readonly AssistantDataPaths _paths;
    private readonly FileCapabilityApprovalStore _approvals;
    private readonly CapabilityEmergencyStop _emergencyStop = new();
    private readonly AuditLedger _audit;
    private readonly ResearchWebSwitch _switch;
    private readonly SafeWebFetcher _fetcher;

    public ResearchWebSwitchTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _approvals = new FileCapabilityApprovalStore(_paths);
        _audit = new AuditLedger(_paths);
        _switch = new ResearchWebSwitch(_approvals, _emergencyStop, _audit);
        _fetcher = new SafeWebFetcher(
            new WebFetchOptions(),
            new PersistentCapabilityPolicy(_approvals),
            _emergencyStop,
            _audit,
            _paths,
            new SystemWebHostResolver(),
            new NetworkInterfaceLocalAddressProvider());
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private string ApprovalsFile => Path.Combine(_root, "capability-approvals.json");

    private byte[]? ApprovalsBytes() => File.Exists(ApprovalsFile) ? File.ReadAllBytes(ApprovalsFile) : null;

    private AuditRecord[] SwitchAudit() => _audit.ReadAll().Where(r => r.Action.StartsWith("capability.research_web.", StringComparison.Ordinal)).ToArray();

    private CapabilityApproval Approved(string actor)
    {
        var approval = _approvals.Create(new CapabilityRequest(CapabilityIds.ResearchWeb, actor, SafeWebFetcher.ApprovalReason));
        Assert.True(_approvals.Approve(approval.ApprovalId, "owner"));
        return approval;
    }

    [Fact]
    public void FreshStoreIsOffAndTheFetcherAgrees()
    {
        var state = _switch.GetState();

        Assert.False(state.Enabled);
        Assert.False(state.EmergencyStop);
        Assert.Null(state.EnabledAt);
        Assert.False(_fetcher.IsResearchAllowed("owner"));
        Assert.Null(ApprovalsBytes());
    }

    [Fact]
    public void EnableApprovesExactlyTheRequestTheFetcherEvaluates()
    {
        var change = _switch.Set(enabled: true);

        Assert.Equal(ResearchWebOutcome.Enabled, change.Outcome);
        Assert.True(change.State.Enabled);
        Assert.NotNull(change.State.EnabledAt);
        Assert.True(_fetcher.IsResearchAllowed("owner"));
        Assert.True(_approvals.IsApproved(ResearchWebSwitch.OwnerRequest));
        Assert.Equal(ResearchWebSwitch.OwnerRequest, ResearchWebSwitch.RequestFor("owner"));
        Assert.False(_fetcher.IsResearchAllowed(Other));
        Assert.False(_approvals.IsApproved(ResearchWebSwitch.RequestFor(Other)));
    }

    [Fact]
    public void EnableTwiceCreatesOneApprovalAndOneAuditEntry()
    {
        _switch.Set(enabled: true);
        var bytes = ApprovalsBytes();

        var again = _switch.Set(enabled: true);

        Assert.Equal(ResearchWebOutcome.Unchanged, again.Outcome);
        Assert.True(again.State.Enabled);
        Assert.Equal(bytes, ApprovalsBytes());
        var entry = Assert.Single(SwitchAudit());
        Assert.Equal("capability.research_web.enabled", entry.Action);
    }

    [Fact]
    public void ConcurrentEnablesCreateOneApproval()
    {
        Parallel.For(0, 16, _ => _switch.Set(enabled: true));

        Assert.Single(SwitchAudit());
        Assert.Single(System.Text.Json.JsonDocument.Parse(ApprovalsBytes()!).RootElement.EnumerateArray());
    }

    [Fact]
    public void DisableRevokesEveryApprovalOfTheCapabilityWhatEverTheActor()
    {
        _switch.Set(enabled: true);
        Approved(Other);
        var unrelated = _approvals.Create(new CapabilityRequest("fs.read", "owner", "unrelated"));
        Assert.True(_approvals.Approve(unrelated.ApprovalId, "owner"));
        Assert.True(_fetcher.IsResearchAllowed(Other));

        var change = _switch.Set(enabled: false);

        Assert.Equal(ResearchWebOutcome.Disabled, change.Outcome);
        Assert.False(change.State.Enabled);
        Assert.False(_fetcher.IsResearchAllowed("owner"));
        Assert.False(_fetcher.IsResearchAllowed(Other));
        Assert.True(_approvals.IsApproved(new CapabilityRequest("fs.read", "owner", "unrelated")));
        var disabled = SwitchAudit().Last();
        Assert.Equal("capability.research_web.disabled", disabled.Action);
        Assert.Equal("revoked=2", disabled.Detail);
    }

    [Fact]
    public void DisableWhenOffChangesNothingAndWritesNoAudit()
    {
        _switch.Set(enabled: true);
        _switch.Set(enabled: false);
        var bytes = ApprovalsBytes();
        var entries = SwitchAudit().Length;

        var again = _switch.Set(enabled: false);

        Assert.Equal(ResearchWebOutcome.Unchanged, again.Outcome);
        Assert.Equal(bytes, ApprovalsBytes());
        Assert.Equal(entries, SwitchAudit().Length);
    }

    [Fact]
    public void EnableIsRefusedUnderTheEmergencyStopAndCreatesNothing()
    {
        _emergencyStop.Engage();

        var change = _switch.Set(enabled: true);

        Assert.Equal(ResearchWebOutcome.BlockedByEmergencyStop, change.Outcome);
        Assert.False(change.State.Enabled);
        Assert.True(change.State.EmergencyStop);
        Assert.Null(ApprovalsBytes());
        Assert.Empty(SwitchAudit());
    }

    [Fact]
    public void DisableStillWorksUnderTheEmergencyStop()
    {
        _switch.Set(enabled: true);
        _emergencyStop.Engage();

        var change = _switch.Set(enabled: false);

        Assert.Equal(ResearchWebOutcome.Disabled, change.Outcome);
        _emergencyStop.Reset();
        Assert.False(_fetcher.IsResearchAllowed("owner"));
    }

    [Fact]
    public void AuditEntriesCarryOnlyIdsAndCounts()
    {
        var created = _switch.Set(enabled: true);
        _switch.Set(enabled: false);

        var entries = SwitchAudit();
        Assert.Equal(2, entries.Length);
        Assert.All(entries, e =>
        {
            Assert.Equal("owner", e.Actor);
            Assert.Equal("ok", e.Outcome);
            Assert.Equal(CapabilityIds.ResearchWeb, e.Capability);
            Assert.Equal("", e.Reason);
        });
        Assert.Matches("^approval=[0-9a-f]{32}$", entries[0].Detail);
        Assert.Equal("revoked=1", entries[1].Detail);
        Assert.NotNull(created.State.EnabledAt);
    }

    [Fact]
    public void EnableFailsClosedWhenTheAuditWriteFails()
    {
        // A write-denied/full data root: the ledger write throws (a directory sits where the file must be) and so would any
        // compensating revoke after the fact, so the switch must never have approved anything before the audit succeeded.
        Directory.CreateDirectory(_paths.AuditLogPath);
        var failing = new ResearchWebSwitch(new ApproveFailsStore(_approvals, approveOk: true, revokeThrows: true), _emergencyStop, _audit);

        Assert.ThrowsAny<Exception>(() => failing.Set(enabled: true));

        Assert.False(_approvals.IsApproved(ResearchWebSwitch.OwnerRequest));
        Assert.False(_fetcher.IsResearchAllowed("owner"));
        Assert.False(_switch.GetState().Enabled);
    }

    [Fact]
    public void EnableFailsClosedWhenTheApprovalCannotBeRecordedAfterTheAudit()
    {
        var failing = new ResearchWebSwitch(new ApproveFailsStore(_approvals, approveOk: false, revokeThrows: false), _emergencyStop, _audit);

        Assert.Throws<InvalidOperationException>(() => failing.Set(enabled: true));

        Assert.False(_approvals.IsApproved(ResearchWebSwitch.OwnerRequest));
        Assert.False(_fetcher.IsResearchAllowed("owner"));
    }

    private sealed class ApproveFailsStore(ICapabilityApprovalStore inner, bool approveOk, bool revokeThrows) : ICapabilityApprovalStore
    {
        public CapabilityApproval Create(CapabilityRequest request, TimeSpan? lifetime = null) => inner.Create(request, lifetime);

        public bool Approve(string approvalId, string decidedBy) => approveOk && inner.Approve(approvalId, decidedBy);

        public bool Revoke(string approvalId, string decidedBy) =>
            revokeThrows ? throw new IOException("data root is write-denied") : inner.Revoke(approvalId, decidedBy);

        public int RevokeAll(string capabilityId, string decidedBy) => inner.RevokeAll(capabilityId, decidedBy);

        public bool IsApproved(CapabilityRequest request) => inner.IsApproved(request);

        public CapabilityApproval? FindApproved(CapabilityRequest request) => inner.FindApproved(request);

        public IReadOnlyList<CapabilityApproval> ListPending() => inner.ListPending();
    }

    [Fact]
    public void RevokeAllWritesNothingWhenNothingMatches()
    {
        Approved(Other);
        var bytes = ApprovalsBytes();

        Assert.Equal(0, _approvals.RevokeAll("fs.read", "owner"));

        Assert.Equal(bytes, ApprovalsBytes());
    }

    [Fact]
    public void RevokeAllSkipsPendingExpiredAndAlreadyRevokedRows()
    {
        var revoked = Approved("a");
        Assert.True(_approvals.Revoke(revoked.ApprovalId, "owner"));
        var expired = _approvals.Create(new CapabilityRequest(CapabilityIds.ResearchWeb, "b", SafeWebFetcher.ApprovalReason), TimeSpan.FromMilliseconds(1));
        Assert.True(_approvals.Approve(expired.ApprovalId, "owner"));
        _approvals.Create(new CapabilityRequest(CapabilityIds.ResearchWeb, "c", SafeWebFetcher.ApprovalReason));
        Approved("d");
        Thread.Sleep(20);

        Assert.Equal(1, _approvals.RevokeAll(CapabilityIds.ResearchWeb, "owner"));
    }
}
