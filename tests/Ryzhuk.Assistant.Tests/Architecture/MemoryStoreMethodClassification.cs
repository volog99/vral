namespace Ryzhuk.Assistant.Tests.Architecture;

/// <summary>
/// PERMREAL1E2: the one classification of the public and internal instance methods of <c>MemoryStore</c> into reads and writes (a write changes the store or
/// gives raw SQL access, <c>Open</c>). The source rules (<see cref="MemoryReadSourceRuleTests"/>, <see cref="MemoryWriteSourceRuleTests"/>) and the IL rule
/// (<see cref="MemoryStoreIlRuleTests"/>) all read it; <c>MemoryWriteSourceRuleTests.Every_public_or_internal_store_method_is_classified_as_read_or_write</c> keeps it complete.
/// </summary>
internal static class MemoryStoreMethodClassification
{
    public static readonly string[] Writes =
    [
        "Insert", "ReplaceSummary", "Update", "Invalidate", "TryChangeTrust", "RevertTrustChange", "Archive", "TryArchive", "RestoreSnapshot",
        "RestoreArchived", "UndoArchive", "UndoRestoreArchived", "MarkSummariesDormantBefore", "SaveEmbedding", "RecordUsage", "InsertConflictVerdict", "TryMarkConflict", "TryClearConflict", "Open",
    ];

    public static readonly string[] Reads =
    [
        "Get", "GetIncludingArchived", "List", "Page", "PageArchived", "ListForGalaxy", "SearchText", "CountByState", "LatestSummary",
        "History", "ListSnapshots", "HasSnapshot", "GetEmbeddings", "CountSummariesUpdatedBefore", "CountEmbeddings", "ListUsage", "CountNeverUsedSince", "UsageSince", "ListRestCandidates",
        "ListConflictVerdicts", "InsertedBefore", "ContradictionPartners", "ListOpenConflictIds",
    ];
}
