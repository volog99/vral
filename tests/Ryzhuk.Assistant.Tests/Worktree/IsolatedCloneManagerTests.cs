using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Xunit;
using LocalProcessSandbox = Ryzhuk.Assistant.Tests.Broker.LocalProcessSandbox;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.Worktree;

/// <summary>
/// T-061f (ADR-114): <see cref="IsolatedCloneManager"/> sostituisce <see
/// cref="GitWorktreeManager"/> — la missione lavora in un CLONE isolato (mai un 'git
/// worktree' del repository del proprietario), nessun collegamento scrivibile verso
/// il '.git' del proprietario esiste (a differenza di T-061 B1/B2, qui non c'e' un
/// file '.git' di redirezione da manomettere: il '.git' del clone e' una cartella
/// completa e indipendente). Ogni git successivo alla creazione gira nel sandbox
/// (requisito 2) — qui il finto <see cref="LocalProcessSandbox"/> di test (nessun
/// demone Docker, come indicato dal Director).
/// </summary>
[Trait("Category", "Slow")]
public sealed class IsolatedCloneManagerTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rzt-icm-data-" + Guid.NewGuid());
    private readonly string _sourceRepo = Path.Combine(Path.GetTempPath(), "rzt-icm-src-" + Guid.NewGuid());

    public IsolatedCloneManagerTests()
    {
        Directory.CreateDirectory(_sourceRepo);
        RunGit(_sourceRepo, "init", "-b", "main");
        RunGit(_sourceRepo, "config", "user.email", "test@example.com");
        RunGit(_sourceRepo, "config", "user.name", "Test");
        File.WriteAllText(Path.Combine(_sourceRepo, "README.md"), "hello\n");
        RunGit(_sourceRepo, "add", "README.md");
        RunGit(_sourceRepo, "commit", "-m", "iniziale");
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_sourceRepo);
        TestDirectories.DeleteRecursive(_dataRoot);
    }

    private static void RunGit(string cwd, params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = System.Diagnostics.Process.Start(psi)!;
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} fallito: {p.StandardError.ReadToEnd()}");
        }
    }

    private static string RunGitCapture(string cwd, params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = System.Diagnostics.Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return stdout;
    }

    private static string ReadHead(string repo) => RunGitCapture(repo, "rev-parse", "HEAD").Trim();

    private IsolatedCloneManager BuildManager()
    {
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        var audit = new AuditLedger(paths);
        var config = new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories = [new CommandAllowlistRepository
            {
                RepositoryId = "test-repo",
                SourcePath = _sourceRepo,
                ContainerImage = "rz-mission-test@sha256:" + new string('0', 64),
                Commands = [],
            }],
        };
        var provider = new CommandAllowlistProvider(config);
        return new IsolatedCloneManager(provider, paths, audit, new LocalProcessSandbox(), Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow);
    }

    [Fact]
    public async Task Crea_clone_isolato_su_branch_rz_missione_senza_toccare_il_repository_sorgente()
    {
        var manager = BuildManager();
        var headBefore = ReadHead(_sourceRepo);
        var statusBefore = RunGitCapture(_sourceRepo, "status", "--porcelain");

        var result = await manager.CreateAsync("test-repo", "m-101", "main", CancellationToken.None);

        Assert.True(result.Ok, result.Error);
        Assert.NotNull(result.Handle);
        Assert.Equal("rz/m-101", result.Handle!.Branch);
        Assert.True(Directory.Exists(result.Handle.WorktreePath));
        Assert.True(File.Exists(Path.Combine(result.Handle.WorktreePath, "README.md")));
        Assert.Equal(headBefore, result.Handle.BaseSha);
        // T-061f (ADR-114): nessun gitdir di redirezione — a differenza del worktree,
        // qui non c'e' NULLA da fissare/verificare contro manomissione (B1/B2 chiuso
        // per costruzione, non per rilevazione).
        Assert.Null(result.Handle.GitDir);
        // Il '.git' del clone e' una CARTELLA completa e indipendente, mai un file di
        // redirezione verso '<sorgente>/.git/worktrees/...' (il vettore di T-061 B1/B2
        // non esiste piu': non c'e' alcun collegamento scrivibile verso il repository
        // del proprietario).
        Assert.True(Directory.Exists(Path.Combine(result.Handle.WorktreePath, ".git")));

        // T-061 REVIEW4 M1-rev4 (MINORE, PROVATO): 'git clone' scrive il percorso
        // ASSOLUTO SULL'HOST del repository sorgente nel remote 'origin' del clone -
        // rimosso subito dopo 'checkout -b', prima che qualunque codice non fidato
        // possa leggerlo (il clone e' montato dal contenitore di ogni comando
        // successivo). Verifica diretta: nessun remote registrato, il percorso host
        // non compare nel config del clone.
        Assert.Equal("", RunGitCapture(result.Handle.WorktreePath, "remote").Trim());
        Assert.DoesNotContain(_sourceRepo, File.ReadAllText(Path.Combine(result.Handle.WorktreePath, ".git", "config")), StringComparison.Ordinal);

        var headAfter = ReadHead(_sourceRepo);
        var statusAfter = RunGitCapture(_sourceRepo, "status", "--porcelain");
        Assert.Equal(headBefore, headAfter);
        Assert.Equal(statusBefore, statusAfter);

        await manager.CleanupAsync(result.Handle, keep: false, CancellationToken.None);
    }

    [Fact]
    public async Task Id_missione_con_newline_finale_e_rifiutato()
    {
        // '$' in a .NET regex also matches before a trailing '\n': the validators use '\z'.
        var result = await BuildManager().CreateAsync("test-repo", "valid-id\n", "main", CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Contains("id missione non valido", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BaseRef_con_newline_finale_e_rifiutato()
    {
        var result = await BuildManager().CreateAsync("test-repo", "m-nl", "main\n", CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Contains("baseRef", result.Error, StringComparison.Ordinal);
        Assert.Contains("non valido", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Impronta_base_dei_manifest_e_calcolata_alla_creazione_e_persistibile()
    {
        // T-061g requisito 2: un manifest presente nel repository sorgente (quindi nel
        // clone appena creato) deve gia' comparire nell'impronta BASE restituita da
        // CreateAsync — prima di questa correzione ManifestFingerprintJson restava
        // sempre null (nessun punto di produzione lo calcolava), quindi ogni comando
        // 'network: "install"' era negato per mancanza di baseline (fail-closed, ma
        // un'installazione legittima non poteva mai partire).
        File.WriteAllText(Path.Combine(_sourceRepo, "package.json"), "{\"name\":\"demo\"}\n");
        RunGit(_sourceRepo, "add", "package.json");
        RunGit(_sourceRepo, "commit", "-m", "aggiunge package.json");

        var manager = BuildManager();
        var created = await manager.CreateAsync("test-repo", "m-101b", "main", CancellationToken.None);
        Assert.True(created.Ok, created.Error);
        var handle = created.Handle!;

        Assert.False(string.IsNullOrWhiteSpace(handle.ManifestFingerprintJson));
        var baseline = ManifestFingerprint.FromJson(handle.ManifestFingerprintJson!);
        Assert.True(baseline.ContainsKey("package.json"));

        // La baseline persistita deve combaciare ESATTAMENTE con l'impronta ricalcolata
        // sul clone (stesso identico meccanismo usato da CommandBroker prima di un
        // comando 'network: "install"', vedi ManifestFingerprint.Diff): nessuna
        // differenza appena dopo la creazione, la missione non ha ancora eseguito nulla.
        var current = ManifestFingerprint.Compute(handle.WorktreePath);
        Assert.Empty(ManifestFingerprint.Diff(baseline, current));

        await manager.CleanupAsync(handle, keep: false, CancellationToken.None);
    }

    [Fact]
    public async Task Staging_diff_e_pulizia_del_clone_girano_nel_sandbox_e_lasciano_il_sorgente_identico()
    {
        var manager = BuildManager();
        var headBefore = ReadHead(_sourceRepo);
        var statusBefore = RunGitCapture(_sourceRepo, "status", "--porcelain");

        var created = await manager.CreateAsync("test-repo", "m-102", "main", CancellationToken.None);
        Assert.True(created.Ok, created.Error);
        var handle = created.Handle!;

        File.WriteAllText(Path.Combine(handle.WorktreePath, "nuovo.txt"), "contenuto\n");
        var (stageOk, stageDetail) = await manager.StageFilesAsync(handle, ["nuovo.txt"], CancellationToken.None);
        Assert.True(stageOk, stageDetail);

        var diff = await manager.ComputeDiffAsync("test-repo", handle.WorktreePath, handle.BaseSha, CancellationToken.None);
        Assert.Contains("nuovo.txt", diff, StringComparison.Ordinal);
        Assert.Contains("contenuto", diff, StringComparison.Ordinal);

        await manager.CleanupAsync(handle, keep: false, CancellationToken.None);

        Assert.False(Directory.Exists(handle.WorktreePath));
        var headAfter = ReadHead(_sourceRepo);
        var statusAfter = RunGitCapture(_sourceRepo, "status", "--porcelain");
        Assert.Equal(headBefore, headAfter);
        Assert.Equal(statusBefore, statusAfter);
        Assert.False(File.Exists(Path.Combine(_sourceRepo, "nuovo.txt")));
    }

    [Fact]
    public async Task Cleanup_con_keep_true_conserva_il_clone_per_la_revisione()
    {
        var manager = BuildManager();
        var created = await manager.CreateAsync("test-repo", "m-103", "main", CancellationToken.None);
        Assert.True(created.Ok, created.Error);
        var handle = created.Handle!;

        await manager.CleanupAsync(handle, keep: true, CancellationToken.None);

        Assert.True(Directory.Exists(handle.WorktreePath));
        await manager.CleanupAsync(handle, keep: false, CancellationToken.None);
    }

    [Fact]
    public async Task StageFiles_rifiuta_git_add_su_una_cartella_e_su_percorsi_vietati()
    {
        var manager = BuildManager();
        var created = await manager.CreateAsync("test-repo", "m-104", "main", CancellationToken.None);
        Assert.True(created.Ok, created.Error);
        var handle = created.Handle!;

        Directory.CreateDirectory(Path.Combine(handle.WorktreePath, "sottocartella"));
        var (dirOk, dirDetail) = await manager.StageFilesAsync(handle, ["sottocartella"], CancellationToken.None);
        Assert.False(dirOk);
        Assert.Contains("cartella", dirDetail, StringComparison.OrdinalIgnoreCase);

        var (dotOk, dotDetail) = await manager.StageFilesAsync(handle, ["."], CancellationToken.None);
        Assert.False(dotOk);
        Assert.Contains("git add .", dotDetail, StringComparison.Ordinal);

        await manager.CleanupAsync(handle, keep: false, CancellationToken.None);
    }

    [Fact]
    public async Task ReconcileOrphans_rimuove_cloni_non_attesi_e_conserva_quelli_attesi()
    {
        var manager = BuildManager();
        var kept = await manager.CreateAsync("test-repo", "m-105", "main", CancellationToken.None);
        var orphan = await manager.CreateAsync("test-repo", "m-106", "main", CancellationToken.None);
        Assert.True(kept.Ok, kept.Error);
        Assert.True(orphan.Ok, orphan.Error);

        var removed = await manager.ReconcileOrphansAsync([kept.Handle!.WorktreePath], CancellationToken.None);

        Assert.Equal(1, removed);
        Assert.True(Directory.Exists(kept.Handle.WorktreePath));
        Assert.False(Directory.Exists(orphan.Handle!.WorktreePath));

        await manager.CleanupAsync(kept.Handle, keep: false, CancellationToken.None);
    }
}
