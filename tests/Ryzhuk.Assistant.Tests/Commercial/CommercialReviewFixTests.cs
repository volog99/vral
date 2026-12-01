using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Commercial;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Commercial;

/// <summary>TASK-047b1 review fixes: approval scope (H1), the commercial share of the action budget (M1), the in-transaction re-check (L2), redaction of prospect fields (L3), the idempotent rejected write (L4).</summary>
public sealed class CommercialReviewFixTests : IDisposable
{
    private readonly CommercialFixture _f = new();

    public void Dispose() => _f.Dispose();

    private CommercialService Svc => _f.Service;

    private static string CodeOf(Action act) => Assert.Throws<CommercialException>(act).Code;

    private sealed class Recording : IExperimentStepExecutor
    {
        public List<int> Ran { get; } = [];

        public Task<StepOutcome> ExecuteAsync(OpportunityExperiment experiment, ExperimentStep step, CancellationToken ct)
        {
            Ran.Add(step.Index);
            return Task.FromResult(new StepOutcome(StepOutcomeKind.Succeeded, "ok"));
        }
    }

    private sealed class NoNotifier : IExperimentNotifier
    {
        public void Notify(string experimentId, string reasonCode)
        {
        }
    }

    private sealed class Caps : IExperimentCaps
    {
        public int MaxIdenticalCalls => 3;
    }

    private ExperimentRunner Runner(Recording exec) => new(_f.Experiments, new ExperimentRunStore(_f.Paths), exec, new NoNotifier(), new Caps(), _f.Audit, _f.Clock,
        new ExperimentRunnerOptions { StepTimeout = TimeSpan.FromSeconds(30), HeartbeatInterval = TimeSpan.FromSeconds(1) });

    [Fact]
    public async Task H1_a_commercial_draft_approval_never_unblocks_the_runner_contact_step()
    {
        var (experiment, _, _, draft) = _f.Seed();
        var exec = new Recording();
        var runner = Runner(exec);
        Assert.True(runner.Start(experiment.Id, ExperimentActors.Owner));
        Assert.Equal(RunTick.Waiting, await runner.AdvanceAsync(experiment.Id));
        Assert.Equal([0], exec.Ran);

        var pending = Svc.RequestApproval(draft.Id, null, CommercialActors.Assistant);
        _f.Experiments.DecideAction(pending.ActionId!, true, ExperimentActors.Owner);
        Assert.Equal(RunTick.Waiting, await runner.AdvanceAsync(experiment.Id));
        Assert.Equal([0], exec.Ran);

        // Only the runner's own request, approved by the owner, runs the step.
        var own = _f.Experiments.Actions(experiment.Id).Single(a => a.RequestedBy == ExperimentActors.System);
        _f.Experiments.DecideAction(own.Id, true, ExperimentActors.Owner);
        await runner.AdvanceAsync(experiment.Id);
        Assert.Equal([0, 1], exec.Ran);
    }

    [Fact]
    public void M1_commercial_requests_have_their_own_cap_and_leave_room_for_the_runner()
    {
        var experiment = _f.ApprovedExperiment();
        var offer = _f.NewOffer(experiment.Id);
        for (var i = 0; i < CommercialService.MaxApprovalRequestsPerExperiment; i++)
        {
            var p = _f.NewProspect(experiment.Id, $"p{i}@x.example");
            var d = _f.NewDraft(experiment.Id, p, offer, "Testo numero " + i);
            var r = Svc.RequestApproval(d.Id, null, CommercialActors.Assistant);
            _f.Experiments.DecideAction(r.ActionId!, false, ExperimentActors.Owner);
        }

        var last = _f.NewProspect(experiment.Id, "ultimo@x.example");
        var extra = _f.NewDraft(experiment.Id, last, offer, "Testo in piu");
        Assert.Equal("approval_limit", CodeOf(() => Svc.RequestApproval(extra.Id, null, CommercialActors.Assistant)));
        Assert.Equal(DraftStatuses.Draft, _f.Store.GetDraft(extra.Id)!.Status);
        Assert.Equal(CommercialService.MaxApprovalRequestsPerExperiment, _f.Experiments.Actions(experiment.Id).Count);

        // The runner can still ask for its own steps.
        var own = _f.Experiments.RequestAction(experiment.Id, 1, ExperimentActionKinds.Contact, 0, "Scrivere ai primi clienti", "Risposta ricevuta", ExperimentActors.System);
        Assert.Equal(ExperimentActionStatuses.Pending, own.Status);
        Assert.True(CommercialService.MaxApprovalRequestsPerExperiment + OpportunityExperimentService.MaxSteps <= OpportunityExperimentStore.MaxActionsPerExperiment);
    }

