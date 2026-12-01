using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Commercial;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Commercial;

/// <summary>TASK-047b: the commercial register. The state machine is a table, the event history is append-only, a failed write leaves nothing behind.</summary>
public sealed class CommercialStoreTests : IDisposable
{
    private readonly CommercialFixture _f = new();

    public void Dispose() => _f.Dispose();

    [Theory]
    [InlineData("new", "contacted", true)]
    [InlineData("new", "lost", true)]
    [InlineData("new", "replied", false)]
    [InlineData("new", "converted", false)]
    [InlineData("new", "new", false)]
    [InlineData("contacted", "replied", true)]
    [InlineData("contacted", "converted", true)]
    [InlineData("contacted", "lost", true)]
    [InlineData("contacted", "new", false)]
    [InlineData("contacted", "contacted", false)]
    [InlineData("replied", "converted", true)]
    [InlineData("replied", "lost", true)]
    [InlineData("replied", "contacted", false)]
    [InlineData("replied", "new", false)]
    [InlineData("converted", "lost", false)]
    [InlineData("converted", "replied", false)]
    [InlineData("converted", "new", false)]
    [InlineData("lost", "contacted", false)]
    [InlineData("lost", "converted", false)]
    [InlineData("lost", "lost", false)]
    [InlineData("bogus", "lost", false)]
    [InlineData("new", "bogus", false)]
    public void Pipeline_only_moves_forward(string from, string to, bool allowed) => Assert.Equal(allowed, ProspectStatuses.CanMove(from, to));

    [Fact]
    public void Events_are_append_only_and_hold_ids_only()
    {
        var (experiment, offer, prospect, draft) = _f.Seed();

        var history = _f.Store.History(experiment.Id);
        Assert.Equal(["offer_added", "prospect_added", "draft_added"], history.Select(h => h.Event).ToArray());
        Assert.Contains(prospect.Id, history[1].Detail, StringComparison.Ordinal);
        Assert.Contains(offer.Id, history[2].Detail, StringComparison.Ordinal);
        Assert.Contains(draft.Id, history[2].Detail, StringComparison.Ordinal);

        var update = Assert.Throws<SqliteException>(() => Exec("UPDATE commercial_events SET detail = 'x'"));
        Assert.Contains("append-only", update.Message, StringComparison.Ordinal);
        var delete = Assert.Throws<SqliteException>(() => Exec("DELETE FROM commercial_events"));
        Assert.Contains("append-only", delete.Message, StringComparison.Ordinal);
        Assert.Equal(3, _f.Store.History(experiment.Id).Count);
    }

    [Fact]
    public void A_replayed_id_is_rejected_and_leaves_no_event()
    {
        var (experiment, offer, _, _) = _f.Seed();
        var events = _f.Store.History(experiment.Id).Count;

        Assert.Throws<SqliteException>(() => _f.Store.InsertOffer(offer, _f.Clock.GetUtcNow(), CommercialActors.Assistant));

        Assert.Equal(events, _f.Store.History(experiment.Id).Count);
        Assert.Single(_f.Store.ListOffers(experiment.Id));
    }

    [Fact]
    public void Reopening_the_database_keeps_the_rows_and_the_triggers()
    {
        var (experiment, _, prospect, draft) = _f.Seed();

        var reopened = new CommercialStore(_f.Paths, _f.ExperimentStore);

        Assert.Equal(prospect.Address, reopened.GetProspect(prospect.Id)!.Address);
        Assert.Equal(draft.Body, reopened.GetDraft(draft.Id)!.Body);
        Assert.Equal(3, reopened.History(experiment.Id).Count);
        Assert.Throws<SqliteException>(() => Exec("DELETE FROM commercial_events"));
    }

    [Fact]
    public void A_throwing_change_stores_nothing()
    {
        var (experiment, _, prospect, _) = _f.Seed();
        var events = _f.Store.History(experiment.Id).Count;

        Assert.Throws<CommercialException>(() => _f.Store.MutateProspect(prospect.Id, "boom", "owner", _f.Clock.GetUtcNow(), _ => throw new CommercialException("invalid_state", "no")));
        Assert.Throws<IOException>(() => _f.Store.MutateProspect(prospect.Id, "boom", "owner", _f.Clock.GetUtcNow(), p => p with { Status = ProspectStatuses.Lost }, _ => throw new IOException("audit down")));

        Assert.Equal(ProspectStatuses.New, _f.Store.GetProspect(prospect.Id)!.Status);
        Assert.Equal(events, _f.Store.History(experiment.Id).Count);
        Assert.Null(_f.Store.MutateProspect("pro-ffffffffffff", "x", "owner", _f.Clock.GetUtcNow(), p => p));
    }

    [Fact]
    public void Retention_deletes_prospects_and_drafts_of_old_closed_experiments_only()
    {
        var (closed, offer, prospect, draft) = _f.Seed();
        _f.Experiments.Close(closed.Id, "kill", Ryzhuk.Assistant.Core.OpportunityExperiments.ExperimentActors.Owner);
        _f.Opps.Statuses["opp-000000000002"] = "shortlisted";
        var open = _f.ApprovedExperiment("opp-000000000002");
        var openProspect = _f.NewProspect(open.Id, "aperto@esperimento.example");
        _f.Clock.Advance(TimeSpan.FromDays(10));
        var cutoff = _f.Clock.GetUtcNow().AddDays(-5); // after the closing, before nothing else

        Assert.Equal(2, _f.Store.CountClosedBefore(cutoff)); // one prospect + one draft
        Assert.Equal(0, _f.Store.CountClosedBefore(_f.Clock.GetUtcNow().AddDays(-20))); // the experiment closed later than this cutoff
        Assert.Equal(2, _f.Store.DeleteClosedBefore(cutoff));

        Assert.Null(_f.Store.GetProspect(prospect.Id));
        Assert.Null(_f.Store.GetDraft(draft.Id));
        Assert.Equal(openProspect.Id, _f.Store.GetProspect(openProspect.Id)!.Id);
        Assert.Equal(offer.Id, _f.Store.GetOffer(offer.Id)!.Id);
        Assert.NotEmpty(_f.Store.History(closed.Id)); // events carry ids only and stay
        Assert.Equal(0, _f.Store.DeleteClosedBefore(cutoff));
    }

    private void Exec(string sql)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _f.Paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
#pragma warning disable CA2100 // test helper: the SQL is a literal written in the calling test
        command.CommandText = sql;
#pragma warning restore CA2100
        command.ExecuteNonQuery();
    }
}
