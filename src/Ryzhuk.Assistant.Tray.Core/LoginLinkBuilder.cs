namespace Ryzhuk.Assistant.Tray;

/// <summary>
/// Builds the one-time panel login link (USE1a): always <c>http://127.0.0.1:&lt;port&gt;/assistant/login?code=&lt;urlencoded&gt;</c>.
/// A non-loopback host is refused (the host listens on IPv4 loopback only and the code must never travel elsewhere), and so is a
/// code that is empty, oversized or carries control characters. The returned URL embeds the code: never log or display it.
/// </summary>
public static class LoginLinkBuilder
{
    public const string LoginPath = "/assistant/login";

    private const int MaxCodeLength = 1024;

    public static Uri? TryBuild(string? host, int port, string? code)
    {
        if (!IsLoopbackHost(host) || port is < 1 or > 65535 || !IsAcceptableCode(code))
        {
            return null;
        }

        return new Uri($"http://127.0.0.1:{port}{LoginPath}?code={Uri.EscapeDataString(code!)}", UriKind.Absolute);
    }

    /// <summary>True for the literal loopback names only; anything with a port, userinfo, a suffix or whitespace is not a host name here.</summary>
    public static bool IsLoopbackHost(string? host) =>
        host is not null
        && (string.Equals(host, "127.0.0.1", StringComparison.Ordinal)
            || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || host is "::1" or "[::1]");

    /// <summary>A code the panel could have issued: printable, no whitespace, bounded.</summary>
    public static bool IsAcceptableCode(string? code) =>
        !string.IsNullOrEmpty(code)
        && code.Length <= MaxCodeLength
        && !code.Any(c => char.IsWhiteSpace(c) || char.IsControl(c));
}
