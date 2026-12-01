namespace Ryzhuk.Assistant.Core.Identity;

/// <param name="BaseVersionId">The base the owner saw; it must still be the proposal base and the active version.</param>
/// <param name="Accept">Distinct indices into the proposal ops; empty rejects the whole proposal.</param>
/// <param name="Edits">Replacement text and reason for some accepted Add/Update ops (keys are a subset of <paramref name="Accept"/>).</param>
public sealed record DecideInput(string BaseVersionId, IReadOnlyList<int> Accept, IReadOnlyDictionary<int, (string Text, string Why)> Edits, string? Note);

/// <summary>
/// Owner-only decide and rollback. The decision is one atomic commit: the proposal must still be Open inside the transaction (the single-use claim, so a
/// retried or concurrent accept never re-runs the stale marking or the records), the audit record is written in the same transaction, and a failed
/// audit leaves the active pointer where it was. Record ops get their Seq/N in that transaction.
/// </summary>
public sealed partial class IdentityProposalService
{
    /// <summary>Owner only. Null when <c>Accept</c> is empty: the proposal is Rejected and no version is made.</summary>
    public IdentityVersion? Decide(string proposalId, DecideInput input, string actor) =>
        Guarded(actor, () => DecideCore(proposalId, input, actor));

    /// <summary>Owner only. The target's entries become a new version whose parent is the active one.</summary>
    public IdentityVersion Rollback(string toVersionId, string motivation, string actor) =>
        Guarded(actor, () => RollbackCore(toVersionId, motivation, actor))!;

