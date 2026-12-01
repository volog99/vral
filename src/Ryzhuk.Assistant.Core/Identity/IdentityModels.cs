namespace Ryzhuk.Assistant.Core.Identity;

/// <summary>The seven layers of the identity, in decreasing authority.</summary>
public enum IdentityLayer { Values, Character, Style, Interests, Ambitions, Procedures, Lessons }

public enum EpistemicLevel { Observed, Theory, Procedure, Tested, Retired }

public enum ProvenanceKind { Genesis, Owner, Assistant, Import, Learned }

public enum ProposalOpKind { Add, Update, Retire, Promote, Demote }

public enum ProposalStatus { Open, Stale, Accepted, Partial, Rejected, Expired, Blocked }

public sealed record Provenance(ProvenanceKind Kind, string? Source, string? BundleHash, bool Untrusted);

/// <param name="Kind"><c>error|eval_run|experiment|audit_seq|commit|task|source_url</c>.</param>
public sealed record EvidenceRef(string Kind, string Id, bool Verified);

public sealed record IdentityEntry(
    string EntryId,
    IdentityLayer Layer,
    string Text,
    string Why,
    EpistemicLevel Level,
    IReadOnlyList<string> Scope,
    Provenance Provenance,
    IReadOnlyList<EvidenceRef> Evidence,
    DateTimeOffset CreatedAt,
    string? Supersedes,
    string ContentHash);

public sealed record IdentityVersion(
    string VersionId,
    string? ParentId,
    long Seq,
    IReadOnlyList<string> EntryHashes,
    string Motivation,
    string Author,
    DateTimeOffset CreatedAt,
    string? ProposalId,
    string? EnvelopeRef);

/// <param name="Kind"><c>skill|trap|coordination|tool</c>.</param>
public sealed record GrowthEvent(
    long Seq,
    DateTimeOffset At,
    string Kind,
    string Text,
    string? EntryId,
    EpistemicLevel? LevelFrom,
    EpistemicLevel? LevelTo,
    IReadOnlyList<EvidenceRef> Evidence);

public sealed record ErrorEntry(int N, DateTimeOffset At, string What, string Cost, string Solution, string SolutionRef, string? RegressionCaseId, bool Counted);

public sealed record ErrorBudget(int Budget, string SetBy, DateTimeOffset SetAt);

/// <summary>A record op carries a growth event, an error entry or a budget staged by an import; entry ops carry <c>NewEntry</c> instead.</summary>
public sealed record ProposalRecord(GrowthEvent? Growth, ErrorEntry? Error, ErrorBudget? Budget);

/// <param name="Group">Names the import group the op belongs to.</param>
public sealed record ProposalOp(ProposalOpKind Op, string? EntryId, IdentityEntry? NewEntry, string Reason, string? Group = null, ProposalRecord? Record = null);

/// <param name="Risk">The union of the per-op risks.</param>
public sealed record IdentityProposal(
    string ProposalId,
    string BaseVersionId,
    IReadOnlyList<ProposalOp> Ops,
    string Motivation,
    IReadOnlyList<EvidenceRef> Evidence,
    string Author,
    ProposalStatus Status,
    IReadOnlyList<string> Risk,
    string? ReplayRunId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt,
    string? OwnerNote,
    bool IsImport = false);

/// <summary>A refusal with a fixed code (<see cref="IdentityCodes"/>); the message never echoes the rejected value.</summary>
public sealed class IdentityException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
