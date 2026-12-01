using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Core.Health;

/// <summary>Produces a <see cref="HealthReport"/>. An interface so the HTTP cache can be tested without real probes.</summary>
public interface IHealthDoctor
{
    Task<HealthReport> RunAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Read-only health diagnostics for the owner (TASK D1). Every check runs under its own timeout and inside a catch-all:
/// a probe that hangs or throws becomes <see cref="HealthStatus.Unknown"/> with a generic Italian text — never the exception
/// message, never a path outside the data directory, never the owner token (not even its length or a hash).
/// </summary>
public sealed partial class HealthDoctor : IHealthDoctor
{
    /// <summary>A completed backup older than this is reported as a warning.</summary>
    public static readonly TimeSpan BackupMaxAge = TimeSpan.FromDays(7);

    /// <summary>Checks whose <see cref="HealthStatus.Unknown"/> is expected today and must not turn the overall result into a warning.</summary>
    private static readonly HashSet<string> InformationalIds = new(StringComparer.Ordinal) { "backup", "recovery", "background_errors" };

    private readonly HealthDoctorOptions _options;

    public HealthDoctor(HealthDoctorOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    private sealed record Outcome(HealthStatus Status, string Detail, string? Action = null);

    public async Task<HealthReport> RunAsync(CancellationToken cancellationToken = default)
    {
        using var totalTimer = new CancellationTokenSource(_options.TotalTimeout, _options.BudgetTimers);
        using var total = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, totalTimer.Token);

        // One inventory read serves the four tool checks.
        var inventory = new Lazy<Task<IReadOnlyList<EnvironmentInventoryValue>>>(
            () => Task.Run(() => _options.Inventory.CollectAsync(total.Token), CancellationToken.None),
            LazyThreadSafetyMode.ExecutionAndPublication);

        var checks = await Task.WhenAll(
            RunCheckAsync("data_dir", "Cartella dati", _ => Task.FromResult(CheckDataDirectory()), total.Token, cancellationToken),
            RunCheckAsync("owner_token", "Token del proprietario", _ => Task.FromResult(CheckOwnerToken()), total.Token, cancellationToken),
            RunCheckAsync("port", "Porta del servizio", CheckPortAsync, total.Token, cancellationToken),
            RunCheckAsync("tool_git", "Git", async ct => CheckTool(await inventory.Value.WaitAsync(ct).ConfigureAwait(false), "git", "Git",
                "Git manca: i compiti di programmazione e le missioni sul codice non possono partire.",
                "Installa Git e assicurati che sia nel PATH, poi ricontrolla."), total.Token, cancellationToken),
            RunCheckAsync("tool_claude", "Claude Code", async ct => CheckTool(await inventory.Value.WaitAsync(ct).ConfigureAwait(false), "claude", "Claude Code",
                "Claude Code manca: i compiti di programmazione approvati non possono partire.",
                "Installa Claude Code e accedi una volta con il comando `claude`, poi ricontrolla."), total.Token, cancellationToken),
            RunCheckAsync("tool_ollama", "Ollama (modelli locali)", async ct => CheckTool(await inventory.Value.WaitAsync(ct).ConfigureAwait(false), "ollama", "Ollama",
                "Ollama manca: i modelli locali non sono utilizzabili (è facoltativo).",
                "Se vuoi usare i modelli locali installa Ollama, poi ricontrolla."), total.Token, cancellationToken),
            RunCheckAsync("tool_dotnet", ".NET", async ct => CheckTool(await inventory.Value.WaitAsync(ct).ConfigureAwait(false), "dotnet", ".NET",
                "Il comando dotnet non è nel PATH: build e test dal terminale non funzionano.",
                "Installa .NET SDK 10 e assicurati che sia nel PATH, poi ricontrolla.", versionKey: "runtime.framework"), total.Token, cancellationToken),
            RunCheckAsync("docker", "Docker", _ => Task.FromResult(CheckDocker()), total.Token, cancellationToken),
            RunCheckAsync("events", "Registro eventi (ultime 24 ore)", ct => Task.FromResult(CheckEvents(ct)), total.Token, cancellationToken),
            RunCheckAsync("backup", "Ultimo backup", _ => Task.FromResult(CheckBackup()), total.Token, cancellationToken),
            RunCheckAsync("emergency_stop", "Arresto di emergenza", _ => Task.FromResult(CheckEmergencyStop()), total.Token, cancellationToken),
            RunCheckAsync("background_errors", "Errori in sottofondo", _ => Task.FromResult(CheckBackgroundErrors()), total.Token, cancellationToken),
            RunCheckAsync("recovery", "Modalità sicura di avvio", _ => Task.FromResult(CheckRecovery()), total.Token, cancellationToken),
            RunCheckAsync(AuditChainId, "Registro delle azioni", _ => Task.FromResult(CheckAuditChain()), total.Token, cancellationToken),
            RunCheckAsync("sqlite_integrity", "Archivi dei dati", ct => Task.FromResult(CheckSqliteIntegrity(ct)), total.Token, cancellationToken),
            RunCheckAsync("approvals_waiting", "Approvazioni in attesa", _ => Task.FromResult(CheckApprovalsWaiting()), total.Token, cancellationToken)).ConfigureAwait(false);

        // The inventory task may still be running after a timeout; make sure a late failure is never left unobserved.
        if (inventory.IsValueCreated) Observe(inventory.Value);

        // The CLI cannot probe the ledger (constructing it writes keys), so its audit_chain is Unknown by design and does not count;
        // with a probe (the host) an Unknown there is a verification that failed to run and counts like any other.
        var counted = _options.AuditVerifyProbe is null ? checks.Where(c => c.Id != AuditChainId) : checks;
        return new HealthReport(_options.Clock.GetUtcNow(), ComputeOverall(counted), checks);
    }

