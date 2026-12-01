namespace Ryzhuk.Assistant.Core.Memory;

/// <summary>The three kinds of item in the working memory (column <c>kind</c>).</summary>
public static class MemoryKinds
{
    public const string Decision = "decision";
    public const string SessionSummary = "session_summary";
    public const string Preference = "preference";

    public static bool IsKnown(string? kind) => kind is Decision or SessionSummary or Preference;
}

/// <summary>MEMLOCAL1A: the area of the owner's life a memory belongs to (column <c>area</c>).</summary>
public static class MemoryAreas
{
    public const string Projects = "projects";
    public const string Owner = "owner";
    public const string Experience = "experience";
    public const string Knowledge = "knowledge";
    public const string Skills = "skills";
    public const string People = "people";
    public const string Economy = "economy";
    public const string Security = "security";

    public static IReadOnlyList<string> All { get; } = [Projects, Owner, Experience, Knowledge, Skills, People, Economy, Security];

    /// <summary>The area an item of the legacy <paramref name="kind"/> gets when none is given: preferences are about the owner, the rest about projects.</summary>
    public static string DefaultFor(string kind) => kind == MemoryKinds.Preference ? Owner : Projects;
}

/// <summary>MEMLOCAL1A: the CoALA-style form of a memory (column <c>form</c>, exposed as JSON <c>kind</c> by <c>/memories</c>); the legacy <c>kind</c> column is never rewritten.</summary>
public static class MemoryForms
{
    public const string Fact = "fact";
    public const string Event = "event";
    public const string Lesson = "lesson";
    public const string Procedure = "procedure";
    public const string Preference = "preference";
    public const string Decision = "decision";
    public const string Summary = "summary";
    public const string Reference = "reference";
    public const string Gap = "gap";

    /// <summary>The form of a legacy kind: <c>session_summary</c> is <c>summary</c>, the other kinds keep their name.</summary>
    public static string FromKind(string kind) => kind == MemoryKinds.SessionSummary ? Summary : kind;

    /// <summary>MEMLOCAL1B1: the forms <c>GET /memories?kind=</c> filters by; the other forms exist in the schema but nothing writes them yet.</summary>
    public static bool IsListable(string? form) => form is Decision or Preference or Summary;
}

/// <summary>MEMLOCAL1A: the lifecycle state of a memory (column <c>state</c>). Only <c>active</c> reaches recall and the default reads.</summary>
public static class MemoryStates
{
    public const string Active = "active";
    public const string Dormant = "dormant";
    public const string InConflict = "in_conflict";
    public const string Archived = "archived";
}

/// <summary>
/// How firmly the owner holds a preference: <c>regola</c> (always applies), <c>preferenza</c> (usually applies) or <c>ipotesi</c>
/// (something the assistant guessed, not confirmed). Promoting an ipotesi is a PATCH by the owner.
/// </summary>
public static class PreferenceClasses
{
    public const string Preferenza = "preferenza";
    public const string Regola = "regola";
    public const string Ipotesi = "ipotesi";

    public static bool IsKnown(string? value) => value is Preferenza or Regola or Ipotesi;
}

/// <summary>
/// SEC1-S5 (C4): provenance tag of memory derived from untrusted content. The tag lives in <see cref="MemoryItem.Source"/> as the
/// suffix <see cref="UntrustedSuffix"/>; a tagged item is shown to the model as data and can become a preferenza or regola only through
/// <see cref="MemoryService.Promote"/> (an explicit owner action).
/// </summary>
public static class MemoryTrust
{
    public const string UntrustedSuffix = "+untrusted";

    /// <summary>The source written by <see cref="MemoryService.Promote"/>: the owner vouched for the item.</summary>
    public const string PromotedSource = "owner-promoted";

    public static bool IsUntrusted(string? source) => source is not null && source.EndsWith(UntrustedSuffix, StringComparison.Ordinal);

    /// <summary>Idempotent: a source that is already tagged is returned unchanged.</summary>
    public static string Tag(string source) => IsUntrusted(source) ? source : source + UntrustedSuffix;

    public static string Clear(string source) => IsUntrusted(source) ? source[..^UntrustedSuffix.Length] : source;
}

