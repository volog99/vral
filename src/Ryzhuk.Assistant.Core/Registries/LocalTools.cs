using System.Diagnostics;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Registries;

public sealed record LocalToolOutcome(bool Success, string? OutputExcerpt, string? Error);

/// <summary>
/// I 4 tool locali integrati (T-016, requisito 4): fs.list, fs.read, fs.write,
/// shell.run. Limitati agli scope della matrice permessi (cartelle collegate del
/// proprietario e cartella di lavoro, RFC-008 §5): ogni percorso deve risolvere
/// dentro una delle radici consentite, altrimenti l'operazione e' rifiutata qui,
/// PRIMA di toccare il filesystem (indipendentemente da cosa direbbe il motore di
/// regole sulla capability read_files/write_files/execute_commands).
///
/// Revisione del Direttore su T-016 (BLOCCANTE, requisito 1): lo scope si verifica
/// sul PERCORSO REALE, non sul percorso testuale. Un link simbolico, una junction
/// NTFS o un mount point dentro una cartella consentita puo' puntare fuori: la
/// verifica cammina componente per componente, risolve ogni link con
/// FileSystemInfo.ResolveLinkTarget(returnFinalTarget: true) (segue l'intera catena
/// in una chiamata) e confronta il risultato con le radici consentite, anch'esse
/// risolte a percorso reale. Percorsi UNC/device path, ADS e nomi riservati di
/// Windows sono rifiutati a priori, qualunque sia il sistema operativo ospite.
/// </summary>
public sealed class LocalTools
{
    private const int MaxReadBytes = 1_000_000;
    private const int MaxOutputChars = 4000;
    /// <summary>Tetto sui caratteri di stdout/stderr TENUTI IN MEMORIA durante la lettura (T-061 IMPORTANTE I2, stesso principio/valore di <see cref="Broker.SafeProcessRunner.DefaultMaxOutputChars"/>, duplicato qui deliberatamente — vedi il commento di classe su LocalTools/Broker indipendenti): il troncamento a <see cref="MaxOutputChars"/> per la risposta al modello restava gia' a posteriori su un buffer che prima cresceva senza limite.</summary>
    private const int MaxRawOutputChars = 1_000_000;
    private static readonly TimeSpan ShellRunTimeout = TimeSpan.FromSeconds(15);

    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private readonly IReadOnlyList<string> _allowedRoots;
    private readonly IReadOnlyList<string> _allowedRealRoots;
    private readonly RunningProcessRegistry _processes;

    public LocalTools(AssistantDataPaths paths, RunningProcessRegistry processes)
    {
        _processes = processes;

        var workspace = Path.Combine(paths.RootDirectory, "workspace");
        Directory.CreateDirectory(workspace);

        var roots = new List<string> { Path.GetFullPath(workspace) };
        var extra = Environment.GetEnvironmentVariable("RYZHUK_ASSISTANT_ALLOWED_ROOTS");
        if (!string.IsNullOrWhiteSpace(extra))
        {
            roots.AddRange(extra.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Path.GetFullPath));
        }

