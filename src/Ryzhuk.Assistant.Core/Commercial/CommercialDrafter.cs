using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.Commercial;

/// <summary>
/// TASK-047b2: the assistant proposes an outreach draft for one prospect and one offer of an approved experiment. The writing goes to an EXTERNAL executor through
/// <see cref="ExecutionService.RunBestAsync"/> (every gate applies: policy, owner budget, executor approval, audit, artifact); it is never attempted locally, and a
/// composition without executors refuses. The package carries constant instructions written here, the offer and the prospect's CHANNEL only: never its name,
/// address or source (the executor writes the literal placeholder <c>{nome}</c>, filled in afterwards from the stored row). The answer is untrusted: it is read
/// strictly (exactly <c>subject</c> and <c>body</c>, strings, bounded size and depth), checked by code point, and stored through the same path as
/// <see cref="CommercialService.AddDraft"/> in status <c>draft</c> with actor <c>assistant</c>. Executor text only ever fills those two slots: refusals, audit
/// records and errors carry ids and closed-set codes. Nothing here approves or sends a draft.
/// </summary>
public sealed partial class CommercialDrafter
{
    public const int MaxProposalsPerProspect = 3;
    public const string Drafted = "drafted";
    public const string ApprovalRequiredOutcome = "approval_required";
    public const string Pending = "pending";
    public const string Refused = "refused";
    public const string ExecutorOutputInvalid = "executor_output_invalid";
    public const string ExecutorRefused = "executor_refused";
    public const string ExecutorFailed = "executor_failed";
    public const string AlreadyCollected = CommercialCodes.AlreadyCollected;
    public const string StoreFailed = "store_failed";

    /// <summary>The executor answered with the approval of a proposal already parked (the same package asked twice): nothing new is stored.</summary>
    public const string ProposalExists = "proposal_exists";

    /// <summary>Where the business name goes; replaced by the stored prospect name after validation.</summary>
    public const string NamePlaceholder = "{nome}";

    private const int MaxPlaceholders = 3;
    private const int MaxAnswerBytes = 16 * 1024;
    private const int MaxAnswerDepth = 4;
    private const string AuditOk = "commercial.draft_proposed";
    private const string AuditRefused = "commercial.draft_proposal_refused";

    internal const string Goal =
        "Scrivi in italiano una breve prima email commerciale, cortese e onesta, che proponga l'offerta descritta nel contesto a una piccola attivita. "
        + "Dove va il nome dell'attivita scrivi esattamente il segnaposto {nome} (al massimo tre volte in tutto). Non inventare fatti, sconti, scadenze o urgenze; "
        + "nessun link oltre alla demo indicata; non chiedere dati personali o pagamenti. Rispondi solo con l'oggetto JSON richiesto.";

    internal const string SuccessCriteria =
        "Un solo oggetto JSON con esattamente le chiavi subject (una riga, al massimo 150 caratteri) e body (al massimo 3000 caratteri), solo testo semplice.";

    internal const string ResultSchema =
        "{\"type\":\"object\",\"additionalProperties\":false,\"required\":[\"subject\",\"body\"],\"properties\":{\"subject\":{\"type\":\"string\",\"maxLength\":150},\"body\":{\"type\":\"string\",\"maxLength\":3000}}}";

    private static readonly StepFacts Facts = new(StepTaint.UntrustedInput);

    private readonly ExecutionService? _executions;
    private readonly CommercialService _service;
    private readonly CommercialStore _store;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, byte> _inFlight = new(StringComparer.Ordinal);

    /// <param name="executions">Null in a composition without executors: every proposal is then refused before anything runs.</param>
    public CommercialDrafter(ExecutionService? executions, CommercialService service, CommercialStore store, AuditLedger audit, TimeProvider time)
    {
        _executions = executions;
        _service = service;
        _store = store;
        _audit = audit;
        _time = time;
    }

