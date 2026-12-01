using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>Audit assertions that stay stable under load: count only the records whose action
/// starts with a prefix, never the whole ledger (other components append concurrently).
/// scripts/lint-tests.ps1 flags raw whole-ledger count assertions.</summary>
internal static class AuditAssert
{
    public static int CountByAction(IEnumerable<AuditRecord> records, string actionPrefix) =>
        records.Count(r => r.Action.StartsWith(actionPrefix, StringComparison.Ordinal));
}
