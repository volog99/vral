using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Contracts;

// TASK-007 / T-060 (AS-9a): contract types of the development cycle (RFC-020 §4, RFC-022 §3).
// Types and validation only: nothing here executes commands, touches the filesystem or the network.
// Field names are snake_case via RyzhukJson.Options. Where the contract registry
// (ryzhukai.net/docs/contracts/registry.md) names a concept without fixing its wire name, the
// member says "assistant-local; pending registry" so the registry can later adopt or rename it.

/// <summary>
/// Additive development fields of <c>rz.data.work_order</c> 1.0 (RFC-020 §4), carried next to
/// the existing work order fields by coding tasks. Wire names <c>repository</c>/<c>forbidden_paths</c>
/// follow the T-060 card; RFC-020 §4 spells them <c>repo</c>/<c>denied_paths</c> (assistant-local; pending registry).
/// </summary>
public sealed record WorkOrderDevelopmentFields
{
    /// <summary>Id of an authorized repository from the command allowlist configuration (same profile as the allowlist repository ids).</summary>
    public required string Repository { get; init; }

    /// <summary>
    /// Relative paths/globs the task may modify. Empty means nothing is allowed (fail-closed). Only '*' and '?' are glob
    /// characters. Matching (TASK-008) runs against normalized concrete repo-relative paths, never by expanding a glob
    /// on the filesystem.
    /// </summary>
    public IReadOnlyList<string> AllowedPaths { get; init; } = [];

    /// <summary>
    /// Relative paths/globs the task must never touch; same grammar and matching as <see cref="AllowedPaths"/>.
    /// A match here wins over <see cref="AllowedPaths"/>.
    /// </summary>
    public IReadOnlyList<string> ForbiddenPaths { get; init; } = [];

    /// <summary>
    /// Check ids (e.g. <c>dotnet-test</c>), never shell strings. They are resolved against the per-repository
    /// command allowlist by the broker (TASK-009); an id the allowlist does not know must fail closed there.
    /// </summary>
    public IReadOnlyList<string> RequiredChecks { get; init; } = [];

    /// <summary>Returns the validation errors (field names only, never values); empty when valid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        DevelopmentContractValidator.CheckRepositoryId(Repository, "repository", errors);
        DevelopmentContractValidator.CheckPathList(AllowedPaths, "allowed_paths", errors);
        DevelopmentContractValidator.CheckPathList(ForbiddenPaths, "forbidden_paths", errors);
        DevelopmentContractValidator.CheckCheckIds(RequiredChecks, "required_checks", errors);
        return errors;
    }
}

/// <summary>
/// <c>rz.data.evidence_reference</c> 1.1 (RFC-022 §3). Extends the 1.0 shape of Ryzhuk OS
/// (<c>id</c>, <c>kind</c>, <c>ref</c>, <c>label</c>, <c>summary</c>, <c>schema_version</c>) additively: a 1.0 document
/// deserializes unchanged. The 1.1 members' wire names are assistant-local; pending registry.
/// </summary>
public sealed record EvidenceReference
{
    public required string Id { get; init; }

    /// <summary>1.0: free text. 1.1: one of <see cref="EvidenceKinds"/> (checked by <see cref="Validate"/> when <see cref="SchemaVersion"/> is 1.1).</summary>
    public required string Kind { get; init; }

    /// <summary>
    /// Opaque reference to the evidence (path, URI or id). It is not validated as a path here: a consumer that
    /// uses it as a filesystem path must first run <see cref="DevelopmentContractValidator.IsSafeRelativePath"/>.
    /// </summary>
    public required string Ref { get; init; }

    /// <summary>Truth label of the evidence (1.0 default <c>observed</c>).</summary>
    public string Label { get; init; } = "observed";

    public string Summary { get; init; } = "";

    /// <summary>
    /// A document that omits <c>schema_version</c> is a legacy 1.0 document (free-text kind accepted), hence the 1.0
    /// default. Code producing 1.1 evidence sets <see cref="ContractVersion.EvidenceReferenceVersion"/> explicitly.
    /// </summary>
    public string SchemaVersion { get; init; } = ContractVersion.EvidenceReferenceBaseVersion;

    /// <summary>Lowercase hex SHA-256 of the evidence content (assistant-local; pending registry).</summary>
    public string? Sha256 { get; init; }

    /// <summary>Size in bytes of the evidence content (assistant-local; pending registry).</summary>
    public long? SizeBytes { get; init; }

    /// <summary>Who produced the evidence, e.g. a tool or role id (assistant-local; pending registry).</summary>
    public string? Producer { get; init; }

    /// <summary>UTC production time; a non-UTC offset is rejected (assistant-local; pending registry).</summary>
    public DateTimeOffset? CreatedAt { get; init; }

    /// <summary>Why this evidence is attached (assistant-local; pending registry).</summary>
    public string? Rationale { get; init; }