    /// <summary>
    /// Asks an external executor for a draft. Preconditions throw <see cref="CommercialException"/> before anything runs (audited); once the per-prospect claim is
    /// held the run itself uses <see cref="CancellationToken.None"/> (an accepted paid run is not lost on a client disconnect) and every later failure is a
    /// <c>refused</c> outcome, never an exception.
    /// </summary>
    public async Task<DraftProposal> ProposeAsync(string experimentId, string prospectId, string offerId, string actor, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var ids = Ids(experimentId, prospectId, offerId);
        var (experiment, prospect, offer) = Audited(ids, actor, () =>
        {
            CommercialService.RequireWriter(actor);
            return RequireTargets(experimentId, prospectId, offerId);
        });

        if (!_inFlight.TryAdd(prospect.Id, 0))
        {
            throw Audited(ids, actor, new CommercialException(CommercialCodes.DraftingBusy, "A draft proposal for this prospect is already running."));
        }

        try
        {
            if (_store.CountAssistantWork(prospect.Id) >= MaxProposalsPerProspect)
            {
                throw Audited(ids, actor, new CommercialException(CommercialCodes.TooMany, "Too many assistant drafts for this prospect."));
            }

            if (_store.CountDrafts(experiment.Id) >= _store.DraftCap)
            {
                throw Audited(ids, actor, new CommercialException(CommercialCodes.TooMany, "Too many drafts for this experiment."));
            }

            if (_executions is null)
            {
                return Refuse(ids, actor, ExecutorRefused, approvalId: null);
            }

            var package = new TaskPackage(ExecutorCapabilities.Writing, Goal, MemoryContext(offer, prospect), SuccessCriteria, TaskBudget.Default, ResultSchema);
            var origin = new ActionOrigin { Type = ActionOriginType.SelfInitiative };
            ExecutionResult result;
            try
            {
                result = await _executions.RunBestAsync(package, origin, $"com:{experiment.Id}:{prospect.Id}", CancellationToken.None, Facts).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // After the claim a paid run never becomes an exception the caller could answer by paying again; a cancellation is counted and audited first.
                CountFailedRun(prospect.Id, ExecutorFailed);
                var refused = Refuse(ids, actor, ExecutorFailed, approvalId: null);
                if (ex is OperationCanceledException && ct.IsCancellationRequested)
                {
                    throw;
                }

                return refused;
            }

            if (result.Status == ExecutionStatus.ApprovalRequired && result.ReasonCode == ExecutionService.OwnerRequestReason)
            {
                // Every executor failed and the service fell back to an owner request: that is a failed (possibly paid) run, not an approval to wait on.
                CountFailedRun(prospect.Id, ExecutorFailed);
                return Refuse(ids, actor, ExecutorFailed, approvalId: null);
            }

            if (result.Status == ExecutionStatus.ApprovalRequired && CommercialIds.IsApproval(result.ApprovalId))
            {
                // An earlier hop of the chain may have been charged before a later one asked for approval: that money counts even if the approval is never granted.
                if (SpentBeforeParking(result))
                {
                    CountFailedRun(prospect.Id, ExecutorFailed);
                }

                return Park(ids, actor, new DraftProposalRow(result.ApprovalId!, experiment.Id, prospect.Id, offer.Id, _time.GetUtcNow(), DraftProposalStates.Pending));
            }

            return Settle(ids, actor, experiment.Id, prospect, offer, result, consume: null);
        }
        finally
        {
            _inFlight.TryRemove(prospect.Id, out _);
        }
    }

