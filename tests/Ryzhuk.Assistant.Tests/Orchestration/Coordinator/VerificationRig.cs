using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD8 support: the real goal service, orchestrator and executor ledger (fake provider) under a real coordinator store, journal and reconciler.</summary>
internal sealed class VerificationRig : IDisposable
{
    public VerificationRig()
    {
        Exec = new ExecutorRig();
        Exec.Credentials.Set("anthropic.token", ExecutorRig.Key);
        Exec.AllowSpend();
        Goals = new GoalService(new GoalStore(Exec.Paths), Exec.Audit, Exec.Time);
        Orchestrator = new Orchestrator(Goals, Exec.Service, Stop, Exec.Audit);
        Store = new CoordinatorStore(Exec.Paths);
        Journal = new CoordinatorJournal(Exec.Paths, Exec.Time);
        Runner = new CallCountingRunner(new OrchestratorStepRunner(Orchestrator, Exec.Service));
        Verification = new CoordinatorVerification(Orchestrator, Store, Journal, Goals, Exec.Audit);
        Reconciler = new CoordinatorReconciler(Store, Journal, Runner, Cards, Stop, Exec.Time, new CoordinatorCostLedger(Exec.Paths, Exec.Time, Store), new CoordinatorEscrow(Exec.Paths, new UsageGuard(Exec.Paths, Exec.Audit, Exec.Time), Exec.Time), Verification);
        Reconciler.RecoverAsync(CancellationToken.None).GetAwaiter().GetResult(); // as in production: recovery runs before any tick
    }

    public ExecutorRig Exec { get; }

    public GoalService Goals { get; }

    public CapabilityEmergencyStop Stop { get; } = new();

    public FakeCards Cards { get; } = new();

    public Orchestrator Orchestrator { get; }

    public CoordinatorStore Store { get; }

    public CoordinatorJournal Journal { get; }

    public CallCountingRunner Runner { get; }

    public CoordinatorVerification Verification { get; }

    public CoordinatorReconciler Reconciler { get; }

    public static ActionOrigin Owner => ExecutorRig.Owner;

    public void Dispose()
    {
        Exec.Dispose();
        SqliteConnection.ClearAllPools();
    }

    /// <summary>An approved, active run over a real goal; each spec is <c>name</c> or <c>name>dependency</c> and every name becomes a real activity.</summary>
    public CoordinatorRun Run(params string[] specs)
    {
        var goal = Goals.CreateGoal(new NewGoal("Ottenere il primo cliente", 100, 10, "clienti", "pezzi", ["contratto firmato"]));
        var ids = specs.Select(s => s.Split('>')[0]).ToDictionary(n => n, n => Goals.AddActivity(new NewActivity(goal.Id, "Ricerca " + n, NextAction: "Elenca tre fonti")).Id);
        var inputs = specs.Select(s =>
        {
            var parts = s.Split('>');
            return new CoordinatorNodeInput(ids[parts[0]], NodeKinds.Research, parts.Skip(1).Select(d => ids[d]).ToArray(), parts[0], NodeRisks.Medium);
        }).ToArray();
        var run = Store.CreateRun(goal.Id, "internal", inputs, Exec.Time.GetUtcNow())!;
        Journal.Append(run.Id, null, JournalEvents.RunCreated, new JournalData());
        Assert.True(Store.TrySetRunState(run.Id, RunStates.Proposed, RunStates.AwaitingPlan));
        Assert.True(Store.TrySetRunState(run.Id, RunStates.AwaitingPlan, RunStates.Active));
        foreach (var node in Store.Nodes(run.Id))
        {
            Assert.True(Store.TrySetNodeState(node.Id, NodeStates.Proposed, NodeStates.Ready));
        }

        Journal.Append(run.Id, null, JournalEvents.PlanApproved, new JournalData(Code: CoordinatorApprovalChannel.Code(OriginChannel.AssistantOwnerSession), PlanVersion: run.PlanVersion));
        return Store.GetRun(run.Id)!;
    }

    public Task<TickResult> TickAsync(CoordinatorRun run) => Reconciler.TickAsync(run.Id, CancellationToken.None);

    public CoordinatorNode Node(CoordinatorRun run, int index) => Store.Nodes(run.Id)[index];

    public string ActivityStatus(CoordinatorRun run, CoordinatorNode node) => Goals.ListActivities(run.GoalId).Single(a => a.Id == node.ActivityId).Status;

    /// <summary>The executor run the node's latest step recorded (its <c>run_ref_recorded</c> row).</summary>
    public string RunRefOf(CoordinatorNode node) =>
        Journal.All(node.RunId).Last(e => e.NodeId == node.Id && e.Event == JournalEvents.NodeState && e.Data.Code == "run_ref_recorded").Data.Ref!;

    public Task<NodeVerdict> SubmitAsync(CoordinatorNode node, string verdict, ActionOrigin? origin = null, CancellationToken ct = default) =>
        Verification.SubmitAsync(node.Id, verdict, origin ?? Owner, ct);

    public int NodeStateRows(CoordinatorRun run, string code) => Journal.All(run.Id).Count(e => e.Event == JournalEvents.NodeState && e.Data.Code == code);

    /// <summary>Makes every <c>node_state</c> journal insert fail (a broken journal), or lifts it.</summary>
    public void BreakNodeStateJournal(bool broken)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = Exec.Paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        if (broken)
        {
            command.CommandText = "CREATE TRIGGER fail_node_state BEFORE INSERT ON coord_journal WHEN NEW.event = 'node_state' BEGIN SELECT RAISE(ABORT, 'journal unavailable'); END";
        }
        else
        {
            command.CommandText = "DROP TRIGGER fail_node_state";
        }

        command.ExecuteNonQuery();
    }

    /// <summary>Counts the real delegations of the coordinator.</summary>
    internal sealed class CallCountingRunner(ICoordinatorStepRunner inner) : ICoordinatorStepRunner
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<StepOutcome> RunAsync(CoordinatorStepRequest request, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return inner.RunAsync(request, ct);
        }

        public Task<StepOutcome?> QueryAsync(string idemKey, CancellationToken ct) => inner.QueryAsync(idemKey, ct);

        public Task<StepOutcome?> ResultAsync(string runRef, CancellationToken ct) => inner.ResultAsync(runRef, ct);
    }
}
