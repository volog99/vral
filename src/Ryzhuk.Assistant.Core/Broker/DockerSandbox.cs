using System.Collections.Concurrent;
using System.Diagnostics;

namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>
/// T-061g requisito 1: etichetta Docker stabile che identifica l'ARCHIVIO DATI (<see
/// cref="Storage.AssistantDataPaths.RootDirectory"/>) dell'Assistant che ha avviato un
/// contenitore <c>rz-mission-*</c> — mai il processo/PID (due avvii dello stesso
/// archivio dati, es. un riavvio, devono riconoscere gli stessi contenitori come
/// "propri"). Derivata dal percorso della cartella dati (hash, non il percorso in
/// chiaro: un'etichetta Docker non deve portare informazioni del filesystem
/// dell'host) cosi' <see cref="DockerOrphanCleanup"/> puo' rimuovere all'avvio SOLO i
/// contenitori del proprio archivio, mai quelli di un'altra istanza/test in
/// esecuzione in parallelo con un archivio dati diverso (root cause T-061 REVIEW2 N8
/// riaperto: vedi log U-t061f1, "'docker rm -f' su TUTTI i contenitori con label
/// 'rz-mission=' senza distinguere l'istanza che li ha avviati").
/// </summary>
public static class DockerArchiveLabel
{
    /// <summary>Valore di ripiego SOLO per una composizione che non ha ancora un archivio dati noto (test che non esercitano la pulizia degli orfani) — MAI usato dal punto di composizione di produzione (<c>DependencyInjection.cs</c>), che calcola sempre <see cref="Compute"/> sulla vera cartella dati.</summary>
    public const string Unlabeled = "unlabeled";

    /// <summary>
    /// Hash stabile (16 esadecimali di SHA-256) del percorso ASSOLUTO e NORMALIZZATO
    /// della cartella dati — mai il percorso in chiaro come etichetta (evita di
    /// esporre la struttura del filesystem dell'host in <c>docker inspect</c>/<c>docker
    /// ps</c>), maiuscole/minuscole ignorate (Windows: lo stesso percorso digitato con
    /// maiuscole diverse deve produrre la stessa etichetta).
    /// </summary>
    public static string Compute(string dataRootDirectory)
    {
        var normalized = Path.GetFullPath(dataRootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var bytes = System.Text.Encoding.UTF8.GetBytes(normalized.ToUpperInvariant());
        var hash = System.Security.Cryptography.SHA256.HashData(bytes);
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }
}

/// <summary>Punto di estensione per i test (T-061d, "finto docker che registra gli argomenti"): produzione = <see cref="RealDockerProcessRunner"/> (lancia davvero <c>docker</c> via <see cref="SafeProcessRunner"/>), test = un runner che registra <see cref="IReadOnlyList{T}"/> di argomenti e restituisce un esito costruito, senza avviare alcun processo.</summary>
public interface IDockerProcessRunner
{
    Task<SafeProcessResult> RunAsync(IReadOnlyList<string> dockerArgs, TimeSpan timeout, CancellationToken ct);
}

/// <summary>Implementazione reale: lancia <c>docker</c> con lo stesso avviatore di processo indurito del Command Broker (<see cref="SafeProcessRunner"/> — niente shell, ambiente a whitelist, output a coda limitata). T-061 REVIEW2 N8: le variabili DOCKER_* dell'ambiente del processo Assistant (<see cref="DockerAvailability.DockerClientEnvironment"/>) passano come <c>extraEnv</c> — STESSO ambiente usato dal sondaggio in <see cref="DockerAvailability.IsAvailable"/>, mai un demone diverso fra "Docker e' disponibile" e "esegui davvero il comando".</summary>
public sealed class RealDockerProcessRunner : IDockerProcessRunner
{
    public Task<SafeProcessResult> RunAsync(IReadOnlyList<string> dockerArgs, TimeSpan timeout, CancellationToken ct) =>
        SafeProcessRunner.RunAsync("docker", dockerArgs, workingDirectory: Path.GetTempPath(), timeout, ct, DockerAvailability.DockerClientEnvironment());
}

/// <summary>
/// Adapter Docker di <see cref="IExecutionSandbox"/> (T-061d, ADR-113): un comando che
/// esegue codice del repository (<c>dotnet build/test</c>, <c>pnpm install/test/...</c>,
/// <c>python -m pytest/...</c>) gira in un contenitore <c>--rm</c>, nominato
/// esplicitamente cosi' un timeout puo' fermarlo con <c>docker kill &lt;nome&gt;</c> (il
/// timeout di <see cref="SafeProcessRunner"/> termina solo il processo CLIENTE 'docker
/// run', non garantisce che il CONTENITORE nel demone si fermi) — sola copia di lavoro
/// della missione montata, utente non privilegiato, rete assente salvo le voci
/// <c>network: "install"</c>, nessuna variabile d'ambiente dell'host, nessun volume
/// della cartella utente, nessun socket.
/// </summary>
public sealed class DockerSandbox : IExecutionSandbox
{
    private static readonly TimeSpan KillTimeout = TimeSpan.FromSeconds(10);

