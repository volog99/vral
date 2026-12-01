using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Recovery;

/// <summary>What <see cref="RecoveryController.ResolveConfig"/> decided for this run.</summary>
/// <param name="Reasons">Why this run is in recovery safe mode; empty = normal start.</param>
/// <param name="ReplaceStored">True when the stored configuration must not be used (it is invalid).</param>
/// <param name="ReplacementJson">The last known good configuration to use instead; null = the built-in defaults.</param>
public sealed record RecoveryConfigResolution(IReadOnlyList<RecoveryReason> Reasons, bool ReplaceStored, string? ReplacementJson);

/// <summary>
/// Recovery controller (TASK-032b, RFC-020): detects an unhealthy start and puts this run in <see cref="AutonomyMode.SafeMode"/>
/// without ever rewriting the owner's stored configuration. State lives in the data directory: a run marker (exists only while a
/// host runs), a counter of consecutive unclean starts and the last known good configuration. Every file is written atomically
/// (temporary file, then move). I/O failures are logged by exception type only and never stop the host.
/// </summary>
public sealed class RecoveryController
{
    private const string AuditActor = "ryzhuk-assistant";
    private const string CounterProperty = "consecutive_unclean_starts";

    private readonly AssistantDataPaths _paths;
    private readonly RecoveryOptions _options;
    private readonly TimeProvider _clock;
    private readonly AuditLedger _audit;
    private readonly ILogger<RecoveryController>? _logger;
    private readonly Lock _lock = new();
    private int _uncleanStarts;
    private bool _invalidCopyFailed;
    private IReadOnlyList<RecoveryReason> _activeReasons = [];

