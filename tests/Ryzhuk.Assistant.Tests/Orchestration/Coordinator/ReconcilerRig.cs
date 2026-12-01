using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>Recording <see cref="ICoordinatorCards"/>; <see cref="Failure"/> makes Raise throw (the card is then not on screen).</summary>
internal sealed class FakeCards : ICoordinatorCards
{
    public List<string> Raised { get; } = [];

    public List<(string Code, string? NodeId, int Attempt)> Asks { get; } = [];

    public Exception? Failure { get; set; }

    public string Raise(string cardCode, string runId, string? nodeId, int attempt = 0)
    {
        if (Failure is { } failure)
        {
            throw failure;
        }

        Raised.Add(cardCode);
        Asks.Add((cardCode, nodeId, attempt));
        return "req-" + Raised.Count;
    }

    public bool Resolve(string cardCode, string runId, string? nodeId, string note) => false;

    public List<(string Code, string RunId)> Notices { get; } = [];

    public void Notify(string noticeCode, string runId) => Notices.Add((noticeCode, runId));
}

/// <summary>Store + journal + fake cards + emergency stop over a temp data dir (the production SQLite file).</summary>
internal sealed class ReconcilerRig : IDisposable
{
    public static readonly DateTimeOffset T0 = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-coord-rec-" + Guid.NewGuid().ToString("n"));

    private int _goals;

    /// <summary><paramref name="recover"/>: the startup recovery already ran (as in production, where the hosted loop recovers before any tick); false builds the not-yet-recovered state.</summary>
    public ReconcilerRig(bool recover = true)
    {
        Directory.CreateDirectory(_root);
        Paths = new AssistantDataPaths(_root);
        Clock = new TestClock(T0);
        Store = new CoordinatorStore(Paths);
        Journal = new CoordinatorJournal(Paths, Clock);
        Runner = new CountingStepRunner();
        Cards = new FakeCards();
        Stop = new CapabilityEmergencyStop();
        Ledger = new CoordinatorCostLedger(Paths, Clock, Store);
        Usage = new UsageGuard(Paths, new AuditLedger(Paths), Clock);
        Escrow = new CoordinatorEscrow(Paths, Usage, Clock);
        Reconciler = new CoordinatorReconciler(Store, Journal, Runner, Cards, Stop, Clock, Ledger, Escrow);
        if (recover)
        {
            Reconciler.RecoverAsync(CancellationToken.None).GetAwaiter().GetResult();
        }
    }

    public AssistantDataPaths Paths { get; }

    public TestClock Clock { get; }

    public CoordinatorStore Store { get; }

    public CoordinatorJournal Journal { get; }

    public CountingStepRunner Runner { get; }

    public FakeCards Cards { get; }

    public CapabilityEmergencyStop Stop { get; }

    public CoordinatorCostLedger Ledger { get; }

    public UsageGuard Usage { get; }

    public CoordinatorEscrow Escrow { get; }

    public CoordinatorReconciler Reconciler { get; }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    /// <summary>A run in <c>active</c> with a journaled <c>plan_approved</c>; each spec is <c>activity</c> or <c>activity>dependency</c>. Every node is <c>ready</c>.</summary>
    public CoordinatorRun ApprovedRun(params string[] specs)
    {
        var run = UnapprovedActiveRun(specs);
        Journal.Append(run.Id, null, JournalEvents.PlanApproved, new JournalData(Code: CoordinatorApprovalChannel.Code(OriginChannel.LocalCli), PlanVersion: run.PlanVersion));
        return run;
    }

    /// <summary>The hostile shape: run_created, then the store forced to <c>active</c> with no plan_approved row.</summary>
    public CoordinatorRun UnapprovedActiveRun(params string[] specs)
    {
        var inputs = specs.Select(s =>
        {
            var parts = s.Split('>');
            return new CoordinatorNodeInput(parts[0], NodeKinds.Research, parts.Skip(1).ToArray(), parts[0], NodeRisks.Medium);
        }).ToArray();
        var run = Store.CreateRun("g-" + Interlocked.Increment(ref _goals), "internal", inputs, T0)!;
        Journal.Append(run.Id, null, JournalEvents.RunCreated, new JournalData());
        Assert.True(Store.TrySetRunState(run.Id, RunStates.Proposed, RunStates.AwaitingPlan));
        Assert.True(Store.TrySetRunState(run.Id, RunStates.AwaitingPlan, RunStates.Active));
        foreach (var node in Store.Nodes(run.Id))
        {
            Assert.True(Store.TrySetNodeState(node.Id, NodeStates.Proposed, NodeStates.Ready));
        }

        return Store.GetRun(run.Id)!;
    }

    public CoordinatorNode Node(string runId, string activity) => Store.Nodes(runId).Single(n => n.ActivityId == activity);

    public JournalEntry LastStepFinished(string runId) => Journal.All(runId).Last(e => e.Event == JournalEvents.StepFinished);
}
