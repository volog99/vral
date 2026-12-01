using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;

namespace Ryzhuk.Assistant.Core.Identity;

/// <param name="Ops">Record ops are accepted only from <c>CreateImport</c>.</param>
public sealed record ProposalInput(string BaseVersionId, IReadOnlyList<ProposalOp> Ops, string Motivation, IReadOnlyList<EvidenceRef> Evidence);

/// <param name="OpRisks"><c>OpRisks[i]</c> belongs to <c>Proposal.Ops[i]</c>.</param>
public sealed record ProposalView(IdentityProposal Proposal, IReadOnlyList<DiffItem> Diff, IReadOnlyList<IReadOnlyList<string>> OpRisks);

/// <summary>
/// Creates and shows identity proposals. Every server-owned field (entry id, hash, time, supersedes, provenance, verified evidence, record numbers) is
/// set here from the actor and the base version, never taken from the caller. Order: emergency stop, actor, shape, base check, normalization,
/// entry validation, then one atomic save with its audit record; a refusal is audited with its code only, a failed audit stores nothing.
/// </summary>
public sealed partial class IdentityProposalService
{
    private readonly IdentityStore _store;
    private readonly AuditLedger _audit;
    private readonly CapabilityEmergencyStop _stop;
    private readonly SecretRedactor _redactor;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public IdentityProposalService(IdentityStore store, AuditLedger audit, CapabilityEmergencyStop stop, SecretRedactor redactor, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(stop);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(time);
        _store = store;
        _audit = audit;
        _stop = stop;
        _redactor = redactor;
        _time = time;
    }

    /// <summary>Owner or assistant only; any other actor, the import included, is <c>forbidden</c>.</summary>
    public IdentityProposal Create(ProposalInput input, string actor) =>
        Run(input, actor, null, actor is IdentityActors.Owner or IdentityActors.Assistant);

    /// <summary>The importer's door: actor <c>import</c>, <c>IsImport</c>, the import caps and the record ops.</summary>
    internal IdentityProposal CreateImport(ProposalInput input, string bundleHash) =>
        Run(input, IdentityActors.Import, bundleHash, !string.IsNullOrWhiteSpace(bundleHash));

    public ProposalView View(string proposalId)
    {
        var proposal = _store.GetProposal(proposalId ?? string.Empty) ?? throw new IdentityException(IdentityCodes.NotFound, "no such proposal");
        var baseEntries = EntriesOf(proposal.BaseVersionId);
        var after = baseEntries.ToDictionary(e => e.EntryId, StringComparer.Ordinal);
        foreach (var op in proposal.Ops.Where(o => o.Record is null))
        {
            var id = op.NewEntry?.EntryId ?? op.EntryId ?? string.Empty;
            switch (op.Op)
            {
                case ProposalOpKind.Add or ProposalOpKind.Update when op.NewEntry is not null:
                    after[id] = op.NewEntry;
                    break;
                case ProposalOpKind.Retire:
                    after.Remove(id);
                    break;
                case ProposalOpKind.Promote or ProposalOpKind.Demote when after.TryGetValue(id, out var e):
                    after[id] = e with { Level = Step(e.Level, op.Op == ProposalOpKind.Promote ? 1 : -1) };
                    break;
            }
        }

        var baseById = baseEntries.ToDictionary(e => e.EntryId, StringComparer.Ordinal);
        var risks = proposal.Ops.Select(o => OpRisks(o, baseById)).ToList();
        return new ProposalView(proposal, IdentityDiff.Between(baseEntries, after.Values.ToList()), risks);
    }

    /// <summary>The risk of the entry an op puts into effect: its new entry, or for Promote/Demote the existing entry it moves (they carry no new text).</summary>
    private static IReadOnlyList<string> OpRisks(ProposalOp op, IReadOnlyDictionary<string, IdentityEntry> baseById)
    {
        var risks = op.NewEntry is null ? [] : IdentityRules.Risks(op.NewEntry);
        if (op.Op is ProposalOpKind.Promote or ProposalOpKind.Demote && op.EntryId is { } id && baseById.TryGetValue(id, out var existing))
        {
            risks = risks.Concat(IdentityRules.Risks(existing)).Distinct().ToList();
        }

        return risks;
    }

    public IReadOnlyList<DiffItem> Diff(string fromVersionId, string toVersionId) => IdentityDiff.Between(EntriesOf(fromVersionId), EntriesOf(toVersionId));

    private IReadOnlyList<IdentityEntry> EntriesOf(string versionId) =>
        _store.GetVersion(versionId ?? string.Empty) is { } v ? _store.GetEntries(v) : throw new IdentityException(IdentityCodes.NotFound, "no such version");

    private static EpistemicLevel Step(EpistemicLevel level, int by) =>
        level is >= EpistemicLevel.Observed and <= EpistemicLevel.Tested ? (EpistemicLevel)Math.Clamp((int)level + by, (int)EpistemicLevel.Observed, (int)EpistemicLevel.Tested) : level;

