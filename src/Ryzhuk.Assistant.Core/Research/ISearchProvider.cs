namespace Ryzhuk.Assistant.Core.Research;

/// <summary>Turns a question into candidate pages. Every address it returns is validated like an owner URL and fetched by <see cref="IWebFetcher"/>.</summary>
public interface ISearchProvider
{
    string Name { get; }

    bool IsConfigured { get; }

    Task<IReadOnlyList<Uri>> SearchAsync(string question, int max, CancellationToken cancellationToken);
}

/// <summary>The default: no provider is configured, so a run needs the owner to list the pages.</summary>
public sealed class NoSearchProvider : ISearchProvider
{
    public string Name => "none";

    public bool IsConfigured => false;

    public Task<IReadOnlyList<Uri>> SearchAsync(string question, int max, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No search provider is configured.");
}

/// <summary>
/// The provider cannot be reached or is overloaded (connection refused, timeout, 5xx, 429), as opposed to answering badly.
/// The run ends with <see cref="ResearchErrors.SearchProviderUnavailable"/> so the owner knows to start the service; the message never carries the question.
/// </summary>
public sealed class SearchProviderUnavailableException : Exception
{
    public SearchProviderUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