    private readonly IDockerProcessRunner _runner;
    private readonly string _archiveLabel;
    private readonly ContainerUserPolicy _userPolicy;

    /// <param name="archiveLabel">T-061g requisito 1: etichetta <see cref="DockerArchiveLabel"/> dell'archivio dati che avvia questo sandbox — il punto di composizione di produzione (<c>DependencyInjection.cs</c>) la passa SEMPRE, calcolata da <see cref="Storage.AssistantDataPaths.RootDirectory"/>; <see cref="DockerArchiveLabel.Unlabeled"/> resta solo per i test che non esercitano la pulizia degli orfani.</param>
    /// <param name="userPolicy">T-061h requisito 1: <see cref="ContainerUserPolicy"/> calcolata UNA VOLTA dal punto di composizione di produzione (<see cref="ContainerUserResolver.Resolve()"/>) — <c>null</c> (test che non esercitano l'utente del contenitore) ricade sul ripiego 1000:1000 senza chown.</param>
    public DockerSandbox(IDockerProcessRunner? runner = null, string? archiveLabel = null, ContainerUserPolicy? userPolicy = null)
    {
        _runner = runner ?? new RealDockerProcessRunner();
        _archiveLabel = string.IsNullOrWhiteSpace(archiveLabel) ? DockerArchiveLabel.Unlabeled : archiveLabel;
        _userPolicy = userPolicy ?? new ContainerUserPolicy(ContainerUserPolicy.FallbackUser, RequiresHostChown: false);
    }

    /// <summary>Schema 1.2: intervallo fra due prove di prontezza di un servizio.</summary>
    public TimeSpan ReadinessPollInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Clock for the readiness budget and the poll delay; tests inject a virtual one so the probe count never depends on CPU load.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    private static readonly TimeSpan SetupTimeout = TimeSpan.FromSeconds(30);

    /// <summary>'docker run -d' di un servizio puo' dover scaricare l'immagine la prima volta.</summary>
    private static readonly TimeSpan ServiceStartTimeout = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan MaxReadinessAttemptTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Un lucchetto per rete di missione: due comandi concorrenti della stessa missione non avviano due volte lo stesso servizio.</summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _missionLocks = new(StringComparer.Ordinal);

    /// <summary>Schema 1.2: nome STABILE della rete interna di una missione, derivato dall'archivio dati e dalla cartella di lavoro (hash, mai il percorso in chiaro) — stessa cartella = stessa rete, cosi' i comandi successivi riusano i servizi.</summary>
    public static string MissionNetworkName(string workingDirectory, string archiveLabel) =>
        "rz-net-" + ShortHash(archiveLabel + "\n" + NormalizeWorkingDirectory(workingDirectory));

    /// <summary>Schema 1.3: nome STABILE del volume di missione di una cartella di dipendenze (<paramref name="relativePath"/>, relativo alla radice del clone), derivato da archivio dati + cartella di lavoro + percorso (hash, mai il percorso in chiaro) — stessa missione e stesso percorso = stesso volume, cosi' il comando successivo ritrova le dipendenze installate.</summary>
    public static string MissionVolumeName(string workingDirectory, string archiveLabel, string relativePath) =>
        "rz-vol-" + ShortHash(archiveLabel + "\n" + NormalizeWorkingDirectory(workingDirectory) + "\n" + relativePath);