    private IdentityProposal Run(ProposalInput input, string actor, string? bundleHash, bool actorAllowed)
    {
        try
        {
            if (_stop.IsActive)
            {
                throw new IdentityException(IdentityCodes.EmergencyStop, "the emergency stop is active");
            }

            if (!actorAllowed)
            {
                throw new IdentityException(IdentityCodes.Forbidden, "this actor may not propose");
            }

            _gate.Wait();
            try
            {
                return Build(input ?? throw new IdentityException(IdentityCodes.InvalidOp, "a proposal needs ops"), actor, bundleHash);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (IdentityException ex) when (ex.Code != IdentityCodes.AuditFailed)
        {
            Refused(actor, ex.Code);
            throw;
        }
    }

    private IdentityProposal Build(ProposalInput input, string actor, string? bundleHash)
    {
        var isImport = bundleHash is not null;
        IdentityRules.ValidateProposalShape(input.Ops, input.Motivation, isImport, _redactor);
        IdentityRules.CheckEvidence(input.Evidence, _redactor);
        if (!_store.TryGetActive(out var active) || active is null)
        {
            throw new IdentityException(IdentityCodes.Unavailable, "no identity is available");
        }

        if (active.FellBack)
        {
            throw new IdentityException(IdentityCodes.IntegrityFailed, "the active identity failed its integrity check");
        }

        if (!string.Equals(input.BaseVersionId, active.Version.VersionId, StringComparison.Ordinal))
        {
            throw new IdentityException(IdentityCodes.ProposalChanged, "the identity changed since the base version");
        }

        var now = _time.GetUtcNow();
        var byId = active.Entries.ToDictionary(e => e.EntryId, StringComparer.Ordinal);
        var ops = input.Ops.Select(op => Normalize(op, actor, bundleHash, byId, now)).ToList();
        var risks = ops.SelectMany(o => OpRisks(o, byId)).Distinct().ToList();
        var proposal = new IdentityProposal(IdentityIds.NewId(), active.Version.VersionId, ops, input.Motivation, Unverified(input.Evidence, actor),
            actor, ProposalStatus.Open, risks, null, now, null, null, isImport);

        if (_stop.IsActive)
        {
            throw new IdentityException(IdentityCodes.EmergencyStop, "the emergency stop is active");
        }

        var auditFailed = false;
        try
        {
            _store.SaveProposal(proposal, p =>
            {
                try
                {
                    _audit.Write(actor, "identity.proposed", "ok", detail: "proposal=" + p.ProposalId);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    auditFailed = true;
                    throw;
                }
            });
        }
        catch (Exception) when (auditFailed)
        {
            throw new IdentityException(IdentityCodes.AuditFailed, "the audit record could not be written");
        }

        return proposal;
    }

    private ProposalOp Normalize(ProposalOp op, string actor, string? bundleHash, Dictionary<string, IdentityEntry> baseEntries, DateTimeOffset now)
    {
        if (op.Record is { } record)
        {
            IdentityRules.ValidateRecord(record, _redactor);
            return op with { Record = new ProposalRecord(
                record.Growth is null ? null : record.Growth with { Seq = 0, At = now, Evidence = Unverified(record.Growth.Evidence, actor) },
                record.Error is null ? null : record.Error with { N = 0, At = now },
                record.Budget is null ? null : record.Budget with { SetBy = IdentityActors.Import, SetAt = now }) };
        }

        if (op.Group is not null && bundleHash is null)
        {
            throw new IdentityException(IdentityCodes.InvalidOp, "groups are import only");
        }

        IdentityEntry? old = null;
        if (op.Op != ProposalOpKind.Add && (op.EntryId is null || !baseEntries.TryGetValue(op.EntryId, out old)))
        {
            throw new IdentityException(IdentityCodes.InvalidOp, "the entry is not active at the base");
        }

        if (op.NewEntry is not { } entry)
        {
            return op;
        }

        var isAdd = op.Op == ProposalOpKind.Add;
        // Tested and Retired are reached only by Promote/Demote (with verified evidence, task 4b), never by Add or Update; an Update keeps the base level.
        var maxLevel = actor == IdentityActors.Assistant ? EpistemicLevel.Theory : EpistemicLevel.Procedure;
        if (isAdd ? entry.Level > maxLevel || !Enum.IsDefined(entry.Level) : entry.Level != old!.Level || old.Level is EpistemicLevel.Tested or EpistemicLevel.Retired)
        {
            throw new IdentityException(IdentityCodes.InvalidLevel, "the level is not allowed here");
        }

        if (!isAdd && entry.Layer != old!.Layer)
        {
            throw new IdentityException(IdentityCodes.InvalidLayer, "an update keeps the layer");
        }

        var untrusted = entry.Provenance?.Untrusted == true;
        var provenance = actor switch
        {
            IdentityActors.Owner => new Provenance(ProvenanceKind.Owner, null, null, untrusted),
            IdentityActors.Assistant => new Provenance(ProvenanceKind.Assistant, null, null, untrusted || old?.Provenance.Untrusted == true),
            _ => new Provenance(ProvenanceKind.Import, entry.Provenance?.Source, bundleHash, false),
        };
        var normalized = entry with
        {
            EntryId = isAdd ? IdentityIds.NewId() : old!.EntryId,
            CreatedAt = now,
            Supersedes = isAdd ? null : old!.ContentHash,
            Provenance = provenance,
            Evidence = Unverified(entry.Evidence, actor),
        };
        IdentityRules.ValidateEntry(normalized, _redactor);
        return op with { EntryId = normalized.EntryId, NewEntry = normalized with { ContentHash = IdentityHashing.ContentHash(normalized) } };
    }

    /// <summary>Only the owner can vouch for evidence; a null list or element is left for the validation to refuse.</summary>
    private static IReadOnlyList<EvidenceRef> Unverified(IReadOnlyList<EvidenceRef> evidence, string actor) =>
        actor == IdentityActors.Owner || evidence is null ? evidence! : evidence.Select(e => e is null ? e! : e with { Verified = false }).ToList();

    private void Refused(string actor, string code)
    {
        try
        {
            // Only the code is audited; the actor is a fixed name (an unknown one is never echoed).
            var who = actor is IdentityActors.Owner or IdentityActors.Assistant or IdentityActors.Import ? actor : "unknown";
            _audit.Write(who, "identity.refused", "refused", reason: code);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The operation is refused either way; a failing audit must not hide the refusal code.
        }
    }
}
