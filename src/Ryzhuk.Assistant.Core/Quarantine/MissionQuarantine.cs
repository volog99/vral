using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Quarantine;

/// <summary>Esito della consegna in quarantena di una missione (T-061f requisito 3).</summary>
public sealed record QuarantineDeliveryResult
{
    public required bool Ok { get; init; }

    public string? Error { get; init; }

    /// <summary>Percorso reale del repository di quarantena bare per REPOSITORY (non per missione): <c>&lt;cartella dati dell'Assistant&gt;/quarantine/&lt;repositoryId&gt;.git</c>.</summary>
    public string? QuarantinePath { get; init; }

    /// <summary>
    /// T-061f requisito 8: comando che il PROPRIETARIO esegue, dal proprio repository
    /// (mai automatico), per portare il branch consegnato nel proprio clone di lavoro:
    /// <c>git fetch "&lt;percorso quarantena&gt;" rz/&lt;id&gt;:rz/&lt;id&gt;</c>.
    /// </summary>
    public string? ImportCommand { get; init; }

    /// <summary>
    /// T-061f requisito 4: diff per il revisore/<c>GET /missions/{id}</c>, calcolato
    /// SOLO nel repository di quarantena bare (<c>git --git-dir=&lt;quarantena&gt; diff
    /// --no-ext-diff --no-textconv &lt;baseSha&gt;..rz/&lt;id&gt;</c>), mai una copia di
    /// lavoro.
    /// </summary>
    public string? Diff { get; init; }
}

/// <summary>
/// Porta (E-02) per la consegna in quarantena di una missione (T-061f requisito 3,
/// ADR-114): invocata quando una missione arriva a <c>awaiting_approval</c> o
/// <c>completed</c> — unica uscita dal clone isolato della missione verso il
/// repository del proprietario. Oggi una sola implementazione (<see
/// cref="MissionQuarantine"/>); punto di estensione per un giorno in cui la
/// consegna passasse da un canale diverso (E-16).
/// </summary>
public interface IMissionQuarantine
{
    Task<QuarantineDeliveryResult> DeliverAsync(string repositoryId, string missionId, string branch, string worktreePath, string? baseSha, CancellationToken ct);
}

