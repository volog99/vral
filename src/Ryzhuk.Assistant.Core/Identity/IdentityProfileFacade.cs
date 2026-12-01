using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Profile;

namespace Ryzhuk.Assistant.Core.Identity;

/// <summary>
/// <c>/profile</c> served from the identity <c>style</c> layer (IDENT1B3, spec sec. 5.3: <c>profile.json</c> is frozen, never written here). Every write goes through
/// <see cref="IdentityProposalService"/>, so the identity gates, the owner-only decision and the emergency stop apply unchanged: an owner edit is a proposal
/// and its decision in one call, an assistant edit is an open proposal and is refused while the identity is empty. Only the owner gives an empty identity its genesis here
/// (a direct commit, audited under the owner inside the transaction with the stop re-checked). An audit that cannot be written surfaces as an <see cref="IOException"/> (the endpoint's 503). Unknown or unreadable state is never "empty": it refuses writes and <see cref="TryGet"/> returns null.
/// </summary>
public sealed class IdentityProfileFacade : IProfileStyleSource
{
    private const string OwnerMotivation = "Updated from the profile panel";
    private const string AssistantMotivation = "Proposed from the profile panel";
    private const string Reason = "Changed through the profile";
    private static readonly string[] Fields = ["name", "address", "tone", "style", "traits"];
    private static readonly IReadOnlyDictionary<int, (string Text, string Why)> NoEdits = new Dictionary<int, (string, string)>();

    private readonly IdentityStore _store;
    private readonly IdentityProposalService _proposals;
    private readonly AuditLedger _audit;
    private readonly CapabilityEmergencyStop _stop;
    private readonly SecretRedactor _redactor;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public IdentityProfileFacade(IdentityStore store, IdentityProposalService proposals, AuditLedger audit, CapabilityEmergencyStop stop, SecretRedactor redactor, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(proposals);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(stop);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(time);
        _store = store;
        _proposals = proposals;
        _audit = audit;
        _stop = stop;
        _redactor = redactor;
        _time = time;
    }

    private enum Kind { Unusable, Empty, Ready }

    private sealed record State(Kind Kind, ActiveIdentity? Active = null);