    /// <summary>
    /// Reads where the executor approval of a parked proposal stands: still pending, settled (the answer goes through the same validation and the proposal is
    /// consumed in the draft's own transaction, so a second collect stores nothing) or not granted (the proposal is closed). The experiment and the prospect are
    /// checked again first.
    /// </summary>
    public Task<DraftProposal> CollectAsync(string experimentId, string approvalId, string actor, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var row = Audited(Ids(experimentId, null, null), actor, () =>
        {
            CommercialService.RequireWriter(actor);
            if (!CommercialIds.IsExperiment(experimentId) || !CommercialIds.IsApproval(approvalId))
            {
                throw new CommercialException(CommercialCodes.InvalidField, "Invalid experiment or approval id.");
            }

            return _store.GetProposal(approvalId) is { } found && found.ExperimentId == experimentId
                ? found
                : throw new CommercialException(CommercialCodes.NotFound, "Unknown proposal for this experiment.");
        });
        var ids = Ids(row.ExperimentId, row.ProspectId, row.OfferId);
        if (row.State != DraftProposalStates.Pending)
        {
            return Task.FromResult(Refuse(ids, actor, AlreadyCollected, approvalId));
        }

        if (_executions is null)
        {
            return Task.FromResult(Close(ids, actor, approvalId, ExecutorRefused));
        }

        var poll = _executions.PollApproval(approvalId);
        if (poll.State == ApprovalPollState.Pending)
        {
            return Task.FromResult(new DraftProposal(Pending, null, approvalId, Pending));
        }

        if (poll is not { State: ApprovalPollState.Settled, Result: { } result })
        {
            return Task.FromResult(Close(ids, actor, approvalId, ExecutorRefused));
        }

        Prospect prospect;
        Offer offer;
        try
        {
            (_, prospect, offer) = RequireTargets(row.ExperimentId, row.ProspectId, row.OfferId);
        }
        catch (CommercialException ex)
        {
            return Task.FromResult(Close(ids, actor, approvalId, ex.Code));
        }

        return Task.FromResult(Settle(ids, actor, row.ExperimentId, prospect, offer, result, consume: approvalId));
    }

    private (OpportunityExperiments.OpportunityExperiment Experiment, Prospect Prospect, Offer Offer) RequireTargets(string experimentId, string prospectId, string offerId)
    {
        var experiment = _service.RequireExperiment(experimentId, mustBeApproved: true);
        if (!CommercialIds.IsProspect(prospectId) || !CommercialIds.IsOffer(offerId))
        {
            throw new CommercialException(CommercialCodes.InvalidField, "Invalid prospect or offer id.");
        }

        var prospect = _store.GetProspect(prospectId);
        var offer = _store.GetOffer(offerId);
        if (prospect is null || prospect.ExperimentId != experiment.Id || offer is null || offer.ExperimentId != experiment.Id)
        {
            throw new CommercialException(CommercialCodes.NotFound, "Unknown prospect or offer for this experiment.");
        }

        if (ProspectStatuses.IsTerminal(prospect.Status))
        {
            throw new CommercialException(CommercialCodes.InvalidState, "The prospect is closed.");
        }

        return (experiment, prospect, offer);
    }

    /// <summary>Offer facts, the prospect's channel and its id (so two prospects never share one package and one approval): never its name, address or source.</summary>
    private static string MemoryContext(Offer offer, Prospect prospect) => string.Create(CultureInfo.InvariantCulture,
        $"Offerta: {offer.Title}\nDescrizione: {offer.Description}\nPrezzo: {offer.PriceEur:0.00} EUR\nDemo: {offer.DemoUrl ?? "nessuna"}\nCanale del contatto: {prospect.Channel}\nRiferimento del contatto: {prospect.Id}");

    private DraftProposal Park(string ids, string actor, DraftProposalRow row)
    {
        try
        {
            if (_store.GetProposal(row.ApprovalId) is not null)
            {
                return Refuse(ids, actor, ProposalExists, row.ApprovalId);
            }

            _store.InsertProposal(row, actor, saved => _audit.Write(actor: actor, action: AuditOk, outcome: "ok", detail: $"{ids} outcome={ApprovalRequiredOutcome} reason=approval_required approval={saved.ApprovalId}"));
            return new DraftProposal(ApprovalRequiredOutcome, null, row.ApprovalId, ApprovalRequiredOutcome);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            return Refuse(ids, actor, ProposalExists, row.ApprovalId); // a concurrent park of the same approval won the primary key
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            CountFailedRun(row.ProspectId, StoreFailed);
            return Refuse(ids, actor, StoreFailed, row.ApprovalId);
        }
    }

    internal static bool SpentBeforeParking(ExecutionResult result) => result.ChainCostEur > 0m || result.CostEur > 0m;

    /// <summary>A failed run may have been paid, and so may a chain that ended in a refusal after an earlier hop spent money.</summary>
    internal static bool WasPaid(ExecutionResult result, string code) => code == ExecutorFailed || result.ChainCostEur > 0m || result.CostEur > 0m;

