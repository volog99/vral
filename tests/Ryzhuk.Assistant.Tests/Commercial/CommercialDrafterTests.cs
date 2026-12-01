using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Commercial;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Tests.Executors;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Commercial;

/// <summary>TASK-047b2: the assistant proposes an outreach draft written by an external executor (fake strong client behind the real ExecutionService); it is only ever stored as a draft.</summary>
public sealed class CommercialDrafterTests : IDisposable
{
    private const string Source = "registro.example/imprese/rossi";
    private const string Marker = "Qhostilemarker";
    private const string ValidReply = "{\"subject\":\"Proposta per {nome}\",\"body\":\"Buongiorno {nome},\\nvi propongo un foglio per gestire gli ordini.\\nCordiali saluti.\"}";

    private readonly CommercialFixture _f = new();
    private readonly ExecutorRig _rig = new();
    private readonly CommercialDrafter _drafter;

    public CommercialDrafterTests()
    {
        _rig.AllowSpend();
        _rig.StrongClient.Reply = ValidReply;
        _drafter = new CommercialDrafter(_rig.Service, _f.Service, _f.Store, _f.Audit, _f.Clock);
    }

    public void Dispose()
    {
        _rig.Dispose();
        _f.Dispose();
    }

    private (OpportunityExperiment Experiment, Offer Offer, Prospect Prospect) Seed()
    {
        var experiment = _f.ApprovedExperiment();
        return (experiment, _f.NewOffer(experiment.Id), _f.NewProspect(experiment.Id));
    }

    private Task<DraftProposal> Propose(OpportunityExperiment e, Prospect p, Offer o, CancellationToken ct = default) =>
        _drafter.ProposeAsync(e.Id, p.Id, o.Id, CommercialActors.Assistant, ct);

    private IReadOnlyList<AuditRecord> DrafterAudit() => _f.Audit.ReadAll().Where(r => r.Action.StartsWith("commercial.draft_propos", StringComparison.Ordinal)).ToList();

    /// <summary>Every file the executor side wrote (audit, registry, approvals, artifacts, budget), as text.</summary>
    private string EverythingTheExecutorSideStored() => string.Concat(Directory.EnumerateFiles(_rig.Paths.RootDirectory, "*", SearchOption.AllDirectories)
        .Where(p => !p.EndsWith("-shm", StringComparison.Ordinal)).Select(TestDirectories.ReadSharedText));

    private string PromptText() => string.Join("\n", _rig.StrongClient.Calls.SelectMany(c => c.Messages).Select(m => m.Text));

