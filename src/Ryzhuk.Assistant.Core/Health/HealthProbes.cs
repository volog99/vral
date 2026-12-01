using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Health;

/// <summary>Counts of the error-like events found in the event log in the last 24 hours. Counts only: no event content leaves this class.</summary>
public sealed record HealthEventCounts(bool DirectoryExists, int ErrorEvents, bool Capped);

/// <summary>
/// The real, read-only probes behind <see cref="HealthDoctorOptions"/>. None of them creates, rotates, repairs or deletes
/// anything (the event-log reader in particular never runs retention, unlike <c>EventLogStore</c>'s constructor).
/// </summary>
public static class HealthProbes
{
    /// <summary>NAME1: the stable, non-display meta tag the panel page carries in its head: how another Assistant instance is told from a foreign program, whatever the display name.</summary>
    internal const string PanelMarker = "<meta name=\"ryzhuk-assistant-panel\"";

    /// <summary>The title text of a pre-NAME1 panel: keeps recognising a running older instance.</summary>
    internal const string LegacyPanelMarker = "Pannello Ryzhuk Assistant";

    private const int MaxReadLineChars = 64 * 1024;
    private const int MaxScannedLines = 200_000;
    private const int MaxIdentifyBytes = 64 * 1024;
    private static readonly TimeSpan IdentifyTimeout = TimeSpan.FromSeconds(2);
    private static readonly string[] ErrorTypeSuffixes = [".failed", ".error", ".degraded", "_failed", "_error", "_degraded"];

    /// <summary>
    /// Tries to bind the loopback port the service uses; if it is taken, asks whether the holder is an Assistant instance.
    /// Port 0 (ephemeral, tests) is always free by definition.
    /// </summary>
    public static Task<PortState> ProbePortAsync(int port, CancellationToken cancellationToken) =>
        ProbePortAsync(port, IdentifyTimeout, cancellationToken);

    /// <summary>The same probe with an explicit identify timeout (tests on a loaded machine); the public overload keeps the 2 s default.</summary>
    internal static async Task<PortState> ProbePortAsync(int port, TimeSpan identifyTimeout, CancellationToken cancellationToken)
    {
        if (port == 0) return PortState.Free;

        try
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return PortState.Free;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            return await IdentifyHolderAsync(port, identifyTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AccessDenied)
        {
            // On Windows this is also what a port in a system-reserved range (Hyper-V, WinNAT) reports: nobody "holds" it.
            return PortState.Forbidden;
        }
    }

    private static async Task<PortState> IdentifyHolderAsync(int port, TimeSpan identifyTimeout, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(identifyTimeout);
        try
        {
            // Loopback only: no proxy, and a redirect is never followed (it could lead anywhere); it just means "not our panel".
            using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, CheckCertificateRevocationList = true };
            using var client = new HttpClient(handler) { Timeout = identifyTimeout };
            using var response = await client.GetAsync($"http://127.0.0.1:{port}/assistant", HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return PortState.InUseByOther;

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            var buffer = new byte[MaxIdentifyBytes];
            var read = 0;
            int n;
            while (read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read), timeout.Token).ConfigureAwait(false)) > 0)
            {
                read += n;
            }

            var head = Encoding.UTF8.GetString(buffer, 0, read);
            return head.Contains(PanelMarker, StringComparison.Ordinal) || head.Contains(LegacyPanelMarker, StringComparison.Ordinal)
                ? PortState.InUseByAssistant
                : PortState.InUseByOther;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException && !cancellationToken.IsCancellationRequested)
        {
            return PortState.InUseByOther;
        }
    }

    /// <summary>
    /// The persisted autonomy mode, read through a read-only connection (never creates or migrates the database).
    /// True = emergency stop engaged, false = another mode, null = no database or no recorded state yet.
    /// </summary>
    public static bool? ReadEmergencyStop(string databasePath)
    {
        if (!File.Exists(databasePath)) return null;

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString();
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT autonomy_mode FROM runtime_state WHERE id = 1;";
        return command.ExecuteScalar() is string mode ? string.Equals(mode, nameof(AutonomyMode.EmergencyStop), StringComparison.Ordinal) : null;
    }

    /// <summary>
    /// Counts events of the last 24 hours whose type ends like a failure (<c>.failed</c>, <c>.error</c>, <c>.degraded</c>, ...).
    /// Reads the day files of today and yesterday (UTC) line by line with bounded memory and at most
    /// <see cref="MaxScannedLines"/> lines; <see cref="HealthEventCounts.Capped"/> is set when that limit cut the scan short.
    /// </summary>
    public static HealthEventCounts CountErrorEvents(string eventsDirectory, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(eventsDirectory)) return new HealthEventCounts(false, 0, false);

        var since = nowUtc.AddHours(-24);
        var today = DateOnly.FromDateTime(nowUtc.UtcDateTime);
        var errors = 0;
        var lines = 0;
        var capped = false;
        foreach (var day in new[] { today.AddDays(-1), today })
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = Path.Combine(eventsDirectory, EventLogStore.FileNameFor(day));
            if (!File.Exists(path)) continue;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var buffer = new StringBuilder();
            while (ReadBoundedLine(reader, buffer, out var tooLong))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++lines > MaxScannedLines)
                {
                    capped = true;
                    break;
                }

                if (tooLong || buffer.Length == 0) continue;
                if (IsRecentErrorEvent(buffer.ToString(), since)) errors++;
            }

            if (capped) break;
        }

        return new HealthEventCounts(true, errors, capped);
    }

    private static bool IsRecentErrorEvent(string line, DateTimeOffset since)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("time", out var time) || time.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var typeText = type.GetString();
            if (typeText is null || !ErrorTypeSuffixes.Any(suffix => typeText.EndsWith(suffix, StringComparison.Ordinal))) return false;
            return EventQuery.TryParseTime(time.GetString(), out var eventTime) && eventTime >= since;
        }
        catch (JsonException)
        {
            return false; // a partial last line from a crash, or a foreign line
        }
    }

    /// <summary>Reads one line without holding more than <see cref="MaxReadLineChars"/> characters of it; a longer line is consumed and flagged.</summary>
    private static bool ReadBoundedLine(StreamReader reader, StringBuilder buffer, out bool tooLong)
    {
        buffer.Clear();
        tooLong = false;
        var readAny = false;
        int c;
        while ((c = reader.Read()) >= 0)
        {
            readAny = true;
            if (c == '\n') return true;
            if (c == '\r') continue;
            if (buffer.Length >= MaxReadLineChars) tooLong = true;
            else buffer.Append((char)c);
        }

        return readAny;
    }
}
