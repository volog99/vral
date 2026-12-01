using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Audit;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// STAB12: an audit baseline on a real host that no start-up writer can move afterwards. The replication send loop starts on a pool thread
/// before the host is up and writes its first-round record (<c>audit_replication.purge</c>) whenever it gets scheduled; under load that lands
/// inside a test's measured window. <see cref="TakeAsync"/> waits for <see cref="AuditReplicationService.FirstRoundCompleted"/> first, then
/// pins the highest <c>seq</c>; <see cref="NewRecords"/> then returns only what was written afterwards, as records (never a raw count).
/// </summary>
internal sealed class AuditBaseline
{
    /// <summary>Ceiling for the first round (a deadline, not a synchronisation: the wait ends as soon as the signal fires).</summary>
    internal static readonly TimeSpan StartupQuietDeadline = TimeSpan.FromSeconds(60);

    /// <summary>Periodic Ryzhuk OS sync (045c): background noise by design, never produced by a request.</summary>
    private const string PermissionSyncPrefix = "permission_sync";

    private readonly AuditLedger _ledger;

    private AuditBaseline(AuditLedger ledger, long seq)
    {
        _ledger = ledger;
        Seq = seq;
    }

    /// <summary>Highest <c>seq</c> in the ledger when the baseline was taken (0 for an empty ledger).</summary>
    public long Seq { get; }

    /// <summary>Waits for the send loop's first round, then takes the baseline. Fails with a message naming the deadline when the signal never fires.</summary>
    public static async Task<AuditBaseline> TakeAsync(IServiceProvider services, TimeSpan? deadline = null)
    {
        var limit = deadline ?? StartupQuietDeadline;
        var firstRound = services.GetRequiredService<AuditReplicationService>().FirstRoundCompleted;
        Assert.True(
            await Task.WhenAny(firstRound, Task.Delay(limit)) == firstRound,
            "the audit replication send loop did not finish its first round within " + limit);

        var ledger = services.GetRequiredService<AuditLedger>();
        return new AuditBaseline(ledger, ledger.ReadAll().Select(r => r.Seq).DefaultIfEmpty(0).Max());
    }

    /// <summary>Records written after the baseline, background <c>permission_sync</c> lines excluded; nothing else is skipped.</summary>
    public IReadOnlyList<AuditRecord> NewRecords() =>
        [.. _ledger.ReadAll().Where(r => r.Seq > Seq && !r.Action.StartsWith(PermissionSyncPrefix, StringComparison.Ordinal))];

    /// <summary>The same records as one line each (action, actor, outcome, seq), for an assertion message that names what was written.</summary>
    public string[] Describe() => [.. NewRecords().Select(Describe)];

    /// <summary>
    /// <see cref="NewRecords"/> without the entries the owner route trust filter writes by design for every request (TRUST11B: <c>trust.zone.*</c>,
    /// <c>trust.shadow</c>, <c>trust.route.*</c>, throttled): what the handler under test wrote. Only for tests about a handler's own side effects.
    /// </summary>
    public IReadOnlyList<AuditRecord> HandlerRecords() => [.. NewRecords().Where(r => !IsTrustFilterAudit(r.Action))];

    /// <summary><see cref="HandlerRecords"/> as one line each, for an assertion message.</summary>
    public string[] DescribeHandler() => [.. HandlerRecords().Select(Describe)];

    private static bool IsTrustFilterAudit(string action) =>
        action.StartsWith("trust.zone.", StringComparison.Ordinal) || action.StartsWith("trust.shadow", StringComparison.Ordinal) || action.StartsWith("trust.route.", StringComparison.Ordinal);

    internal static string Describe(AuditRecord r) => $"{r.Action} (actor={r.Actor}, outcome={r.Outcome}, seq={r.Seq})";
}
