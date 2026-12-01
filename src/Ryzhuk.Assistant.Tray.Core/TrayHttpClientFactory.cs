namespace Ryzhuk.Assistant.Tray;

/// <summary>HTTP clients for the loopback API: no proxy and no redirects, so the bearer token can only ever reach 127.0.0.1.</summary>
public static class TrayHttpClientFactory
{
    /// <summary>Client for status polling and owner actions (finite timeout).</summary>
    public static HttpClient CreateControlClient() => Create(TimeSpan.FromSeconds(5));

    /// <summary>Client for the SSE stream (the response headers arrive quickly, the body stays open).</summary>
    public static HttpClient CreateStreamClient() => Create(Timeout.InfiniteTimeSpan);

    private static HttpClient Create(TimeSpan timeout) => new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        UseCookies = false,
    })
    {
        Timeout = timeout,
    };
}