/// <summary>
/// One item of the working memory. For a <c>session_summary</c> <see cref="Text"/> is the summary and <see cref="Reason"/> holds the
/// resume point (punto di ripresa); for a <c>decision</c> <see cref="Reason"/> is why and <see cref="Alternatives"/> what else was
/// considered. <see cref="Source"/> says where it came from (<c>chat:&lt;conversationId&gt;</c>, <c>proposal:&lt;id&gt;</c>, <c>owner</c>).
/// MEMTEMP1: <see cref="ValidFrom"/> is when the current value became true (null: since <see cref="CreatedAt"/>);
/// <see cref="InvalidatedAt"/> is set once the owner said it is no longer true.
/// </summary>
public sealed record MemoryItem(
    string Id,
    string Kind,
    string Text,
    string? Reason,
    IReadOnlyList<string>? Alternatives,
    string? PreferenceClass,
    string? Source,
    string CreatedAt,
    string UpdatedAt,
    string? ValidFrom = null,
    string? InvalidatedAt = null,
    string? Area = null,
    string? Form = null,
    string? State = null)
{
    // MEMLOCAL1A: null means "the default of the kind", resolved here so an item built in memory equals the one read back from the store.
    public string? Area { get; init; } = Area ?? MemoryAreas.DefaultFor(Kind);

    public string? Form { get; init; } = Form ?? MemoryForms.FromKind(Kind);

    public string? State { get; init; } = State ?? MemoryStates.Active;
}

/// <summary>
/// MEMARCH1D: what the undo of one archive or restore needs: the row as that call found it (<see cref="OriginalState"/>,
/// <see cref="OriginalPriorState"/>, <see cref="OriginalUpdatedAt"/>, read inside its write transaction) and the <see cref="Stamp"/>
/// (updated_at) it wrote, so the undo is a compare-and-swap on the exact post-state of that call.
/// </summary>
public sealed record StateChangeReceipt(string OriginalState, string? OriginalPriorState, string OriginalUpdatedAt, string Stamp);

/// <summary>
/// MEMTEMP1: one previous value of a memory item: what was believed (<see cref="Text"/>, <see cref="Reason"/>, class, source) from
/// <see cref="ValidFrom"/> until <see cref="ValidTo"/>, recorded at <see cref="RecordedAt"/> by the change with correlation id
/// <see cref="ChangedBy"/>.
/// </summary>
public sealed record MemoryHistoryEntry(
    string ItemId,
    string Text,
    string? Reason,
    string? PreferenceClass,
    string? Source,
    string ValidFrom,
    string ValidTo,
    string RecordedAt,
    string? ChangedBy);

/// <summary>Body of POST /working-memory: a decision or a preference added by the owner.</summary>
public sealed record MemoryCreateRequest(string? Kind, string? Text, string? Reason, IReadOnlyList<string>? Alternatives, string? PreferenceClass);

/// <summary>Body of POST /working-memory/{id}/promote: the class (preferenza or regola) the owner gives to an item of untrusted origin.</summary>
public sealed record MemoryPromoteRequest(string? PreferenceClass);

/// <summary>Body of PATCH /working-memory/{id}: only the given fields change. An empty <see cref="Reason"/> clears it.</summary>
public sealed record MemoryPatchRequest(string? Text, string? Reason, string? PreferenceClass);

public enum MemoryOutcome
{
    /// <summary>200: done.</summary>
    Ok,

    /// <summary>403: the origin is not the owner. Nothing changed.</summary>
    Denied,

    /// <summary>404: unknown item or conversation.</summary>
    NotFound,

    /// <summary>422: invalid input.</summary>
    Invalid,

    /// <summary>503: the local model gave no usable summary. Nothing was stored.</summary>
    ModelUnavailable,

    /// <summary>503: the change could not be audited, so it was undone (MEMARCH1D). The state is as before the call.</summary>
    AuditUnavailable,
}

/// <summary>Outcome plus the data to send; <see cref="Message"/> is always a plain Italian sentence for a failure.</summary>
public sealed record MemoryResult(MemoryOutcome Outcome, MemoryItem? Item, IReadOnlyList<MemoryItem>? Items, string? Message)
{
    /// <summary>MEMFORGET1A: the snapshot a delete, change or restore kept of the previous value (null when nothing was kept).</summary>
    public string? SnapshotId { get; init; }

    public static MemoryResult Ok(MemoryItem item) => new(MemoryOutcome.Ok, item, null, null);

    public static MemoryResult OkList(IReadOnlyList<MemoryItem> items) => new(MemoryOutcome.Ok, null, items, null);

    public static MemoryResult OkEmpty() => new(MemoryOutcome.Ok, null, null, null);

    public static MemoryResult Fail(MemoryOutcome outcome, string message) => new(outcome, null, null, message);
}

/// <summary>MEMTEMP1B: outcome of <see cref="MemoryService.History"/>; <see cref="Entries"/> are the previous values, oldest first.</summary>
public sealed record MemoryHistoryResult(MemoryOutcome Outcome, IReadOnlyList<MemoryHistoryEntry>? Entries, string? Message)
{
    public static MemoryHistoryResult Ok(IReadOnlyList<MemoryHistoryEntry> entries) => new(MemoryOutcome.Ok, entries, null);

