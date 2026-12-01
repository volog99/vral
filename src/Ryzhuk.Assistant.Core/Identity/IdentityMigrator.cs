using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Profile;

namespace Ryzhuk.Assistant.Core.Identity;

/// <summary>
/// One-way import of <c>profile.json</c> (task 048) into the identity genesis version (spec sec. 5.3). It runs as the store initializer, once, under the store gate,
/// and only while the store has no versions. It only reads the profile (never opens it for write) and never copies profile text into the audit.
/// Profile text was accepted by the older, looser profile gate, so every entry is validated with the identity gate BEFORE anything is committed: an entry that
/// fails is skipped and audited as <c>identity.migration_skipped</c> with the error code and its position only, and the migration never throws because of profile
/// content (a throw would take the whole store down). Fail-closed choices: a refused active entry is dropped from the genesis (all refused: an empty genesis, so
/// the store stays available and owner-governed), and the profile proposal is then not imported because its positions no longer line up with the genesis.
/// </summary>
public sealed class IdentityMigrator(IdentityStore store, ProfileStore profiles, AuditLedger audit, TimeProvider time)
{
    private const string ProfileSource = "profile.json";
    private const string MissingCode = "profile_missing";
    private const string ActiveMotivation = "migration from profile 048 v1";
    private const string ProposalOnlyMotivation = "migration: empty genesis, profile 048 had only a proposal";

    public void EnsureMigrated()
    {
        var versions = store.ListVersions(null, 2);
        if (versions.Count > 1)
        {
            return;
        }

        if (versions.Count == 1)
        {
            ResumeProposal(versions[0]);
            return;
        }

        var load = profiles.Load();
        if (load.Error is not null || !load.Exists)
        {
            audit.Write(IdentityActors.Assistant, "identity.migration_skipped", "ok", detail: load.Error ?? MissingCode);
            return;
        }

        var at = time.GetUtcNow();
        if (load.Active is { } active)
        {
            var all = ToEntries(active, ProvenanceKind.Owner, at);
            var genesis = Genesis(KeepValid(all, "active"), ActiveMotivation);
            if (load.Proposal is { } proposal && ProposalLinesUp(all))
            {
                SaveProposal(genesis, ChangesAgainst(genesis, proposal, at), at);
            }
        }
        else if (load.Proposal is { } onlyProposal)
        {
            var genesis = Genesis([], ProposalOnlyMotivation);
            SaveProposal(genesis, AddsOf(onlyProposal, at), at);
        }
        else
        {
            audit.Write(IdentityActors.Assistant, "identity.migration_skipped", "ok", detail: MissingCode);
        }
    }

    /// <summary>
    /// The genesis commit and the proposal save are two transactions, so a crash between them leaves only the migrated genesis. That exact state (the one migrated version,
    /// still no proposal row of any status) saves the profile proposal now; any other state, including a proposal the owner already decided, is left alone.
    /// </summary>
    private void ResumeProposal(IdentityVersion only)
    {
        // A proposal written after the genesis was cut was not part of the migration: it is never imported (one-way import, only while the store has no versions).
        var migrated = only.EntryHashes is not null && only.ParentId is null && only.ProposalId is null && string.Equals(only.Author, IdentityActors.Owner, StringComparison.Ordinal)
            && only.Motivation is ActiveMotivation or ProposalOnlyMotivation;
        if (!migrated || store.HasProposals() || profiles.Load() is not { Error: null, Proposal: { } proposal } load || proposal.UpdatedAt > only.CreatedAt)
        {
            return;
        }

        var at = time.GetUtcNow();
        if (string.Equals(only.Motivation, ActiveMotivation, StringComparison.Ordinal))
        {
            if (load.Active is { } active && ProposalLinesUp(ToEntries(active, ProvenanceKind.Owner, at)))
            {
                SaveProposal(only, ChangesAgainst(only, proposal, at), at);
            }
        }
        else
        {
            SaveProposal(only, AddsOf(proposal, at), at);
        }
    }

    private IdentityVersion Genesis(IReadOnlyList<IdentityEntry> entries, string motivation)
    {
        return store.Commit(new IdentityCommit(null, entries, motivation, IdentityActors.Owner, true, null, []),
            v => audit.Write(IdentityActors.Assistant, "identity.migrated", "ok", detail: $"version={v.VersionId};entries={entries.Count}"));
    }