    private static string NormalizeWorkingDirectory(string workingDirectory)
    {
        var normalized = Path.GetFullPath(workingDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return OperatingSystem.IsWindows() ? normalized.ToUpperInvariant() : normalized;
    }

    private static string ShortHash(string value) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)))[..16].ToLowerInvariant();

    /// <summary>Schema 1.2: nome del contenitore di un servizio nella rete <paramref name="networkName"/>.</summary>
    public static string ServiceContainerName(string networkName, string serviceName) =>
        "rz-svc-" + networkName["rz-net-".Length..] + "-" + serviceName;

    public async Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct)
    {
        var serviceSteps = new List<IReadOnlyList<string>>();
        string? network = null;
        var volumes = new List<MissionVolumeMount>();
        // Schema 1.3: i volumi delle cartelle di dipendenze valgono solo per i comandi
        // NON git (ProtectGitDirectoryReadOnly vero) — git non deve mai vederli.
        var wantsVolumes = request.VolumePaths.Count > 0 && request.ProtectGitDirectoryReadOnly;
        if (request.Services.Count > 0 && request.AllowNetwork)
        {
            return new SandboxExecutionResult(false, null, "", "", TimeSpan.Zero, "servizi e rete di installazione non sono combinabili nello stesso comando", [], serviceSteps);
        }

        if (wantsVolumes && ContainerVolumePathRules.ListProblem(request.VolumePaths) is { } volumeProblem)
        {
            return new SandboxExecutionResult(false, null, "", "", TimeSpan.Zero, $"cartelle di dipendenze su volume non valide: {volumeProblem}", [], serviceSteps);
        }

        if (request.Services.Count > 0 || wantsVolumes)
        {
            var missionKey = MissionNetworkName(request.WorkingDirectory, _archiveLabel);
            var gate = _missionLocks.GetOrAdd(missionKey, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (request.Services.Count > 0)
                {
                    network = missionKey;
                    var setupError = await EnsureServicesAsync(request.Services, network, serviceSteps, ct).ConfigureAwait(false);
                    if (setupError is not null)
                    {
                        return new SandboxExecutionResult(false, null, "", "", TimeSpan.Zero, setupError, [], serviceSteps);
                    }
                }

                if (wantsVolumes)
                {
                    var volumeError = await EnsureVolumesAsync(request, missionKey, volumes, serviceSteps, ct).ConfigureAwait(false);
                    if (volumeError is not null)
                    {
                        return new SandboxExecutionResult(false, null, "", "", TimeSpan.Zero, volumeError, [], serviceSteps);
                    }
                }
            }
            finally
            {
                gate.Release();
            }
        }

        var containerName = "rz-mission-" + Guid.NewGuid().ToString("N")[..12];
        var args = DockerArgsBuilder.BuildRunArgs(request, containerName, _archiveLabel, _userPolicy.ContainerUser, network, volumes);

        var result = await _runner.RunAsync(args, request.Timeout, ct).ConfigureAwait(false);

        // Started=true ed ExitCode=null è come SafeProcessRunner segnala un
        // timeout/annullamento (vedi RunCoreAsync): il processo CLIENTE 'docker run' è
        // già stato terminato, ma questo non garantisce che il CONTENITORE nel demone lo
        // sia — 'docker kill' esplicito è l'unico modo certo (requisito T-061d).
        // Migliore sforzo, mai propagato: un contenitore già finito da solo fa fallire
        // 'docker kill' con un errore innocuo ("no such container").
        if (result.Started && result.ExitCode is null)
        {
            try
            {
                await _runner.RunAsync(DockerArgsBuilder.BuildKillArgs(containerName), KillTimeout, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // migliore sforzo: '--rm' pulirà comunque il contenitore quando esce.
            }
        }

        return new SandboxExecutionResult(result.Started, result.ExitCode, result.Stdout, result.Stderr, result.Duration, result.Error, args, serviceSteps);
    }

    /// <summary>
    /// Schema 1.2: rimuove servizi e rete interna della missione legata a <paramref
    /// name="workingDirectory"/> (migliore sforzo: una risorsa gia' assente non e' un
    /// errore). Alla prossima richiesta con servizi vengono ricreati. Schema 1.3: anche
    /// i volumi delle cartelle di dipendenze della missione (etichetta <c>rz-mission</c>).
    /// </summary>
    public async Task ReleaseAsync(string workingDirectory, CancellationToken ct)
    {
        var network = MissionNetworkName(workingDirectory, _archiveLabel);
        var gate = _missionLocks.GetOrAdd(network, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var list = await _runner.RunAsync(["ps", "-aq", "--filter", $"label=rz-mission={network}"], SetupTimeout, ct).ConfigureAwait(false);
            if (list.Started && list.ExitCode == 0)
            {
                foreach (var id in list.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    await _runner.RunAsync(["rm", "-f", id], SetupTimeout, ct).ConfigureAwait(false);
                }
            }

            // Schema 1.3: volumi di missione, dopo i contenitori che li usavano.
            var volumes = await _runner.RunAsync(["volume", "ls", "-q", "--filter", $"label=rz-mission={network}"], SetupTimeout, ct).ConfigureAwait(false);
            if (volumes.Started && volumes.ExitCode == 0)
            {
                foreach (var name in volumes.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    await _runner.RunAsync(["volume", "rm", name], SetupTimeout, ct).ConfigureAwait(false);
                }
            }

            var inspect = await _runner.RunAsync(["network", "inspect", "--format", "{{.Name}}", network], SetupTimeout, ct).ConfigureAwait(false);
            if (inspect.Started && inspect.ExitCode == 0)
            {
                await _runner.RunAsync(["network", "rm", network], SetupTimeout, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Schema 1.3: per ogni cartella di dipendenze prepara il punto di montaggio nel
    /// clone (cartella reale, mai attraverso un collegamento simbolico), crea il volume
    /// di missione se manca e, appena creato, lo rende scrivibile dall'utente del
    /// contenitore (<see cref="DockerArgsBuilder.BuildVolumeChownArgs"/>). Ritorna il
    /// motivo del fallimento o <c>null</c>; <paramref name="mounts"/> riceve i volumi da montare.
    /// </summary>
    private async Task<string?> EnsureVolumesAsync(SandboxExecutionRequest request, string missionKey, List<MissionVolumeMount> mounts, List<IReadOnlyList<string>> steps, CancellationToken ct)
    {
        foreach (var relativePath in request.VolumePaths)
        {
            var mountPointError = await PrepareMountPointAsync(request.WorkingDirectory, relativePath, ct).ConfigureAwait(false);
            if (mountPointError is not null)
            {
                return $"cartella di dipendenze '{relativePath}': {mountPointError}";
            }

            var name = MissionVolumeName(request.WorkingDirectory, _archiveLabel, relativePath);
            var inspect = await _runner.RunAsync(["volume", "inspect", "--format", "{{.Name}}", name], SetupTimeout, ct).ConfigureAwait(false);
            if (!(inspect.Started && inspect.ExitCode == 0))
            {
                var createArgs = DockerArgsBuilder.BuildVolumeCreateArgs(name, missionKey, _archiveLabel);
                steps.Add(createArgs);
                var created = await _runner.RunAsync(createArgs, SetupTimeout, ct).ConfigureAwait(false);
                if (!(created.Started && created.ExitCode == 0))
                {
                    return $"creazione del volume di '{relativePath}' non riuscita: {Short(created.Error ?? created.Stderr)}";
                }

                var chownArgs = DockerArgsBuilder.BuildVolumeChownArgs(name, "rz-volinit-" + Guid.NewGuid().ToString("N")[..12], missionKey, _archiveLabel, request.Image, _userPolicy.ContainerUser);
                steps.Add(chownArgs);
                // Puo' dover scaricare l'immagine la prima volta, come un servizio.
                var chowned = await _runner.RunAsync(chownArgs, ServiceStartTimeout, ct).ConfigureAwait(false);
                if (!(chowned.Started && chowned.ExitCode == 0))
                {
                    // Mai un volume non scrivibile lasciato li' per il comando successivo.
                    await _runner.RunAsync(["volume", "rm", name], SetupTimeout, CancellationToken.None).ConfigureAwait(false);
                    return $"preparazione del volume di '{relativePath}' per l'utente {_userPolicy.ContainerUser} non riuscita: {Short(chowned.Error ?? chowned.Stderr)}";
                }
            }

            mounts.Add(new MissionVolumeMount(name, relativePath));
        }

        return null;
    }

    /// <summary>
    /// Crea nel clone dell'host le cartelle del punto di montaggio che mancano (proprieta'
    /// dell'utente dell'Assistant invece che del demone Docker), fail-closed se un
    /// componente esistente e' un collegamento simbolico/reparse point o un file: il
    /// volume finirebbe montato altrove.
    /// </summary>
    private async Task<string?> PrepareMountPointAsync(string workingDirectory, string relativePath, CancellationToken ct)
    {
        var current = Path.GetFullPath(workingDirectory);
        string? firstCreated = null;
        foreach (var component in relativePath.Split('/'))
        {
            current = Path.Combine(current, component);
            if (new FileInfo(current).LinkTarget is not null)
            {
                return "il percorso attraversa un collegamento simbolico nel clone";
            }

            if (Directory.Exists(current))
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    return "il percorso attraversa un collegamento simbolico nel clone";
                }

                continue;
            }

            if (File.Exists(current))
            {
                return "nel clone esiste un file dove serve una cartella";
            }

            Directory.CreateDirectory(current);
            firstCreated ??= current;
        }

        if (firstCreated is not null && !await HostMissionFolderOwner.EnsureWritableByContainerAsync(firstCreated, _userPolicy, ct).ConfigureAwait(false))
        {
            return "cartella creata ma non resa scrivibile dall'utente del contenitore";
        }

        return null;
    }

    /// <summary>Crea (se manca) la rete interna e avvia (se non gia' in esecuzione) ogni servizio, poi ne attende la prontezza. Ritorna il motivo del fallimento o <c>null</c>.</summary>
    private async Task<string?> EnsureServicesAsync(IReadOnlyList<SandboxServiceSpec> services, string network, List<IReadOnlyList<string>> steps, CancellationToken ct)
    {
        var netInspect = await _runner.RunAsync(["network", "inspect", "--format", "{{.Name}}", network], SetupTimeout, ct).ConfigureAwait(false);
        if (!(netInspect.Started && netInspect.ExitCode == 0))
        {
            var createArgs = DockerArgsBuilder.BuildNetworkCreateArgs(network, _archiveLabel);
            steps.Add(createArgs);
            var created = await _runner.RunAsync(createArgs, SetupTimeout, ct).ConfigureAwait(false);
            if (!(created.Started && created.ExitCode == 0))
            {
                return $"creazione della rete interna '{network}' non riuscita: {Short(created.Error ?? created.Stderr)}";
            }
        }

        foreach (var service in services)
        {
            var name = ServiceContainerName(network, service.Name);
            var state = await _runner.RunAsync(["container", "inspect", "--format", "{{.State.Running}}", name], SetupTimeout, ct).ConfigureAwait(false);
            var exists = state.Started && state.ExitCode == 0;
            var running = exists && state.Stdout.Trim() == "true";
            if (!running)
            {
                if (exists)
                {
                    // Contenitore fermo (uscito da solo): si ricrea, mai un servizio a meta'.
                    await _runner.RunAsync(["rm", "-f", name], SetupTimeout, ct).ConfigureAwait(false);
                }

                var runArgs = DockerArgsBuilder.BuildServiceRunArgs(service, name, network, _archiveLabel);
                steps.Add(runArgs);
                var started = await _runner.RunAsync(runArgs, ServiceStartTimeout, ct).ConfigureAwait(false);
                if (!(started.Started && started.ExitCode == 0))
                {
                    return $"avvio del servizio '{service.Name}' non riuscito: {Short(started.Error ?? started.Stderr)}";
                }
            }

            var readinessError = await WaitReadyAsync(service, name, steps, ct).ConfigureAwait(false);
            if (readinessError is not null)
            {
                return readinessError;
            }
        }

        return null;
    }

    /// <summary>Prova <c>docker exec &lt;servizio&gt; &lt;readinessCommand&gt;</c> fino a successo o scadenza di <see cref="SandboxServiceSpec.ReadinessTimeout"/> — esito esplicito, mai attesa infinita.</summary>
    private async Task<string?> WaitReadyAsync(SandboxServiceSpec service, string containerName, List<IReadOnlyList<string>> steps, CancellationToken ct)
    {
        var readinessArgs = DockerArgsBuilder.BuildServiceReadinessArgs(containerName, service.ReadinessCommand);
        steps.Add(readinessArgs);
        var started = Time.GetTimestamp();
        var attempts = 0;
        var last = "";
        while (true)
        {
            var remaining = service.ReadinessTimeout - Time.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
            {
                return $"servizio '{service.Name}' non pronto entro {service.ReadinessTimeout.TotalSeconds:F0} s ({attempts} prove, ultimo esito: {Short(last)})";
            }

            attempts++;
            var probe = await _runner.RunAsync(readinessArgs, remaining < MaxReadinessAttemptTimeout ? remaining : MaxReadinessAttemptTimeout, ct).ConfigureAwait(false);
            if (probe.Started && probe.ExitCode == 0)
            {
                return null;
            }

            last = probe.ExitCode is null ? probe.Error ?? "nessun esito" : $"exit {probe.ExitCode} {probe.Stderr}{probe.Stdout}";
            var wait = service.ReadinessTimeout - Time.GetElapsedTime(started);
            if (wait > ReadinessPollInterval)
            {
                wait = ReadinessPollInterval;
            }

            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, Time, ct).ConfigureAwait(false);
            }
        }
    }

    private static string Short(string? text)
    {
        var value = (text ?? "").Trim();
        return value.Length <= 500 ? value : value[..500] + "…";
    }
}