/// <summary>
/// T-061f requisito 3 (ADR-114): il sandbox esegue <c>git bundle create</c> del branch
/// <c>rz/&lt;id&gt;</c> in una cartella di OUTPUT della missione montata dal sandbox
/// (mai dentro <c>.git</c> del clone — vedi <see
/// cref="SandboxExecutionRequest.OutputDirectory"/>); l'host verifica quel bundle
/// (<c>git bundle verify</c>) e lo importa (<c>git fetch &lt;bundle&gt;
/// rz/&lt;id&gt;:rz/&lt;id&gt;</c>) in un repository di quarantena BARE PER
/// REPOSITORY (<c>&lt;cartella dati dell'Assistant&gt;/quarantine/&lt;repositoryId&gt;.git</c>,
/// creato con <c>git init --bare</c> dall'host se non esiste gia').
///
/// QUESTI SONO GLI UNICI GIT DELL'HOST OLTRE AL CLONE INIZIALE (<see
/// cref="Worktree.IsolatedCloneManager.CreateAsync"/>): <c>bundle verify</c>,
/// <c>fetch</c> e, per il requisito 4, <c>diff</c> — SEMPRE con <c>--git-dir</c>
/// esplicito sul repository di quarantena bare, MAI con una copia di lavoro (un
/// repository bare non ne ha) e MAI sul repository del proprietario ne' sul clone
/// della missione: l'host non scrive mai direttamente nel repository del
/// proprietario, in nessun punto di questa classe.
///
/// Un bundle non valido (manomesso, corrotto, prerequisiti mancanti) fa fallire
/// <c>bundle verify</c>: <see cref="DeliverAsync"/> ritorna <c>Ok=false</c> con il
/// motivo — <see cref="Missions.MissionRunner"/> porta la missione a <c>Failed</c>,
/// mai una consegna incompleta o silenziosa.
/// </summary>
public sealed class MissionQuarantine : IMissionQuarantine
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(60);

    private readonly CommandAllowlistProvider _allowlist;
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly IExecutionSandbox _sandbox;
    private readonly IPermissionCheck _permissionCheck;
    private readonly ContainerUserPolicy _containerUserPolicy;

    public MissionQuarantine(CommandAllowlistProvider allowlist, AssistantDataPaths paths, AuditLedger audit, IExecutionSandbox sandbox, IPermissionCheck permissionCheck, ContainerUserPolicy? containerUserPolicy = null)
    {
        _permissionCheck = permissionCheck;
        _allowlist = allowlist;
        _paths = paths;
        _audit = audit;
        _sandbox = sandbox;
        _containerUserPolicy = containerUserPolicy ?? new ContainerUserPolicy(ContainerUserPolicy.FallbackUser, RequiresHostChown: false);
    }

    /// <summary>Repository di quarantena bare PER REPOSITORY (mai per missione — piu' missioni sullo stesso repository condividono lo stesso repository di quarantena, un ref <c>rz/&lt;id&gt;</c> ciascuna).</summary>
    private string QuarantinePath(string repositoryId) => Path.Combine(_paths.RootDirectory, "quarantine", repositoryId + ".git");

    private string BundleDirectory(string missionId) => Path.Combine(_paths.MissionsDirectory, missionId, "bundle");

    public async Task<QuarantineDeliveryResult> DeliverAsync(string repositoryId, string missionId, string branch, string worktreePath, string? baseSha, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(baseSha))
        {
            return Fail("nessuno SHA base registrato per questa missione: impossibile calcolare il diff di quarantena (requisito 4)");
        }

        if (!_allowlist.TryGetRepository(repositoryId, out var repo) || string.IsNullOrWhiteSpace(repo.ContainerImage))
        {
            return Fail("nessuna 'containerImage' dichiarata per questo repository: impossibile creare il bundle nel sandbox (requisito 2/3)");
        }

        if (!PathScope.TryResolveRealPath(Path.GetFullPath(worktreePath), out var cloneRealRoot) || !Directory.Exists(cloneRealRoot))
        {
            return Fail("clone isolato della missione inesistente o irraggiungibile: nessun bundle da creare");
        }

        // 1) Sandbox: 'git bundle create <output>/<missionId>.bundle <branch>' — SOLO
        // nella cartella di output montata separatamente (mai dentro '.git' del clone,
        // vedi SandboxExecutionRequest.OutputDirectory). 'missionId' e' gia' validato
        // sicuro come nome di file/branch da IWorktreeManager.CreateAsync alla nascita
        // del clone (IsSafeMissionId): riusato qui cosi' com'e', mai ricostruito da
        // input non fidato.
        var bundleDir = BundleDirectory(missionId);
        Directory.CreateDirectory(bundleDir);
        var bundleFileName = missionId + ".bundle";
        var bundleHostPath = Path.Combine(bundleDir, bundleFileName);
        if (File.Exists(bundleHostPath))
        {
            // Consegna precedente per la stessa missione (es. dopo un 'reject' e un
            // nuovo giro): il file va ricreato da zero, mai lasciato un bundle vecchio
            // se 'git bundle create' fallisse a meta' sovrascrivendolo parzialmente.
            TryDeleteBestEffort(bundleHostPath);
        }

        // T-061h requisito 1: 'bundleDir' e' appena stato creato dall'host (root,
        // tipico di un demone di sistema/CI) e monta in lettura/scrittura nel
        // contenitore (OutputDirectory sotto) — se il contenitore gira con l'uid di
        // ripiego 1000:1000, quell'utente non puo' ancora scriverci ('git bundle
        // create' fallirebbe con "Permission denied" sul file di output): 'chown -R'
        // PRIMA di passare al sandbox.
        var chownOk = await HostMissionFolderOwner.EnsureWritableByContainerAsync(bundleDir, _containerUserPolicy, ct).ConfigureAwait(false);
        if (!chownOk)
        {
            return Fail($"impossibile preparare i permessi della cartella di output per l'utente del contenitore ({_containerUserPolicy.ContainerUser}): 'chown -R' fallito");
        }

        var bundleRequest = new SandboxExecutionRequest
        {
            Image = repo.ContainerImage!,
            WorkingDirectory = cloneRealRoot,
            Program = "git",
            Arguments = GitHardening.HardenArgs(_paths.RootDirectory, ["bundle", "create", $"{DockerArgsBuilder.ContainerOutputDir}/{bundleFileName}", branch]),
            Timeout = GitTimeout,
            AllowNetwork = false,
            Environment = GitHardening.ExtraEnvironment(_paths.RootDirectory),
            // T-061f (ADR-114): clone isolato, '.git' e' una cartella completa — vedi
            // il commento su SandboxExecutionRequest.ProtectGitDirectoryReadOnly.
            ProtectGitDirectoryReadOnly = false,
            OutputDirectory = bundleDir,
        };

        var sandboxResult = await _sandbox.RunAsync(bundleRequest, ct).ConfigureAwait(false);
        var bundleResult = new SafeProcessResult(sandboxResult.Started, sandboxResult.ExitCode, sandboxResult.Stdout, sandboxResult.Stderr, sandboxResult.Duration, sandboxResult.Error);
        var bundleOk = bundleResult.Started && bundleResult.ExitCode == 0;
        WriteEvidence(repositoryId, missionId, "quarantine.bundle_create", bundleOk, bundleResult, new { branch, bundleHostPath });
        if (!bundleOk)
        {
            return Fail($"'git bundle create' nel sandbox fallito (exit={bundleResult.ExitCode}): {bundleResult.Stderr}{bundleResult.Error}");
        }

        if (!File.Exists(bundleHostPath))
        {
            return Fail("'git bundle create' e' terminato con successo ma il bundle non e' comparso nella cartella di output montata: nessun import, nessuna consegna");
        }

        // 2) Host: repository di quarantena bare PER REPOSITORY — creato una sola volta
        // (git init --bare), poi SOLO 'bundle verify'/'fetch'/'diff' con --git-dir
        // esplicito, mai una copia di lavoro (vedi GitHardening.WithExplicitBareGitDir).
        var quarantinePath = QuarantinePath(repositoryId);
        var ensureResult = await EnsureBareQuarantineAsync(quarantinePath, ct).ConfigureAwait(false);
        if (!ensureResult.Ok)
        {
            return Fail(ensureResult.Error!);
        }

        var verifyResult = await RunHardenedBareGitAsync(quarantinePath, ["bundle", "verify", bundleHostPath], _paths.RootDirectory, ct).ConfigureAwait(false);
        var verifyOk = verifyResult.Started && verifyResult.ExitCode == 0;
        WriteEvidence(repositoryId, missionId, "quarantine.bundle_verify", verifyOk, verifyResult, new { bundleHostPath, quarantinePath });
        if (!verifyOk)
        {
            // Requisito 3, ultima frase: "un bundle non valido -> missione failed con motivo".
            return Fail($"bundle non valido: 'git bundle verify' fallito (exit={verifyResult.ExitCode}): {verifyResult.Stderr}{verifyResult.Error}");
        }

        // PERMREAL1F (spec permessi-reali 4.2 row git_commit, c): the clone is untrusted ground, a commit can be made there by any script, so the check sits at
        // this trusted exit: DeliverAsync asks the permission itself (no flag from the caller), after the bundle is verified and before anything is fetched. With
        // git_commit denied only a bundle that holds exactly the mission branch still at BaseSha leaves (nothing new); every other shape is refused.
        var gitCommit = GitCommitGate.CheckSelfInitiative(_permissionCheck, "git_commit.deliver", missionId);
        if (!gitCommit.Allowed)
        {
            var headsResult = await RunHardenedBareGitAsync(quarantinePath, ["bundle", "list-heads", bundleHostPath], _paths.RootDirectory, ct).ConfigureAwait(false);
            if (!(headsResult.Started && headsResult.ExitCode == 0 && BundleHeadsAreOnlyTheBase(headsResult.Stdout, branch, baseSha)))
            {
                _audit.Write(
                    actor: $"assistant:quarantine:{missionId}",
                    action: "quarantine.git_commit_refused",
                    outcome: "deny",
                    reason: GitCommitGate.DeniedCode,
                    capability: GitCommitGate.Capability,
                    autonomyMode: "mission",
                    nodeId: $"repo:{repositoryId}",
                    detail: JsonSerializer.Serialize(new { headsStarted = headsResult.Started, headsExitCode = headsResult.ExitCode })); // spec 8: no path in a refusal record
                return Fail(GitCommitGate.DeniedText(gitCommit));
            }
        }

        var refspec = $"{branch}:{branch}";
        var fetchArgs = new List<string> { "-c", "protocol.file.allow=always", "fetch", bundleHostPath, refspec };
        var fetchResult = await RunHardenedBareGitAsync(quarantinePath, fetchArgs, _paths.RootDirectory, ct).ConfigureAwait(false);
        var fetchOk = fetchResult.Started && fetchResult.ExitCode == 0;
        WriteEvidence(repositoryId, missionId, "quarantine.import", fetchOk, fetchResult, new { bundleHostPath, quarantinePath, refspec });
        if (!fetchOk)
        {
            return Fail($"'git fetch' del bundle nel repository di quarantena fallito (exit={fetchResult.ExitCode}): {fetchResult.Stderr}{fetchResult.Error}");
        }

        // 3) Requisito 4: diff per il revisore/GET /missions/{id} SOLO dal repository
        // di quarantena, mai una copia di lavoro. '--no-ext-diff'/'--no-textconv'
        // aggiunti automaticamente da GitHardening.HardenArgs per il sottocomando
        // 'diff' (stesso meccanismo di GitWorktreeManager.ComputeDiffAsync).
        var diffResult = await RunHardenedBareGitAsync(quarantinePath, ["diff", $"{baseSha}..{branch}"], _paths.RootDirectory, ct).ConfigureAwait(false);
        var diffOk = diffResult.Started && diffResult.ExitCode == 0;
        var diffText = diffOk
            ? diffResult.Stdout
            : $"(diff dalla quarantena non disponibile: 'git diff' fallito, exit={diffResult.ExitCode}: {diffResult.Stderr}{diffResult.Error})";
        WriteEvidence(repositoryId, missionId, "quarantine.diff", diffOk, diffResult, new { quarantinePath, baseSha, branch });

        // Requisito 8: comando documentato per il PROPRIETARIO — MAI eseguito
        // automaticamente da questa classe o da chiunque altro nell'Assistant, solo
        // restituito perche' il proprietario lo lanci lui stesso, nel SUO repository.
        var importCommand = $"git fetch \"{quarantinePath}\" {refspec}";

        _audit.Write(
            actor: $"assistant:quarantine:{missionId}",
            action: "quarantine.deliver",
            outcome: "allow",
            reason: "",
            capability: "execute_commands",
            autonomyMode: "mission",
            nodeId: $"repo:{repositoryId}",
            detail: JsonSerializer.Serialize(new { quarantinePath, bundleHostPath, refspec, importCommand }));

        return new QuarantineDeliveryResult { Ok = true, QuarantinePath = quarantinePath, ImportCommand = importCommand, Diff = diffText };
    }

    /// <summary>Crea il repository di quarantena bare PER REPOSITORY se non esiste ancora (<c>git init --bare &lt;percorso&gt;</c>, host, GitHardening) — idempotente: se il marcatore bare (<c>HEAD</c> + <c>objects/</c>) e' gia' presente non lo tocca di nuovo.</summary>
    private async Task<(bool Ok, string? Error)> EnsureBareQuarantineAsync(string quarantinePath, CancellationToken ct)
    {
        if (BareRepoMarkerExists(quarantinePath))
        {
            return (true, null);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(quarantinePath)!);
        var initArgs = GitHardening.HardenArgs(_paths.RootDirectory, ["init", "--bare", quarantinePath]);
        var initResult = await SafeProcessRunner.RunAsync("git", initArgs, _paths.RootDirectory, GitTimeout, ct, GitHardening.ExtraEnvironment(_paths.RootDirectory)).ConfigureAwait(false);
        var initOk = initResult.Started && initResult.ExitCode == 0 && BareRepoMarkerExists(quarantinePath);
        WriteEvidence("(quarantine-init)", "startup", "quarantine.init_bare", initOk, initResult, new { quarantinePath });
        return initOk
            ? (true, null)
            : (false, $"'git init --bare' del repository di quarantena fallito (exit={initResult.ExitCode}): {initResult.Stderr}{initResult.Error}");
    }

    private static bool BareRepoMarkerExists(string path) =>
        Directory.Exists(path) && File.Exists(Path.Combine(path, "HEAD")) && Directory.Exists(Path.Combine(path, "objects"));

    /// <summary>Ogni comando git dell'host su un repository di quarantena bare: <c>--git-dir</c> esplicito (mai <c>--work-tree</c> — un repository bare non ne ha, il contratto vieta una copia di lavoro), sempre GitHardening. Cartella di lavoro del PROCESSO (mai letta/scritta da git stesso, dato <c>--git-dir</c> esplicito su un repository bare): la cartella dati dell'Assistant, mai <c>%TEMP%</c> (T-061 REVIEW2 N6 — condivisa fra utenti su Linux).</summary>
    private Task<SafeProcessResult> RunHardenedBareGitAsync(string quarantinePath, IReadOnlyList<string> args, string processWorkingDirectory, CancellationToken ct) =>
        SafeProcessRunner.RunAsync("git", GitHardening.WithExplicitBareGitDir(quarantinePath, GitHardening.HardenArgs(_paths.RootDirectory, args)), processWorkingDirectory, GitTimeout, ct, GitHardening.ExtraEnvironment(_paths.RootDirectory));

    private static bool TryDeleteBestEffort(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void WriteEvidence(string repositoryId, string missionId, string action, bool success, SafeProcessResult result, object detail)
    {
        _audit.Write(
            actor: $"assistant:quarantine:{missionId}",
            action: action,
            outcome: success ? "allow" : "deny",
            reason: success ? "" : (result.Error ?? $"exit code {result.ExitCode}"),
            capability: "execute_commands",
            autonomyMode: "mission",
            nodeId: $"repo:{repositoryId}",
            detail: JsonSerializer.Serialize(new { detail, exitCode = result.ExitCode, durationMs = result.Duration.TotalMilliseconds }));
    }

    /// <summary>
    /// PERMREAL1F: true only when <paramref name="listHeadsOutput"/> (<c>git bundle list-heads</c> of the verified bundle) is exactly ONE line,
    /// <c>&lt;baseSha&gt; refs/heads/&lt;branch&gt;</c>: one ref, the mission branch (a tag, HEAD or a second ref refuse), at the full base id (a new commit has
    /// another id). Anything else (no ref, extra fields, control characters, a short id) is false: fail closed.
    /// </summary>
    internal static bool BundleHeadsAreOnlyTheBase(string listHeadsOutput, string branch, string baseSha)
    {
        if (string.IsNullOrEmpty(listHeadsOutput) || string.IsNullOrEmpty(branch) || !IsFullLowerHex(baseSha))
        {
            return false;
        }

        var lines = listHeadsOutput.TrimEnd('\r', '\n').Split('\n');
        return lines.Length == 1 && string.Equals(lines[0].TrimEnd('\r'), $"{baseSha} refs/heads/{branch}", StringComparison.Ordinal);
    }

    private static bool IsFullLowerHex(string value) =>
        (value.Length == 40 || value.Length == 64) && value.All(static c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    private static QuarantineDeliveryResult Fail(string reason) => new() { Ok = false, Error = reason };
}
