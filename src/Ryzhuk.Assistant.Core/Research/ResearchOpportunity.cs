namespace Ryzhuk.Assistant.Core.Research;

/// <summary>
/// A completed research run whose results wait for the owner's evaluation (TASK-045c). Deliberately thin: run id, completion time,
/// how many pages were read or unavailable and up to <see cref="MaxDomains"/> source domains. Never the question, a title, an
/// excerpt, page text or any part of an address beyond its host.
/// </summary>
/// <param name="CompletedAt">UTC, <c>yyyy-MM-ddTHH:mm:ss.fffZ</c> (the run's own <c>completed_at</c>): fixed width, so text order is time order.</param>
/// <param name="Domains">Lower-case ASCII (punycode for IDN) hosts of the pages that were read, distinct, in source order.</param>
public sealed record ResearchOpportunity(string RunId, string CompletedAt, int SourcesRead, int SourcesFailed, IReadOnlyList<string> Domains)
{
    public const int MaxDomains = 3;

    /// <summary>The opportunity of a finished run: <c>read</c> = extracted pages, <c>failed</c> = rejected pages.</summary>
    public static ResearchOpportunity From(string runId, string completedAt, IReadOnlyList<ResearchSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var domains = sources
            .Where(s => s.Status is ResearchSourceStatus.Extracted or ResearchSourceStatus.Fetched)
            .OrderBy(s => s.Ordinal)
            .Select(s => HostOf(s.Url))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Take(MaxDomains)
            .ToArray();
        return new ResearchOpportunity(
            runId,
            completedAt,
            sources.Count(s => s.Status == ResearchSourceStatus.Extracted),
            sources.Count(s => s.Status == ResearchSourceStatus.Rejected),
            domains);
    }

    /// <summary>Host only (<see cref="Uri.IdnHost"/>: punycode for an IDN), lower-case; no port, path or query. Null when the address is not an absolute URL.</summary>
    private static string? HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IdnHost.Length > 0 ? uri.IdnHost.ToLowerInvariant() : null;
}
