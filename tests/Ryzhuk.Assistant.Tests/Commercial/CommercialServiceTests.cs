using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Commercial;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Commercial;

/// <summary>TASK-047b: the commercial cycle on real SQLite/audit/rules/budget. The assistant drafts and asks; only the owner marks a draft sent, and only while its contact action is authorised.</summary>
public sealed class CommercialServiceTests : IDisposable
{
    private readonly CommercialFixture _f = new();

    public void Dispose() => _f.Dispose();

    private CommercialService Svc => _f.Service;

    private static string CodeOf(Action act) => Assert.Throws<CommercialException>(act).Code;

    private int Bookings(string experimentId) => _f.BudgetStore.List().Count(e => e.Kind == BudgetEntryKinds.RevenueCollected && e.Project == experimentId);

    [Fact]
    public void RequestApproval_CreatesContactAction()
    {
        var (experiment, _, prospect, draft) = _f.Seed();

        var requested = Svc.RequestApproval(draft.Id, null, CommercialActors.Assistant);

        Assert.Equal(DraftStatuses.PendingApproval, requested.Status);
        var action = Assert.Single(_f.Experiments.Actions(experiment.Id));
        Assert.Equal(requested.ActionId, action.Id);
        Assert.Equal(ExperimentActionKinds.Contact, action.ActionKind);
        Assert.Equal(ExperimentActionStatuses.Pending, action.Status);
        Assert.Equal(1, action.StepIndex); // the plan's contact step
        Assert.Equal(CommercialActors.Assistant, action.RequestedBy);
        Assert.Contains(prospect.Id, action.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain(CommercialFixture.ProspectName, action.Reason + action.ExpectedBenefit, StringComparison.Ordinal);
        Assert.Equal(DraftStatuses.PendingApproval, Svc.GetDraft(draft.Id)!.Status);
        Assert.Equal("invalid_state", CodeOf(() => Svc.RequestApproval(draft.Id, null, CommercialActors.Assistant)));
    }

    [Fact]
    public void Commercial_and_direct_requests_share_the_requester_cap()
    {
        var experiment = _f.ApprovedExperiment();
        var offer = _f.NewOffer(experiment.Id);
        for (var i = 0; i < CommercialService.MaxApprovalRequestsPerExperiment; i++)
        {
            var d = _f.NewDraft(experiment.Id, _f.NewProspect(experiment.Id, $"p{i}@x.example"), offer, "Testo numero " + i);
            Assert.Equal(DraftStatuses.PendingApproval, Svc.RequestApproval(d.Id, null, CommercialActors.Assistant).Status);
        }

        var room = OpportunityExperimentStore.MaxRequesterActionsPerExperiment - CommercialService.MaxApprovalRequestsPerExperiment;
        for (var i = 0; i < room; i++)
        {
            _f.Experiments.RequestAction(experiment.Id, 1, ExperimentActionKinds.Contact, 0, "Diretta " + i, "Beneficio", ExperimentActors.Assistant);
        }

        // The next request of the assistant or the owner is refused whichever path it takes; the runner keeps its room.
        Assert.Equal(ExperimentCodes.RequesterActionLimit, Assert.Throws<ExperimentException>(() =>
            _f.Experiments.RequestAction(experiment.Id, 1, ExperimentActionKinds.Contact, 0, "Diretta in piu", "Beneficio", ExperimentActors.Owner)).Code);
        var extra = _f.NewDraft(experiment.Id, _f.NewProspect(experiment.Id, "ultimo@x.example"), offer, "Testo in piu");
        Assert.Equal("approval_limit", CodeOf(() => Svc.RequestApproval(extra.Id, null, CommercialActors.Owner)));
        Assert.Equal(DraftStatuses.Draft, _f.Store.GetDraft(extra.Id)!.Status);
        Assert.Contains(_f.Audit.ReadAll(), r => r.Action == "experiment.action_refused" && r.Detail.Contains("code=requester_action_limit", StringComparison.Ordinal));
        Assert.Equal(OpportunityExperimentStore.MaxRequesterActionsPerExperiment, _f.Experiments.Actions(experiment.Id).Count);
        Assert.Equal(ExperimentActors.System, _f.Experiments.RequestAction(experiment.Id, 1, ExperimentActionKinds.Contact, 0, "Scrivere ai primi clienti", "Risposta ricevuta", ExperimentActors.System).RequestedBy);

        // Direct requests that used the whole requester share first: the commercial ask is refused by the shared cap, audited, the draft unchanged.
        var second = _f.ApprovedExperiment("opp-000000000002");
        var secondOffer = _f.NewOffer(second.Id);
        for (var i = 0; i < OpportunityExperimentStore.MaxRequesterActionsPerExperiment; i++)
        {
            _f.Experiments.RequestAction(second.Id, 1, ExperimentActionKinds.Contact, 0, "Diretta " + i, "Beneficio", ExperimentActors.Assistant);
        }

        var blocked = _f.NewDraft(second.Id, _f.NewProspect(second.Id, "secondo@x.example"), secondOffer, "Testo bloccato");
        Assert.Equal(ExperimentCodes.RequesterActionLimit, Assert.Throws<ExperimentException>(() => Svc.RequestApproval(blocked.Id, null, CommercialActors.Assistant)).Code);
        Assert.Equal(DraftStatuses.Draft, _f.Store.GetDraft(blocked.Id)!.Status);
        Assert.Contains(_f.Audit.ReadAll(), r => r.Action == "experiment.action_refused" && r.Detail.Contains($"id={second.Id}", StringComparison.Ordinal)
            && r.Detail.Contains("code=requester_action_limit", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("owner_approves", DraftStatuses.Approved)]
    [InlineData("allow_rule", DraftStatuses.Approved)]
    [InlineData("owner_denies", DraftStatuses.Rejected)]
    [InlineData("deny_rule", DraftStatuses.Rejected)]
    [InlineData("waiting", DraftStatuses.PendingApproval)]
    [InlineData("not_requested", DraftStatuses.Draft)]
    public void Approval_Theory(string scenario, string expected)
    {
        var (_, _, prospect, draft) = _f.Seed();
        if (scenario is "allow_rule" or "deny_rule")
        {
            _f.ActiveRule("action:contact", scenario == "allow_rule" ? "allow" : "deny");
        }

        if (scenario != "not_requested")
        {
            var requested = Svc.RequestApproval(draft.Id, null, CommercialActors.Assistant);
            if (scenario is "owner_approves" or "owner_denies")
            {
                _f.Experiments.DecideAction(requested.ActionId!, scenario == "owner_approves", ExperimentActors.Owner);
            }
        }

        Assert.Equal(expected, Svc.GetDraft(draft.Id)!.Status);
        if (expected == DraftStatuses.Approved)
        {
            var sent = Svc.MarkSent(draft.Id, CommercialActors.Owner);
            Assert.Equal(DraftStatuses.Sent, sent.Status);
            Assert.Equal(ProspectStatuses.Contacted, _f.Store.GetProspect(prospect.Id)!.Status);
            Assert.NotNull(sent.SentAt);
        }
        else
        {
            Assert.Equal("invalid_state", CodeOf(() => Svc.MarkSent(draft.Id, CommercialActors.Owner)));
            Assert.Equal(ProspectStatuses.New, _f.Store.GetProspect(prospect.Id)!.Status);
            Assert.Null(_f.Store.GetDraft(draft.Id)!.SentAt);
        }
    }

    [Fact]
    public void Approval_is_read_live_never_remembered()
    {
        var (experiment, _, prospect, draft) = _f.Seed();
        var rule = _f.ActiveRule("action:contact", "allow");
        Svc.RequestApproval(draft.Id, null, CommercialActors.Assistant);
        Assert.Equal(DraftStatuses.Approved, Svc.GetDraft(draft.Id)!.Status);

        // The rule that granted the action is revoked: the draft is no longer sendable, and nothing was cached.
        _f.Rules.Revoke(rule.Id, Ryzhuk.Assistant.Core.OwnerRules.OwnerRuleActors.Owner);
        Assert.Equal(DraftStatuses.PendingApproval, Svc.GetDraft(draft.Id)!.Status);
        Assert.Equal("invalid_state", CodeOf(() => Svc.MarkSent(draft.Id, CommercialActors.Owner)));

        // An owner approval stops counting when the experiment closes or the mode forbids acting.
        var action = _f.Experiments.GetAction(Svc.GetDraft(draft.Id)!.ActionId!)!;
        Assert.Equal(ExperimentActionStatuses.AutoApproved, action.Status);
        var second = _f.NewDraft(experiment.Id, prospect, _f.Store.ListOffers(experiment.Id)[0], "Secondo messaggio per la stessa azienda.");
        var pending = Svc.RequestApproval(second.Id, null, CommercialActors.Assistant);
        _f.Experiments.DecideAction(pending.ActionId!, true, ExperimentActors.Owner);
        Assert.Equal(DraftStatuses.Approved, Svc.GetDraft(second.Id)!.Status);
        _f.Mode.Current = Ryzhuk.Assistant.Contracts.AutonomyMode.EmergencyStop;
        Assert.Equal(DraftStatuses.PendingApproval, Svc.GetDraft(second.Id)!.Status);
        Assert.Equal("invalid_state", CodeOf(() => Svc.MarkSent(second.Id, CommercialActors.Owner)));
        _f.Mode.Current = Ryzhuk.Assistant.Contracts.AutonomyMode.Supervised;
        Assert.Equal(DraftStatuses.Approved, Svc.GetDraft(second.Id)!.Status);
        _f.Experiments.Close(experiment.Id, "kill", ExperimentActors.Owner);
        Assert.NotEqual(DraftStatuses.Approved, Svc.GetDraft(second.Id)!.Status);
        Assert.Equal("invalid_state", CodeOf(() => Svc.MarkSent(second.Id, CommercialActors.Owner)));
    }

    [Theory]
    [InlineData("assistant")]
    [InlineData("system")]
    [InlineData("untrusted")]
    public void Only_the_owner_marks_sent_replied_lost_or_converted(string actor)
    {
        var (_, _, prospect, draft) = _f.SeedApproved();

        Assert.Equal("forbidden", CodeOf(() => Svc.MarkSent(draft.Id, actor)));
        Assert.Equal(DraftStatuses.PendingApproval, _f.Store.GetDraft(draft.Id)!.Status);
        Svc.MarkSent(draft.Id, CommercialActors.Owner);
        Assert.Equal("forbidden", CodeOf(() => Svc.MarkReplied(prospect.Id, actor)));
        Assert.Equal("forbidden", CodeOf(() => Svc.MarkLost(prospect.Id, actor)));
        Assert.Equal("forbidden", CodeOf(() => Svc.MarkConverted(prospect.Id, 10m, null, actor, CommercialFixture.OwnerOrigin)));
        Assert.Equal(ProspectStatuses.Contacted, _f.Store.GetProspect(prospect.Id)!.Status);
        Assert.Equal(0, Bookings(prospect.ExperimentId));
    }

    [Fact]
    public void Writers_are_the_owner_or_the_assistant_only()
    {
        var (experiment, _, _, draft) = _f.Seed();
        Assert.Equal("forbidden", CodeOf(() => Svc.AddOffer(experiment.Id, "Titolo", "Descrizione", 1m, null, "system")));
        Assert.Equal("forbidden", CodeOf(() => Svc.AddProspect(experiment.Id, "Nome", "email", "a@b.example", "https://x.example/p", "untrusted")));
        Assert.Equal("forbidden", CodeOf(() => Svc.RequestApproval(draft.Id, null, "system")));
    }

    [Theory]
    [InlineData("phishing")]
    [InlineData("truffa")]
    public void Legality_And_Redaction(string forbidden)
    {
        var experiment = _f.ApprovedExperiment();
        var offer = _f.NewOffer(experiment.Id);
        var prospect = _f.NewProspect(experiment.Id);

        Assert.Equal("legality_floor", CodeOf(() => Svc.AddOffer(experiment.Id, "Servizio di " + forbidden, "Descrizione normale", 10m, null, CommercialActors.Assistant)));
        Assert.Equal("legality_floor", CodeOf(() => Svc.AddOffer(experiment.Id, "Titolo normale", "Una " + forbidden + " ben fatta", 10m, null, CommercialActors.Assistant)));
        Assert.Equal("legality_floor", CodeOf(() => Svc.AddDraft(experiment.Id, prospect.Id, offer.Id, "Oggetto", "Vi scrivo per una " + forbidden + ".", CommercialActors.Assistant)));
        Assert.Equal("legality_floor", CodeOf(() => Svc.AddDraft(experiment.Id, prospect.Id, offer.Id, "Una " + forbidden, "Testo normale", CommercialActors.Assistant)));
        Assert.Single(_f.Store.ListOffers(experiment.Id));
        Assert.Empty(_f.Store.ListDrafts(experiment.Id));
        var audit = _f.AuditText();
        Assert.Contains("commercial.refused", audit, StringComparison.Ordinal);
        Assert.DoesNotContain(forbidden, audit, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Secrets_in_free_text_are_redacted_before_storage()
    {
        var experiment = _f.ApprovedExperiment();
        var secret = "ghp_" + new string('c', 36);
        var offer = Svc.AddOffer(experiment.Id, "Offerta " + secret, "Accesso con " + secret + " incluso", 5m, null, CommercialActors.Assistant);
        var prospect = _f.NewProspect(experiment.Id);

        var draft = Svc.AddDraft(experiment.Id, prospect.Id, offer.Id, "Oggetto " + secret, "Il mio token e " + secret + " buona giornata", CommercialActors.Assistant);

        Assert.DoesNotContain(secret, draft.Body + draft.Subject + offer.Title + offer.Description, StringComparison.Ordinal);
        var stored = _f.Store.GetDraft(draft.Id)!;
        Assert.DoesNotContain(secret, stored.Body + stored.Subject, StringComparison.Ordinal);
        Assert.Contains("buona giornata", stored.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, _f.Store.GetOffer(offer.Id)!.Description, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, _f.AuditText() + string.Join('\n', _f.Store.History(experiment.Id).Select(e => e.Detail)), StringComparison.Ordinal);
    }

    [Fact]
    public void Conversion_IsIdempotent()
    {
        var (experiment, offer, prospect, draft) = _f.SeedApproved();
        Svc.MarkSent(draft.Id, CommercialActors.Owner);
        Svc.MarkReplied(prospect.Id, CommercialActors.Owner);

        var first = Svc.MarkConverted(prospect.Id, 120.50m, new DateOnly(2026, 10, 20), CommercialActors.Owner, CommercialFixture.OwnerOrigin);
        var second = Svc.MarkConverted(prospect.Id, 120.50m, new DateOnly(2026, 10, 20), CommercialActors.Owner, CommercialFixture.OwnerOrigin);

        Assert.Equal(ProspectStatuses.Converted, first.Status);
        Assert.Equal(first.BudgetEntryId, second.BudgetEntryId);
        var entry = Assert.Single(_f.BudgetStore.List(), e => e.Kind == BudgetEntryKinds.RevenueCollected);
        Assert.Equal(first.BudgetEntryId, entry.Id);
        Assert.Equal(experiment.Id, entry.Project);
        Assert.Equal("Incasso offerta " + offer.Id, entry.Description);
        Assert.Equal(12_050, entry.AmountCents);
        Assert.DoesNotContain(CommercialFixture.ProspectName, entry.Description + entry.Category, StringComparison.Ordinal);
        Assert.Equal(120.50m, Svc.Metrics(experiment.Id).CollectedEur);
        Assert.Equal(1, Svc.Metrics(experiment.Id).Converted);
    }

    [Fact]
    public void Conversion_after_a_store_failure_reports_state_not_updated_and_a_retry_never_books_twice()
    {
        var (experiment, _, prospect, draft) = _f.SeedApproved();
        Svc.MarkSent(draft.Id, CommercialActors.Owner);
        Exec("CREATE TRIGGER fail_conversion BEFORE UPDATE ON commercial_prospects WHEN NEW.status = 'converted' BEGIN SELECT RAISE(ABORT, 'disk full'); END;");

        Assert.Equal("state_not_updated", CodeOf(() => Svc.MarkConverted(prospect.Id, 80m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin)));
        Assert.Equal(ProspectStatuses.Contacted, _f.Store.GetProspect(prospect.Id)!.Status);
        Assert.Equal(1, Bookings(experiment.Id));
        Assert.Contains(_f.Audit.ReadAll(), r => r.Action == "commercial.state_not_updated");

        Assert.Equal("state_not_updated", CodeOf(() => Svc.MarkConverted(prospect.Id, 80m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin)));
        Assert.Equal(1, Bookings(experiment.Id));

        Exec("DROP TRIGGER fail_conversion;");
        var done = Svc.MarkConverted(prospect.Id, 80m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin);
        Assert.Equal(ProspectStatuses.Converted, done.Status);
        Assert.Equal(1, Bookings(experiment.Id));
        Assert.Equal(80m, Svc.Metrics(experiment.Id).CollectedEur);
    }

    [Fact]
    public void Conversion_whose_state_audit_fails_reports_state_not_updated_and_the_retry_books_nothing_more()
    {
        var (experiment, _, prospect, draft) = _f.SeedApproved();
        Svc.MarkSent(draft.Id, CommercialActors.Owner);

        // The budget entry audits as budget.* (fine); the prospect update audits as commercial.* inside its transaction and fails, rolling back.
        _f.Audit.FailActionPrefix = "commercial.";
        Assert.Equal("state_not_updated", CodeOf(() => Svc.MarkConverted(prospect.Id, 45m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin)));
        Assert.Equal(ProspectStatuses.Contacted, _f.Store.GetProspect(prospect.Id)!.Status);
        Assert.Null(_f.Store.GetProspect(prospect.Id)!.BudgetEntryId);
        Assert.Equal(1, Bookings(experiment.Id));

        _f.Audit.FailActionPrefix = null;
        Assert.Equal(ProspectStatuses.Converted, Svc.MarkConverted(prospect.Id, 45m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin).Status);
        Assert.Equal(1, Bookings(experiment.Id));
    }

    [Fact]
    public async Task Concurrent_conversions_book_one_entry()
    {
        var (experiment, _, prospect, draft) = _f.SeedApproved();
        Svc.MarkSent(draft.Id, CommercialActors.Owner);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => Svc.MarkConverted(prospect.Id, 30m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin))));

        Assert.All(results, p => Assert.Equal(ProspectStatuses.Converted, p.Status));
        Assert.Equal(1, Bookings(experiment.Id));
        Assert.Equal(30m, Svc.Metrics(experiment.Id).CollectedEur);
    }

    [Fact]
    public void Conversion_needs_a_sent_message_a_valid_amount_and_a_live_token()
    {
        var (experiment, _, prospect, draft) = _f.SeedApproved();

        Assert.Equal("invalid_state", CodeOf(() => Svc.MarkConverted(prospect.Id, 10m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin))); // nothing sent yet
        Svc.MarkSent(draft.Id, CommercialActors.Owner);
        foreach (var bad in new[] { 0m, -5m, 10.005m, 1_000_000.01m })
        {
            Assert.Equal("invalid_field", CodeOf(() => Svc.MarkConverted(prospect.Id, bad, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin)));
        }

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => Svc.MarkConverted(prospect.Id, 10m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin, cancelled.Token));
        Assert.Equal(0, Bookings(experiment.Id));
        Assert.Equal("not_found", CodeOf(() => Svc.MarkConverted("pro-ffffffffffff", 10m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin)));
        Assert.Equal("not_found", CodeOf(() => Svc.MarkConverted("bogus", 10m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin)));
        Assert.Equal(ProspectStatuses.Converted, Svc.MarkConverted(prospect.Id, 1_000_000m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin).Status); // the cap itself is accepted
    }

    [Fact]
    public void The_pipeline_only_moves_forward()
    {
        var (_, _, prospect, draft) = _f.SeedApproved();

        Assert.Equal("invalid_state", CodeOf(() => Svc.MarkReplied(prospect.Id, CommercialActors.Owner))); // new -> replied is not a move
        Svc.MarkSent(draft.Id, CommercialActors.Owner);
        Assert.Equal(ProspectStatuses.Replied, Svc.MarkReplied(prospect.Id, CommercialActors.Owner).Status);
        Assert.Equal("invalid_state", CodeOf(() => Svc.MarkReplied(prospect.Id, CommercialActors.Owner)));
        Assert.Equal(ProspectStatuses.Lost, Svc.MarkLost(prospect.Id, CommercialActors.Owner).Status);
        Assert.Equal("invalid_state", CodeOf(() => Svc.MarkLost(prospect.Id, CommercialActors.Owner)));
        Assert.Equal("invalid_state", CodeOf(() => Svc.MarkReplied(prospect.Id, CommercialActors.Owner)));
        Assert.Equal("invalid_state", CodeOf(() => Svc.MarkConverted(prospect.Id, 10m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin)));
        Assert.Equal(["draft_sent", "replied", "lost"], _f.Store.History(prospect.ExperimentId).Select(e => e.Event).Where(e => e is "draft_sent" or "replied" or "lost").ToArray());
    }

    [Fact]
    public void A_closed_prospect_gets_no_new_draft_and_no_approval_request()
    {
        var (experiment, offer, prospect, draft) = _f.Seed();
        Svc.MarkLost(prospect.Id, CommercialActors.Owner);

        Assert.Equal("invalid_state", CodeOf(() => _f.NewDraft(experiment.Id, prospect, offer)));
        Assert.Equal("invalid_state", CodeOf(() => Svc.RequestApproval(draft.Id, null, CommercialActors.Assistant)));
        Assert.Empty(_f.Experiments.Actions(experiment.Id));
    }

    [Fact]
    public void Audit_HasNoProspectData()
    {
        var (experiment, offer, prospect, draft) = _f.SeedApproved();
        Assert.Equal("duplicate", CodeOf(() => _f.NewProspect(experiment.Id, CommercialFixture.ProspectAddress.ToUpperInvariant())));
        Svc.MarkSent(draft.Id, CommercialActors.Owner);
        Svc.MarkReplied(prospect.Id, CommercialActors.Owner);
        Svc.MarkConverted(prospect.Id, 99m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin);
        var other = Svc.AddProspect(experiment.Id, "Bianchi Mobili Qwxyz", "web_form", "https://bianchi-qwxyz.example/contatti", "https://registro.example/bianchi", CommercialActors.Owner);
        Svc.MarkLost(other.Id, CommercialActors.Owner);

        var audit = _f.AuditText();
        Assert.Contains("commercial.draft_sent", audit, StringComparison.Ordinal);
        Assert.Contains("commercial.prospect_converted", audit, StringComparison.Ordinal);
        Assert.Contains("commercial.prospect_added", audit, StringComparison.Ordinal);
        var events = string.Join('\n', _f.Store.History(experiment.Id).Select(e => e.Event + " " + e.Detail + " " + e.Actor));
        foreach (var private_ in new[] { CommercialFixture.ProspectName, "Zzyzx", "rossi-zzyzx", "Bianchi", "Qwxyz", "bianchi-qwxyz", "registro.example", "Proposta per la gestione", "Buongiorno", "Mini-template", "foglio pronto" })
        {
            Assert.DoesNotContain(private_, audit, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(private_, events, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains(prospect.Id, events, StringComparison.Ordinal);
        Assert.Equal(offer.Id, _f.Store.ListOffers(experiment.Id)[0].Id);
    }

    [Fact]
    public void Metrics_count_the_funnel_and_read_the_collected_total_back_from_the_budget()
    {
        var (experiment, offer, p1, d1) = _f.SeedApproved();
        var p2 = _f.NewProspect(experiment.Id, "info@secondo.example");
        var p3 = _f.NewProspect(experiment.Id, "info@terzo.example");
        _f.NewProspect(experiment.Id, "info@quarto.example");
        foreach (var (prospect, text) in new[] { (p2, "Secondo messaggio per il secondo contatto."), (p3, "Terzo messaggio per il terzo contatto.") })
        {
            var d = _f.NewDraft(experiment.Id, prospect, offer, text);
            Svc.RequestApproval(d.Id, null, CommercialActors.Assistant);
            _f.Experiments.DecideAction(Svc.GetDraft(d.Id)!.ActionId!, true, ExperimentActors.Owner);
            Svc.MarkSent(d.Id, CommercialActors.Owner);
        }

        Svc.MarkSent(d1.Id, CommercialActors.Owner);
        Svc.MarkReplied(p1.Id, CommercialActors.Owner);
        Svc.MarkConverted(p1.Id, 200m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin);
        Svc.MarkConverted(p2.Id, 50.25m, null, CommercialActors.Owner, CommercialFixture.OwnerOrigin);
        Svc.MarkLost(p3.Id, CommercialActors.Owner);

        var m = Svc.Metrics(experiment.Id);
        Assert.Equal(4, m.Prospects);
        Assert.Equal(3, m.Contacted);
        Assert.Equal(2, m.Converted);
        Assert.Equal(3, m.DraftsSent);
        Assert.Equal(0.6667, m.ConversionRate);
        Assert.Equal(250.25m, m.CollectedEur);
        Assert.Equal(1, m.ByStatus[ProspectStatuses.New]);
        Assert.Equal(1, m.ByStatus[ProspectStatuses.Lost]);

        // Read back, not stored: the owner deletes a booking in the budget and the metric follows.
        var entryId = Svc.Summary(experiment.Id).Prospects.Single(p => p.Id == p1.Id).BudgetEntryId!;
        Assert.True(_f.BudgetStore.Delete(entryId));
        Assert.Equal(50.25m, Svc.Metrics(experiment.Id).CollectedEur);
    }

    [Fact]
    public void Only_an_approved_experiment_takes_new_offers_prospects_and_drafts()
    {
        var proposed = _f.Experiments.Propose(new ExperimentInput("gol-000000000001", CommercialFixture.Opp, "Ipotesi", "EUR", 100, 10, CommercialFixture.T0.AddDays(10), ["stop"],
            [new ExperimentStep(0, "Passo", "manual", 0, "ok", "contact")]), ExperimentActors.Assistant);

        Assert.Equal("invalid_state", CodeOf(() => _f.NewOffer(proposed.Id)));
        Assert.Equal("not_found", CodeOf(() => _f.NewOffer("exp-ffffffffffff")));
        Assert.Equal("not_found", CodeOf(() => _f.NewOffer("not-an-id")));
        _f.Experiments.Approve(proposed.Id, ExperimentActors.Owner);
        var offer = _f.NewOffer(proposed.Id);
        _f.Experiments.Close(proposed.Id, "keep", ExperimentActors.Owner);
        Assert.Equal("invalid_state", CodeOf(() => _f.NewOffer(proposed.Id)));
        Assert.Equal("invalid_state", CodeOf(() => _f.NewProspect(proposed.Id)));
        Assert.Equal(offer.Id, Svc.Summary(proposed.Id).Offers.Single().Id); // reads still work on a closed experiment
    }

    [Fact]
    public void A_draft_cannot_mix_entities_of_two_experiments()
    {
        var (_, offer, _, _) = _f.Seed();
        _f.Opps.Statuses["opp-000000000002"] = "shortlisted";
        var other = _f.ApprovedExperiment("opp-000000000002");
        var foreign = _f.NewProspect(other.Id, "altro@altra.example");

        Assert.Equal("not_found", CodeOf(() => Svc.AddDraft(other.Id, foreign.Id, offer.Id, "Oggetto", "Testo", CommercialActors.Assistant)));
        Assert.Equal("not_found", CodeOf(() => Svc.AddDraft(other.Id, "pro-ffffffffffff", offer.Id, "Oggetto", "Testo", CommercialActors.Assistant)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddDraft(other.Id, "x", "y", "Oggetto", "Testo", CommercialActors.Assistant)));
    }

    [Theory]
    [InlineData("a\0b")]
    [InlineData("a‮b")]
    [InlineData("a​b")]
    [InlineData("a﻿b")]
    [InlineData("a\U000E0041b")]
    [InlineData("a\U000E0100b")]
    [InlineData("a\uD800b")]
    [InlineData("a\u0007b")]
    public void Odd_text_is_refused_everywhere_by_code_point(string odd)
    {
        var experiment = _f.ApprovedExperiment();
        var offer = _f.NewOffer(experiment.Id);
        var prospect = _f.NewProspect(experiment.Id);

        Assert.Equal("invalid_field", CodeOf(() => Svc.AddOffer(experiment.Id, odd, "Descrizione", 1m, null, CommercialActors.Assistant)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddOffer(experiment.Id, "Titolo", odd, 1m, null, CommercialActors.Assistant)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddProspect(experiment.Id, odd, "email", "x@y.example", "https://x.example/p", CommercialActors.Assistant)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddProspect(experiment.Id, "Nome", "email", odd, "https://x.example/p", CommercialActors.Assistant)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddDraft(experiment.Id, prospect.Id, offer.Id, odd, "Testo", CommercialActors.Assistant)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddDraft(experiment.Id, prospect.Id, offer.Id, "Oggetto", odd, CommercialActors.Assistant)));
        Assert.Single(_f.Store.ListOffers(experiment.Id));
        Assert.Single(_f.Store.ListProspects(experiment.Id));
        Assert.Empty(_f.Store.ListDrafts(experiment.Id));
    }

    [Fact]
    public void Text_round_trips_non_ascii_crlf_and_the_real_caps()
    {
        var experiment = _f.ApprovedExperiment();
        var offer = Svc.AddOffer(experiment.Id, new string('t', CommercialService.MaxTitle), new string('d', CommercialService.MaxDescription), 0m, "https://d.example/" + new string('x', 282), CommercialActors.Owner);
        var prospect = Svc.AddProspect(experiment.Id, "Caffè Müller 日本 😀 " + new string('n', 90), "marketplace", new string('a', CommercialService.MaxAddress), "https://registro.example/" + new string('s', 270), CommercialActors.Owner);
        const string lead = "Gentile cliente,\r\nè un'offerta — 日本語 😀\r\n";
        var body = lead + new string('b', CommercialService.MaxBody - lead.Length);
        var draft = Svc.AddDraft(experiment.Id, prospect.Id, offer.Id, new string('s', CommercialService.MaxSubject), body, CommercialActors.Owner);

        var stored = _f.Store.GetDraft(draft.Id)!;
        Assert.Equal(body, stored.Body);
        Assert.Equal(prospect.Name, _f.Store.GetProspect(prospect.Id)!.Name);
        Assert.Equal(CommercialService.MaxDescription, _f.Store.GetOffer(offer.Id)!.Description.Length);

        Assert.Equal("invalid_field", CodeOf(() => Svc.AddOffer(experiment.Id, new string('t', CommercialService.MaxTitle + 1), "d", 1m, null, CommercialActors.Owner)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddOffer(experiment.Id, "t", new string('d', CommercialService.MaxDescription + 1), 1m, null, CommercialActors.Owner)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddProspect(experiment.Id, new string('n', CommercialService.MaxName + 1), "email", "q@q.example", "https://x.example/p", CommercialActors.Owner)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddProspect(experiment.Id, "n", "email", new string('a', CommercialService.MaxAddress + 1), "https://x.example/p", CommercialActors.Owner)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddDraft(experiment.Id, prospect.Id, offer.Id, new string('s', CommercialService.MaxSubject + 1), "b", CommercialActors.Owner)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddDraft(experiment.Id, prospect.Id, offer.Id, "s", new string('b', CommercialService.MaxBody + 1), CommercialActors.Owner)));
    }

    [Theory]
    [InlineData("http://demo.example/x")]
    [InlineData("ftp://demo.example/x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user:pw@demo.example/x")]
    [InlineData("https://demo.example/a b")]
    [InlineData("https://")]
    [InlineData("demo.example/x")]
    public void The_demo_url_and_the_source_are_https_only(string url)
    {
        var experiment = _f.ApprovedExperiment();

        Assert.Equal("invalid_field", CodeOf(() => Svc.AddOffer(experiment.Id, "Titolo", "Descrizione", 1m, url, CommercialActors.Owner)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddProspect(experiment.Id, "Nome", "email", "x@y.example", url, CommercialActors.Owner)));
        Assert.Equal("invalid_field", CodeOf(() => Svc.AddProspect(experiment.Id, "Nome", "carrier_pigeon", "x@y.example", "https://x.example/p", CommercialActors.Owner)));
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1_000_000.01)]
    [InlineData(10.005)]
    public void The_price_is_a_decimal_within_the_cap(double price)
    {
        var experiment = _f.ApprovedExperiment();

        Assert.Equal("invalid_field", CodeOf(() => Svc.AddOffer(experiment.Id, "Titolo", "Descrizione", (decimal)price, null, CommercialActors.Owner)));
        Assert.Equal(0m, Svc.AddOffer(experiment.Id, "Gratis", "Descrizione", 0m, null, CommercialActors.Owner).PriceEur);
    }

    [Fact]
    public async Task The_same_contact_is_one_prospect_even_when_added_concurrently()
    {
        var experiment = _f.ApprovedExperiment();

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() =>
        {
            try
            {
                _f.NewProspect(experiment.Id, "Unico@Contatto.example");
                return "ok";
            }
            catch (CommercialException ex)
            {
                return ex.Code;
            }
        })));

        Assert.Equal(1, outcomes.Count(o => o == "ok"));
        Assert.All(outcomes.Where(o => o != "ok"), o => Assert.Equal("duplicate", o));
        Assert.Single(_f.Store.ListProspects(experiment.Id));
    }