    /// <summary>Returns the validation errors (field names only, never values); empty when valid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        DevelopmentContractValidator.CheckText(Id, "id", DevelopmentContractLimits.MaxIdLength, required: true, errors);
        DevelopmentContractValidator.CheckText(Kind, "kind", DevelopmentContractLimits.MaxIdLength, required: true, errors);
        DevelopmentContractValidator.CheckText(Ref, "ref", DevelopmentContractLimits.MaxEntryLength, required: true, errors);
        DevelopmentContractValidator.CheckText(Label, "label", DevelopmentContractLimits.MaxIdLength, required: true, errors);
        DevelopmentContractValidator.CheckText(Summary, "summary", DevelopmentContractLimits.MaxTextLength, required: false, errors);
        DevelopmentContractValidator.CheckText(Producer, "producer", DevelopmentContractLimits.MaxIdLength, required: false, errors);
        DevelopmentContractValidator.CheckText(Rationale, "rationale", DevelopmentContractLimits.MaxTextLength, required: false, errors);

        if (SchemaVersion is not (ContractVersion.EvidenceReferenceBaseVersion or ContractVersion.EvidenceReferenceVersion))
        {
            errors.Add("schema_version: unsupported");
        }
        else if (SchemaVersion == ContractVersion.EvidenceReferenceVersion && !EvidenceKinds.IsKnown(Kind))
        {
            errors.Add("kind: not a 1.1 evidence kind");
        }

        if (Sha256 is not null && !DevelopmentContractValidator.IsSha256Hex(Sha256))
        {
            errors.Add("sha256: must be 64 lowercase hex characters");
        }

        if (SizeBytes is < 0)
        {
            errors.Add("size_bytes: must not be negative");
        }

        if (CreatedAt is { } createdAt && createdAt.Offset != TimeSpan.Zero)
        {
            errors.Add("created_at: must be UTC");
        }

        return errors;
    }
}

/// <summary>Evidence kinds of <c>rz.data.evidence_reference</c> 1.1 (RFC-022 §3).</summary>
public static class EvidenceKinds
{
    public const string Diff = "diff";
    public const string Log = "log";
    public const string Test = "test";
    public const string Hash = "hash";
    public const string Output = "output";
    public const string Artifact = "artifact";

    public static bool IsKnown(string? kind) =>
        kind is Diff or Log or Test or Hash or Output or Artifact;
}

/// <summary>String-only enum converter for the development contracts: a numeric JSON value (e.g. <c>"status":2</c>) is rejected, never mapped to a member.</summary>
public sealed class StrictStringEnumConverter<TEnum> : JsonStringEnumConverter<TEnum>
    where TEnum : struct, Enum
{
    public StrictStringEnumConverter()
        : base(namingPolicy: null, allowIntegerValues: false)
    {
    }
}

/// <summary>Lifecycle of a <c>rz.data.structured_failure</c> (RFC-022 §3, shared with Failure Memory RFC-009 §3.7).</summary>
[JsonConverter(typeof(StrictStringEnumConverter<FailureStatus>))]
public enum FailureStatus
{
    [JsonStringEnumMemberName("open")]
    Open,

    [JsonStringEnumMemberName("solved")]
    Solved,

    [JsonStringEnumMemberName("recurring")]
    Recurring,

    [JsonStringEnumMemberName("deprecated")]
    Deprecated,
}

/// <summary>
/// <c>rz.data.structured_failure</c> 1.0 (RFC-022 §3: type, cause, impact, log, reproduction, attempts, solution, status).
/// The registry lists these concepts in prose only, so every wire name here is assistant-local; pending registry.
/// <see cref="Code"/> is the failure type, <see cref="Message"/> the cause. Text is caller-authored and bounded:
/// there is deliberately no factory taking an <see cref="Exception"/>, so exception text/stack traces cannot be
/// copied into a failure by accident; callers must redact (SecretRedactor) before filling <see cref="Details"/>.
/// </summary>
public sealed record StructuredFailure
{
    public string SchemaVersion { get; init; } = ContractVersion.StructuredFailureVersion;

    /// <summary>Stable machine-readable failure type, e.g. <c>check_failed</c> (lowercase, digits, '_' and '.').</summary>
    public required string Code { get; init; }

    /// <summary>Short human-readable cause.</summary>
    public required string Message { get; init; }

    /// <summary>Whether retrying the same work order can reasonably succeed.</summary>
    public bool Retryable { get; init; }

    public string? Impact { get; init; }

    /// <summary>Bounded key/value context (keys: lowercase id-like; at most <see cref="DevelopmentContractLimits.MaxDetailsEntries"/> entries).</summary>
    public IReadOnlyDictionary<string, string>? Details { get; init; }

    /// <summary>Log of the failure as evidence (RFC-022 §3: "log (evidence_reference)").</summary>
    public EvidenceReference? Log { get; init; }