    private void SaveProposal(IdentityVersion genesis, IReadOnlyList<ProposalOp> ops, DateTimeOffset at)
    {
        if (ops.Count == 0)
        {
            return;
        }

        var kept = new List<ProposalOp>();
        for (var i = 0; i < ops.Count; i++)
        {
            if (ops[i].NewEntry is not { } candidate || RefusalCode(candidate) is not { } code)
            {
                kept.Add(ops[i]);
            }
            else
            {
                SkipAudit("proposal", i, code);
            }
        }

        ops = kept;
        if (ops.Count == 0)
        {
            return;
        }

        var entries = ops.Where(o => o.NewEntry is not null).Select(o => o.NewEntry!).ToList();
        var risk = entries.SelectMany(IdentityRules.Risks).Distinct(StringComparer.Ordinal).ToList();
        var proposal = new IdentityProposal(IdentityIds.NewId(), genesis.VersionId, ops, "migration from profile 048 proposal", [], IdentityActors.Assistant,
            ProposalStatus.Open, risk, null, at, null, null);
        store.SaveProposal(proposal, p => audit.Write(IdentityActors.Assistant, "identity.proposal", "ok", detail: $"proposal={p.ProposalId};ops={p.Ops.Count};source=migration"));
    }

    /// <summary>The identity-gate code that refuses the entry, or null when it passes. Only the code leaves this method, never the text.</summary>
    private string? RefusalCode(IdentityEntry entry)
    {
        try
        {
            IdentityRules.ValidateEntry(entry, profiles.Redactor);
            return null;
        }
        catch (IdentityException ex)
        {
            return ex.Code;
        }
    }

    private List<IdentityEntry> KeepValid(IReadOnlyList<IdentityEntry> entries, string source)
    {
        var kept = new List<IdentityEntry>();
        for (var i = 0; i < entries.Count; i++)
        {
            if (RefusalCode(entries[i]) is { } code)
            {
                SkipAudit(source, i, code);
            }
            else
            {
                kept.Add(entries[i]);
            }
        }

        return kept;
    }

    private bool ProposalLinesUp(IReadOnlyList<IdentityEntry> activeEntries) => activeEntries.All(e => RefusalCode(e) is null);

    private void SkipAudit(string source, int position, string code) =>
        audit.Write(IdentityActors.Assistant, "identity.migration_skipped", "ok", detail: $"{code};source={source};entry={position}");

    /// <summary>Update ops for the facts the proposal changes (by position: name, address, tone, style, then traits in order), Add for surplus traits, Retire for dropped ones.</summary>
    private IReadOnlyList<ProposalOp> ChangesAgainst(IdentityVersion genesis, AssistantProfile proposal, DateTimeOffset at)
    {
        var baseEntries = store.GetEntries(genesis);
        var proposed = ToEntries(proposal, ProvenanceKind.Assistant, at);
        var ops = new List<ProposalOp>();
        for (var i = 0; i < Math.Max(baseEntries.Count, proposed.Count); i++)
        {
            if (i >= baseEntries.Count)
            {
                ops.Add(new ProposalOp(ProposalOpKind.Add, null, proposed[i], "Carried over from the profile proposal"));
            }
            else if (i >= proposed.Count)
            {
                ops.Add(new ProposalOp(ProposalOpKind.Retire, baseEntries[i].EntryId, null, "Dropped by the profile proposal"));
            }
            else if (!string.Equals(baseEntries[i].Text, proposed[i].Text, StringComparison.Ordinal))
            {
                var updated = proposed[i] with { EntryId = baseEntries[i].EntryId, Supersedes = baseEntries[i].ContentHash, ContentHash = string.Empty };
                ops.Add(new ProposalOp(ProposalOpKind.Update, baseEntries[i].EntryId, updated with { ContentHash = IdentityHashing.ContentHash(updated) }, "Changed by the profile proposal"));
            }
        }

        return ops;
    }

    private static List<ProposalOp> AddsOf(AssistantProfile proposal, DateTimeOffset at) =>
        [.. ToEntries(proposal, ProvenanceKind.Assistant, at).Select(e => new ProposalOp(ProposalOpKind.Add, null, e, "Carried over from the profile proposal"))];

    private static List<IdentityEntry> ToEntries(AssistantProfile profile, ProvenanceKind kind, DateTimeOffset at) =>
        [.. IdentityProfileMapping.ToStyleEntries(profile, new Provenance(kind, ProfileSource, null, false), at)];
}