    [Fact]
    public void A_failing_audit_rolls_the_write_back()
    {
        var experiment = _f.ApprovedExperiment();
        var offer = _f.NewOffer(experiment.Id);
        var prospect = _f.NewProspect(experiment.Id);
        var draft = _f.NewDraft(experiment.Id, prospect, offer);
        _f.Audit.Fail = true;

        Assert.Throws<IOException>(() => _f.NewOffer(experiment.Id));
        Assert.Throws<IOException>(() => _f.NewProspect(experiment.Id, "altro@contatto.example"));
        Assert.Throws<IOException>(() => _f.NewDraft(experiment.Id, prospect, offer, "Altro testo"));
        Assert.Throws<IOException>(() => Svc.MarkLost(prospect.Id, CommercialActors.Owner));

        _f.Audit.Fail = false;
        Assert.Single(_f.Store.ListOffers(experiment.Id));
        Assert.Single(_f.Store.ListProspects(experiment.Id));
        Assert.Single(_f.Store.ListDrafts(experiment.Id));
        Assert.Equal(ProspectStatuses.New, _f.Store.GetProspect(prospect.Id)!.Status);
        Assert.Equal(DraftStatuses.Draft, _f.Store.GetDraft(draft.Id)!.Status);
    }

    [Fact]
    public void A_refusal_whose_audit_fails_is_still_a_refusal()
    {
        var experiment = _f.ApprovedExperiment();
        _f.Audit.Fail = true;

        Assert.Equal("legality_floor", CodeOf(() => Svc.AddOffer(experiment.Id, "Un phishing", "d", 1m, null, CommercialActors.Assistant)));
    }

