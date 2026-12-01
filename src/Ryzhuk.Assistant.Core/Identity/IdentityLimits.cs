namespace Ryzhuk.Assistant.Core.Identity;

public static class IdentityLimits
{
    public const int MaxActiveEntries = 120;
    public const int MaxPerLayer = 40;
    public const int MaxText = 280;
    public const int MaxWhy = 400;
    public const int MaxOps = 30;
    public const int MaxImportEntryOps = 120;
    public const int MaxImportRecordOps = 500;
    public const int MaxMotivation = 400;
    public const int MaxScopes = 5;
    public const int MaxScopeLength = 40;
}

/// <summary>Fixed snake_case strings, one per refusal (also the HTTP <c>error</c> field).</summary>
public static class IdentityCodes
{
    public const string MissingWhy = "missing_why";
    public const string TextTooLong = "text_too_long";
    public const string WhyTooLong = "why_too_long";
    public const string InvalidText = "invalid_text";
    public const string Secret = "secret";
    public const string ConsciousnessClaim = "consciousness_claim";
    public const string InvalidLayer = "invalid_layer";
    public const string InvalidLevel = "invalid_level";
    public const string InvalidScope = "invalid_scope";
    public const string InvalidEvidence = "invalid_evidence";
    public const string TooManyEntries = "too_many_entries";
    public const string LayerFull = "layer_full";
    public const string TooManyOps = "too_many_ops";
    public const string InvalidOp = "invalid_op";
    public const string MissingMotivation = "missing_motivation";
    public const string EmergencyStop = "emergency_stop";
    public const string ProposalChanged = "proposal_changed";
    public const string ProposalClosed = "proposal_closed";
    public const string NotFound = "not_found";
    public const string Forbidden = "forbidden";
    public const string Unavailable = "unavailable";
    public const string IntegrityFailed = "integrity_failed";
    public const string AuditFailed = "audit_failed";
}

/// <summary>Refusal codes of the import bundle intake (own block: the intake runs before any parsing and is not an HTTP route).</summary>
public static class IdentityBundleCodes
{
    public const string BadPath = "bundle_path";
    public const string NotFound = "bundle_not_found";
    public const string TooLarge = "bundle_too_large";
    public const string Symlink = "bundle_symlink";
    public const string ManifestInvalid = "bundle_manifest_invalid";
    public const string HashMismatch = "bundle_hash_mismatch";
    public const string UnlistedFile = "bundle_unlisted_file";
    public const string DeniedFile = "bundle_denied_file";
    public const string Secret = "bundle_secret";

    /// <summary>The copy of this bundle already in the inbox no longer matches the verified bytes (the owner clears <c>inbox/&lt;hash&gt;</c>; the intake never repairs it).</summary>
    public const string InboxMismatch = "bundle_inbox_mismatch";

    /// <summary>An import proposal of the same bundle is still open (the importer's own refusal; HTTP 409).</summary>
    public const string ImportPending = "import_pending";
}

public static class IdentityActors
{
    public const string Owner = "owner";
    public const string Assistant = "assistant";
    public const string Import = "import";
}

public static class IdentityRisks
{
    public const string Imperative = "imperative";
}

public static class IdentityIds
{
    /// <summary>A time-ordered id (UUID v7, no separators): sortable by creation, no new dependency.</summary>
    public static string NewId() => Guid.CreateVersion7().ToString("N");
}