    public IReadOnlyList<string> ReproductionSteps { get; init; } = [];

    public int Attempts { get; init; }

    public string? ProposedSolution { get; init; }

    public FailureStatus Status { get; init; } = FailureStatus.Open;

    /// <summary>Returns the validation errors (field names only, never values); empty when valid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (SchemaVersion != ContractVersion.StructuredFailureVersion)
        {
            errors.Add("schema_version: unsupported");
        }

        if (!DevelopmentContractValidator.IsFailureCode(Code))
        {
            errors.Add("code: must match [a-z][a-z0-9_.]{0,63}");
        }

        DevelopmentContractValidator.CheckText(Message, "message", DevelopmentContractLimits.MaxMessageLength, required: true, errors);
        DevelopmentContractValidator.CheckText(Impact, "impact", DevelopmentContractLimits.MaxMessageLength, required: false, errors);
        DevelopmentContractValidator.CheckText(ProposedSolution, "proposed_solution", DevelopmentContractLimits.MaxMessageLength, required: false, errors);
        DevelopmentContractValidator.CheckDetails(Details, "details", errors);
        DevelopmentContractValidator.CheckTextList(ReproductionSteps, "reproduction_steps", DevelopmentContractLimits.MaxReproductionSteps, errors);

        if (Attempts < 0)
        {
            errors.Add("attempts: must not be negative");
        }

        if (!Enum.IsDefined(Status))
        {
            errors.Add("status: unknown");
        }

        if (Log is not null)
        {
            foreach (var error in Log.Validate())
            {
                errors.Add("log." + error);
            }
        }

        return errors;
    }
}

/// <summary>Final status of a development task (<c>ryzhuk.development.result</c> 1.1, RFC-020 §4).</summary>
[JsonConverter(typeof(StrictStringEnumConverter<DevelopmentResultStatus>))]
public enum DevelopmentResultStatus
{
    [JsonStringEnumMemberName("completed")]
    Completed,

    [JsonStringEnumMemberName("failed")]
    Failed,

    /// <summary>The task delivered evidence and waits for the owner before commit/merge (RFC-020 §4).</summary>
    [JsonStringEnumMemberName("awaiting_approval")]
    AwaitingApproval,

    [JsonStringEnumMemberName("cancelled")]
    Cancelled,
}

/// <summary>
/// <c>ryzhuk.development.result</c> 1.1 (RFC-020 §4): outcome of a development task with <c>evidence[]</c>,
/// <c>failure</c> and the <c>awaiting_approval</c> status. The member wire names other than <c>evidence</c>,
/// <c>failure</c> and <c>status</c> are assistant-local; pending registry.
/// </summary>
public sealed record DevelopmentResult
{
    public string SchemaVersion { get; init; } = ContractVersion.DevelopmentResultVersion;

    /// <summary>Id of the work order this result answers.</summary>
    public required string WorkOrderId { get; init; }

    public required DevelopmentResultStatus Status { get; init; }

    public string? Summary { get; init; }

    public IReadOnlyList<EvidenceReference> Evidence { get; init; } = [];

    /// <summary>Required when <see cref="Status"/> is <c>failed</c>.</summary>
    public StructuredFailure? Failure { get; init; }

    /// <summary>Repository-relative paths touched by the task (same path rules as <see cref="WorkOrderDevelopmentFields.AllowedPaths"/>).</summary>
    public IReadOnlyList<string> FilesTouched { get; init; } = [];

    /// <summary>Returns the validation errors (field names only, never values); empty when valid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (SchemaVersion != ContractVersion.DevelopmentResultVersion)
        {
            errors.Add("schema_version: unsupported");
        }

        DevelopmentContractValidator.CheckText(WorkOrderId, "work_order_id", DevelopmentContractLimits.MaxIdLength, required: true, errors);
        DevelopmentContractValidator.CheckText(Summary, "summary", DevelopmentContractLimits.MaxTextLength, required: false, errors);

        if (!Enum.IsDefined(Status))
        {
            errors.Add("status: unknown");
        }

        if (Evidence.Count > DevelopmentContractLimits.MaxEvidenceEntries)
        {
            errors.Add("evidence: too many entries");
        }
        else
        {
            for (var i = 0; i < Evidence.Count; i++)
            {
                foreach (var error in Evidence[i].Validate())
                {
                    errors.Add($"evidence[{i}].{error}");
                }
            }
        }

        if (Status == DevelopmentResultStatus.Failed && Failure is null)
        {
            errors.Add("failure: required when status is failed");
        }

        if (Failure is not null)
        {
            foreach (var error in Failure.Validate())
            {
                errors.Add("failure." + error);
            }
        }

        DevelopmentContractValidator.CheckPathList(FilesTouched, "files_touched", errors);
        return errors;
    }
}