    /// <summary>A finished run: a completed answer is validated and stored, anything else is refused. Never throws after the paid run.</summary>
    private DraftProposal Settle(string ids, string actor, string experimentId, Prospect prospect, Offer offer, ExecutionResult result, string? consume)
    {
        if (result.Status != ExecutionStatus.Completed || result.ArtifactId is null)
        {
            var code = result.Status is ExecutionStatus.Refused or ExecutionStatus.ApprovalRequired ? ExecutorRefused : ExecutorFailed;
            return Fail(ids, actor, prospect.Id, code, consume, paid: WasPaid(result, code));
        }

        string? answer;
        try
        {
            answer = _executions!.ReadArtifact(result.ArtifactId);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            answer = null;
        }

        if (!TryReadAnswer(answer, out var subject, out var body) || !TryFill(ref subject, ref body, prospect.Name, offer.DemoUrl))
        {
            return Fail(ids, actor, prospect.Id, ExecutorOutputInvalid, consume, paid: true);
        }

        try
        {
            var draft = _service.AddDraftCore(experimentId, prospect.Id, offer.Id, subject, body, CommercialActors.Assistant, MaxProposalsPerProspect, consume);
            TryAudit(actor, AuditOk, "ok", $"{ids} outcome={Drafted} reason=ok draft={draft.Id}");
            return new DraftProposal(Drafted, draft, consume, "ok");
        }
        catch (CommercialException ex)
        {
            var code = ex.Code switch
            {
                CommercialCodes.LegalityFloor => CommercialCodes.LegalityFloor,
                CommercialCodes.InvalidField => ExecutorOutputInvalid,
                _ => ex.Code,
            };
            return code == AlreadyCollected
                ? Refuse(ids, actor, code, consume)
                : Fail(ids, actor, prospect.Id, code, consume, paid: code is ExecutorOutputInvalid or CommercialCodes.LegalityFloor or CommercialCodes.TooMany);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            // Rolled back: the proposal (if any) is still pending, so a later collect can store the draft.
            if (consume is null)
            {
                CountFailedRun(prospect.Id, StoreFailed);
            }

            return Refuse(ids, actor, StoreFailed, consume);
        }
    }