    public RecoveryController(AssistantDataPaths paths, RecoveryOptions options, TimeProvider clock, AuditLedger audit, ILogger<RecoveryController>? logger = null)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _logger = logger;
    }

    /// <summary>How many consecutive earlier runs ended without a graceful shutdown, as seen by this start.</summary>
    public int ConsecutiveUncleanStarts => Volatile.Read(ref _uncleanStarts);

    /// <summary>The reasons this run is in recovery safe mode right now; empty once the owner left it or when the start was normal.</summary>
    public IReadOnlyList<RecoveryReason> ActiveReasons => Volatile.Read(ref _activeReasons);

    /// <summary>
    /// True when the stored configuration is invalid and its preservation copy could not be written. The stored row is then the only
    /// copy of the owner's data, so nothing may be committed over it (see <see cref="InvalidConfigNotPreservedException"/>).
    /// </summary>
    public bool InvalidConfigCopyFailed => Volatile.Read(ref _invalidCopyFailed);

    public IReadOnlyList<string> ActiveReasonLabels => RecoveryReasons.Labels(ActiveReasons);

    /// <summary>
    /// First thing a host does: a marker left by the previous run means it crashed, so the counter grows; no marker means the
    /// previous run was clean. Then this run's marker is written.
    /// </summary>
    public void BeginStartup()
    {
        lock (_lock)
        {
            var count = File.Exists(_paths.RunMarkerPath) ? ReadCounter() + 1 : 0;
            Volatile.Write(ref _uncleanStarts, count);
            TryIo("write recovery state", () => WriteCounter(count));
            TryIo("write run marker", WriteMarker);
        }
    }

    /// <summary>
    /// Validates the stored configuration and decides the reasons of this run. An invalid stored configuration is preserved as
    /// <c>config.invalid-&lt;utc&gt;.json</c> (never deleted or overwritten) and replaced, for this run, by the last known good one
    /// or by the built-in defaults.
    /// </summary>
    public RecoveryConfigResolution ResolveConfig(string? storedConfigJson)
    {
        lock (_lock)
        {
            var invalid = storedConfigJson is not null && !RecoveryConfigValidator.IsValid(storedConfigJson);
            string? replacement = null;
            if (invalid)
            {
                Volatile.Write(ref _invalidCopyFailed, !TryIo("preserve invalid configuration", () => PreserveInvalidCopy(storedConfigJson!)));
                replacement = ReadLastKnownGood();
            }

            var reasons = RecoveryPolicy.Decide(_options.ForceSafeMode, ConsecutiveUncleanStarts, _options.CrashThreshold, invalid);
            return new RecoveryConfigResolution(reasons, invalid, replacement);
        }
    }

    /// <summary>The host is now running in recovery safe mode: remembers the reasons and writes the audit event (reasons only, no config content).</summary>
    public void EnterSafeMode(IReadOnlyList<RecoveryReason> reasons)
    {
        ArgumentNullException.ThrowIfNull(reasons);
        if (reasons.Count == 0)
        {
            return;
        }

        Volatile.Write(ref _activeReasons, reasons);
        var labels = string.Join(',', RecoveryReasons.Labels(reasons));
        TryIo("audit safe mode entry", () => _audit.Write(
            AuditActor,
            "recovery.safe_mode_entered",
            outcome: "ok",
            reason: labels,
            autonomyMode: RyzhukJson.EnumLabel(AutonomyMode.SafeMode),
            detail: $"reasons={labels} unclean_starts={ConsecutiveUncleanStarts.ToString(CultureInfo.InvariantCulture)}"));
        SafeLog(logger => logger.LogWarning("Starting in recovery safe mode (reasons: {Reasons}); the stored autonomy mode is untouched", labels));
    }

    /// <summary>The owner changed the autonomy mode: recovery safe mode ends for this run and the crash counter restarts from zero.</summary>
    public void OwnerExitedSafeMode()
    {
        var previous = Interlocked.Exchange(ref _activeReasons, []);
        if (previous.Count == 0)
        {
            return;
        }

        lock (_lock)
        {
            Volatile.Write(ref _uncleanStarts, 0);
            TryIo("reset recovery state", () => WriteCounter(0));
        }

        var labels = string.Join(',', RecoveryReasons.Labels(previous));
        TryIo("audit safe mode exit", () => _audit.Write(AuditActor, "recovery.safe_mode_exited", outcome: "ok", reason: labels, detail: "left by owner mode change"));
        SafeLog(logger => logger.LogInformation("Recovery safe mode left by the owner (was: {Reasons})", labels));
    }

    /// <summary>
    /// The host has run for <see cref="RecoveryOptions.HealthyAfter"/>: the crash counter is reset and, when the stored
    /// configuration is valid, it becomes the last known good one. An invalid stored configuration never replaces it.
    /// </summary>
    public void MarkHealthy(string? storedConfigJson)
    {
        lock (_lock)
        {
            Volatile.Write(ref _uncleanStarts, 0);
            TryIo("reset recovery state", () => WriteCounter(0));
            if (storedConfigJson is not null && RecoveryConfigValidator.IsValid(storedConfigJson))
            {
                TryIo("write last known good configuration", () => WriteAtomic(_paths.LastKnownGoodConfigPath, Encoding.UTF8.GetBytes(storedConfigJson)));
            }
        }
    }

    /// <summary>Graceful shutdown: the counter is reset and the run marker removed, so the next start is a normal one.</summary>
    public void MarkCleanShutdown()
    {
        lock (_lock)
        {
            TryIo("reset recovery state", () => WriteCounter(0));
            TryIo("remove run marker", () => File.Delete(_paths.RunMarkerPath));
        }
    }

    private int ReadCounter()
    {
        try
        {
            if (!File.Exists(_paths.RecoveryStatePath))
            {
                return 0;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(_paths.RecoveryStatePath));
            return document.RootElement.TryGetProperty(CounterProperty, out var value) && value.TryGetInt32(out var count) && count >= 0
                ? count
                : 0;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // An unreadable counter counts as zero: the marker that triggered this read still adds one.
            return 0;
        }
    }

    private void WriteCounter(int count) =>
        WriteAtomic(_paths.RecoveryStatePath, JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, int> { [CounterProperty] = count }));

    private void WriteMarker()
    {
        var version = typeof(RecoveryController).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        var marker = new Dictionary<string, object>
        {
            ["started_utc"] = _clock.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            ["pid"] = Environment.ProcessId,
            ["version"] = version,
        };
        WriteAtomic(_paths.RunMarkerPath, JsonSerializer.SerializeToUtf8Bytes(marker));
    }

    private string? ReadLastKnownGood()
    {
        try
        {
            var path = _paths.LastKnownGoodConfigPath;
            if (!File.Exists(path))
            {
                return null;
            }

            var json = File.ReadAllText(path);
            return RecoveryConfigValidator.IsValid(json) ? json : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes the invalid stored configuration next to the data, unless an identical copy is already there (a crash loop must not fill the disk).</summary>
    private void PreserveInvalidCopy(string storedConfigJson)
    {
        var bytes = Encoding.UTF8.GetBytes(storedConfigJson);
        foreach (var existing in Directory.EnumerateFiles(_paths.RootDirectory, AssistantDataPaths.InvalidConfigFilePrefix + "*.json"))
        {
            if (new FileInfo(existing).Length == bytes.Length && File.ReadAllBytes(existing).AsSpan().SequenceEqual(bytes))
            {
                return;
            }
        }

        var stamp = _clock.GetUtcNow().UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var target = Path.Combine(_paths.RootDirectory, $"{AssistantDataPaths.InvalidConfigFilePrefix}{stamp}.json");
        for (var n = 2; File.Exists(target); n++)
        {
            target = Path.Combine(_paths.RootDirectory, $"{AssistantDataPaths.InvalidConfigFilePrefix}{stamp}-{n.ToString(CultureInfo.InvariantCulture)}.json");
        }

        WriteAtomic(target, bytes);
    }

    private static void WriteAtomic(string path, byte[] content)
    {
        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("n");
        try
        {
            File.WriteAllBytes(temporary, content);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <returns>True when the operation completed; false when it failed with an I/O error (logged by type only).</returns>
    private bool TryIo(string what, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Exception type only: a message can carry local paths. Recovery state is best effort and never stops the host.
            SafeLog(logger => logger.LogWarning("Recovery: could not {Operation} ({ExceptionType})", what, ex.GetType().Name));
            return false;
        }
    }

    /// <summary>Logging is diagnostics only: a failing or already disposed logger provider (typical during shutdown) must never break recovery bookkeeping.</summary>
    private void SafeLog(Action<ILogger<RecoveryController>> write)
    {
        if (_logger is null)
        {
            return;
        }

        try
        {
            write(_logger);
        }
        catch (Exception ex) when (ex is AggregateException or ObjectDisposedException or InvalidOperationException)
        {
            // Nothing sensible left to do: the logger is gone.
        }
    }
}

/// <summary>
/// A configuration commit was refused because the stored configuration is invalid and its preservation copy could not be written:
/// committing would destroy the only copy of the owner's data. Fail closed; a restart retries the copy. The message is a fixed
/// Italian text (no paths), safe to show to the owner.
/// </summary>
public sealed class InvalidConfigNotPreservedException()
    : InvalidOperationException("Copia della configurazione non valida non riuscita: la configurazione salvata non viene sovrascritta. Libera spazio o permessi nella cartella dati e riavvia l'assistente.")
{
    public const string ErrorCode = "invalid_config_not_preserved";
}