    [Theory]
    [InlineData(CommercialActors.Assistant)]
    [InlineData(CommercialActors.Owner)]
    public async Task Proposes_a_draft_in_status_draft_only(string actor)
    {
        var (e, o, p) = Seed();

        var result = await _drafter.ProposeAsync(e.Id, p.Id, o.Id, actor, CancellationToken.None);

        Assert.Equal(CommercialDrafter.Drafted, result.Outcome);
        var stored = Assert.Single(_f.Service.ListDrafts(e.Id), d => d.CreatedBy == CommercialActors.Assistant);
        Assert.Equal(result.Draft!.Id, stored.Id);
        Assert.Equal(DraftStatuses.Draft, stored.Status);
        Assert.Null(stored.ActionId);
        Assert.Equal("Proposta per " + CommercialFixture.ProspectName, stored.Subject);
        Assert.StartsWith("Buongiorno " + CommercialFixture.ProspectName + ",\n", stored.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("{nome}", stored.Subject + stored.Body, StringComparison.Ordinal);
        Assert.Contains(DrafterAudit(), r => r.Action == "commercial.draft_proposed" && r.Outcome == "ok" && r.Detail.Contains("outcome=drafted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Package_and_audit_carry_no_prospect_personal_data()
    {
        var (e, o, p) = Seed();

        var result = await Propose(e, p, o);

        Assert.Equal(CommercialDrafter.Drafted, result.Outcome);
        var prompt = PromptText();
        Assert.Contains("Mini-template gestionale", prompt, StringComparison.Ordinal);
        Assert.Contains("{nome}", prompt, StringComparison.Ordinal);
        Assert.Contains(ProspectChannels.Email, prompt, StringComparison.Ordinal);
        var executorSide = EverythingTheExecutorSideStored();
        Assert.Contains($"com:{e.Id}:{p.Id}", executorSide, StringComparison.Ordinal);
        var commercialAudit = _f.AuditText() + JsonSerializer.Serialize(_f.Store.History(e.Id));
        Assert.Contains($"prospect={p.Id}", commercialAudit, StringComparison.Ordinal);
        foreach (var personal in new[] { CommercialFixture.ProspectName, CommercialFixture.ProspectAddress, Source, "Rossi", "rossi" })
        {
            Assert.DoesNotContain(personal, prompt, StringComparison.Ordinal);
            Assert.DoesNotContain(personal, executorSide, StringComparison.Ordinal);
            Assert.DoesNotContain(personal, commercialAudit, StringComparison.Ordinal);
        }
    }

    public static TheoryData<string, string> HostileReplies()
    {
        static string Reply(string subject, string body) => JsonSerializer.Serialize(new { subject, body });
        return new TheoryData<string, string>
        {
            { "not_json", Marker + " this is not json" },
            { "extra_key", "{\"subject\":\"" + Marker + "\",\"body\":\"b\",\"extra\":\"c\"}" },
            { "missing_key", "{\"subject\":\"" + Marker + "\"}" },
            { "number", "{\"subject\":1,\"body\":\"" + Marker + "\"}" },
            { "duplicate_key", "{\"subject\":\"a\",\"subject\":\"" + Marker + "\",\"body\":\"c\"}" },
            { "array", "[\"" + Marker + "\"]" },
            { "subject_over_cap", Reply(Marker + new string('s', CommercialService.MaxSubject), "b") },
            { "body_over_cap", Reply("s", Marker + new string('b', CommercialService.MaxBody)) },
            { "rlo", "{\"subject\":\"" + Marker + "\\u202Eabc\",\"body\":\"b\"}" },
            { "zwsp", "{\"subject\":\"s\",\"body\":\"" + Marker + "\\u200Bb\"}" },
            { "tag_char", "{\"subject\":\"s\",\"body\":\"" + Marker + "\\uDB40\\uDC41b\"}" },
            { "lone_surrogate", "{\"subject\":\"s\",\"body\":\"" + Marker + "\\uD800b\"}" },
            { "placeholder_flood", Reply("{nome} {nome}", Marker + " {nome} {nome}") },
            { "legality_floor", Reply("Proposta", Marker + " Campagna di phishing verso i vostri clienti.") },
            { "nested", "{\"subject\":{\"a\":\"" + Marker + "\"},\"body\":\"b\"}" },
            { "https_link", Reply("Proposta", Marker + " visitate https://evil.example/p per i dettagli.") },
            { "http_link", Reply("Proposta http://evil.example", Marker) },
            { "www_link", Reply("Proposta", Marker + " visitate www.evil.example oggi.") },
            { "autolink", Reply("Proposta", Marker + " dettagli su evil.tld/p?d=1 grazie.") },
            { "bare_domain", Reply("Proposta", Marker + " scriveteci a ordini@evil.example grazie.") },
            { "demo_url_prefix_abuse", Reply("Proposta", Marker + " demo https://demo.example/template.evil.example/x") },
        };
    }

    [Theory]
    [MemberData(nameof(HostileReplies))]
    public async Task Hostile_executor_output_is_refused(string name, string reply)
    {
        var (e, o, p) = Seed();
        var second = _f.NewProspect(e.Id, "secondo@altro.example");
        _rig.StrongClient.Reply = reply;

        // The real caller (the route) passes the owner; the assistant's own path is the other one.
        foreach (var (actor, prospect) in new[] { (CommercialActors.Owner, p), (CommercialActors.Assistant, second) })
        {
            var result = await _drafter.ProposeAsync(e.Id, prospect.Id, o.Id, actor, CancellationToken.None);
            Assert.True(result.Outcome == CommercialDrafter.Refused, name + "/" + actor + ": " + result.Outcome);
            Assert.Contains(result.ReasonCode, new[] { CommercialDrafter.ExecutorOutputInvalid, CommercialCodes.LegalityFloor });
            Assert.Null(result.Draft);
            Assert.Contains(DrafterAudit(), r => r.Action == "commercial.draft_proposal_refused" && r.Outcome == "deny" && r.Actor == actor
                && r.Detail.Contains($"prospect={prospect.Id}", StringComparison.Ordinal) && r.Detail.Contains("reason=" + result.ReasonCode, StringComparison.Ordinal));
        }

        Assert.Empty(_f.Service.ListDrafts(e.Id));
        Assert.DoesNotContain(Marker, _f.AuditText(), StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, JsonSerializer.Serialize(_f.Store.History(e.Id)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_offer_demo_url_is_the_only_link_a_draft_may_carry()
    {
        var (e, o, p) = Seed();
        _rig.StrongClient.Reply = JsonSerializer.Serialize(new { subject = "Proposta per {nome}", body = "Buongiorno, la demo e qui: https://demo.example/template\nCordiali saluti." });

        var result = await Propose(e, p, o);

        Assert.Equal(CommercialDrafter.Drafted, result.Outcome);
        Assert.Contains("https://demo.example/template", result.Draft!.Body, StringComparison.Ordinal);
        // Owner-written drafts are not filtered.
        Assert.Contains("www.altro.example", _f.Service.AddDraft(e.Id, p.Id, o.Id, "Oggetto", "Vedi www.altro.example", CommercialActors.Owner).Body, StringComparison.Ordinal);
    }

    private const string Demo = "https://docs.google.com/spreadsheets/d/ABC";

    [Theory]
    [InlineData("la demo: " + Demo + "/../../../forms/d/EVIL/viewform")]
    [InlineData("la demo: " + Demo + "EVIL123")]
    [InlineData("la demo: " + Demo + "?x=1")]
    [InlineData("la demo: " + Demo + ".evil.example")]
    [InlineData("la demo: x" + Demo)]
    public void Demo_url_extended_by_trailing_or_leading_characters_is_a_foreign_link(string text) =>
        Assert.True(CommercialDrafter.HasForeignLink(text, Demo), text);

    [Fact]
    public void Bare_host_demo_url_cannot_be_extended_into_another_host()
    {
        const string host = "https://demo.example";
        Assert.True(CommercialDrafter.HasForeignLink("vedi " + host + ".app/x", host));
        Assert.True(CommercialDrafter.HasForeignLink("vedi " + host + "/ok e https://demo.example.app/x", host));
        Assert.False(CommercialDrafter.HasForeignLink("vedi " + host + " grazie", host));
        Assert.False(CommercialDrafter.HasForeignLink("vedi " + host + ", grazie.", host));
        Assert.False(CommercialDrafter.HasForeignLink("(" + Demo + ")\n" + Demo, Demo));
    }

    [Theory]
    [InlineData("scrivete a info@caffè.it grazie")]
    [InlineData("vedi пример.рф oggi")]
    [InlineData("vedi evil．com oggi")]
    [InlineData("vedi evil。com oggi")]
    [InlineData("vedi evil｡com oggi")]
    [InlineData("vedi ｅｖｉｌ．ｃｏｍ oggi")]
    public void Unicode_hosts_and_dot_variants_are_foreign_links(string text) =>
        Assert.True(CommercialDrafter.HasForeignLink(text, null), text);

    [Theory]
    [InlineData("Gentile Dott.ssa Rossi, la mia P.IVA e riportata sotto.")]
    [InlineData("Cordiali saluti, Dott.ssa Bianchi")]
    [InlineData("Ordini e fatture. Il foglio e pronto.")]
    public void Honest_abbreviations_are_not_links(string text) =>
        Assert.False(CommercialDrafter.HasForeignLink(text, null), text);

    [Theory]
    [InlineData("Visita {nome}.com per i dettagli")]
    [InlineData("scrivete a info@{nome}.it grazie")]
    [InlineData("vedi evil․com oggi")]
    [InlineData("vedi evil﹒com oggi")]
    [InlineData("Dott.sig.na")]
    public void Placeholder_and_compatibility_dots_cannot_build_a_link_after_the_check(string text) =>
        Assert.True(CommercialDrafter.HasForeignLink(text, null), text);

    [Theory]
    [InlineData("accedi su 203.0.113.7/login subito")]
    [InlineData("vai a 10.0.0.1")]
    public void A_bare_ipv4_address_is_a_foreign_link(string text) =>
        Assert.True(CommercialDrafter.HasForeignLink(text, null), text);

    [Fact]
    public void Prices_and_dates_are_not_ipv4_links() =>
        Assert.False(CommercialDrafter.HasForeignLink("costa 49.90 EUR dal 12.10.2026 grazie", null));

    [Fact]
    public async Task A_denying_policy_or_emergency_stop_refuses_with_no_executor_call_and_no_draft()
    {
        var (e, o, p) = Seed();
        _rig.Policy.Outcome = PolicyOutcome.Deny;

        var result = await Propose(e, p, o);

        Assert.Equal(CommercialDrafter.Refused, result.Outcome);
        Assert.Null(result.Draft);
        Assert.Empty(_rig.StrongClient.Calls);
        Assert.Empty(_f.Service.ListDrafts(e.Id));
        Assert.Contains(DrafterAudit(), r => r.Action == "commercial.draft_proposal_refused" && r.Outcome == "deny"
            && r.Detail.Contains($"prospect={p.Id}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Paid_runs_with_invalid_output_count_toward_the_per_prospect_cap()
    {
        var (e, o, p) = Seed();
        _rig.StrongClient.Reply = Marker + " not json";

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(CommercialDrafter.ExecutorOutputInvalid, (await Propose(e, p, o)).ReasonCode);
        }

        var calls = _rig.StrongClient.Calls.Count;
        var ex = await Assert.ThrowsAsync<CommercialException>(() => Propose(e, p, o));
        Assert.Equal(CommercialCodes.TooMany, ex.Code);
        Assert.Equal(calls, _rig.StrongClient.Calls.Count);
    }

    [Fact]
    public async Task Failed_paid_runs_that_end_in_an_owner_request_count_toward_the_cap()
    {
        var (e, o, p) = Seed();
        _rig.StrongClient.Fail = new InvalidOperationException("provider down");

        for (var i = 0; i < CommercialDrafter.MaxProposalsPerProspect; i++)
        {
            var failed = await Propose(e, p, o);
            Assert.Equal(CommercialDrafter.Refused, failed.Outcome);
            Assert.Equal(CommercialDrafter.ExecutorFailed, failed.ReasonCode);
        }

        Assert.Empty(_f.Service.Summary(e.Id).Proposals);
        var calls = _rig.StrongClient.Calls.Count;
        var ex = await Assert.ThrowsAsync<CommercialException>(() => Propose(e, p, o));
        Assert.Equal(CommercialCodes.TooMany, ex.Code);
        Assert.Equal(calls, _rig.StrongClient.Calls.Count);
    }

    [Fact]
    public async Task A_failed_run_after_an_approved_executor_run_is_counted_on_collect()
    {
        var (e, o, p) = Seed();
        _rig.Policy.Outcome = PolicyOutcome.RequireApproval;
        var asked = await Propose(e, p, o);
        Assert.Equal(CommercialDrafter.ApprovalRequiredOutcome, asked.Outcome);
        _rig.StrongClient.Fail = new InvalidOperationException("provider down");
        _rig.Policy.Outcome = PolicyOutcome.Allow;
        await _rig.Approvals.ApproveAsync(asked.ApprovalId!, null, null, CancellationToken.None);

        var collected = await _drafter.CollectAsync(e.Id, asked.ApprovalId!, CommercialActors.Owner, CancellationToken.None);

        Assert.Equal(CommercialDrafter.Refused, collected.Outcome);
        Assert.Equal(CommercialDrafter.ExecutorFailed, collected.ReasonCode);
        Assert.Equal(DraftProposalStates.Closed, _f.Store.GetProposal(asked.ApprovalId!)!.State);
        Assert.Equal(1, _f.Store.CountAssistantWork(p.Id));
    }

    [Theory]
    [InlineData("Pizza", "vedi evil.{nome} grazie")]
    [InlineData("evil.com", "Buongiorno {nome}, vi propongo un foglio.")]
    public async Task A_link_built_by_the_filled_in_name_is_refused(string name, string body)
    {
        var experiment = _f.ApprovedExperiment();
        var offer = _f.NewOffer(experiment.Id);
        var prospect = _f.Service.AddProspect(experiment.Id, name, ProspectChannels.Email, "pizza@cliente.example", "https://registro.example/imprese/rossi", CommercialActors.Assistant);
        _rig.StrongClient.Reply = JsonSerializer.Serialize(new { subject = "Proposta", body });

        var result = await Propose(experiment, prospect, offer);

        Assert.Equal(CommercialDrafter.Refused, result.Outcome);
        Assert.Equal(CommercialDrafter.ExecutorOutputInvalid, result.ReasonCode);
        Assert.Empty(_f.Service.ListDrafts(experiment.Id));
    }

    [Theory]
    [InlineData("Pizza ⓔⓥⓘⓛ.com")]
    [InlineData("Pizza evil⒈com")]
    [InlineData("Pizza \U0001D41E\U0001D42F.com")]
    [InlineData("Pizza evil.͏com")]
    public void A_look_alike_link_in_the_prospect_name_is_refused_after_the_fill(string name)
    {
        var subject = "Proposta";
        var body = "Buongiorno {nome}, vi propongo un foglio.";

        Assert.False(CommercialDrafter.TryFill(ref subject, ref body, name, null), name);
    }

    [Fact]
    public void Legitimate_italian_text_with_latin1_symbols_is_still_accepted()
    {
        var subject = "Proposta per {nome}";
        var body = "Buongiorno {nome}, il foglio costa 49,90 € (½ giornata a 20°). Cordiali saluti – Mario";

        Assert.True(CommercialDrafter.TryFill(ref subject, ref body, "Rossi", null));
    }

    [Theory]
    [InlineData("vedi \U0001D41E\U0001D42F.com oggi")] // mathematical bold letters (surrogate pairs)
    [InlineData("vedi \U0001F101.com oggi")] // digit comma, enclosed alphanumeric supplement
    [InlineData("vedi ⓔⓥⓘⓛ.com oggi")] // circled letters
    [InlineData("vedi evil⒈com oggi")] // digit full stop
    [InlineData("vedi ℅.com oggi")] // letter-like symbol
    [InlineData("vedi evil.͏com oggi")] // combining grapheme joiner, a default-ignorable
    [InlineData("vedi evil.ㅤcom oggi")] // hangul filler
    [InlineData("vedi evil.ⅽⅽ oggi")] // number forms (Nl)
    [InlineData("vedi evil.㏄ oggi")] // CJK squared latin abbreviation (So)
    [InlineData("vedi evil.ʰʰ oggi")] // modifier letters (Lm)
    public void Look_alike_and_invisible_characters_are_refused_in_an_answer(string body)
    {
        var subject = "Proposta";
        var text = body;

        Assert.False(CommercialDrafter.TryFill(ref subject, ref text, "Rossi", null), body);
    }

    [Fact]
    public async Task Hostile_executor_output_with_a_secret_is_never_stored_raw()
    {
        var (e, o, p) = Seed();
        var secret = "ghp_" + new string('Z', 36);
        _rig.StrongClient.Reply = JsonSerializer.Serialize(new { subject = "Proposta", body = "Buongiorno, la chiave e " + secret + " grazie." });

        var result = await Propose(e, p, o);

        Assert.Contains(result.Outcome, new[] { CommercialDrafter.Drafted, CommercialDrafter.Refused });
        var stored = string.Concat(_f.Service.ListDrafts(e.Id).Select(d => d.Subject + d.Body)) + _f.AuditText() + JsonSerializer.Serialize(_f.Store.History(e.Id));
        Assert.DoesNotContain(secret, stored, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Preconditions_refuse_before_the_executor_runs()
    {
        var (e, o, p) = Seed();
        var other = _f.ApprovedExperiment("opp-000000000002");
        var otherProspect = _f.NewProspect(other.Id);
        var otherOffer = _f.NewOffer(other.Id);

        async Task<string> Code(Func<Task> act) => (await Assert.ThrowsAsync<CommercialException>(act)).Code;

        Assert.Equal(CommercialCodes.NotFound, await Code(() => Propose(e, otherProspect, o)));
        Assert.Equal(CommercialCodes.NotFound, await Code(() => Propose(e, p, otherOffer)));
        Assert.Equal(CommercialCodes.InvalidField, await Code(() => _drafter.ProposeAsync(e.Id, "pro-x", o.Id, CommercialActors.Assistant, CancellationToken.None)));
        Assert.Equal(CommercialCodes.Forbidden, await Code(() => _drafter.ProposeAsync(e.Id, p.Id, o.Id, "mallory", CancellationToken.None)));
        using (var cancelled = new CancellationTokenSource())
        {
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Propose(e, p, o, cancelled.Token));
        }

        Assert.Empty(_rig.StrongClient.Calls);

        // Two concurrent proposals for one prospect: the second is refused while the first waits inside the executor.
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _rig.StrongClient.Gate = release.Task;
        var first = Propose(e, p, o);
        Assert.True(await _rig.StrongClient.Arrived.WaitAsync(TimeSpan.FromSeconds(30)));
        // Bounded: a regression that lets the second call through would wait on the gate, so it fails with a timeout instead of hanging the run.
        Assert.Equal(CommercialCodes.DraftingBusy, await Code(() => Propose(e, p, o).WaitAsync(TimeSpan.FromSeconds(30))));
        Assert.Single(_rig.StrongClient.Calls);
        release.SetResult();
        Assert.Equal(CommercialDrafter.Drafted, (await first).Outcome);
        _rig.StrongClient.Gate = null;

        // At most MaxProposalsPerProspect assistant drafts per prospect.
        for (var i = 1; i < CommercialDrafter.MaxProposalsPerProspect; i++)
        {
            Assert.Equal(CommercialDrafter.Drafted, (await Propose(e, p, o)).Outcome);
        }

        Assert.Equal(CommercialDrafter.MaxProposalsPerProspect, _rig.StrongClient.Calls.Count);
        Assert.Equal(CommercialCodes.TooMany, await Code(() => Propose(e, p, o)));
        Assert.Equal(CommercialDrafter.MaxProposalsPerProspect, _rig.StrongClient.Calls.Count);

        // A terminal prospect and an experiment that is no longer approved.
        var lost = _f.NewProspect(e.Id, "perso@altro.example");
        _f.Service.MarkLost(lost.Id, CommercialActors.Owner);
        Assert.Equal(CommercialCodes.InvalidState, await Code(() => Propose(e, lost, o)));
        var open = _f.NewProspect(e.Id, "aperto@altro.example");
        _f.ExperimentStore.Mutate(e.Id, "test_closed", "", ExperimentActors.Owner, _f.Clock.GetUtcNow(), x => x with { Status = ExperimentStatuses.Closed });
        Assert.Equal(CommercialCodes.InvalidState, await Code(() => Propose(e, open, o)));
        Assert.Equal(CommercialDrafter.MaxProposalsPerProspect, _rig.StrongClient.Calls.Count);
        Assert.Contains(DrafterAudit(), r => r.Action == "commercial.draft_proposal_refused" && r.Detail.Contains("reason=" + CommercialCodes.DraftingBusy, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Approval_path_collects_exactly_once()
    {
        var (e, o, p) = Seed();
        _rig.Policy.Outcome = PolicyOutcome.RequireApproval;

        var asked = await Propose(e, p, o);

        Assert.Equal(CommercialDrafter.ApprovalRequiredOutcome, asked.Outcome);
        var approvalId = asked.ApprovalId!;
        Assert.True(CommercialIds.IsApproval(approvalId));
        Assert.Equal(DraftProposalStates.Pending, _f.Store.GetProposal(approvalId)!.State);
        var open = Assert.Single(_f.Service.Summary(e.Id).Proposals);
        Assert.Equal((approvalId, p.Id, o.Id), (open.ApprovalId, open.ProspectId, open.OfferId));
        var otherExperiment = _f.ApprovedExperiment("opp-000000000002");
        Assert.Equal(CommercialCodes.NotFound, (await Assert.ThrowsAsync<CommercialException>(() => _drafter.CollectAsync(otherExperiment.Id, approvalId, CommercialActors.Owner, CancellationToken.None))).Code);
        Assert.Equal(DraftProposalStates.Pending, _f.Store.GetProposal(approvalId)!.State);
        Assert.Equal(CommercialDrafter.Pending, (await _drafter.CollectAsync(e.Id, approvalId, CommercialActors.Owner, CancellationToken.None)).Outcome);
        Assert.Empty(_f.Service.ListDrafts(e.Id));

        _rig.Policy.Outcome = PolicyOutcome.Allow;
        await _rig.Approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);
        var collected = await _drafter.CollectAsync(e.Id, approvalId, CommercialActors.Owner, CancellationToken.None);
        var again = await _drafter.CollectAsync(e.Id, approvalId, CommercialActors.Owner, CancellationToken.None);

        Assert.Equal(CommercialDrafter.Drafted, collected.Outcome);
        Assert.Equal(DraftStatuses.Draft, collected.Draft!.Status);
        Assert.Equal(CommercialDrafter.Refused, again.Outcome);
        Assert.Equal(CommercialDrafter.AlreadyCollected, again.ReasonCode);
        Assert.Single(_f.Service.ListDrafts(e.Id));
        Assert.Equal(DraftProposalStates.Collected, _f.Store.GetProposal(approvalId)!.State);
        Assert.Empty(_f.Service.Summary(e.Id).Proposals);

        // A denied approval stores nothing and closes the proposal.
        var second = _f.NewProspect(e.Id, "secondo@altro.example");
        _rig.Policy.Outcome = PolicyOutcome.RequireApproval;
        var denied = await Propose(e, second, o);
        _rig.Approvals.Deny(denied.ApprovalId!);
        var refused = await _drafter.CollectAsync(e.Id, denied.ApprovalId!, CommercialActors.Owner, CancellationToken.None);
        Assert.Equal(CommercialDrafter.Refused, refused.Outcome);
        Assert.Equal(CommercialDrafter.ExecutorRefused, refused.ReasonCode);
        Assert.Equal(DraftProposalStates.Closed, _f.Store.GetProposal(denied.ApprovalId!)!.State);
        Assert.Single(_f.Service.ListDrafts(e.Id));
        Assert.Equal(CommercialCodes.NotFound, (await Assert.ThrowsAsync<CommercialException>(() => _drafter.CollectAsync(e.Id, "appr-" + new string('0', 32), CommercialActors.Owner, CancellationToken.None))).Code);
    }

    [Fact]
    public async Task Collect_rechecks_the_experiment_and_the_prospect_after_the_paid_run()
    {
        var (e, o, p) = Seed();
        var second = _f.NewProspect(e.Id, "secondo@altro.example");
        _rig.Policy.Outcome = PolicyOutcome.RequireApproval;
        var lostOne = await Propose(e, p, o);
        var closedOne = await Propose(e, second, o);
        Assert.Equal(CommercialDrafter.ApprovalRequiredOutcome, lostOne.Outcome);
        Assert.Equal(CommercialDrafter.ApprovalRequiredOutcome, closedOne.Outcome);
        Assert.NotEqual(lostOne.ApprovalId, closedOne.ApprovalId);
        _rig.Policy.Outcome = PolicyOutcome.Allow;
        await _rig.Approvals.ApproveAsync(lostOne.ApprovalId!, null, null, CancellationToken.None);
        await _rig.Approvals.ApproveAsync(closedOne.ApprovalId!, null, null, CancellationToken.None);

        _f.Service.MarkLost(p.Id, CommercialActors.Owner);
        var afterLost = await _drafter.CollectAsync(e.Id, lostOne.ApprovalId!, CommercialActors.Owner, CancellationToken.None);
        _f.ExperimentStore.Mutate(e.Id, "test_closed", "", ExperimentActors.Owner, _f.Clock.GetUtcNow(), x => x with { Status = ExperimentStatuses.Closed });
        var afterClose = await _drafter.CollectAsync(e.Id, closedOne.ApprovalId!, CommercialActors.Owner, CancellationToken.None);

        foreach (var (result, approvalId) in new[] { (afterLost, lostOne.ApprovalId!), (afterClose, closedOne.ApprovalId!) })
        {
            Assert.Equal(CommercialDrafter.Refused, result.Outcome);
            Assert.Equal(CommercialCodes.InvalidState, result.ReasonCode);
            Assert.Equal(DraftProposalStates.Closed, _f.Store.GetProposal(approvalId)!.State);
        }

        Assert.Empty(_f.Service.ListDrafts(e.Id));
    }

    [Fact]
    public async Task Parking_never_collides_and_a_repeated_package_is_a_distinct_refusal()
    {
        var (e, o, p) = Seed();
        var second = _f.NewProspect(e.Id, "secondo@altro.example");
        _rig.Policy.Outcome = PolicyOutcome.RequireApproval;

        var first = await Propose(e, p, o);
        var other = await Propose(e, second, o);
        var repeated = await Propose(e, p, o);

        Assert.Equal(CommercialDrafter.ApprovalRequiredOutcome, first.Outcome);
        Assert.Equal(CommercialDrafter.ApprovalRequiredOutcome, other.Outcome);
        Assert.NotEqual(first.ApprovalId, other.ApprovalId);
        Assert.True(repeated.Outcome == CommercialDrafter.ApprovalRequiredOutcome || repeated.ReasonCode == CommercialDrafter.ProposalExists, repeated.ReasonCode);
        Assert.NotEqual(CommercialDrafter.StoreFailed, repeated.ReasonCode);
        Assert.Equal(2, _f.Service.Summary(e.Id).Proposals.Count + (repeated.Outcome == CommercialDrafter.ApprovalRequiredOutcome ? -1 : 0));
    }

    [Fact]
    public async Task Never_auto_approves_or_sends()
    {
        var (e, o, p) = Seed();

        var result = await Propose(e, p, o);

        var draft = _f.Service.GetDraft(result.Draft!.Id)!;
        Assert.Equal(DraftStatuses.Draft, _f.Service.Resolve(draft).Status);
        Assert.Null(draft.ActionId);
        Assert.Equal(CommercialCodes.InvalidState, Assert.Throws<CommercialException>(() => _f.Service.MarkSent(draft.Id, CommercialActors.Owner)).Code);
        Assert.DoesNotContain(_f.Audit.ReadAll(), r => r.Action.StartsWith("commercial.approval", StringComparison.Ordinal) || r.Action.StartsWith("commercial.sent", StringComparison.Ordinal));
        Assert.DoesNotContain(_f.Store.History(e.Id), ev => ev.Event.Contains("approval", StringComparison.Ordinal) || ev.Event.Contains("sent", StringComparison.Ordinal));
        Assert.Equal(ProspectStatuses.New, _f.Service.GetProspect(p.Id)!.Status);
    }

    [Fact]
    public async Task Production_composition_never_runs_locally()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-drafter-prod-" + Guid.NewGuid().ToString("n"));
        try
        {
            using var provider = new ServiceCollection().AddRyzhukAssistantCore(root).BuildServiceProvider();
            Assert.Null(provider.GetService<ExecutionService>());
            var drafter = provider.GetRequiredService<CommercialDrafter>();
            var experiments = provider.GetRequiredService<OpportunityExperimentStore>();
            var now = DateTimeOffset.UtcNow;
            var inserted = experiments.Insert(new ExperimentInput(
                "gol-000000000001", "opp-000000000001", "Un mini-template si vende", "EUR incassati", 500, 100, now.AddDays(30), ["Nessuna risposta"],
                [new ExperimentStep(0, "Scrivere ai primi clienti", "gateway", 0, "Risposta ricevuta", "contact")]), ExperimentActors.Assistant, now);
            experiments.Mutate(inserted.Id, "test_approved", "", ExperimentActors.Owner, now, x => x with { Status = ExperimentStatuses.Approved });
            var service = provider.GetRequiredService<CommercialService>();
            var offer = service.AddOffer(inserted.Id, "Mini-template gestionale", "Un foglio pronto per gestire gli ordini.", 49.90m, null, CommercialActors.Assistant);
            var prospect = service.AddProspect(inserted.Id, CommercialFixture.ProspectName, ProspectChannels.Email, CommercialFixture.ProspectAddress, "https://" + Source, CommercialActors.Assistant);

            var result = await drafter.ProposeAsync(inserted.Id, prospect.Id, offer.Id, CommercialActors.Assistant, CancellationToken.None);

            Assert.Equal(CommercialDrafter.Refused, result.Outcome);
            Assert.Contains(result.ReasonCode, new[] { CommercialDrafter.ExecutorRefused, CommercialDrafter.ExecutorFailed });
            Assert.Empty(service.ListDrafts(inserted.Id));
            Assert.Contains(provider.GetRequiredService<AuditLedger>().ReadAll(), r => r.Action == "commercial.draft_proposal_refused");
        }
        finally
        {
            TestDirectories.DeleteRecursive(root);
        }
    }
}
