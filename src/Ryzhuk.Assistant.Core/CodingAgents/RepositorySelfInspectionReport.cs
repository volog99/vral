using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Core.CodingAgents;

/// <summary>Outcome of a repository self-inspection. Anything other than <see cref="Ok"/> carries no repository data.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SelfInspectionStatus>))]
public enum SelfInspectionStatus
{
    [JsonStringEnumMemberName("ok")]
    Ok,

    /// <summary>No source root configured and none found next to the running binaries (honest "unknown").</summary>
    [JsonStringEnumMemberName("source_root_not_found")]
    SourceRootNotFound,

    /// <summary>RYZHUK_ASSISTANT_SOURCE_ROOT is set but is not an absolute, existing, local directory. Never falls back to auto-discovery.</summary>
    [JsonStringEnumMemberName("source_root_invalid")]
    SourceRootInvalid,

    /// <summary>The internal time budget elapsed; no partial data is returned.</summary>
    [JsonStringEnumMemberName("timeout")]
    Timeout,

    /// <summary>Unexpected failure while inspecting; details are deliberately not exposed.</summary>
    [JsonStringEnumMemberName("error")]
    Error
}

/// <summary>
/// Sanitized, deterministic, bounded self-inspection of the Assistant's own source repository.
/// Every path is repository-relative with forward slashes; no absolute path, user name, token,
/// environment value or file content (other than the single NEXT.md heading line) is ever included.
/// For any status other than <see cref="SelfInspectionStatus.Ok"/> only <see cref="Status"/> and
/// <see cref="InspectedAtUtc"/> are populated.
/// </summary>
public sealed record RepositorySelfInspectionReport(
    SelfInspectionStatus Status,
    DateTimeOffset InspectedAtUtc,
    string? RootName = null,
    string? RootPath = null,
    SelfInspectionGit? Git = null,
    IReadOnlyList<string>? Solutions = null,
    IReadOnlyList<SelfInspectionProject>? Projects = null,
    IReadOnlyList<SelfInspectionInstructionFile>? InstructionFiles = null,
    string? ActiveTask = null,
    bool? HasAndroid = null,
    IReadOnlyList<SelfInspectionEvidence>? Evidence = null,
    IReadOnlyList<string>? Notes = null)
{
    public static RepositorySelfInspectionReport Unavailable(SelfInspectionStatus status, DateTimeOffset inspectedAtUtc) =>
        new(status, inspectedAtUtc);
}

/// <summary>
/// Git state read by parsing <c>.git</c> files directly (no git process). <see cref="State"/> is
/// <c>ok</c> (HEAD and commit resolved), <c>partial</c> (branch known, commit unresolved, e.g. an unborn branch)
/// or <c>unknown</c> (unreadable). A detached HEAD has <see cref="Detached"/> = true and no branch.
/// </summary>
public sealed record SelfInspectionGit(string State, string? Branch, string? HeadCommit, bool Detached);

/// <param name="Path">Repository-relative path of the csproj.</param>
/// <param name="Kind"><c>src</c>, <c>tests</c> or <c>other</c>, by top-level folder.</param>
/// <param name="TargetFramework">Parsed from a single-line TargetFramework(s) element of the csproj or the nearest Directory.Build.props; null when unknown.</param>
/// <param name="CsFileCount">Number of .cs files whose nearest enclosing project is this one.</param>
public sealed record SelfInspectionProject(string Path, string Kind, string? TargetFramework, int CsFileCount);

/// <param name="Path">Repository-relative path.</param>
/// <param name="SizeBytes">File size in bytes.</param>
/// <param name="LineCount">Line count; null when the content was not read (see <paramref name="Note"/>).</param>
/// <param name="Sha256">Lower-case hex SHA-256 of the raw bytes; null when the content was not read.</param>
/// <param name="Note"><c>too_large</c>, <c>secret_pattern</c> or <c>unreadable</c> when hash and line count are omitted.</param>
public sealed record SelfInspectionInstructionFile(string Path, long SizeBytes, int? LineCount, string? Sha256, string? Note);

/// <summary>Pointer to the exact lines (1-based, inclusive) a reported fact was read from.</summary>
public sealed record SelfInspectionEvidence(string Path, int LineStart, int LineEnd, string Note);