    /// <summary>Never throws: any fault means "no identity style" and the caller falls back to the file view.</summary>
    public ProfileView? TryGet()
    {
        try
        {
            if (Snapshot().Active is not { } active)
            {
                return null;
            }

            var current = Style(active.Entries) is { Count: > 0 } style ? IdentityProfileMapping.FromStyleEntries(style, ProfileStatuses.Active, active.Version.CreatedAt, Who(active.Version.Author)) : null;
            var proposal = OpenProposal(active)?.Profile;
            return new ProfileView(current, proposal, current is not null ? ProfileStatuses.Active : proposal is not null ? ProfileStatuses.Proposed : ProfileStatuses.None, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>Never throws. The style of the verified active version (or of its verified ancestor, as the identity prompt does) from eligible entries only; a missing fact gives null.</summary>
    public bool TryGetPromptProfile(out AssistantProfile? profile)
    {
        profile = null;
        try
        {
            if (_store.Availability != IdentityAvailability.Available)
            {
                return false;
            }

            if (_store.TryGetActive(out var active) && active is not null)
            {
                var eligible = Style(active.Entries).Where(IdentityCompiler.IsEligible).ToList();
                profile = eligible.Count == 0 ? null : IdentityProfileMapping.FromStyleEntries(eligible, ProfileStatuses.Active, active.Version.CreatedAt, Who(active.Version.Author));
            }

            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            profile = null;
            return true;
        }
    }

    public AssistantProfile Update(ProfileInput input, string actor)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (actor is not (ProfileActors.Owner or ProfileActors.Assistant))
        {
            throw new ProfileException(ProfileCodes.Forbidden);
        }

        RequireNotStopped();
        var normalized = ProfileRules.Normalize(input);
        var profile = new AssistantProfile(normalized.Name!, normalized.Address!, normalized.Tone!, normalized.Style!, normalized.Traits is null ? null! : normalized.Traits.Select(t => t!).ToList(),
            actor == ProfileActors.Owner ? ProfileStatuses.Active : ProfileStatuses.Proposed, _time.GetUtcNow(), actor);
        if (ProfileRules.FirstInvalid(profile, _redactor) is { } invalid)
        {
            throw new ProfileException(invalid);
        }

        return Serialized(() => actor == ProfileActors.Owner ? OwnerUpdate(profile) : AssistantUpdate(profile));
    }

    public AssistantProfile Accept(string actor, string? expectedHash, ProfileView shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        if (actor != ProfileActors.Owner)
        {
            throw new ProfileException(ProfileCodes.Forbidden);
        }

        RequireNotStopped();
        var proposal = shown.Proposal ?? throw new ProfileException(ProfileCodes.NoProposal);
        if (expectedHash is null || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(expectedHash), System.Text.Encoding.UTF8.GetBytes(ProfileService.ProposalHash(proposal))))
        {
            throw new ProfileException(ProfileCodes.ProposalChanged);
        }

        return Serialized(() =>
        {
            var state = Writable();
            if (state.Kind == Kind.Empty)
            {
                // First run: the shown default is the only proposal there can be, and accepting it makes the genesis.
                return CommitGenesis(proposal, proposal.UpdatedBy == ProfileActors.Owner ? ProvenanceKind.Owner : ProvenanceKind.Assistant, IdentityActors.Owner);
            }

            // The shown proposal must still be the open one: a proposal decided or replaced since is refused, never guessed.
            var open = OpenProposal(state.Active!);
            if (open is null || !string.Equals(ProfileService.ProposalHash(open.Value.Profile), ProfileService.ProposalHash(proposal), StringComparison.Ordinal))
            {
                throw new ProfileException(ProfileCodes.ProposalChanged);
            }

            return ActiveOf(_proposals.Decide(open.Value.Proposal.ProposalId, AcceptAll(open.Value.Proposal), actor));
        });
    }

    private AssistantProfile OwnerUpdate(AssistantProfile profile)
    {
        var state = Writable();
        if (state.Kind == Kind.Empty)
        {
            return CommitGenesis(profile, ProvenanceKind.Owner, IdentityActors.Owner);
        }

        var active = state.Active!;
        var ops = StyleOps(Style(active.Entries), profile, ProvenanceKind.Owner);
        if (ops.Count == 0)
        {
            return IdentityProfileMapping.FromStyleEntries(Style(active.Entries), ProfileStatuses.Active, active.Version.CreatedAt, Who(active.Version.Author)) ?? profile;
        }

        var created = _proposals.Create(new ProposalInput(active.Version.VersionId, ops, OwnerMotivation, []), ProfileActors.Owner);
        try
        {
            return ActiveOf(_proposals.Decide(created.ProposalId, AcceptAll(created), ProfileActors.Owner));
        }
        catch (IdentityException)
        {
            // Best effort: do not leave the owner's own refused edit behind as an open proposal (a stop or audit fault may refuse this too).
            TryReject(created);
            throw;
        }
    }

    private AssistantProfile AssistantUpdate(AssistantProfile profile)
    {
        var state = Writable();
        if (state.Kind == Kind.Empty)
        {
            // Only the owner gives an empty identity its genesis: a proposal needs an active version to stand on, and a refused one must not leave an empty genesis behind.
            throw new ProfileException(ProfileCodes.FileInvalid);
        }

        var active = state.Active!;
        var ops = StyleOps(Style(active.Entries), profile, ProvenanceKind.Assistant);
        if (ops.Count == 0)
        {
            return profile;
        }

        var created = _proposals.Create(new ProposalInput(active.Version.VersionId, ops, AssistantMotivation, []), ProfileActors.Assistant);
        return OpenProposal(active, created)?.Profile ?? profile;
    }

    private void TryReject(IdentityProposal proposal)
    {
        try
        {
            _proposals.Decide(proposal.ProposalId, new DecideInput(proposal.BaseVersionId, [], NoEdits, null), ProfileActors.Owner);
        }
        catch (IdentityException)
        {
            // The original refusal is the one that matters.
        }
    }

    private static DecideInput AcceptAll(IdentityProposal proposal) => new(proposal.BaseVersionId, Enumerable.Range(0, proposal.Ops.Count).ToList(), NoEdits, null);

    /// <summary>Serialises the multi-step writes of this process and turns identity refusals into profile codes (never the message).</summary>
    private T Serialized<T>(Func<T> body)
    {
        _gate.Wait();
        try
        {
            return body();
        }
        catch (IdentityException ex) when (ex.Code == IdentityCodes.AuditFailed)
        {
            // Same contract as the file path: an audit that cannot be written refuses the write and the endpoint answers 503, not a profile code.
            throw new IOException("the audit record could not be written", ex);
        }
        catch (IdentityException ex)
        {
            throw new ProfileException(ex.Code switch
            {
                IdentityCodes.EmergencyStop => ProfileCodes.EmergencyStop,
                IdentityCodes.ProposalChanged or IdentityCodes.ProposalClosed => ProfileCodes.ProposalChanged,
                IdentityCodes.Forbidden => ProfileCodes.Forbidden,
                _ => ProfileCodes.FileInvalid,
            });
        }
        finally
        {
            _gate.Release();
        }
    }

    private void RequireNotStopped()
    {
        if (_stop.IsActive)
        {
            throw new ProfileException(ProfileCodes.EmergencyStop);
        }
    }

    private State Snapshot()
    {
        if (_store.Availability != IdentityAvailability.Available)
        {
            return new State(Kind.Unusable);
        }

        if (_store.TryGetActive(out var active) && active is not null)
        {
            return active.FellBack ? new State(Kind.Unusable) : new State(Kind.Ready, active);
        }

        // No active version: empty only when no version exists at all; versions that cannot be verified mean a broken identity, never a fresh one.
        return _store.ListVersions(null, 1).Count == 0 ? new State(Kind.Empty) : new State(Kind.Unusable);
    }

    private State Writable() => Snapshot() is { Kind: not Kind.Unusable } state ? state : throw new ProfileException(ProfileCodes.FileInvalid);

    private AssistantProfile ActiveOf(IdentityVersion? version) =>
        version is not null && IdentityProfileMapping.FromStyleEntries(Style(_store.GetEntries(version)), ProfileStatuses.Active, version.CreatedAt, Who(version.Author)) is { } profile
            ? profile
            : throw new ProfileException(ProfileCodes.FileInvalid);

    private static List<IdentityEntry> Style(IReadOnlyList<IdentityEntry> entries) => entries.Where(e => e.Layer == IdentityLayer.Style).ToList();

    private static string Who(string author) => author == IdentityActors.Owner ? ProfileActors.Owner : ProfileActors.Assistant;

    /// <summary>The newest open, non-import, purely-style proposal on the active version and the profile it would make; a proposal that cannot be read as a profile is skipped.</summary>
    private (IdentityProposal Proposal, AssistantProfile Profile)? OpenProposal(ActiveIdentity active, IdentityProposal? only = null)
    {
        var style = Style(active.Entries);
        IReadOnlyList<IdentityProposal> candidates = only is null ? _store.ListProposals(ProposalStatus.Open, 50) : [only];
        foreach (var p in candidates)
        {
            try
            {
                if (!p.IsImport && string.Equals(p.BaseVersionId, active.Version.VersionId, StringComparison.Ordinal) && ApplyStyle(style, p) is { } applied
                    && IdentityProfileMapping.FromStyleEntries(applied, ProfileStatuses.Proposed, p.CreatedAt, Who(p.Author)) is { } profile)
                {
                    return (p, profile);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A stored row with missing members must not break the read: it is simply not shown.
            }
        }

        return null;
    }

    /// <summary>The style entries after the proposal, or null when it touches anything but style entries.</summary>
    private static List<IdentityEntry>? ApplyStyle(List<IdentityEntry> style, IdentityProposal p)
    {
        var list = style.ToList();
        if (p.Ops.Count == 0)
        {
            return null;
        }

        foreach (var op in p.Ops)
        {
            var at = list.FindIndex(e => string.Equals(e.EntryId, op.EntryId ?? op.NewEntry?.EntryId, StringComparison.Ordinal));
            switch (op.Op)
            {
                case ProposalOpKind.Add when op.Record is null && op.NewEntry is { Layer: IdentityLayer.Style } added && at < 0:
                    list.Add(added);
                    break;
                case ProposalOpKind.Update when op.Record is null && op.NewEntry is { Layer: IdentityLayer.Style } updated && at >= 0:
                    list[at] = updated;
                    break;
                case ProposalOpKind.Retire when op.Record is null && at >= 0:
                    list.RemoveAt(at);
                    break;
                default:
                    return null;
            }
        }

        return list;
    }

    /// <summary>Per field, by position: Update the entry whose text changed (keeping its level, scope and reason), Add surplus values, Retire dropped ones.</summary>
    private List<ProposalOp> StyleOps(List<IdentityEntry> activeStyle, AssistantProfile profile, ProvenanceKind kind)
    {
        var target = IdentityProfileMapping.ToStyleEntries(profile, new Provenance(kind, null, null, false), _time.GetUtcNow());
        var ops = new List<ProposalOp>();
        foreach (var field in Fields)
        {
            var tag = "style:" + field;
            var existing = activeStyle.Where(e => e.Scope.Contains(tag, StringComparer.Ordinal)).ToList();
            var wanted = target.Where(e => e.Scope.Contains(tag, StringComparer.Ordinal)).ToList();
            for (var i = 0; i < Math.Max(existing.Count, wanted.Count); i++)
            {
                if (i >= existing.Count)
                {
                    ops.Add(new ProposalOp(ProposalOpKind.Add, null, wanted[i], Reason));
                }
                else if (i >= wanted.Count)
                {
                    ops.Add(new ProposalOp(ProposalOpKind.Retire, existing[i].EntryId, null, Reason));
                }
                else if (!string.Equals(existing[i].Text, wanted[i].Text, StringComparison.Ordinal))
                {
                    ops.Add(new ProposalOp(ProposalOpKind.Update, existing[i].EntryId, existing[i] with { Text = wanted[i].Text }, Reason));
                }
            }
        }

        return ops;
    }

    private AssistantProfile CommitGenesis(AssistantProfile profile, ProvenanceKind kind, string actor)
    {
        var entries = IdentityProfileMapping.ToStyleEntries(profile, new Provenance(kind, null, null, false), _time.GetUtcNow());
        foreach (var entry in entries)
        {
            IdentityRules.ValidateEntry(entry, _redactor);
        }

        IdentityRules.ValidateVersionLimits(entries);
        return ActiveOf(Genesis(entries, "Genesis from the assistant profile", "entries=" + entries.Count, actor));
    }

    /// <summary>The genesis is committed and audited under the actor that triggered it (the audit actor and the version author are the same).</summary>
    private IdentityVersion Genesis(IReadOnlyList<IdentityEntry> entries, string motivation, string detail, string actor)
    {
        var auditFailed = false;
        try
        {
            return _store.Commit(new IdentityCommit(null, entries, motivation, actor, true, null, []), version =>
            {
                // The stop may have been engaged while this call waited for the gate: re-check inside the transaction, so the commit rolls back.
                if (_stop.IsActive)
                {
                    throw new IdentityException(IdentityCodes.EmergencyStop, "the emergency stop is active");
                }

                try
                {
                    _audit.Write(actor, "identity.genesis_created", "ok", detail: "version=" + version.VersionId + " " + detail);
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
}
