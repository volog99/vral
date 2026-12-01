using System.Text.Json;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Worktree;

/// <summary>
/// Implementazione di <see cref="IWorktreeManager"/> su un CLONE ISOLATO (T-061f,
/// ADR-114), sostituisce <see cref="GitWorktreeManager"/> (git worktree del
/// repository del proprietario) nel punto di composizione DI (E-25: sostituzione
/// graduale, <see cref="GitWorktreeManager"/> resta nel codice finche' T-061f non e'
/// verificato). Correzione strutturale: tre revisioni di sicurezza su T-061
/// (B1/B2 -&gt; N1 -&gt; R1) hanno chiuso una via e trovato una equivalente perche' la
/// causa comune era che L'HOST eseguiva git dentro una cartella che il codice non
/// fidato della missione poteva scrivere (file <c>.git</c> del worktree, sottomoduli
/// annidati, <c>.gitattributes</c>). Qui l'host non esegue PIU' git dentro la cartella
/// della missione dopo la creazione: la missione lavora in un CLONE a se stante
/// (<c>git clone --no-hardlinks --no-local</c> del repository sorgente, MAI un
/// <c>git worktree</c> che condivide <c>.git/worktrees/</c> con la copia del
/// proprietario — nessun collegamento scrivibile verso il repository del
/// proprietario esiste). Ogni git SUCCESSIVO alla creazione (status/diff/add/commit/
/// log/show) gira nel contenitore Docker (T-061f requisito 2, <see
/// cref="Broker.IExecutionSandbox"/>), mai piu' sull'host: l'unica uscita verso il
/// repository del proprietario e' un <c>git bundle</c> verificato importato in un
/// repository di quarantena (T-061f requisito 3), mai questo clone direttamente.
/// </summary>
public sealed partial class IsolatedCloneManager : IWorktreeManager
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(60);

    private readonly CommandAllowlistProvider _allowlist;
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly IExecutionSandbox _sandbox;
    private readonly IPermissionCheck _permissionCheck;
    private readonly ContainerUserPolicy _containerUserPolicy;

    public IsolatedCloneManager(CommandAllowlistProvider allowlist, AssistantDataPaths paths, AuditLedger audit, IExecutionSandbox sandbox, IPermissionCheck permissionCheck, ContainerUserPolicy? containerUserPolicy = null)
    {
        _permissionCheck = permissionCheck;
        _allowlist = allowlist;
        _paths = paths;
        _audit = audit;
        _sandbox = sandbox;
        _containerUserPolicy = containerUserPolicy ?? new ContainerUserPolicy(ContainerUserPolicy.FallbackUser, RequiresHostChown: false);
    }

    /// <summary>Radice di tutti i cloni isolati gestiti da questo manager (T-061f requisito 1): <c>&lt;radice missioni&gt;/&lt;missionId&gt;/repo</c> (radice: <see cref="AssistantDataPaths.MissionsDirectory"/>).</summary>
    private string CloneRoot(string missionId) => Path.Combine(_paths.MissionsDirectory, missionId, "repo");

    public async Task<WorktreeCreateResult> CreateAsync(string repositoryId, string missionId, string baseRef, CancellationToken ct)
    {
        if (!_allowlist.TryGetRepository(repositoryId, out var repo) || string.IsNullOrWhiteSpace(repo.SourcePath))
        {
            return Fail("repository non in elenco consentito o senza sourcePath configurato: " + repositoryId);
        }

        // PERMREAL1C: repo_read is asked after the allowlist lookup and BEFORE any file system or git activity (nothing below runs when off).
        var readVerdict = RepoReadGate.CheckSelfInitiative(_permissionCheck, "repo.clone", missionId);
        if (!readVerdict.Allowed)
        {
            return Fail("lettura del repository non consentita: il permesso e' spento, nessun clone creato (" + readVerdict.Reason + ")");
        }

        if (!Directory.Exists(repo.SourcePath) || !GitRepoRootMarkerExists(repo.SourcePath))
        {
            return Fail("sourcePath non e' un repository git valido: " + repo.SourcePath);
        }

        if (!PathScope.TryResolveRealPath(Path.GetFullPath(repo.SourcePath), out var sourceRealPath))
        {
            return Fail("impossibile risolvere il percorso reale del repository sorgente");
        }

        if (!IsSafeMissionId(missionId))
        {
            return Fail("id missione non valido per un nome di branch/cartella: " + missionId);
        }

        if (!IsSafeRef(baseRef))
        {
            return Fail("riferimento (baseRef) non valido o potenzialmente pericoloso: " + baseRef);
        }

        var branch = "rz/" + missionId;
        var clonePath = CloneRoot(missionId);
        if (Directory.Exists(clonePath))
        {
            return Fail("clone gia' esistente per questa missione: " + clonePath);
        }

        // T-061f requisito 1: SHA base risolto QUI, nel repository sorgente (fidato,
        // copia di lavoro del proprietario), PRIMA del clone — stesso motivo di T-061
        // IMPORTANTE I1 (baseRef puo' essere un riferimento simbolico che avanza nel
        // sorgente durante la missione): il diff per il revisore resta ancorato al
        // commit REALE da cui si e' partiti. Nessun altro git host dentro la cartella
        // del clone oltre a 'clone' e 'checkout -b' sotto (contratto Req.1).
        var baseShaResult = await RunHardenedGitAsync(["rev-parse", baseRef], sourceRealPath, ct).ConfigureAwait(false);
        if (!baseShaResult.Started || baseShaResult.ExitCode != 0)
        {
            return Fail($"impossibile risolvere baseRef a uno SHA: {baseRef} ({baseShaResult.Error ?? baseShaResult.Stderr})");
        }

        var baseSha = baseShaResult.Stdout.Trim();

        Directory.CreateDirectory(Path.GetDirectoryName(clonePath)!);

        // 'git clone --no-hardlinks --no-local --branch <base> <source> <dest>'
        // (T-061f requisito 1, contratto del Director): --no-local forza il protocollo
        // di trasporto locale "copia" invece dell'ottimizzazione hardlink/condivisione
        // oggetti di --local (di default quando sorgente e destinazione sono sullo
        // stesso filesystem) — --no-hardlinks e' ridondante con --no-local ma esplicito
        // per chiarezza: il clone NON deve condividere alcun inode/oggetto scrivibile
        // col repository del proprietario. Eseguito dall'host con GitHardening: il
        // sorgente e' la copia del proprietario (fidata), il clone e' nuovo — nessun
        // contenuto non fidato ancora presente in questo passo.
        // 'protocol.file.allow=always' e' un'eccezione MIRATA a 'protocol.allow=never'
        // di GitHardening (altrimenti anche un percorso locale sarebbe rifiutato,
        // "transport 'file' not allowed"): vale SOLO per il trasporto 'file' —
        // ssh/http/git restano negati. Il remote 'origin' che 'clone' registra punta
        // al sorgente, ma fetch/pull/push/remote/clone restano vietati a ogni missione
        // (ForbiddenGitSubcommands, invariato) e ogni git successivo gira comunque nel
        // sandbox senza rete (requisito 2): nessuna via per usare quel remote.
        var cloneResult = await RunHardenedGitAsync(["-c", "protocol.file.allow=always", "clone", "--no-hardlinks", "--no-local", "--branch", baseRef, sourceRealPath, clonePath], _paths.RootDirectory, ct).ConfigureAwait(false);
        var cloneSuccess = cloneResult.Started && cloneResult.ExitCode == 0;
        WriteEvidence(repositoryId, missionId, "clone.create", cloneSuccess, cloneResult, new { branch, clonePath, baseRef });

        if (!cloneSuccess)
        {
            return Fail($"git clone fallito (exit={cloneResult.ExitCode}): {cloneResult.Stderr}{cloneResult.Error}");
        }

        if (!PathScope.TryResolveRealPath(clonePath, out var cloneRealPath))
        {
            return Fail("clone creato ma il percorso reale non e' risolvibile");
        }

        // T-061g requisito 2: impronta BASE dei manifest calcolata QUI, SUBITO dopo il
        // clone e PRIMA di qualunque comando della missione (persino prima di
        // 'checkout -b' sotto, che non e' un comando della missione ma resta
        // amministrativo) — sola lettura di file sul clone appena creato (mai git),
        // stesso identico meccanismo con cui CommandBroker ricalcola "current" prima
        // di un comando 'network: "install"' (vedi ManifestFingerprint). Prima di
        // questa correzione MissionRecord.ManifestFingerprintJson restava sempre nullo
        // (nessun punto di produzione lo calcolava alla creazione): CommandBroker
        // negava OGNI install per mancanza di baseline (fail-closed corretto, ma
        // un'installazione legittima non poteva mai partire).
        var manifestFingerprintJson = ManifestFingerprint.ToJson(ManifestFingerprint.Compute(cloneRealPath));

        // 'git -C <dest> checkout -b rz/<id>' — ULTIMO git dell'host dentro questa
        // cartella (contratto Req.1): da qui in avanti ogni git della missione su
        // questo clone gira nel sandbox (T-061f requisito 2).
        var checkoutResult = await RunHardenedGitAsync(["checkout", "-b", branch], cloneRealPath, ct).ConfigureAwait(false);
        var checkoutSuccess = checkoutResult.Started && checkoutResult.ExitCode == 0;
        WriteEvidence(repositoryId, missionId, "clone.checkout_branch", checkoutSuccess, checkoutResult, new { branch, clonePath });

        if (!checkoutSuccess)
        {
            TryDeleteBestEffort(cloneRealPath);
            return Fail($"'git checkout -b {branch}' fallito (exit={checkoutResult.ExitCode}): {checkoutResult.Stderr}{checkoutResult.Error}");
        }

        // T-061 REVIEW4 M1-rev4 (MINORE, PROVATO): 'git clone' scrive il percorso
        // ASSOLUTO SULL'HOST del repository sorgente del proprietario in
        // '<clone>/.git/config' (remote 'origin') — il codice non fidato della
        // missione (build/test in sandbox, il clone e' montato) lo leggerebbe e
        // apprenderebbe la struttura del filesystem dell'host (fetch/clone/remote
        // restano comunque vietati al Broker e il sandbox e' senza rete: solo
        // disclosure di percorso, mai sfruttabile). Rimosso QUI, sull'host, SUBITO
        // dopo 'checkout -b' e PRIMA che esista qualunque codice non fidato nel
        // clone (nessuna finestra in cui il remote e' leggibile da un contenitore di
        // missione) — 'remote' resta comunque vietato al Broker per ogni git di
        // missione (ForbiddenGitSubcommands), questo e' amministrativo come 'clone'/
        // 'checkout -b' sopra, mai un comando della missione. Migliore sforzo (mai
        // un motivo per far fallire l'intera creazione del clone: l'unico effetto di
        // un fallimento qui e' che il percorso host resta leggibile nel config, non
        // una falla di confinamento).
        var removeOriginResult = await RunHardenedGitAsync(["remote", "remove", "origin"], cloneRealPath, ct).ConfigureAwait(false);
        WriteEvidence(repositoryId, missionId, "clone.remove_origin", removeOriginResult.Started && removeOriginResult.ExitCode == 0, removeOriginResult, new { clonePath });

        // T-061h requisito 1: il clone e' appena stato creato dall'host (root, tipico
        // di un demone di sistema/CI) — se il contenitore gira con l'uid di ripiego
        // 1000:1000 (ContainerUserPolicy.RequiresHostChown), quell'utente non puo'
        // ancora scriverci (index/objects/refs di 'add'/'commit' nel sandbox, vedi
        // RunInSandboxAsync sotto): 'chown -R' PRIMA che qualunque comando della
        // missione monti questa cartella. Fallito = niente missione silenziosamente
        // bloccata su "Permission denied" nel primo comando in sandbox: fail-closed
        // qui, con un motivo esplicito.
        var chownOk = await HostMissionFolderOwner.EnsureWritableByContainerAsync(cloneRealPath, _containerUserPolicy, ct).ConfigureAwait(false);
        if (!chownOk)
        {
            TryDeleteBestEffort(cloneRealPath);
            return Fail($"impossibile preparare i permessi del clone per l'utente del contenitore ({_containerUserPolicy.ContainerUser}): 'chown -R' fallito");
        }

        // Collaudo reale del 28/09: con Docker Desktop su Windows la cartella del clone
        // puo' risultare VUOTA dentro il contenitore (file creati sotto %LOCALAPPDATA%
        // non visibili) — ogni git della missione falliva poi con "not a git
        // repository" e la consegna con "Need a repository to create a bundle", senza
        // spiegare il perche'. Verifica QUI, prima di qualunque comando della missione,
        // che il sandbox reale veda il clone: fail-closed con un motivo esplicito.
        if (_sandbox is DockerSandbox && !string.IsNullOrWhiteSpace(repo.ContainerImage))
        {
            var probe = await _sandbox.RunAsync(new SandboxExecutionRequest
            {
                Image = repo.ContainerImage!,
                WorkingDirectory = cloneRealPath,
                Program = "git",
                Arguments = GitHardening.HardenArgs(_paths.RootDirectory, ["rev-parse", "--verify", "HEAD"]),
                Timeout = GitTimeout,
                AllowNetwork = false,
                Environment = GitHardening.ExtraEnvironment(_paths.RootDirectory),
                ProtectGitDirectoryReadOnly = false,
            }, ct).ConfigureAwait(false);
            var probeOk = probe.Started && probe.ExitCode == 0;
            WriteEvidence(repositoryId, missionId, "clone.sandbox_visibility", probeOk,
                new SafeProcessResult(probe.Started, probe.ExitCode, probe.Stdout, probe.Stderr, probe.Duration, probe.Error), new { clonePath });
            if (!probeOk)
            {
                TryDeleteBestEffort(cloneRealPath);
                return Fail("il contenitore Docker non vede il clone della missione in " + _paths.MissionsDirectory
                    + " (cartella montata vuota o illeggibile): imposta RYZHUK_ASSISTANT_MISSIONS_DIR su una cartella condivisa con Docker"
                    + $" (exit={probe.ExitCode}: {probe.Stderr}{probe.Error})");
            }
        }

        // T-061f (ADR-114): a differenza del worktree (T-061 B1/B2), qui non esiste un
        // file '.git' di redirezione verso il repository del proprietario da fissare/
        // verificare — il clone E' un repository a se stante, il suo '.git' e' una
        // cartella completa che non punta a nulla fuori da se stessa. Nessuna
        // registrazione in CommandAllowlistProvider.RegisterActiveWorktree (quel
        // meccanismo presume un file '.git' di worktree, non una cartella): il Broker
        // instrada OGNI git di missione al sandbox (matchedEntry.Sandbox=="container").
        //
        // T-061h: registrato PERO' come "trusted" per il gate R4 (vedi
        // CommandAllowlistProvider.RegisterTrustedClone/IsTrustedForSandbox) — senza
        // questo, CommandBroker.ExecuteInSandboxAsync negava OGNI comando sandbox
        // (git incluso) su questo clone, mai registrato altrove: ogni missione
        // finiva "failed" al primo comando, comando o non comando in elenco.
        _allowlist.RegisterTrustedClone(cloneRealPath);

        var handle = new WorktreeHandle
        {
            RepositoryId = repositoryId,
            MissionId = missionId,
            Branch = branch,
            WorktreePath = cloneRealPath,
            SourceRepoPath = sourceRealPath,
            BaseSha = baseSha,
            GitDir = null,
            ManifestFingerprintJson = manifestFingerprintJson,
        };

        return new WorktreeCreateResult { Ok = true, Handle = handle };
    }

    /// <summary>
    /// TASK-003c (spec §4.9/§4.10): clones the allowed repository's <c>main</c> into
    /// <c>&lt;cloneRoot&gt;/repo</c> and pins it at EXACTLY <paramref name="approvedBaseSha"/> (the
    /// commit the owner approved) on a new branch <c>ct/&lt;taskId&gt;</c>, for a later Claude Code
    /// run. Same hardened host git as <see cref="CreateAsync"/>, but: no origin remote is left, the
    /// only ref left is <c>ct/&lt;taskId&gt;</c> (no <c>main</c>, remote-tracking refs or tags), the
    /// reflogs are purged (they record the absolute source path), the objects only reachable through
    /// the dropped refs are repacked/pruned away, the
    /// clone is NOT registered as a trusted clone (nothing runs in the sandbox here) and it never
    /// lives under <see cref="AssistantDataPaths.MissionsDirectory"/> (where
    /// <see cref="ReconcileOrphansAsync"/> would delete it). On any failure or cancellation the
    /// clone directory is removed when this call created it (a <paramref name="cloneRoot"/> created by this
    /// call goes with it; a pre-existing one and its other contents are kept; a link swapped in at the
    /// destination is removed as a link, its target is never entered). Error codes: <c>repository_not_allowed</c>,
    /// <c>clone_failed</c> (invalid input, destination already present, git failure),
    /// <c>base_mismatch</c> (the SHA is a real commit but not in <c>main</c>'s history, e.g. only on a
    /// side branch, or HEAD does not end up on it). An unknown or non-commit object is <c>clone_failed</c>.
    /// The task id is validated against the git ref-name rules before any clone activity.
    /// <paramref name="adoptedBranch"/> (TASK-017) is null for the ordinary case: the commit must be in <c>main</c>'s history. A coding
    /// task's adopted branch <c>rz/ct-&lt;12 hex&gt;</c> (any other name is <c>clone_failed</c>) makes the commit have to be in THAT
    /// branch's history instead, which is how an experiment pins the candidate commit that is not in <c>main</c>.
    /// Cancellation throws <see cref="OperationCanceledException"/> after the cleanup.
    /// </summary>
    public async Task<CloneAtCommitResult> CreateAtCommitAsync(string repositoryId, string cloneRoot, string taskId, string approvedBaseSha, CancellationToken ct, string? adoptedBranch = null)
    {
        ct.ThrowIfCancellationRequested();

        if (!_allowlist.TryGetRepository(repositoryId, out var repo) || string.IsNullOrWhiteSpace(repo.SourcePath))
        {
            return CloneAtCommitFail(CloneAtCommitErrors.RepositoryNotAllowed);
        }

        // PERMREAL1C: repo_read, after the allowlist lookup and before input validation touches anything (no directory, no process when off).
        if (!RepoReadGate.CheckSelfInitiative(_permissionCheck, "repo.clone", taskId).Allowed)
        {
            return CloneAtCommitFail(CloneAtCommitErrors.PermissionDenied);
        }

        // Input validation happens before ANY filesystem or git activity: the SHA reaches
        // git as an argument and the task id becomes a branch name.
        if (!IsFullHexSha(approvedBaseSha) || !IsSafeTaskId(taskId) || (adoptedBranch is not null && !AdoptedBranchPattern().IsMatch(adoptedBranch)))
        {
            return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
        }

        var sha = approvedBaseSha.ToLowerInvariant();
        var historyRef = adoptedBranch is null ? "refs/remotes/origin/main" : "refs/remotes/origin/" + adoptedBranch;

        if (string.IsNullOrWhiteSpace(cloneRoot) || !Path.IsPathFullyQualified(cloneRoot) || PathScope.IsDangerousRawPath(cloneRoot))
        {
            return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
        }

        string fullCloneRoot;
        string missionsRoot;
        try
        {
            fullCloneRoot = Path.GetFullPath(cloneRoot);
            missionsRoot = Path.GetFullPath(_paths.MissionsDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
        }

        if (!Directory.Exists(repo.SourcePath) || !GitRepoRootMarkerExists(repo.SourcePath)
            || !PathScope.TryResolveRealPath(Path.GetFullPath(repo.SourcePath), out var sourceRealPath)
            || !PathScope.TryResolveRealPath(fullCloneRoot, out var realCloneRoot)
            || !PathScope.TryResolveRealPath(missionsRoot, out var realMissionsRoot))
        {
            return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
        }

        // Real paths on both sides: a link must not smuggle the clone under the missions
        // directory (orphan reconciliation would delete it) or into the owner's source repo.
        if (IsSameOrUnder(realMissionsRoot, realCloneRoot) || IsSameOrUnder(sourceRealPath, realCloneRoot))
        {
            return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
        }

        var clonePath = Path.Combine(realCloneRoot, "repo");
        var branch = "ct/" + taskId;
        if (Path.Exists(clonePath) || new DirectoryInfo(clonePath).LinkTarget is not null)
        {
            // Never touch (let alone delete) something this call did not create.
            return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
        }

        var createdRoot = !Directory.Exists(realCloneRoot);
        try
        {
            Directory.CreateDirectory(realCloneRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
        }

        var createdClone = false;
        var succeeded = false;
        try
        {
            // The destination is created here (not left to git) so this call can prove it owns it: an
            // entry that appeared since the check above (e.g. a junction planted in the meantime) is
            // never cloned into nor deleted. A directory that is not new and empty is not ours.
            if (Path.Exists(clonePath) || new DirectoryInfo(clonePath).LinkTarget is not null)
            {
                return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
            }

            try
            {
                Directory.CreateDirectory(clonePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
            }

            createdClone = true;

            // Immediately before 'git clone': still a plain, empty directory (not swapped for a link
            // to a place outside the clone root, which git would then populate).
            if (!IsEmptyPlainDirectory(clonePath))
            {
                // A link is removed (the link only) by the cleanup; a populated plain directory is not ours.
                createdClone = IsLinkOrReparsePoint(clonePath);
                return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
            }

            // Same transport exception as CreateAsync (only the local 'file' protocol is
            // re-enabled). All branches are fetched on purpose: a SHA that exists only on another
            // branch must be recognised as "not on main" (base_mismatch), not as unknown.
            var clone = await RunCloneAtCommitStepAsync(repositoryId, taskId, "clone.create_at_commit",
                ["-c", "protocol.file.allow=always", "clone", "--no-hardlinks", "--no-local", "--branch", "main", "--", sourceRealPath, clonePath],
                realCloneRoot, new { clonePath, branch, sha }, ct, noOptionalLocks: true).ConfigureAwait(false);
            if (!clone.Succeeded)
            {
                return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
            }

            // The approved commit must be part of main's history. Exit 1 = a valid commit that
            // is not an ancestor of main; anything else (e.g. 128 unknown object) is a failure.
            var ancestor = await RunCloneAtCommitStepAsync(repositoryId, taskId, "clone.at_commit.verify_on_main",
                ["merge-base", "--is-ancestor", sha, historyRef], clonePath, new { sha }, ct).ConfigureAwait(false);
            if (!ancestor.Succeeded)
            {
                return CloneAtCommitFail(ancestor.Result.Started && ancestor.Result.ExitCode == 1
                    ? CloneAtCommitErrors.BaseMismatch
                    : CloneAtCommitErrors.CloneFailed);
            }

            var detach = await RunCloneAtCommitStepAsync(repositoryId, taskId, "clone.at_commit.checkout_detached",
                ["checkout", "--detach", sha, "--"], clonePath, new { sha }, ct).ConfigureAwait(false);
            if (!detach.Succeeded)
            {
                return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
            }

            var head = await RunCloneAtCommitStepAsync(repositoryId, taskId, "clone.at_commit.verify_head",
                ["rev-parse", "HEAD"], clonePath, new { sha }, ct).ConfigureAwait(false);
            if (!head.Succeeded)
            {
                return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
            }

            if (!string.Equals(head.Result.Stdout.Trim(), sha, StringComparison.Ordinal))
            {
                return CloneAtCommitFail(CloneAtCommitErrors.BaseMismatch);
            }

            var branchStep = await RunCloneAtCommitStepAsync(repositoryId, taskId, "clone.at_commit.checkout_branch",
                ["checkout", "-b", branch], clonePath, new { branch }, ct).ConfigureAwait(false);
            if (!branchStep.Succeeded)
            {
                return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
            }

            // Unlike CreateAsync (best effort), removing origin is fail-closed here: the
            // run must never see the owner's host path or a usable remote.
            var removeOrigin = await RunCloneAtCommitStepAsync(repositoryId, taskId, "clone.at_commit.remove_origin",
                ["remote", "remove", "origin"], clonePath, new { clonePath }, ct).ConfigureAwait(false);
            if (!removeOrigin.Succeeded)
            {
                return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
            }

            // The run must see one branch only: drop the local 'main' the clone created, any
            // remote-tracking ref and the tags (all other refs would expose the source's other
            // history). Ref names come from git itself and always start with 'refs/'.
            var listRefs = await RunCloneAtCommitStepAsync(repositoryId, taskId, "clone.at_commit.list_refs",
                ["for-each-ref", "--format=%(refname)"], clonePath, new { clonePath }, ct).ConfigureAwait(false);
            if (!listRefs.Succeeded)
            {
                return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
            }

            var keptRef = "refs/heads/" + branch;
            foreach (var refName in listRefs.Result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (string.Equals(refName, keptRef, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!refName.StartsWith("refs/", StringComparison.Ordinal))
                {
                    return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
                }

                var deleteRef = await RunCloneAtCommitStepAsync(repositoryId, taskId, "clone.at_commit.delete_ref",
                    ["update-ref", "-d", refName], clonePath, new { refName }, ct).ConfigureAwait(false);
                if (!deleteRef.Succeeded)
                {
                    return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
                }
            }

            // 'git clone' records "clone: from <absolute host path of the source>" in the reflogs:
            // purge them so the run cannot learn the owner's filesystem layout (same concern as
            // the origin remote above).
            var expireReflogs = await RunCloneAtCommitStepAsync(repositoryId, taskId, "clone.at_commit.expire_reflogs",
                ["reflog", "expire", "--expire=now", "--all"], clonePath, new { clonePath }, ct).ConfigureAwait(false);
            if (!expireReflogs.Succeeded)
            {
                return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
            }

            // Dropping the refs leaves the other branches' and tags' objects behind as unreachable
            // objects: repack keeps only what the task branch reaches, prune removes the loose rest, so
            // the run cannot read history it was never meant to see (e.g. via 'git cat-file <sha>').
            var repack = await RunCloneAtCommitStepAsync(repositoryId, taskId, "clone.at_commit.repack",
                ["repack", "-a", "-d"], clonePath, new { clonePath }, ct).ConfigureAwait(false);
            if (!repack.Succeeded)
            {
                return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
            }

            var prune = await RunCloneAtCommitStepAsync(repositoryId, taskId, "clone.at_commit.prune",
                ["prune", "--expire=now"], clonePath, new { clonePath }, ct).ConfigureAwait(false);
            if (!prune.Succeeded)
            {
                return CloneAtCommitFail(CloneAtCommitErrors.CloneFailed);
            }

            succeeded = true;
            return new CloneAtCommitResult(true, null, clonePath, branch);
        }
        finally
        {
            if (!succeeded)
            {
                if (createdClone)
                {
                    DeleteCreatedCloneDirectory(clonePath);
                }

                if (createdRoot)
                {
                    TryDeleteEmptyDirectory(realCloneRoot);
                }
            }
        }
    }

    private async Task<(bool Succeeded, SafeProcessResult Result)> RunCloneAtCommitStepAsync(string repositoryId, string taskId, string action, IReadOnlyList<string> args, string workingDirectory, object detail, CancellationToken ct, bool noOptionalLocks = false)
    {
        var result = await RunHardenedGitAsync(args, workingDirectory, ct, noOptionalLocks).ConfigureAwait(false);
        var succeeded = result.Started && result.ExitCode == 0;
        WriteEvidence(repositoryId, taskId, action, succeeded, result, detail);

        // SafeProcessRunner reports a cancelled run as a (non-throwing) failed result: surface it
        // as a cancellation so the caller's cleanup runs and nothing proceeds.
        ct.ThrowIfCancellationRequested();
        return (succeeded, result);
    }

    private static CloneAtCommitResult CloneAtCommitFail(string errorCode) => new(false, errorCode, null, null);

    private static bool IsSameOrUnder(string root, string path)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var trimmedRoot = root.TrimEnd(Path.DirectorySeparatorChar);
        var trimmedPath = path.TrimEnd(Path.DirectorySeparatorChar);
        return trimmedPath.Equals(trimmedRoot, comparison)
            || trimmedPath.StartsWith(trimmedRoot + Path.DirectorySeparatorChar, comparison);
    }

    private static bool IsLinkOrReparsePoint(string path)
    {
        var info = new DirectoryInfo(path);
        return info.LinkTarget is not null || (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint));
    }

    private static bool IsEmptyPlainDirectory(string path)
    {
        try
        {
            return Directory.Exists(path)
                && !IsLinkOrReparsePoint(path)
                && !Directory.EnumerateFileSystemEntries(path).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Removes the clone directory this call created. If it was swapped for a link meanwhile, only the
    /// link itself is removed (non-recursive): the link target belongs to someone else and is never entered.
    /// </summary>
    private static void DeleteCreatedCloneDirectory(string path)
    {
        if (!IsLinkOrReparsePoint(path))
        {
            TryDeleteBestEffort(path);
            return;
        }

        try
        {
            Directory.Delete(path, recursive: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort, like the rest of the cleanup.
        }
    }

    private static void TryDeleteEmptyDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not empty (or already gone): leave it; only an empty directory this call created is removed.
        }
    }

    /// <summary>
    /// T-061f: nessun gitdir da ri-registrare (vedi commento su <see
    /// cref="CreateAsync"/>) — verifica solo che il clone esista ancora dove atteso.
    /// T-061h (bug scoperto verificando requisito 1: "missione running al riavvio
    /// riprende dal checkpoint" falliva SEMPRE dopo un riavvio): la registrazione
    /// "trusted" di <see cref="CommandAllowlistProvider.RegisterTrustedClone"/> vive
    /// SOLO in memoria (come <see cref="CommandAllowlistProvider.RegisterActiveWorktree"/>
    /// per il vecchio worktree) — sparisce a ogni riavvio del processo. Senza
    /// ri-registrarla QUI, ogni comando sandbox (git incluso) su un clone isolato
    /// gia' esistente veniva negato dal gate R4 dopo un riavvio, per il resto della
    /// vita della missione — <c>AssistantApiHost.Build</c> chiama questo metodo per
    /// OGNI missione non terminale all'avvio (vedi la correzione li' che non salta
    /// piu' le missioni con <c>GitDir</c> nullo, il caso NORMALE per un clone
    /// isolato).
    /// </summary>
    public bool Reattach(string repositoryId, string worktreeRealRoot, string sourceRepoPath, string gitDir)
    {
        if (!Directory.Exists(worktreeRealRoot) || !GitRepoRootMarkerExists(worktreeRealRoot))
        {
            return false;
        }

        if (PathScope.TryResolveRealPath(Path.GetFullPath(worktreeRealRoot), out var realRoot))
        {
            _allowlist.RegisterTrustedClone(realRoot);
        }

        return true;
    }

    private Task<SafeProcessResult> RunHardenedGitAsync(
        IReadOnlyList<string> args, string workingDirectory, CancellationToken ct, bool noOptionalLocks = false)
    {
        var environment = GitHardening.ExtraEnvironment(_paths.RootDirectory);
        if (noOptionalLocks)
        {
            // The command reads the owner's repository: git must not take optional locks (e.g. refresh the index) there.
            environment = new Dictionary<string, string>(environment, StringComparer.Ordinal) { ["GIT_OPTIONAL_LOCKS"] = "0" };
        }

        return SafeProcessRunner.RunAsync("git", GitHardening.HardenArgs(_paths.RootDirectory, args), workingDirectory, GitTimeout, ct, environment);
    }

    public async Task<(bool Ok, string Detail)> StageFilesAsync(WorktreeHandle handle, IReadOnlyList<string> relativeFilePaths, CancellationToken ct)
    {
        if (relativeFilePaths.Count == 0)
        {
            return (false, "elenco file vuoto: nessuno staging implicito");
        }

        var forbidden = new HashSet<string>(StringComparer.Ordinal) { ".", "-A", "--all", "*" };
        var resolved = new List<string>();
        foreach (var file in relativeFilePaths)
        {
            if (forbidden.Contains(file))
            {
                return (false, $"'git add {file}' non consentito: solo file espliciti toccati dagli strumenti della missione (mai 'git add .'/-A)");
            }

            if (!PathScope.IsWithin(handle.WorktreePath, handle.WorktreePath, file, out var resolvedPath))
            {
                return (false, $"percorso fuori dal worktree della missione: {file}");
            }

            // T-061 REVIEW3 R1 (stesso motivo di GitWorktreeManager): mai 'git add' su
            // una cartella (possibile repository annidato/gitlink) — solo file
            // espliciti.
            if (Directory.Exists(resolvedPath))
            {
                return (false, $"'git add {file}' rifiutato: e' una cartella, non un file esplicito (possibile repository annidato/gitlink — T-061 R1)");
            }

            resolved.Add(file);
        }

        var args = new List<string> { "add" };
        args.AddRange(resolved);

        var (ok, detail, result) = await RunInSandboxAsync(handle, args, ct).ConfigureAwait(false);
        WriteEvidence(handle.RepositoryId, handle.MissionId, "clone.stage", ok, result, new { files = resolved });
        return ok ? (true, $"aggiunti {resolved.Count} file") : (false, detail);
    }

    public async Task CleanupAsync(WorktreeHandle handle, bool keep, CancellationToken ct)
    {
        // Schema 1.2: servizi e rete interna della missione rilasciati SEMPRE, anche
        // con keep=true (si ricreano alla prossima richiesta che li dichiara).
        await ReleaseSandboxResourcesAsync(handle, ct).ConfigureAwait(false);

        if (keep)
        {
            _audit.Write(actor: $"assistant:worktree:{handle.MissionId}", action: "worktree.cleanup.kept", outcome: "allow",
                reason: "missione in awaiting_approval: clone conservato per la revisione", capability: "execute_commands",
                autonomyMode: "mission", nodeId: $"worktree:{handle.WorktreePath}");
            return;
        }

        // Nessun 'git worktree remove'/prune da coordinare col repository sorgente
        // (T-061f: il clone e' indipendente) — si cancella semplicemente la cartella.
        // Il repository sorgente (HEAD, index, branch corrente) non e' mai toccato.
        // T-061h: derigistrato dal gate R4 PRIMA della cancellazione — un comando
        // arrivato in ritardo su questo clone (già in corso di pulizia) deve trovarlo
        // non piu' attendibile, non una cartella a meta' cancellata ma ancora "trusted".
        _allowlist.UnregisterTrustedClone(handle.WorktreePath);
        var deleted = TryDeleteBestEffort(handle.WorktreePath);
        _audit.Write(actor: $"assistant:worktree:{handle.MissionId}", action: "clone.cleanup", outcome: deleted ? "allow" : "error",
            reason: deleted ? "" : "cancellazione della cartella del clone non riuscita (migliore sforzo)", capability: "execute_commands",
            autonomyMode: "mission", nodeId: $"worktree:{handle.WorktreePath}",
            detail: JsonSerializer.Serialize(new { worktreePath = handle.WorktreePath }));

    }

    private async Task ReleaseSandboxResourcesAsync(WorktreeHandle handle, CancellationToken ct)
    {
        // Stessa chiave usata dal Command Broker (percorso REALE della copia di lavoro).
        var workingDirectory = PathScope.TryResolveRealPath(Path.GetFullPath(handle.WorktreePath), out var real) ? real : handle.WorktreePath;
        try
        {
            await _sandbox.ReleaseAsync(workingDirectory, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _audit.Write(actor: $"assistant:worktree:{handle.MissionId}", action: "sandbox.release", outcome: "error",
                reason: "rilascio di servizi/rete della missione non riuscito (migliore sforzo): " + ex.Message, capability: "execute_commands",
                autonomyMode: "mission", nodeId: $"worktree:{handle.WorktreePath}");
        }
    }

    /// <summary>
    /// T-061f requisito 4: durante la missione il diff si calcola nel SANDBOX come
    /// DATO di sola lettura (il clone e' scrivibile dal codice non fidato della
    /// missione — questo output non e' la fonte di verita' per la revisione finale,
    /// che dopo la consegna viene SOLO dal repository di quarantena bare, mai da
    /// questo clone).
    /// </summary>
    public async Task<string> ComputeDiffAsync(string repositoryId, string worktreePath, string? baseSha, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(baseSha))
        {
            return "(diff non disponibile: nessuno SHA base registrato per questa missione)";
        }

        if (!PathScope.TryResolveRealPath(Path.GetFullPath(worktreePath), out var cloneRealRoot) || !Directory.Exists(cloneRealRoot))
        {
            return "(diff non disponibile: clone della missione inesistente o irraggiungibile)";
        }

        if (!_allowlist.TryGetRepository(repositoryId, out var repo) || string.IsNullOrWhiteSpace(repo.ContainerImage))
        {
            return "(diff non disponibile: nessuna 'containerImage' dichiarata per questo repository — impossibile calcolare il diff in sandbox)";
        }

        var handle = new WorktreeHandle { RepositoryId = repositoryId, MissionId = "diff", Branch = "", WorktreePath = cloneRealRoot, SourceRepoPath = "" };

        var (diffOk, diffDetail, diffResult) = await RunInSandboxAsync(handle, ["diff", baseSha], ct).ConfigureAwait(false);
        var diffText = diffOk ? diffResult.Stdout : $"(git diff fallito: {diffDetail})";

        var (statusOk, _, statusResult) = await RunInSandboxAsync(handle, ["status", "--porcelain", "--untracked-files=all"], ct).ConfigureAwait(false);
        if (!statusOk)
        {
            return diffText;
        }

        var untrackedPaths = statusResult.Stdout.Split('\n')
            .Where(line => line.StartsWith("?? ", StringComparison.Ordinal))
            .Select(line => line[3..].Trim())
            .Where(p => p.Length > 0)
            .ToList();

        if (untrackedPaths.Count == 0)
        {
            return diffText;
        }

        var section = new System.Text.StringBuilder();
        section.Append(diffText);
        section.Append("\n\n--- file non tracciati (mai passati da 'git add', altrimenti assenti da qualunque diff) ---\n");
        section.Append(await RenderUntrackedFilesAsync(cloneRealRoot, untrackedPaths, ct).ConfigureAwait(false));
        return section.ToString();
    }

    /// <summary>
    /// QUALFIX1 S6 (R10): pure-filesystem part of the untracked-files section, extracted so it is testable without Docker. Same guards as before
    /// (<see cref="PathScope.IsWithin"/>, directories, <see cref="RegularFileGuard"/>); in addition at most <see cref="MaxUntrackedFiles"/> files
    /// are shown, a file over <see cref="MaxUntrackedReadBytes"/> is never opened, and any other file is read only up to
    /// <see cref="MaxUntrackedFileChars"/> characters (a bounded reader), never whole.
    /// </summary>
    internal static async Task<string> RenderUntrackedFilesAsync(string cloneRealRoot, IReadOnlyList<string> untrackedPaths, CancellationToken ct)
    {
        var section = new System.Text.StringBuilder();
        foreach (var relativePath in untrackedPaths.Take(MaxUntrackedFiles))
        {
            if (!PathScope.IsWithin(cloneRealRoot, cloneRealRoot, relativePath, out var resolvedFile))
            {
                continue;
            }

            section.Append(relativePath).Append(":\n");
            if (Directory.Exists(resolvedFile))
            {
                section.Append("(directory)\n");
                continue;
            }

            if (!RegularFileGuard.IsRegularFile(resolvedFile))
            {
                // T-061 REVIEW4 R1-rev4 (IMPORTANTE): stessa protezione di
                // ManifestFingerprint — un FIFO/socket/device non tracciato (nome
                // scelto dal codice di missione) bloccherebbe qui un
                // File.ReadAllTextAsync sull'host indefinitamente (l'apertura di un
                // FIFO puo' non osservare 'ct'). Mai aperto.
                section.Append("(non un file regolare: fifo/socket/device — non letto)\n");
                continue;
            }

            try
            {
                var length = new FileInfo(resolvedFile).Length;
                if (length > MaxUntrackedReadBytes)
                {
                    // R10: a huge file is not opened at all (the old ReadAllTextAsync loaded it whole before cutting to 4000 chars).
                    section.Append("(troppo grande: ").Append(length.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(" byte — non letto)\n");
                    continue;
                }

                // One char beyond the cap tells "cut" from "exactly the cap"; the reader never pulls more than that into memory.
                using var reader = new StreamReader(resolvedFile, detectEncodingFromByteOrderMarks: true);
                var buffer = new char[MaxUntrackedFileChars + 1];
                var read = await reader.ReadBlockAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                section.Append(buffer, 0, Math.Min(read, MaxUntrackedFileChars));
                if (read > MaxUntrackedFileChars)
                {
                    section.Append('…');
                }

                section.Append('\n');
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                section.Append("(non leggibile: ").Append(ex.Message).Append(")\n");
            }
        }

        if (untrackedPaths.Count > MaxUntrackedFiles)
        {
            section.Append("... ").Append((untrackedPaths.Count - MaxUntrackedFiles).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(" file in piu' non mostrati\n");
        }

        return section.ToString();
    }

    private const int MaxUntrackedFileChars = 4000;

    /// <summary>R10: files shown in the untracked section; the rest is summarised in one line.</summary>
    internal const int MaxUntrackedFiles = 200;

    /// <summary>R10: an untracked file over this size is never opened (only its size is reported).</summary>
    internal const long MaxUntrackedReadBytes = 1_000_000;

    /// <summary>T-061f requisito 2: punto unico da cui questo manager lancia 'git' DOPO la creazione — sempre nel sandbox (mai piu' sull'host), con l'irrigidimento di <see cref="GitHardening"/> sugli argomenti (difesa in profondita': anche se i percorsi dei file vuoti non esistono dentro il contenitore, l'effetto e' comunque "nessun hook/configurazione", mai peggio dell'assenza dell'opzione).</summary>
    private async Task<(bool Ok, string Detail, SafeProcessResult Result)> RunInSandboxAsync(WorktreeHandle handle, IReadOnlyList<string> gitArgs, CancellationToken ct)
    {
        if (!_allowlist.TryGetRepository(handle.RepositoryId, out var repo) || string.IsNullOrWhiteSpace(repo.ContainerImage))
        {
            var failResult = new SafeProcessResult(false, null, "", "", TimeSpan.Zero, "nessuna 'containerImage' dichiarata per questo repository (T-061f requisito 2: git di missione gira solo in sandbox)");
            return (false, failResult.Error!, failResult);
        }

        var sandboxRequest = new SandboxExecutionRequest
        {
            Image = repo.ContainerImage!,
            WorkingDirectory = handle.WorktreePath,
            Program = "git",
            Arguments = GitHardening.HardenArgs(_paths.RootDirectory, gitArgs),
            Timeout = GitTimeout,
            AllowNetwork = false,
            Environment = GitHardening.ExtraEnvironment(_paths.RootDirectory),
            // T-061f (ADR-114): '.git' e' una cartella completa del clone isolato, non
            // il file di redirezione del vecchio worktree — deve restare scrivibile
            // (vedi il commento su SandboxExecutionRequest.ProtectGitDirectoryReadOnly).
            ProtectGitDirectoryReadOnly = false,
        };

        var sandboxResult = await _sandbox.RunAsync(sandboxRequest, ct).ConfigureAwait(false);
        var result = new SafeProcessResult(sandboxResult.Started, sandboxResult.ExitCode, sandboxResult.Stdout, sandboxResult.Stderr, sandboxResult.Duration, sandboxResult.Error);
        var success = result.Started && result.ExitCode == 0;
        return success ? (true, "", result) : (false, $"git {string.Join(' ', gitArgs)} fallito (exit={result.ExitCode}): {result.Stderr}{result.Error}", result);
    }

    public Task<int> ReconcileOrphansAsync(IReadOnlyCollection<string> expectedActiveWorktreePaths, CancellationToken ct)
    {
        var missionsRoot = _paths.MissionsDirectory;
        if (!Directory.Exists(missionsRoot))
        {
            return Task.FromResult(0);
        }

        var expected = new HashSet<string>(expectedActiveWorktreePaths, StringComparer.Ordinal);
        var removedCount = 0;

        foreach (var missionDir in Directory.EnumerateDirectories(missionsRoot))
        {
            var clonePath = Path.Combine(missionDir, "repo");
            if (!Directory.Exists(clonePath))
            {
                continue;
            }

            var realClonePath = PathScope.TryResolveRealPath(Path.GetFullPath(clonePath), out var resolved) ? resolved : Path.GetFullPath(clonePath);
            if (expected.Contains(realClonePath))
            {
                continue;
            }

            if (TryDeleteBestEffort(realClonePath))
            {
                removedCount++;
                WriteEvidence("(sconosciuto)", "startup-reconcile", "clone.reconcile_orphan", true,
                    new SafeProcessResult(true, 0, "", "", TimeSpan.Zero, null), new { clonePath = realClonePath });
            }
        }

        return Task.FromResult(removedCount);
    }

    private static bool TryDeleteBestEffort(string path)
    {
        if (!Directory.Exists(path))
        {
            return true;
        }

        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in Directory.EnumerateFiles(path, "*", options))
            {
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                catch
                {
                    // migliore sforzo.
                }
            }

            Directory.Delete(path, recursive: true);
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
            actor: $"assistant:worktree:{missionId}",
            action: action,
            outcome: success ? "allow" : "deny",
            reason: success ? "" : (result.Error ?? $"exit code {result.ExitCode}"),
            capability: "execute_commands",
            autonomyMode: "mission",
            nodeId: $"repo:{repositoryId}",
            detail: JsonSerializer.Serialize(new { detail, exitCode = result.ExitCode, durationMs = result.Duration.TotalMilliseconds }));
    }

    private static WorktreeCreateResult Fail(string reason) => new() { Ok = false, Error = reason };

    private static bool GitRepoRootMarkerExists(string path) => Directory.Exists(Path.Combine(path, ".git")) || File.Exists(Path.Combine(path, ".git"));

    // '\z', not '$': '$' also matches before a trailing newline.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z")]
    private static partial Regex SafeMissionIdPattern();

    private static bool IsSafeMissionId(string missionId) => !string.IsNullOrWhiteSpace(missionId) && SafeMissionIdPattern().IsMatch(missionId);

    // '\z', not '$': '$' also matches before a trailing newline.
    [GeneratedRegex(@"^[0-9a-fA-F]{40}\z")]
    private static partial Regex FullHexShaPattern();

    private static bool IsFullHexSha(string? sha) => sha is not null && FullHexShaPattern().IsMatch(sha);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z")]
    private static partial Regex SafeTaskIdPattern();

    /// <summary>The branch a promotion creates for a coding task (<c>rz/&lt;task id&gt;</c>); nothing else is accepted as a history ref.</summary>
    [GeneratedRegex(@"^rz/ct-[0-9a-f]{12}\z")]
    private static partial Regex AdoptedBranchPattern();

    /// <summary>Whitelist plus the git ref-name rules that the whitelist alone does not cover (the id becomes <c>ct/&lt;taskId&gt;</c>): no <c>..</c>, no trailing <c>.</c>, no <c>.lock</c> suffix (any case). A leading <c>-</c>/<c>.</c> and <c>@{</c> are already excluded by the pattern.</summary>
    private static bool IsSafeTaskId(string? taskId) =>
        taskId is not null
        && SafeTaskIdPattern().IsMatch(taskId)
        && !taskId.Contains("..", StringComparison.Ordinal)
        && !taskId.EndsWith('.')
        && !taskId.EndsWith(".lock", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._/-]{0,200}\z")]
    private static partial Regex SafeRefPattern();

    private static bool IsSafeRef(string baseRef) =>
        !string.IsNullOrWhiteSpace(baseRef)
        && !baseRef.StartsWith('-')
        && !baseRef.Contains("..", StringComparison.Ordinal)
        && !baseRef.Contains('~')
        && !baseRef.Contains(' ')
        && SafeRefPattern().IsMatch(baseRef);
}

/// <summary>Outcome of <see cref="IsolatedCloneManager.CreateAtCommitAsync"/>. <c>ErrorCode</c> is one of <c>repository_not_allowed</c>, <c>clone_failed</c>, <c>base_mismatch</c>.</summary>
public sealed record CloneAtCommitResult(bool Ok, string? ErrorCode, string? ClonePath, string? Branch);

/// <summary>Stable error codes of <see cref="CloneAtCommitResult.ErrorCode"/>.</summary>
public static class CloneAtCommitErrors
{
    public const string RepositoryNotAllowed = "repository_not_allowed";
    public const string CloneFailed = "clone_failed";
    public const string BaseMismatch = "base_mismatch";
    public const string PermissionDenied = "permission_denied";
}
