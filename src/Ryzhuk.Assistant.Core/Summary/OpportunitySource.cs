using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Ryzhuk.Assistant.Core.Opportunities;

namespace Ryzhuk.Assistant.Core.Summary;

/// <summary>
/// One open opportunity of the morning summary (TASK-045e). Identifiers, category, score, status and a count only: never the title
/// (it comes from the web), an evidence link or any free text. <paramref name="Category"/> and <paramref name="ShortId"/> are restricted to <c>[a-z0-9_-]</c> (anything else is <c>?</c>).
/// </summary>
public sealed record MorningSummaryOpportunity(
    string Id,
    string ShortId,
    string Category,
    double Score,
    string Status,
    int EvidenceDomains,
    DateTimeOffset CreatedAt);

/// <param name="Items">The top open opportunities by score, capped by the caller's limit.</param>
/// <param name="Total">How many opportunities are open (candidate or shortlisted).</param>
/// <param name="New">How many opportunities, of any status, were created in the window.</param>
public sealed record OpportunityWindow(IReadOnlyList<MorningSummaryOpportunity> Items, int Total, int New);

/// <summary>The open opportunities now and those created in (<c>since</c>, <c>until</c>]; read-only. <c>null</c> = the source cannot answer, which is not the same as none.</summary>
public interface IOpportunitySource
{
    Task<OpportunityWindow?> ListAsync(DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IOpportunitySource"/> over the opportunity register (<see cref="OpportunityService"/>). A failing register must not fail the
/// summary: it answers <c>null</c> and only the exception type is logged (cancellation still propagates).
/// </summary>
internal sealed class RegisterOpportunitySource(OpportunityService register, ILogger<RegisterOpportunitySource>? logger = null) : IOpportunitySource
{
    /// <summary>Rows read per query; the register of one owner stays far below it.</summary>
    internal const int MaxScanned = 10_000;

    private const int MaxIdLength = 40;
    private const int ShortIdLength = 10; // "opp-" plus six hex digits

    private readonly ILogger<RegisterOpportunitySource> _logger = logger ?? NullLogger<RegisterOpportunitySource>.Instance;

    public Task<OpportunityWindow?> ListAsync(DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var notRejected = register.List(null, MaxScanned);
            var open = notRejected
                .Where(o => o.Status is OpportunityStatuses.Candidate or OpportunityStatuses.Shortlisted)
                .OrderByDescending(o => o.Score)
                .ThenBy(o => o.Id, StringComparer.Ordinal)
                .ToList();
            var created = notRejected.Concat(register.List(OpportunityStatuses.Rejected, MaxScanned)).Count(o => o.CreatedAt > since && o.CreatedAt <= until);
            var top = open.Take(MorningSummaryService.MaxListedOpportunities).Select(Map).ToList();
            return Task.FromResult<OpportunityWindow?>(new OpportunityWindow(top, open.Count, created));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Only the exception type: its message may carry a path.
            _logger.LogWarning("Opportunity register unavailable for the morning summary ({ExceptionType})", ex.GetType().Name);
            return Task.FromResult<OpportunityWindow?>(null);
        }
    }

    private static MorningSummaryOpportunity Map(Opportunity o)
    {
        var shortId = Safe(o.Id, ShortIdLength);
        return new MorningSummaryOpportunity(Safe(o.Id, MaxIdLength), shortId, Safe(o.Category, OpportunityService.MaxCategoryLength), o.Score, o.Status, DistinctDomains(o.Evidence), o.CreatedAt);
    }

    /// <summary>Anything outside <c>[a-z0-9_-]</c> becomes <c>?</c>; at most <paramref name="max"/> characters.</summary>
    private static string Safe(string value, int max) =>
        string.Create(Math.Min(value.Length, max), value, static (span, source) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                var c = source[i];
                span[i] = c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-' ? c : '?';
            }
        });

    private static int DistinctDomains(IReadOnlyList<string> evidence) =>
        evidence
            .Select(EvidenceDomains.OfLink)
            .Where(host => !string.IsNullOrEmpty(host))
            .Distinct(StringComparer.Ordinal)
            .Count();
}