        _allowedRoots = roots;
        _allowedRealRoots = roots.Select(root => TryResolveRealPath(root, out var real) ? real : root).ToList();
    }

    public string WorkspaceRoot => _allowedRoots[0];

    /// <summary>Scope rispetto alla cartella di lavoro predefinita (fs.list/fs.read/fs.write).</summary>
    public bool IsInScope(string path, out string resolvedPath) => IsInScopeRelativeTo(path, WorkspaceRoot, out resolvedPath);

    /// <summary>
    /// Scope rispetto a una cartella di lavoro arbitraria (shell.run, revisione
    /// requisito 3: gli argomenti che sembrano percorsi si risolvono rispetto alla
    /// working_directory della chiamata, non alla cartella di lavoro predefinita).
    /// La verifica va rifatta immediatamente prima di ogni I/O: nessun risultato va
    /// mai riusato fra una chiamata e l'altra.
    /// </summary>
    public bool IsInScopeRelativeTo(string path, string baseDir, out string resolvedPath)
    {
        resolvedPath = "";
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (IsDangerousRawPath(path))
        {
            return false;
        }

        string fullPath;
        try
        {
            fullPath = Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : Path.GetFullPath(Path.Combine(baseDir, path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        if (!TryResolveRealPath(fullPath, out var realPath))
        {
            return false;
        }

        if (!_allowedRealRoots.Any(root => realPath.Equals(root, StringComparison.Ordinal)
            || realPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            return false;
        }

        resolvedPath = realPath;
        return true;
    }

    public bool FileExists(string path) => IsInScope(path, out var resolved) && File.Exists(resolved);

    public LocalToolOutcome List(string path)
    {
        if (!IsInScope(path, out var resolved))
        {
            return new LocalToolOutcome(false, null, "percorso fuori dallo scope consentito (cartelle collegate/cartella di lavoro)");
        }

        if (!Directory.Exists(resolved))
        {
            return new LocalToolOutcome(false, null, "directory non trovata: " + path);
        }

        var entries = Directory.EnumerateFileSystemEntries(resolved).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal);
        return new LocalToolOutcome(true, string.Join('\n', entries), null);
    }

    public LocalToolOutcome Read(string path)
    {
        if (!IsInScope(path, out var resolved))
        {
            return new LocalToolOutcome(false, null, "percorso fuori dallo scope consentito");
        }

        if (!File.Exists(resolved))
        {
            return new LocalToolOutcome(false, null, "file non trovato: " + path);
        }

        var info = new FileInfo(resolved);
        if (info.Length > MaxReadBytes)
        {
            return new LocalToolOutcome(false, null, $"file troppo grande ({info.Length} byte, limite {MaxReadBytes})");
        }

        var text = File.ReadAllText(resolved);
        return new LocalToolOutcome(true, Truncate(text), null);
    }

    public LocalToolOutcome Write(string path, string content)
    {
        if (!IsInScope(path, out var resolved))
        {
            return new LocalToolOutcome(false, null, "percorso fuori dallo scope consentito");
        }

        var directory = Path.GetDirectoryName(resolved);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(resolved, content);
        return new LocalToolOutcome(true, $"scritti {content.Length} caratteri in {path}", null);
    }

    /// <summary>INCARICO MIS requisito 1: fs.edit fuori dalle missioni — stesso scope di <see cref="Write"/> (<see cref="IsInScope"/>) e stessa implementazione delle missioni (<see cref="Missions.MissionFileTools.EditAsync"/>), mai una seconda.</summary>
    public async Task<LocalToolOutcome> EditAsync(string path, string oldStr, string newStr, bool replaceAll, CancellationToken ct)
    {
        var (ok, detail) = await Missions.MissionFileTools.EditAsync((string p, out string r) => IsInScope(p, out r), path, oldStr, newStr, replaceAll, ct).ConfigureAwait(false);
        return ok ? new LocalToolOutcome(true, detail, null) : new LocalToolOutcome(false, null, detail);
    }

    /// <summary>
    /// Esecuzione di un comando (revisione requisito 3, IMPORTANTE): working_directory
    /// e' obbligatoria e deve stare nello scope consentito; ogni argomento che ha
    /// l'aspetto di un percorso (assoluto, con separatori, "~", "..") va risolto
    /// rispetto alla working_directory e deve stare nello scope, altrimenti deny con
    /// motivo; le variabili d'ambiente ereditate escludono quelle che sembrano
    /// portare token o chiavi dell'assistente. L'isolamento completo (filesystem,
    /// rete, risorse) e' fornito solo dalla modalita' sandbox (T-020): qui c'e' solo
    /// il controllo di scope sui percorsi e la lista permessi dei comandi lanciabili
    /// dal motore di regole (execute_commands).
    /// </summary>
    public async Task<LocalToolOutcome> RunAsync(string command, IReadOnlyList<string>? args, string? workingDirectory, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workingDirectory))
        {
            return new LocalToolOutcome(false, null, "working_directory obbligatoria (deve stare nello scope consentito)");
        }

        if (!IsInScopeRelativeTo(workingDirectory, WorkspaceRoot, out var cwd) || !Directory.Exists(cwd))
        {
            return new LocalToolOutcome(false, null, "cartella di lavoro fuori dallo scope consentito o inesistente");
        }

        var effectiveArgs = args ?? [];
        foreach (var arg in effectiveArgs)
        {
            if (LooksLikePathArgument(arg) && !IsInScopeRelativeTo(arg, cwd, out _))
            {
                return new LocalToolOutcome(false, null, $"argomento fuori dallo scope consentito: {arg}");
            }
        }

        var psi = new ProcessStartInfo(command)
        {
            WorkingDirectory = cwd,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in effectiveArgs)
        {
            psi.ArgumentList.Add(arg);
        }

        // T-061 IMPORTANTE I3: whitelist (mai piu' una blacklist per nome), HOME/USERPROFILE
        // reindirizzate a una cartella dedicata DENTRO lo scope consentito (mai la home reale
        // dell'utente: un comando lanciato da qui non deve poter leggere .netrc/.npmrc/
        // .gitconfig/credenziali dell'utente).
        var missionHome = Path.Combine(WorkspaceRoot, ".rz-mission-home");
        Directory.CreateDirectory(missionHome);
        ProcessEnvironmentAllowlist.Apply(psi, missionHome);

        LaunchedProcess? launched = null;
        Process? process = null;
        string? registrationId = null;
        WindowsProcessJob? job = null;
        try
        {
            // Job Object (T-016/D, revisione del Direttore, requisito 2 BLOCCANTE): su Windows il figlio nasce
            // sospeso, viene assegnato al job e solo dopo ripreso (SECFIX-JOB1), quindi nessun discendente puo'
            // nascere fuori dal job e l'annullamento termina e attende l'INTERO albero (vedi WindowsProcessJob).
            // Un'assegnazione fallita termina il figlio mai ripreso e solleva (fail closed). Fuori da Windows:
            // Process.Start, nessun job, resta Kill(entireProcessTree).
            launched = WindowsJobLauncher.Start(psi);
            process = launched.Process;
            job = launched.Job;
            registrationId = _processes.Register(process, "shell.run:" + command, job);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(ShellRunTimeout);

            // Lettura a coda limitata (T-061 IMPORTANTE I2): vedi BoundedTailReader.
            var stdoutTask = BoundedTailReader.ReadAllAsync(launched.StandardOutput!, MaxRawOutputChars, timeoutCts.Token);
            var stderrTask = BoundedTailReader.ReadAllAsync(launched.StandardError!, MaxRawOutputChars, timeoutCts.Token);
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            var stdout = (await stdoutTask.ConfigureAwait(false)).Text;
            var stderr = (await stderrTask.ConfigureAwait(false)).Text;

            var combined = stdout + (string.IsNullOrEmpty(stderr) ? "" : "\n[stderr] " + stderr);
            return new LocalToolOutcome(process.ExitCode == 0, Truncate(combined), process.ExitCode == 0 ? null : $"exit code {process.ExitCode}");
        }
        catch (OperationCanceledException)
        {
            // Timeout o annullamento (emergency_stop/POST /stop): il processo va
            // terminato e ATTESO, non solo abbandonato (revisione requisito 2 BLOCCANTE
            // — "processi orfani").
            await KillAndWaitAsync(process, job).ConfigureAwait(false);
            return new LocalToolOutcome(false, null, ct.IsCancellationRequested ? "annullato" : $"timeout ({ShellRunTimeout.TotalSeconds}s)");
        }
        catch (Exception ex)
        {
            await KillAndWaitAsync(process, job).ConfigureAwait(false);
            return new LocalToolOutcome(false, null, ex.Message);
        }
        finally
        {
            if (registrationId is not null)
            {
                // Dispone anche il Job Object, se presente (RunningProcessRegistry.Unregister).
                _processes.Unregister(registrationId);
            }
            else
            {
                // Mai registrato (Start o l'assegnazione al job sono falliti prima):
                // nessun altro lo disporrebbe.
                job?.Dispose();
            }

            launched?.Dispose();
        }
    }

    /// <summary>
    /// Termina il processo e ATTENDE che sia davvero uscito (T-016/D). Su Windows, con
    /// <paramref name="job"/> presente, termina e attende l'INTERO albero tramite il
    /// Job Object (vedi <see cref="WindowsProcessJob"/> sul perche' Kill(entireProcessTree)
    /// da solo non basta); altrove ricade su Process.Kill(entireProcessTree: true).
    /// </summary>
    private static async Task KillAndWaitAsync(Process? process, WindowsProcessJob? job)
    {
        if (process is null)
        {
            return;
        }

        try
        {
            WindowsProcessJob.KillTreeAndWait(process, job, TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync().ConfigureAwait(false);
        }
        catch
        {
            // Migliore sforzo: gia' uscito o accesso negato dal SO.
        }
    }

    private static bool LooksLikePathArgument(string arg) =>
        !string.IsNullOrEmpty(arg)
        && (arg.Contains('/') || arg.Contains('\\') || arg.StartsWith('~') || IsRootedSafe(arg));

    private static bool IsRootedSafe(string arg)
    {
        try
        {
            return Path.IsPathRooted(arg);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Rifiuta a priori (T-016 revisione requisito 1; T-061 IMPORTANTE I4): percorsi UNC/device path (\\server\..., \\?\..., \\.\...) COMPRESE le varianti con '/' al posto di '\' (es. <c>//host/share</c>, <c>/??/</c>: senza normalizzare, superavano <c>StartsWith(@"\\")</c> ed erano poi risolte dal SO come UNC/NT device path prima di qualunque confronto con le radici consentite), flussi dati alternativi (ADS, "file:stream") e nomi riservati di Windows, qualunque sia il sistema operativo ospite.</summary>
    private static bool IsDangerousRawPath(string path)
    {
        var normalized = path.Replace('/', '\\');
        if (normalized.StartsWith(@"\\", StringComparison.Ordinal) || normalized.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            return true;
        }

        if (HasAlternateDataStreamMarker(path))
        {
            return true;
        }

        foreach (var segment in path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            var dot = segment.IndexOf('.');
            var name = dot >= 0 ? segment[..dot] : segment;
            if (ReservedWindowsNames.Contains(name))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAlternateDataStreamMarker(string path)
    {
        // "C:\foo" (lettera di unita' Windows) e' legittimo: il due punti in posizione
        // 1 non conta. Qualunque ALTRO due punti e' un marcatore di ADS ("file:stream")
        // o comunque un carattere non valido in un percorso reale.
        var isDriveLetter = path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':';
        var searchStart = isDriveLetter ? 2 : 0;
        return path.IndexOf(':', searchStart) >= 0;
    }

    /// <summary>
    /// Risolve un percorso gia' assoluto al suo percorso REALE (T-016 revisione
    /// requisito 1): cammina componente per componente dalla radice, e per ogni
    /// componente ESISTENTE segue l'intera catena di link simbolici/junction/mount
    /// point con FileSystemInfo.ResolveLinkTarget(returnFinalTarget: true). Al primo
    /// componente inesistente si ferma a risolvere (non puo' esisterne altri sotto) e
    /// concatena il resto cosi' com'e': questo copre anche il caso "file nuovo in una
    /// cartella che e' un link" (l'ultimo antenato esistente, la cartella padre, viene
    /// comunque risolto).
    /// </summary>
    private static bool TryResolveRealPath(string fullyQualifiedPath, out string realPath)
    {
        realPath = fullyQualifiedPath;
        try
        {
            var root = Path.GetPathRoot(fullyQualifiedPath) ?? "";
            var relative = fullyQualifiedPath[root.Length..];
            var segments = relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

            var current = string.IsNullOrEmpty(root) ? Path.DirectorySeparatorChar.ToString() : root;
            var stillExists = true;

            foreach (var segment in segments)
            {
                var candidate = Path.Combine(current, segment);
                if (stillExists && (Directory.Exists(candidate) || File.Exists(candidate)))
                {
                    FileSystemInfo info = Directory.Exists(candidate) ? new DirectoryInfo(candidate) : new FileInfo(candidate);
                    var target = info.ResolveLinkTarget(returnFinalTarget: true);
                    current = target?.FullName ?? candidate;
                }
                else
                {
                    stillExists = false;
                    current = Path.Combine(current, segment);
                }
            }

            realPath = current;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string Truncate(string value) => value.Length <= MaxOutputChars ? value : value[..MaxOutputChars] + "…";
}