    /// <summary>
    /// The worst status wins: fail, then warn. An unknown result counts as a warning (something could not be checked)
    /// except for the informational checks, whose unknown is the expected state while the feature does not exist yet.
    /// </summary>
    public static HealthStatus ComputeOverall(IEnumerable<HealthCheckResult> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        var overall = HealthStatus.Ok;
        foreach (var check in checks)
        {
            if (check.Status == HealthStatus.Fail) return HealthStatus.Fail;
            if (check.Status == HealthStatus.Warn || (check.Status == HealthStatus.Unknown && !InformationalIds.Contains(check.Id)))
            {
                overall = HealthStatus.Warn;
            }
        }

        return overall;
    }

    private async Task<HealthCheckResult> RunCheckAsync(
        string id,
        string title,
        Func<CancellationToken, Task<Outcome>> body,
        CancellationToken totalToken,
        CancellationToken callerToken)
    {
        using var checkTimer = new CancellationTokenSource(_options.CheckTimeout, _options.BudgetTimers);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(totalToken, checkTimer.Token);

        // Task.Run so that a probe that blocks its thread (Docker, file system) cannot stall the others or the timeout.
        var work = Task.Run(() => body(budget.Token), CancellationToken.None);
        var timeout = Task.Delay(Timeout.InfiniteTimeSpan, budget.Token);
        var finished = await Task.WhenAny(work, timeout).ConfigureAwait(false);
        callerToken.ThrowIfCancellationRequested();

        if (finished != work)
        {
            Observe(work);
            return Unknown(id, title, "Il controllo non si è concluso entro il tempo previsto.", "Premi «Ricontrolla»; se si ripete verifica che il PC non sia sovraccarico.");
        }

        try
        {
            var outcome = await work.ConfigureAwait(false);
            return new HealthCheckResult(id, title, outcome.Status, outcome.Detail, outcome.Action);
        }
        catch (Exception) when (!callerToken.IsCancellationRequested)
        {
            // Deliberately no message and no exception type: they can carry paths and other local details.
            return Unknown(id, title, "Il controllo non è riuscito.", "Premi «Ricontrolla»; se si ripete segnalalo allo sviluppatore.");
        }
    }

    private static HealthCheckResult Unknown(string id, string title, string detail, string? action) =>
        new(id, title, HealthStatus.Unknown, detail, action);

