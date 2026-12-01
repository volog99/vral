namespace Ryzhuk.Assistant.Tray;

/// <summary>
/// Where the tray talks to the host: always loopback, port from RYZHUK_ASSISTANT_PORT (default 8802, same variable the
/// host reads). An invalid, non-numeric or out-of-range value falls back to the default instead of failing.
/// </summary>
public static class TrayEndpoint
{
    public const string PortVariable = "RYZHUK_ASSISTANT_PORT";

    public const int DefaultPort = 8802;

    public static int ResolvePort(string? raw) =>
        int.TryParse(raw?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) && port is >= 1 and <= 65535
            ? port
            : DefaultPort;

    /// <summary>Base URL of the assistant API (no trailing slash), e.g. <c>http://127.0.0.1:8802/v1/assistant</c>.</summary>
    public static Uri BuildBaseUri(string? rawPort) => new($"http://127.0.0.1:{ResolvePort(rawPort)}/v1/assistant", UriKind.Absolute);

    public static Uri FromEnvironment() => BuildBaseUri(Environment.GetEnvironmentVariable(PortVariable));
}