    public static MemoryHistoryResult Fail(MemoryOutcome outcome, string message) => new(outcome, null, message);
}

/// <summary>FEATM3A: how often one memory item entered the "Memoria" block of a prompt (ids and times only, never the text).</summary>
public sealed record MemoryUsageEntry(string ItemId, string LastUsedAt, int Uses);

/// <summary>FEATM3A: outcome of <see cref="MemoryService.Usage"/>; <see cref="NeverUsed90Days"/> counts the active items never used in the last 90 days.</summary>
public sealed record MemoryUsageResult(MemoryOutcome Outcome, IReadOnlyList<MemoryUsageEntry>? Entries, int NeverUsed90Days, string? Message)
{
    public static MemoryUsageResult Ok(IReadOnlyList<MemoryUsageEntry> entries, int neverUsed90Days) => new(MemoryOutcome.Ok, entries, neverUsed90Days, null);

    public static MemoryUsageResult Fail(MemoryOutcome outcome, string message) => new(outcome, null, 0, message);
}

/// <summary>FEATM3B: one item proposed "at rest"; <see cref="LastUsedAt"/> is null when it was never used; <see cref="ArchiveRoute"/> is the existing owner route that archives it.</summary>
public sealed record MemoryRestCandidate(string Id, string Text, string? LastUsedAt, string ArchiveRoute);

/// <summary>FEATM3B: outcome of <see cref="MemoryService.RestProposal"/>.</summary>
public sealed record MemoryRestProposalResult(MemoryOutcome Outcome, IReadOnlyList<MemoryRestCandidate>? Items, string? Message)
{
    public static MemoryRestProposalResult Ok(IReadOnlyList<MemoryRestCandidate> items) => new(MemoryOutcome.Ok, items, null);

    public static MemoryRestProposalResult Fail(MemoryOutcome outcome, string message) => new(outcome, null, message);
}

/// <summary>MEMFORGET1A: why a snapshot was kept.</summary>
public static class MemorySnapshotOperations
{
    public const string Delete = "delete";
    public const string Archive = "archive";
    public const string Update = "update";
    public const string Restore = "restore";
}

/// <summary>
/// MEMFORGET1A: a restorable copy of one item and its history, kept before the owner deleted or changed it (or before a restore
/// replaced it). Snapshots live in their own table: they never reach lists, the prompt or the search.
/// </summary>
public sealed record MemorySnapshot(string Id, string ItemId, string Operation, string CreatedAt, MemoryItem Item, IReadOnlyList<MemoryHistoryEntry> History);

/// <summary>MEMFORGET1A: outcome of <see cref="MemoryService.ListSnapshots"/>, newest first.</summary>
public sealed record MemorySnapshotResult(MemoryOutcome Outcome, IReadOnlyList<MemorySnapshot>? Snapshots, string? Message)
{
    public static MemorySnapshotResult Ok(IReadOnlyList<MemorySnapshot> snapshots) => new(MemoryOutcome.Ok, snapshots, null);

    public static MemorySnapshotResult Fail(MemoryOutcome outcome, string message) => new(outcome, null, message);
}

/// <summary>One hit of the memory search: the item and its cosine score, rounded to 3 decimals.</summary>
public sealed record MemorySearchHit(MemoryItem Item, double Score);

/// <summary>
/// Outcome of <see cref="MemoryService.SearchAsync"/>. <see cref="Embedder"/> names what scored the hits ("ollama:&lt;model&gt;" or
/// "deterministico") and <see cref="FellBack"/> is true when the model could not be used, so the owner can see the search was not semantic.
/// </summary>
public sealed record MemorySearchResult(MemoryOutcome Outcome, IReadOnlyList<MemorySearchHit>? Hits, string? Embedder, bool FellBack, string? Message)
{
    public static MemorySearchResult Ok(IReadOnlyList<MemorySearchHit> hits, string embedder, bool fellBack) => new(MemoryOutcome.Ok, hits, embedder, fellBack, null);

    public static MemorySearchResult Fail(MemoryOutcome outcome, string message) => new(outcome, null, null, false, message);
}

/// <summary>PERMREAL1E (D6): what automatic learning did: the texts stored, and the permission verdict when learning stopped because memory_write was denied (otherwise null).</summary>
public sealed record LearnOutcome(IReadOnlyList<string> Learned, Ryzhuk.Assistant.Core.Policy.PermissionVerdict? Denied)
{
    public static LearnOutcome None { get; } = new([], null);
}