/// <summary>
/// T-061 REVIEW2 N8 (MINORE), corretto da T-061g requisito 1: all'avvio del processo,
/// ferma e rimuove ogni contenitore rimasto dalla vita precedente DI QUESTO STESSO
/// ARCHIVIO DATI (crash dell'Assistant fra l'avvio del contenitore e la sua conclusione
/// — <c>--rm</c> pulisce solo quando il contenitore ESCE) prima che il Worktree Manager
/// riconcili/rimuova i worktree orfani: un contenitore orfano ancora in esecuzione
/// potrebbe altrimenti continuare a scrivere in un worktree che nel frattempo viene
/// cancellato. Identificati per etichetta <c>rz-archive=&lt;hash cartella dati&gt;</c>
/// (<see cref="DockerArchiveLabel"/>, <see cref="DockerArgsBuilder.BuildRunArgs"/>), MAI
/// per la sola etichetta generica <c>rz-mission</c> (che ogni contenitore di missione
/// porta, di QUALUNQUE istanza dell'Assistant/test in esecuzione in parallelo con un
/// archivio dati diverso — root cause verificata dei fallimenti exit 137/143 "un
/// avvio dell'Host uccide i contenitori di un test Docker in corso", log U-t061f1) ne'
/// per il prefisso del nome (un nome container potrebbe in teoria collidere con
/// qualcos'altro, l'etichetta e' inequivocabile).
/// </summary>
public static class DockerOrphanCleanup
{
    /// <param name="archiveLabel">T-061g requisito 1: <see cref="DockerArchiveLabel.Compute"/> della cartella dati di QUESTA istanza — solo i contenitori con questa stessa etichetta <c>rz-archive</c> sono rimossi, mai quelli di un'altra istanza/test.</param>
    public static async Task<int> CleanupAsync(IDockerProcessRunner runner, string archiveLabel, CancellationToken ct)
    {
        var list = await runner.RunAsync(["ps", "-aq", "--filter", $"label=rz-archive={archiveLabel}"], TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
        if (!list.Started || list.ExitCode != 0)
        {
            return 0;
        }

        var ids = list.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var removed = 0;
        foreach (var id in ids)
        {
            var killed = await runner.RunAsync(["rm", "-f", id], TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            if (killed.Started && killed.ExitCode == 0)
            {
                removed++;
            }
        }

        return removed;
    }

    /// <summary>Schema 1.3: rimuove i volumi delle cartelle di dipendenze rimasti dalla vita precedente DI QUESTO archivio dati (etichetta <c>rz-archive</c>, mai quelli di un'altra istanza/test) — da chiamare DOPO <see cref="CleanupAsync"/> (un volume in uso da un contenitore non si rimuove).</summary>
    public static async Task<int> CleanupVolumesAsync(IDockerProcessRunner runner, string archiveLabel, CancellationToken ct)
    {
        var list = await runner.RunAsync(["volume", "ls", "-q", "--filter", $"label=rz-archive={archiveLabel}"], TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
        if (!list.Started || list.ExitCode != 0)
        {
            return 0;
        }

        var removed = 0;
        foreach (var name in list.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var rm = await runner.RunAsync(["volume", "rm", name], TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            if (rm.Started && rm.ExitCode == 0)
            {
                removed++;
            }
        }

        return removed;
    }

    /// <summary>Schema 1.2: rimuove le reti interne di missione rimaste dalla vita precedente DI QUESTO archivio dati (etichetta <c>rz-archive</c>) — da chiamare DOPO <see cref="CleanupAsync"/> (una rete con contenitori collegati non si rimuove).</summary>
    public static async Task<int> CleanupNetworksAsync(IDockerProcessRunner runner, string archiveLabel, CancellationToken ct)
    {
        var list = await runner.RunAsync(["network", "ls", "-q", "--filter", $"label=rz-archive={archiveLabel}"], TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
        if (!list.Started || list.ExitCode != 0)
        {
            return 0;
        }

        var removed = 0;
        foreach (var id in list.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var rm = await runner.RunAsync(["network", "rm", id], TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            if (rm.Started && rm.ExitCode == 0)
            {
                removed++;
            }
        }

        return removed;
    }
}
