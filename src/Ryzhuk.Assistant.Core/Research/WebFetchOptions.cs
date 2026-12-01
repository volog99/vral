namespace Ryzhuk.Assistant.Core.Research;

/// <summary>
/// Limits of <see cref="SafeWebFetcher"/> (TASK-045a), bound from the <c>Research:Fetch</c> configuration section.
/// There is deliberately no option that relaxes the address checks: loopback, private and link-local targets
/// are refused unconditionally. Note that the configuration binder appends array values to the defaults
/// instead of replacing them, so configuration can widen the allowed ports and content types but not narrow them.
/// </summary>
public sealed class WebFetchOptions
{
    public const string SectionName = "Research:Fetch";

    /// <summary>Largest accepted response body, in bytes (also bounds the streamed bytes when no Content-Length is sent).</summary>
    public long MaxBytes { get; init; } = 10L * 1024 * 1024;

    /// <summary>Total time budget of one fetch, redirects and DNS included.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Redirects that may be followed; the next one is refused.</summary>
    public int MaxRedirects { get; init; } = 3;

    /// <summary>Media types (header parameters ignored) that may be downloaded.</summary>
    public string[] AllowedContentTypes { get; init; } =
    [
        "text/html",
        "text/plain",
        "application/pdf",
        "application/json",
        "application/xml",
        "text/xml"
    ];

    /// <summary>Destination ports that may be contacted.</summary>
    public int[] AllowedPorts { get; init; } = [80, 443];

    public string UserAgent { get; init; } = "RyzhukAssistant-Research/1.0";

    /// <summary>Fail-closed validation of values that would silently disable a limit.</summary>
    public void Validate()
    {
        if (MaxBytes <= 0)
            throw new ArgumentException("MaxBytes must be positive.", nameof(MaxBytes));
        if (Timeout <= TimeSpan.Zero || Timeout == System.Threading.Timeout.InfiniteTimeSpan)
            throw new ArgumentException("Timeout must be a positive, finite duration.", nameof(Timeout));
        if (MaxRedirects is < 0 or > 10)
            throw new ArgumentException("MaxRedirects must be between 0 and 10.", nameof(MaxRedirects));
        if (AllowedContentTypes is null || AllowedContentTypes.Length == 0 || AllowedContentTypes.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("AllowedContentTypes must list at least one media type.", nameof(AllowedContentTypes));
        if (AllowedPorts is null || AllowedPorts.Length == 0 || AllowedPorts.Any(p => p is < 1 or > 65535))
            throw new ArgumentException("AllowedPorts must list valid TCP ports.", nameof(AllowedPorts));
        if (string.IsNullOrWhiteSpace(UserAgent))
            throw new ArgumentException("UserAgent must not be empty.", nameof(UserAgent));
    }
}
