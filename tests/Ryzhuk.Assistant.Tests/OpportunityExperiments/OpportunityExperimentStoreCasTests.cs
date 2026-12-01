using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OpportunityExperiments;

/// <summary>TRUST10B3: the updated_at compare-and-swap of the experiment and action approve is a clause of the UPDATE itself, tested with callbacks that never throw (no service hash check in front of it).</summary>
public sealed class OpportunityExperimentStoreCasTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-experiment-cas-" + Guid.NewGuid().ToString("n"));
    private readonly OpportunityExperimentStore _store;

    public OpportunityExperimentStoreCasTests()
    {
        Directory.CreateDirectory(_root);
        _store = new OpportunityExperimentStore(new AssistantDataPaths(_root));
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private OpportunityExperiment Proposed() => _store.Insert(
        new ExperimentInput("gol-000000000001", "opp-000000000001", "Un mini-template si vende", "EUR incassati", 500, 100, T0.AddDays(30), ["Nessuna risposta"],
            [new ExperimentStep(0, "Pagare l'inserzione", "manual", 40, "Online", "spend")]),
        ExperimentActors.Assistant, T0);

    [Fact]
    public void ExperimentStore_Approve_StaleContent_Refuses()
    {
        var experiment = Proposed();
        var stale = T0.AddSeconds(-1);

        var refused = Assert.Throws<ExperimentContentChangedException>(() =>
            _store.Mutate(experiment.Id, "approved", string.Empty, ExperimentActors.Owner, T0.AddSeconds(5), e => e with { Status = ExperimentStatuses.Approved }, expectedUpdatedAt: stale));

        Assert.NotNull(refused);
        var after = _store.Get(experiment.Id)!;
        Assert.Equal((ExperimentStatuses.Proposed, experiment.UpdatedAt), (after.Status, after.UpdatedAt));
        Assert.Single(_store.History(experiment.Id));

        var approved = _store.Mutate(experiment.Id, "approved", string.Empty, ExperimentActors.Owner, T0.AddSeconds(5), e => e with { Status = ExperimentStatuses.Approved }, expectedUpdatedAt: experiment.UpdatedAt);
        Assert.Equal(ExperimentStatuses.Approved, approved!.Status);
    }

    [Fact]
    public void ExperimentStore_DecideAction_StaleContent_Refuses()
    {
        var experiment = Proposed();
        _store.Mutate(experiment.Id, "approved", string.Empty, ExperimentActors.Owner, T0.AddSeconds(1), e => e with { Status = ExperimentStatuses.Approved });
        var action = _store.AddAction(experiment.Id, T0.AddSeconds(2), ExperimentActors.Assistant, e => new ExperimentAction(
            OpportunityExperimentStore.NewActionId(), e.Id, 0, ExperimentActionKinds.Spend, 10, "Motivo", "Beneficio", ExperimentActionStatuses.Pending, null, ExperimentActors.Assistant, null, T0.AddSeconds(2), T0.AddSeconds(2)))!.Value.Action;

        var refused = Assert.Throws<ExperimentContentChangedException>(() =>
            _store.DecideAction(action.Id, true, ExperimentActors.Owner, T0.AddSeconds(9), (_, _) => { }, expectedUpdatedAt: action.UpdatedAt.AddSeconds(-1)));

        Assert.NotNull(refused);
        Assert.Equal((ExperimentActionStatuses.Pending, 0.0), (_store.GetAction(action.Id)!.Status, _store.Get(experiment.Id)!.SpentEur));

        var decided = _store.DecideAction(action.Id, true, ExperimentActors.Owner, T0.AddSeconds(9), (_, _) => { }, expectedUpdatedAt: action.UpdatedAt);
        Assert.Equal(ExperimentActionStatuses.Approved, decided!.Value.Action.Status);
    }
}