    [Fact]
    public void L2_mark_sent_re_checks_the_authorisation_inside_the_write()
    {
        var (_, _, prospect, draft) = _f.SeedApproved();
        var reads = 0;

        // The first read (the outer check) still allows acting; from the next one on, the emergency stop is engaged.
        _f.Mode.Script = () => Interlocked.Increment(ref reads) == 1 ? AutonomyMode.Supervised : AutonomyMode.EmergencyStop;

        Assert.Equal("invalid_state", CodeOf(() => Svc.MarkSent(draft.Id, CommercialActors.Owner)));
        Assert.True(reads >= 2);
        _f.Mode.Script = null;
        Assert.Equal(DraftStatuses.PendingApproval, _f.Store.GetDraft(draft.Id)!.Status);
        Assert.Equal(ProspectStatuses.New, _f.Store.GetProspect(prospect.Id)!.Status);
        Assert.DoesNotContain(_f.Audit.ReadAll(), r => r.Action == "commercial.draft_sent");
    }

    [Fact]
    public void L3_prospect_fields_never_store_a_secret()
    {
        var experiment = _f.ApprovedExperiment();
        var secret = "ghp_" + new string('c', 36);

        var prospect = Svc.AddProspect(experiment.Id, "Rossi " + secret, ProspectChannels.Email, "info@rossi.example", "https://registro.example/rossi", CommercialActors.Assistant);
        Assert.DoesNotContain(secret, _f.Store.GetProspect(prospect.Id)!.Name, StringComparison.Ordinal);
        Assert.StartsWith("Rossi", _f.Store.GetProspect(prospect.Id)!.Name, StringComparison.Ordinal);

        Assert.Equal("invalid_field", CodeOf(() => Svc.AddProspect(experiment.Id, "Bianchi", ProspectChannels.Other, secret, "https://registro.example/b", CommercialActors.Assistant)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddProspect(experiment.Id, "Verdi", ProspectChannels.Email, "info@verdi.example", "https://registro.example/" + secret, CommercialActors.Assistant)));
        Assert.Single(_f.Store.ListProspects(experiment.Id));
        Assert.DoesNotContain(secret, _f.AuditText(), StringComparison.Ordinal);
    }

    [Fact]
    public void L4_the_rejected_write_happens_once_even_from_stale_reads()
    {
        var (experiment, _, _, draft) = _f.Seed();
        Svc.RequestApproval(draft.Id, null, CommercialActors.Assistant);
        var stale = _f.Store.GetDraft(draft.Id)!;
        _f.Experiments.DecideAction(stale.ActionId!, false, ExperimentActors.Owner);

        Assert.Equal(DraftStatuses.Rejected, Svc.Resolve(stale).Status);
        Assert.Equal(DraftStatuses.Rejected, Svc.Resolve(stale).Status);

        Assert.Single(_f.Store.History(experiment.Id), e => e.Event == "rejected");
        Assert.Single(_f.Audit.ReadAll(), r => r.Action == "commercial.draft_rejected");
    }

    [Fact]
    public async Task L4_concurrent_reads_of_a_denied_draft_write_rejected_once()
    {
        var (experiment, _, _, draft) = _f.Seed();
        Svc.RequestApproval(draft.Id, null, CommercialActors.Assistant);
        var stale = _f.Store.GetDraft(draft.Id)!;
        _f.Experiments.DecideAction(stale.ActionId!, false, ExperimentActors.Owner);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => Svc.Resolve(stale))));

        Assert.All(results, d => Assert.Equal(DraftStatuses.Rejected, d.Status));
        Assert.Single(_f.Store.History(experiment.Id), e => e.Event == "rejected");
        Assert.Single(_f.Audit.ReadAll(), r => r.Action == "commercial.draft_rejected");
    }

    public static TheoryData<string> NonOwnerOrigins => ["self_initiative", "untrusted_content", "voice_below_threshold"];

    [Theory]
    [MemberData(nameof(NonOwnerOrigins))]
    public void L5_the_booking_carries_the_real_origin_and_a_non_owner_origin_books_nothing(string kind)
    {
        var (experiment, _, prospect, draft) = _f.SeedApproved();
        Svc.MarkSent(draft.Id, CommercialActors.Owner);
        var origin = kind switch
        {
            "self_initiative" => new ActionOrigin { Type = ActionOriginType.SelfInitiative },
            "untrusted_content" => new ActionOrigin { Type = ActionOriginType.UntrustedContent, SourceRef = "web" },
            _ => new ActionOrigin { Type = ActionOriginType.OwnerCommand, Channel = OriginChannel.Voice, AsrConfidence = 0.2, BelowConfidenceThreshold = true },
        };

        Assert.Equal("forbidden", CodeOf(() => Svc.MarkConverted(prospect.Id, 10m, null, CommercialActors.Owner, origin)));

        Assert.Empty(_f.BudgetStore.List());
        Assert.Equal(ProspectStatuses.Contacted, _f.Store.GetProspect(prospect.Id)!.Status);
        Assert.Contains(_f.Audit.ReadAll(), r => r.Action == "budget.entry.add" && r.Outcome == "deny");
        Assert.Equal(ProspectStatuses.Converted, Svc.MarkConverted(prospect.Id, 10m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin).Status);
        Assert.Single(_f.BudgetStore.List(), e => e.Project == experiment.Id);
    }
}
