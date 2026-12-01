namespace Ryzhuk.Assistant.Core.Research;

/// <summary>The fetch seam of the research runner; <see cref="SafeWebFetcher"/> is the only production implementation.</summary>
public interface IWebFetcher
{
    /// <summary>Fetches <paramref name="url"/> into quarantine, or throws <see cref="WebFetchRefusedException"/> with a stable reason code.</summary>
    Task<WebFetchResult> FetchAsync(Uri url, string actor, CancellationToken cancellationToken = default);

    /// <summary>True when a fetch for <paramref name="actor"/> would pass the <c>research.web</c> capability check right now (fail closed).</summary>
    bool IsResearchAllowed(string actor);
}