    /// <summary>Exactly <c>{"subject":string,"body":string}</c>, each key once, nothing else, within 16 KiB and depth 4; the raw strings are returned unnormalised.</summary>
    internal static bool TryReadAnswer(string? json, out string subject, out string body)
    {
        subject = body = string.Empty;
        if (string.IsNullOrEmpty(json) || json.Length > MaxAnswerBytes || Encoding.UTF8.GetByteCount(json) > MaxAnswerBytes)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaxAnswerDepth });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            string? s = null;
            string? b = null;
            var count = 0;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                count++;
                if (property.Value.ValueKind != JsonValueKind.String)
                {
                    return false;
                }

                switch (property.Name)
                {
                    case "subject" when s is null:
                        s = property.Value.GetString();
                        break;
                    case "body" when b is null:
                        b = property.Value.GetString();
                        break;
                    default:
                        return false; // unknown or repeated key
                }
            }

            if (count != 2 || s is null || b is null)
            {
                return false;
            }

            subject = s;
            body = b;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return false; // includes a lone surrogate escape
        }
    }

    /// <summary>Code-point check of the raw answer, no link but the offer's own demo URL, at most three placeholders, the stored name filled in and the caps checked again.</summary>
    internal static bool TryFill(ref string subject, ref string body, string name, string? demoUrl)
    {
        try
        {
            subject = CommercialText.Required(subject, CommercialService.MaxSubject, multiline: false, "subject");
            body = CommercialText.Required(body, CommercialService.MaxBody, multiline: true, "body");
            var placeholders = Count(subject) + Count(body);
            if (HasDeceptiveCharacter(subject) || HasDeceptiveCharacter(body) || HasForeignLink(subject, demoUrl) || HasForeignLink(body, demoUrl) || placeholders > MaxPlaceholders)
            {
                return false;
            }

            // The stored name is data the executor never saw: a link in it, or one it builds with the text around the placeholder ("evil.{nome}"), is checked too.
            if (placeholders > 0 && HasForeignLink(name, demoUrl))
            {
                return false;
            }

            var filledSubject = CommercialText.Required(subject.Replace(NamePlaceholder, name, StringComparison.Ordinal), CommercialService.MaxSubject, multiline: false, "subject");
            var filledBody = CommercialText.Required(body.Replace(NamePlaceholder, name, StringComparison.Ordinal), CommercialService.MaxBody, multiline: true, "body");
            if (HasDeceptiveCharacter(filledSubject) || HasDeceptiveCharacter(filledBody) || HasForeignLink(filledSubject, demoUrl) || HasForeignLink(filledBody, demoUrl))
            {
                return false;
            }

            subject = filledSubject;
            body = filledBody;
            return true;
        }
        catch (CommercialException)
        {
            return false;
        }
    }

    /// <summary>
    /// Link-like text in an executor answer: a scheme (<c>x://</c>, <c>mailto:</c>), <c>www.</c> or a scheme-less <c>label.tld</c> (autolinked by mail clients, also
    /// e-mail addresses); letters and digits are Unicode-aware and U+3002, U+FF0E, U+FF61 count as dots. A whitespace-separated token is exempt only when, after
    /// trimming sentence punctuation, it is exactly the offer's demo URL or a known honest abbreviation (never a substring removal, so the demo URL cannot be
    /// extended). A match that times out counts as a link. Checked on the raw answer, before the stored name is filled in.
    /// </summary>
    internal static bool HasForeignLink(string text, string? demoUrl)
    {
        var scanned = new StringBuilder(text.Length);
        foreach (var token in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var core = token.TrimStart(LeadingPunctuation).TrimEnd(TrailingPunctuation);
            if ((!string.IsNullOrEmpty(demoUrl) && string.Equals(core, demoUrl, StringComparison.Ordinal)) || HonestAbbreviations.Contains(core))
            {
                continue;
            }

            // The placeholder is a word character: the stored name is filled in after this check.
            scanned.Append(token.Replace(NamePlaceholder, "a", StringComparison.Ordinal)).Append(' ');
        }

        var normalised = scanned.ToString().Normalize(NormalizationForm.FormKC).Replace('。', '.').Replace('．', '.').Replace('｡', '.').Replace('․', '.').Replace('﹒', '.'); // explicit: NFKC is a no-op in invariant-globalization hosts
        try
        {
            return LinkPattern().IsMatch(normalised);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    /// <summary>
    /// Characters a browser's IDNA mapping can fold into a plain letter or dot but that neither <c>\p{L}</c> nor <see cref="string.Normalize(NormalizationForm)"/> can
    /// be relied on to catch (FormKC is a no-op under InvariantGlobalization): anything outside the BMP (surrogate pairs), enclosed and letter-like alphanumerics
    /// (U+2100-214F, U+2460-24FF) and default-ignorable code points (U+034F, U+061C, U+115F/1160, U+17B4/17B5, U+180B-180F, U+3164, U+FFA0, U+FE00-FE0F).
    /// Any symbol, number-like or modifier letter above Latin-1 (categories So, No, Nl, Lm: number forms, CJK squared abbreviations, ...) is refused too, since a
    /// denylist of ranges is never complete; Latin-1 symbols such as the euro-adjacent degree and fractions stay. Run on the raw answer and on the filled text
    /// (so the stored name is covered). A draft needs none of them, so the answer is refused.
    /// </summary>
    private static bool HasDeceptiveCharacter(string text)
    {
        foreach (var c in text)
        {
            if (char.IsSurrogate(c)
                || c is >= '℀' and <= '⅏'
                || c is >= '①' and <= '⓿'
                || c is '͏' or '؜' or 'ᅟ' or 'ᅠ' or '឴' or '឵' or 'ㅤ' or 'ﾠ'
                || c is >= '᠋' and <= '᠏'
                || c is >= '︀' and <= '️'
                || (c > 'ÿ' && char.GetUnicodeCategory(c) is UnicodeCategory.OtherSymbol or UnicodeCategory.OtherNumber or UnicodeCategory.LetterNumber or UnicodeCategory.ModifierLetter))
            {
                return true;
            }
        }

        return false;
    }

    private static readonly char[] LeadingPunctuation = ['(', '[', '{', '"', '\'', '<'];
    private static readonly char[] TrailingPunctuation = ['.', ',', ';', ':', '!', '?', ')', ']', '}', '"', '\'', '>'];
    private static readonly HashSet<string> HonestAbbreviations = new(["dott.ssa", "prof.ssa", "p.iva", "sig.ra"], StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"\p{L}[\p{L}\p{M}\p{N}+.\-]*://|mailto:|\bwww\.|[\p{L}\p{M}\p{N}\-]+\.\p{L}{2,}|(?<!\d)\d{1,3}(?:\.\d{1,3}){3}(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex LinkPattern();

    private static int Count(string text)
    {
        var count = 0;
        for (var at = text.IndexOf(NamePlaceholder, StringComparison.Ordinal); at >= 0; at = text.IndexOf(NamePlaceholder, at + NamePlaceholder.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>A paid run that stored nothing still uses one of the prospect's proposals; a failure to record it is swallowed (the run is already paid).</summary>
    private void CountFailedRun(string prospectId, string reason)
    {
        try
        {
            _store.RecordFailedRun(prospectId, reason, _time.GetUtcNow());
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            // Nothing more to do; the audit of the refusal still follows.
        }
    }

    /// <summary>
    /// A finished run that stored nothing. A direct propose records a paid run at once; a collected proposal records it only when this call closed the
    /// proposal, so two concurrent collects (or a close that failed and leaves it pending, which already counts) never record one paid run twice.
    /// </summary>
    private DraftProposal Fail(string ids, string actor, string prospectId, string code, string? consume, bool paid)
    {
        if (consume is null)
        {
            if (paid)
            {
                CountFailedRun(prospectId, code);
            }

            return Refuse(ids, actor, code, null);
        }

        return Close(ids, actor, consume, code, paid ? prospectId : null);
    }

    internal DraftProposal Close(string ids, string actor, string approvalId, string code, string? countFailedRunFor = null)
    {
        try
        {
            if (_store.CloseProposal(approvalId, _time.GetUtcNow()) && countFailedRunFor is not null)
            {
                CountFailedRun(countFailedRunFor, code);
            }
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            // Still pending: a later collect decides again; nothing was stored.
        }

        return Refuse(ids, actor, code, approvalId);
    }

    private DraftProposal Refuse(string ids, string actor, string code, string? approvalId)
    {
        TryAudit(actor, AuditRefused, "deny", $"{ids} outcome={Refused} reason={code}");
        return new DraftProposal(Refused, null, approvalId, code);
    }

    private T Audited<T>(string ids, string actor, Func<T> check)
    {
        try
        {
            return check();
        }
        catch (CommercialException ex)
        {
            throw Audited(ids, actor, ex);
        }
    }

    private CommercialException Audited(string ids, string actor, CommercialException ex)
    {
        TryAudit(actor, AuditRefused, "deny", $"{ids} outcome={Refused} reason={ex.Code}");
        return ex;
    }

    private void TryAudit(string actor, string action, string outcome, string detail)
    {
        try
        {
            _audit.Write(actor: CommercialActors.Owner == actor || CommercialActors.Assistant == actor ? actor : "unknown", action: action, outcome: outcome, detail: detail);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            // The decision already happened (refusal, or a draft whose own audit record was written inside its transaction).
        }
    }

    /// <summary>Ids for the audit detail; a value of the wrong shape is never echoed.</summary>
    private static string Ids(string? experimentId, string? prospectId, string? offerId) =>
        $"experiment={Shape(experimentId, CommercialIds.IsExperiment)} prospect={Shape(prospectId, CommercialIds.IsProspect)} offer={Shape(offerId, CommercialIds.IsOffer)}";

    private static string Shape(string? id, Func<string, bool> valid) => id is not null && valid(id) ? id : "-";

    private static bool IsStoreFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException;
}