    private static void Observe(Task task) =>
        _ = task.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    private Outcome CheckDataDirectory()
    {
        if (!Directory.Exists(_options.DataRoot))
        {
            return new Outcome(HealthStatus.Fail, "La cartella dati non esiste.",
                "Avvia `serve` una volta per crearla, oppure controlla la variabile RYZHUK_ASSISTANT_DATA.");
        }

        // A short-lived temporary file proves writability; nothing else is written.
        var probe = Path.Combine(_options.DataRoot, $".doctor-probe-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.WriteByte(0);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Outcome(HealthStatus.Fail, "La cartella dati esiste ma non è scrivibile.",
                "Controlla i permessi della cartella dati e lo spazio libero sul disco.");
        }
        finally
        {
            try { File.Delete(probe); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        return new Outcome(HealthStatus.Ok, "La cartella dati esiste ed è scrivibile.");
    }

    private Outcome CheckOwnerToken()
    {
        if (!File.Exists(_options.OwnerTokenPath))
        {
            return new Outcome(HealthStatus.Fail, "Il token del proprietario non esiste ancora.",
                "Avvia `serve` una volta: il token viene creato al primo avvio.");
        }

        // The decoded value is only tested for presence and dropped at once: it is never stored, logged or measured.
        var readable = OwnerTokenStore.TryReadToken(_options.OwnerTokenPath) is not null;
        return readable
            ? new Outcome(HealthStatus.Ok, "Il file del token esiste ed è leggibile.")
            : new Outcome(HealthStatus.Fail, "Il file del token esiste ma non è leggibile o non è valido.",
                "Rigenera il token con `Ryzhuk.Assistant.Host token rotate` (il vecchio smette di valere).");
    }

    private async Task<Outcome> CheckPortAsync(CancellationToken cancellationToken)
    {
        var raw = _options.RawPortSetting;
        if (!string.IsNullOrWhiteSpace(raw))
        {
            if (!int.TryParse(raw, out var configured))
            {
                return new Outcome(HealthStatus.Warn, $"RYZHUK_ASSISTANT_PORT non è un numero: viene usata la porta {_options.Port}.",
                    "Correggi o rimuovi la variabile RYZHUK_ASSISTANT_PORT.");
            }

            if (configured is < 0 or > 65535)
            {
                return new Outcome(HealthStatus.Fail, "RYZHUK_ASSISTANT_PORT è fuori dall'intervallo 0-65535: il servizio non può avviarsi.",
                    "Imposta RYZHUK_ASSISTANT_PORT a un numero di porta valido.");
            }
        }

        if (_options.Mode == HealthRunMode.Service)
        {
            return new Outcome(HealthStatus.Ok, _options.Port == 0
                ? "Il servizio è in ascolto su una porta scelta dal sistema."
                : $"Il servizio è in ascolto sulla porta {_options.Port}.");
        }

        return await _options.PortProbe(_options.Port, cancellationToken).ConfigureAwait(false) switch
        {
            PortState.Free => new Outcome(HealthStatus.Ok, $"La porta {_options.Port} è libera: il servizio può avviarsi (ora non è in esecuzione)."),
            PortState.InUseByAssistant => new Outcome(HealthStatus.Ok, $"La porta {_options.Port} è usata dal servizio Ryzhuk Assistant già in esecuzione."),
            PortState.Forbidden => new Outcome(HealthStatus.Fail, $"La porta {_options.Port} non è utilizzabile: il sistema la riserva o ne vieta l'uso, quindi il servizio non può avviarsi.",
                "Imposta RYZHUK_ASSISTANT_PORT a un'altra porta (per esempio 8802)."),
            _ => new Outcome(HealthStatus.Fail, $"La porta {_options.Port} è occupata da un altro programma: il servizio non può avviarsi.",
                "Chiudi il programma che la usa oppure imposta RYZHUK_ASSISTANT_PORT a una porta libera."),
        };
    }

    private static Outcome CheckTool(IReadOnlyList<EnvironmentInventoryValue> values, string tool, string displayName, string missingDetail, string missingAction, string? versionKey = null)
    {
        var entry = values.FirstOrDefault(v => string.Equals(v.Key, $"tool.{tool}.available", StringComparison.Ordinal));
        if (entry is null || entry.State != InventoryValueState.Observed)
        {
            return new Outcome(HealthStatus.Unknown, $"Non è stato possibile verificare se {displayName} è presente.", "Premi «Ricontrolla».");
        }

        if (!string.Equals(entry.Value, "true", StringComparison.Ordinal))
        {
            return new Outcome(HealthStatus.Warn, missingDetail, missingAction);
        }

        var version = versionKey is null ? null : values.FirstOrDefault(v => string.Equals(v.Key, versionKey, StringComparison.Ordinal))?.Value;
        version = RuntimeEnvironmentInventorySource.SanitizeHardwareText(version);
        return new Outcome(HealthStatus.Ok, version.Length > 0
            ? $"{displayName} è presente nel PATH (runtime in uso: {version})."
            : $"{displayName} è presente nel PATH.");
    }

    private Outcome CheckDocker() =>
        _options.DockerProbe()
            ? new Outcome(HealthStatus.Ok, "Docker è raggiungibile con il motore Linux.")
            : new Outcome(HealthStatus.Warn, "Docker non è disponibile: le missioni nel sandbox non possono partire.",
                "Avvia Docker Desktop con il motore Linux, poi ricontrolla.");

    private Outcome CheckEvents(CancellationToken cancellationToken)
    {
        var live = _options.EventLogLiveProbe?.Invoke();
        var counts = HealthProbes.CountErrorEvents(_options.EventsDirectory, _options.Clock.GetUtcNow(), cancellationToken);

        if (live is { } state && (state.Degraded || state.DroppedEvents > 0))
        {
            return new Outcome(HealthStatus.Warn,
                $"Il registro eventi ha problemi di scrittura: {state.DroppedEvents} eventi non salvati dall'avvio del servizio.",
                "Controlla lo spazio libero e i permessi della cartella dati, poi riavvia il servizio.");
        }

        if (counts.ErrorEvents > 0)
        {
            var count = counts.Capped ? $"almeno {counts.ErrorEvents}" : counts.ErrorEvents.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return new Outcome(HealthStatus.Warn, $"{count} eventi di errore o degrado nelle ultime 24 ore.",
                "Nel pannello apri «Percezioni ed eventi» e filtra per tipo (per esempio *.failed) per vedere che cosa è successo.");
        }

        return new Outcome(HealthStatus.Ok, counts.DirectoryExists
            ? "Nessun evento di errore o degrado nelle ultime 24 ore."
            : "Nessun evento registrato finora.");
    }

    private Outcome CheckBackup()
    {
        var last = _options.LastBackupProbe();
        if (last is null)
        {
            return new Outcome(HealthStatus.Unknown, "Nessun backup registrato finora.", "Esegui «backup create --to <cartella>» (vedi README, sezione Backup).");
        }

        var age = _options.Clock.GetUtcNow() - last.Value;
        var day = last.Value.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return age > BackupMaxAge
            ? new Outcome(HealthStatus.Warn, $"L'ultimo backup risale al {day} (UTC), più di 7 giorni fa.", "Esegui un nuovo backup.")
            : new Outcome(HealthStatus.Ok, $"Ultimo backup completato il {day} (UTC).");
    }

    private Outcome CheckRecovery()
    {
        if (_options.RecoveryProbe is not { } probe)
        {
            return new Outcome(HealthStatus.Unknown, "Lo stato della modalità sicura di avvio non è rilevabile qui.");
        }

        var reasons = probe();
        var copyFailed = _options.RecoveryCopyFailedProbe?.Invoke() ?? false;
        if (reasons.Count == 0 && !copyFailed)
        {
            return new Outcome(HealthStatus.Ok, "Avvio normale: nessuna modalità sicura di recupero in corso.");
        }

        var detail = reasons.Count == 0
            ? "Modalità sicura di recupero non attiva"
            : $"Avvio in modalità sicura: {string.Join(", ", reasons.Select(DescribeRecoveryReason))}";
        if (copyFailed)
        {
            return new Outcome(HealthStatus.Warn,
                $"{detail}; copia della configurazione non valida non riuscita: la configurazione salvata non viene sovrascritta e le modifiche di configurazione sono rifiutate; il cambio di modalità di autonomia e /resume restano consentiti.",
                "Libera spazio o permessi nella cartella dati e riavvia l'assistente: la copia verrà ritentata.");
        }

        return new Outcome(HealthStatus.Warn,
            $"{detail}. L'assistente può solo leggere e diagnosticare.",
            "Controlla gli eventi e l'audit; quando hai risolto cambia la modalità di autonomia dal pannello, oppure riavvia senza `--safe-mode`.");
    }

    /// <summary>Italian wording of a recovery reason label (also used by the panel banner).</summary>
    public static string DescribeRecoveryReason(string label) => label switch
    {
        "forced_by_owner" => "richiesta dal proprietario",
        "repeated_crash" => "arresti anomali ripetuti",
        "invalid_config" => "configurazione non valida",
        _ => "motivo non riconosciuto",
    };

    private Outcome CheckEmergencyStop()
    {
        if (_options.EmergencyStopProbe is not { } probe)
        {
            return new Outcome(HealthStatus.Unknown, "Lo stato dell'arresto di emergenza non è rilevabile qui.");
        }

        return probe() switch
        {
            true => new Outcome(HealthStatus.Warn, "L'arresto di emergenza è attivo: l'assistente non esegue azioni.",
                "Se non l'hai attivato tu, controlla gli eventi; per ripartire usa «Riprendi» dal pannello."),
            _ => new Outcome(HealthStatus.Ok, "L'arresto di emergenza non è attivo."),
        };
    }
}