    [Fact]
    public void Per_experiment_caps_hold_at_their_real_values()
    {
        var experiment = _f.ApprovedExperiment();
        for (var i = 0; i < CommercialStore.MaxOffersPerExperiment; i++)
        {
            Svc.AddOffer(experiment.Id, "Offerta " + i.ToString(System.Globalization.CultureInfo.InvariantCulture), "Descrizione", 1m, null, CommercialActors.Owner);
        }

        Assert.Equal("too_many", CodeOf(() => _f.NewOffer(experiment.Id)));
        Assert.Equal(20, _f.Store.ListOffers(experiment.Id).Count);
    }

    [Fact]
    public void The_manual_mode_still_needs_the_owner_for_every_contact_even_with_an_allow_rule()
    {
        var (_, _, _, draft) = _f.Seed();
        _f.ActiveRule("action:contact", "allow");
        _f.Mode.Current = Ryzhuk.Assistant.Contracts.AutonomyMode.Manual;

        var requested = Svc.RequestApproval(draft.Id, null, CommercialActors.Assistant);

        Assert.Equal(DraftStatuses.PendingApproval, requested.Status);
        Assert.Equal("invalid_state", CodeOf(() => Svc.MarkSent(draft.Id, CommercialActors.Owner)));
    }

    [Fact]
    public void A_plan_without_a_contact_step_refuses_the_request_with_the_experiment_code()
    {
        var experiment = _f.ApprovedExperiment();
        var offer = _f.NewOffer(experiment.Id);
        var prospect = _f.NewProspect(experiment.Id);
        var draft = _f.NewDraft(experiment.Id, prospect, offer);

        // Step 0 declares "none", not "contact": the experiment service refuses and no action exists.
        var ex = Assert.Throws<ExperimentException>(() => Svc.RequestApproval(draft.Id, 0, CommercialActors.Assistant));
        Assert.Equal(ExperimentCodes.InvalidStep, ex.Code);
        Assert.Empty(_f.Experiments.Actions(experiment.Id));
        Assert.Equal(DraftStatuses.Draft, _f.Store.GetDraft(draft.Id)!.Status);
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