    private T Guarded<T>(string actor, Func<T> body)
    {
        try
        {
            if (_stop.IsActive)
            {
                throw new IdentityException(IdentityCodes.EmergencyStop, "the emergency stop is active");
            }

            if (actor != IdentityActors.Owner)
            {
                throw new IdentityException(IdentityCodes.Forbidden, "only the owner may decide");
            }

            _gate.Wait();
            try
            {
                return body();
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

    private IdentityVersion? DecideCore(string proposalId, DecideInput input, string actor)
    {
        if (input?.Accept is null)
        {
            throw new IdentityException(IdentityCodes.InvalidOp, "a decision needs the accepted indices");
        }

        RequireAvailable();
        var proposal = _store.GetProposal(proposalId ?? string.Empty) ?? throw new IdentityException(IdentityCodes.NotFound, "no such proposal");
        if (proposal.Status == ProposalStatus.Stale)
        {
            throw new IdentityException(IdentityCodes.ProposalChanged, "the identity changed since the base version");
        }

        if (proposal.Status != ProposalStatus.Open)
        {
            throw new IdentityException(IdentityCodes.ProposalClosed, "the proposal is already decided");
        }

        var accept = input.Accept;
        var edits = input.Edits ?? new Dictionary<int, (string Text, string Why)>();
        if (accept.Any(i => i < 0 || i >= proposal.Ops.Count) || accept.Distinct().Count() != accept.Count || edits.Keys.Any(k => !accept.Contains(k)))
        {
            throw new IdentityException(IdentityCodes.InvalidOp, "the accepted indices are not valid");
        }

        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note;
        IdentityRules.ValidateNote(note, _redactor);
        var now = _time.GetUtcNow();
        if (accept.Count == 0)
        {
            var rejected = proposal with { Status = ProposalStatus.Rejected, DecidedAt = now, OwnerNote = note };
            AuditedWrite(audit => _store.CloseProposal(rejected, _ => audit()), actor, "identity.decided", "proposal=" + proposal.ProposalId + " status=Rejected");
            return null;
        }

        var baseEntries = CheckBase(proposal, input.BaseVersionId, actor);
        var list = baseEntries.ToList();
        var records = new List<ProposalRecord>();
        foreach (var i in accept.Order())
        {
            Apply(proposal, i, edits.TryGetValue(i, out var edit) ? edit : null, list, records, now);
        }

        IdentityRules.ValidateVersionLimits(list);
        var status = accept.Count == proposal.Ops.Count ? ProposalStatus.Accepted : ProposalStatus.Partial;
        var decided = proposal with { Status = status, DecidedAt = now, OwnerNote = note };
        var versionId = IdentityHashing.VersionId(proposal.BaseVersionId, list.Select(e => e.ContentHash));
        var detail = "proposal=" + proposal.ProposalId + " version=" + versionId + " status=" + status + " accepted=" + accept.Count;
        return AuditedWrite(audit => _store.Commit(new IdentityCommit(proposal.BaseVersionId, list, proposal.Motivation, actor, true, decided, records, true), _ => audit()),
            actor, "identity.decided", detail);
    }

    /// <summary>The base must be the one the owner saw, intact, and still the active version; a moved base makes the proposal Stale, a broken one Blocked.</summary>
    private IReadOnlyList<IdentityEntry> CheckBase(IdentityProposal proposal, string inputBase, string actor)
    {
        if (!string.Equals(inputBase, proposal.BaseVersionId, StringComparison.Ordinal))
        {
            throw Closing(proposal, ProposalStatus.Stale, actor, IdentityCodes.ProposalChanged, "the identity changed since the base version");
        }

        var baseVersion = _store.GetVersion(proposal.BaseVersionId);
        var entries = baseVersion is null ? null : _store.GetEntries(baseVersion);
        if (baseVersion is null || entries is null || !IdentityHashing.Verify(baseVersion, entries))
        {
            throw Closing(proposal, ProposalStatus.Blocked, actor, IdentityCodes.IntegrityFailed, "the base version failed its integrity check");
        }

        var active = ActiveOrThrow();
        if (!string.Equals(active.Version.VersionId, proposal.BaseVersionId, StringComparison.Ordinal))
        {
            throw Closing(proposal, ProposalStatus.Stale, actor, IdentityCodes.ProposalChanged, "the identity changed since the base version");
        }

        return entries;
    }

    private IdentityException Closing(IdentityProposal proposal, ProposalStatus status, string actor, string code, string message)
    {
        var closed = proposal with { Status = status };
        AuditedWrite(audit => _store.CloseProposal(closed, _ => audit()), actor, "identity.proposal_closed", "proposal=" + proposal.ProposalId + " status=" + status);
        return new IdentityException(code, message);
    }

    private void Apply(IdentityProposal proposal, int index, (string Text, string Why)? edit, List<IdentityEntry> list, List<ProposalRecord> records, DateTimeOffset now)
    {
        var op = proposal.Ops[index];
        if (op.Record is { } record)
        {
            records.Add(edit is null ? record : throw new IdentityException(IdentityCodes.InvalidOp, "a record op has no text to edit"));
            return;
        }

        var at = list.FindIndex(e => string.Equals(e.EntryId, op.EntryId ?? op.NewEntry?.EntryId, StringComparison.Ordinal));
        switch (op.Op)
        {
            case ProposalOpKind.Add when at < 0:
                list.Add(Edited(op, edit));
                break;
            case ProposalOpKind.Update when at >= 0:
                list[at] = Edited(op, edit);
                break;
            case ProposalOpKind.Retire when at >= 0 && edit is null:
                list.RemoveAt(at);
                break;
            case ProposalOpKind.Promote or ProposalOpKind.Demote when at >= 0 && edit is null:
                list[at] = Stepped(list[at], op.Op == ProposalOpKind.Promote ? 1 : -1, proposal.Evidence, now);
                break;
            default:
                throw new IdentityException(IdentityCodes.InvalidOp, "the op cannot be applied");
        }
    }

    /// <summary>An edit replaces only text and reason; the entry is validated again and gets a new hash (same level, id, layer).</summary>
    private IdentityEntry Edited(ProposalOp op, (string Text, string Why)? edit)
    {
        var entry = op.NewEntry ?? throw new IdentityException(IdentityCodes.InvalidOp, "the op has no entry");
        if (edit is not { } e)
        {
            return entry;
        }

        var edited = entry with { Text = e.Text, Why = e.Why };
        IdentityRules.ValidateEntry(edited, _redactor);
        return edited with { ContentHash = IdentityHashing.ContentHash(edited) };
    }

    /// <summary>One level up or down. Tested needs verified evidence: the owner's own on the proposal or already on the entry (an assistant cannot verify).</summary>
    private IdentityEntry Stepped(IdentityEntry old, int by, IReadOnlyList<EvidenceRef> proposalEvidence, DateTimeOffset now)
    {
        var level = Step(old.Level, by);
        if (level == old.Level)
        {
            throw new IdentityException(IdentityCodes.InvalidLevel, "the level cannot move that way");
        }

        var evidence = old.Evidence;
        if (level == EpistemicLevel.Tested)
        {
            if (!proposalEvidence.Concat(old.Evidence).Any(e => e.Verified))
            {
                throw new IdentityException(IdentityCodes.InvalidEvidence, "Tested needs verified evidence");
            }

            evidence = old.Evidence.Concat(proposalEvidence.Where(e => e.Verified)).Distinct().ToList();
            IdentityRules.CheckEvidence(evidence, _redactor);
        }

        var moved = old with { Level = level, Evidence = evidence, Supersedes = old.ContentHash, CreatedAt = now };
        return moved with { ContentHash = IdentityHashing.ContentHash(moved) };
    }

    private IdentityVersion RollbackCore(string toVersionId, string motivation, string actor)
    {
        IdentityRules.ValidateMotivation(motivation, _redactor);
        RequireAvailable();
        var target = _store.GetVersion(toVersionId ?? string.Empty) ?? throw new IdentityException(IdentityCodes.NotFound, "no such version");
        var entries = _store.GetEntries(target);
        if (!IdentityHashing.Verify(target, entries))
        {
            throw new IdentityException(IdentityCodes.IntegrityFailed, "the target version failed its integrity check");
        }

        var active = ActiveOrThrow();
        if (active.Entries.Select(e => e.ContentHash).Order(StringComparer.Ordinal).SequenceEqual(entries.Select(e => e.ContentHash).Order(StringComparer.Ordinal), StringComparer.Ordinal))
        {
            throw new IdentityException(IdentityCodes.InvalidOp, "the active identity already has this content");
        }

        IdentityRules.ValidateVersionLimits(entries);
        var versionId = IdentityHashing.VersionId(active.Version.VersionId, entries.Select(e => e.ContentHash));
        return AuditedWrite(audit => _store.Commit(new IdentityCommit(active.Version.VersionId, entries, motivation, actor, true, null, []), _ => audit()),
            actor, "identity.rolled_back", "to=" + target.VersionId + " version=" + versionId);
    }

    private void RequireAvailable()
    {
        if (_store.Availability != IdentityAvailability.Available)
        {
            throw new IdentityException(IdentityCodes.Unavailable, "no identity is available");
        }
    }

    private ActiveIdentity ActiveOrThrow() =>
        !_store.TryGetActive(out var active) || active is null
            ? throw new IdentityException(IdentityCodes.Unavailable, "no identity is available")
            : active.FellBack ? throw new IdentityException(IdentityCodes.IntegrityFailed, "the active identity failed its integrity check") : active;

    /// <summary>Runs a store write whose audit record is written inside its transaction; a failing audit rolls the write back and surfaces as <c>audit_failed</c>.</summary>
    private T AuditedWrite<T>(Func<Action, T> write, string actor, string action, string detail)
    {
        var auditFailed = false;
        try
        {
            return write(() =>
            {
                // The stop may have been engaged while this call waited on the gate: re-check inside the transaction, so every write refuses and rolls back.
                if (_stop.IsActive)
                {
                    throw new IdentityException(IdentityCodes.EmergencyStop, "the emergency stop is active");
                }

                try
                {
                    _audit.Write(actor, action, "ok", detail: detail);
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
    }

    private void AuditedWrite(Action<Action> write, string actor, string action, string detail) =>
        AuditedWrite<bool>(audit =>
        {
            write(audit);
            return true;
        }, actor, action, detail);
}
