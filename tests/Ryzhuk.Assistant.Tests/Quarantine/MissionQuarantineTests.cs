using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Quarantine;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Xunit;
using LocalProcessSandbox = Ryzhuk.Assistant.Tests.Broker.LocalProcessSandbox;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.Quarantine;

/// <summary>
/// T-061f requisiti 3/4/8 (ADR-114): <see cref="MissionQuarantine"/> e' l'UNICA uscita
/// del clone isolato di una missione verso il repository del proprietario — bundle
/// creato nel sandbox (qui il finto <see cref="LocalProcessSandbox"/> di test, nessun
/// demone Docker), verificato e importato dall'host in un repository di quarantena
/// BARE per repository, mai il repository del proprietario. Criteri di accettazione
/// del contratto: bundle creato e importato; bundle manomesso -> rifiutato; il
/// repository sorgente del proprietario resta identico; il diff dalla quarantena
/// coincide con quello calcolato nel sandbox prima della consegna; il comando di
/// import funziona su un repository di prova.
/// </summary>
[Trait("Category", "Slow")]
public sealed class MissionQuarantineTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rzt-mq-data-" + Guid.NewGuid());
    private readonly string _sourceRepo = Path.Combine(Path.GetTempPath(), "rzt-mq-src-" + Guid.NewGuid());

    public MissionQuarantineTests()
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
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} fallito: {stderr}");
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

    private (CommandAllowlistProvider allowlist, AssistantDataPaths paths, AuditLedger audit) BuildInfra()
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
        return (new CommandAllowlistProvider(config), paths, audit);
    }

    /// <summary>Crea il clone isolato e vi aggiunge un commit sul branch rz/&lt;id&gt; — riproduce cio' che una missione reale avrebbe fatto prima della consegna.</summary>
    private static async Task<WorktreeHandle> CreateCloneWithCommitAsync(IsolatedCloneManager clones, string missionId)
    {
        var created = await clones.CreateAsync("test-repo", missionId, "main", CancellationToken.None);
        Assert.True(created.Ok, created.Error);
        var handle = created.Handle!;

        File.WriteAllText(Path.Combine(handle.WorktreePath, "nuovo.txt"), "contenuto della missione\n");
        var (stageOk, stageDetail) = await clones.StageFilesAsync(handle, ["nuovo.txt"], CancellationToken.None);
        Assert.True(stageOk, stageDetail);
        RunGit(handle.WorktreePath, "-c", "user.email=mission@example.com", "-c", "user.name=Mission", "commit", "-m", "lavoro della missione");

        return handle;
    }

    [Fact]
    public async Task DeliverAsync_crea_verifica_e_importa_il_bundle_lasciando_il_sorgente_identico()
    {
        var (allowlist, paths, audit) = BuildInfra();
        var sandbox = new LocalProcessSandbox();
        var clones = new IsolatedCloneManager(allowlist, paths, audit, sandbox, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow);
        var quarantine = new MissionQuarantine(allowlist, paths, audit, sandbox, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow);

        var headBefore = ReadHead(_sourceRepo);
        var statusBefore = RunGitCapture(_sourceRepo, "status", "--porcelain");

        var handle = await CreateCloneWithCommitAsync(clones, "m-201");

        // Diff calcolato PRIMA della consegna (nel sandbox, sul clone — quello che il
        // revisore vedeva finora, IWorktreeManager.ComputeDiffAsync).
        var preDeliveryDiff = await clones.ComputeDiffAsync("test-repo", handle.WorktreePath, handle.BaseSha, CancellationToken.None);

        var result = await quarantine.DeliverAsync("test-repo", "m-201", handle.Branch, handle.WorktreePath, handle.BaseSha, CancellationToken.None);

        Assert.True(result.Ok, result.Error);
        Assert.NotNull(result.QuarantinePath);
        Assert.True(Directory.Exists(result.QuarantinePath));
        // Repository di quarantena BARE: nessuna copia di lavoro (niente '.git' annidato, e' esso stesso il gitdir).
        Assert.True(File.Exists(Path.Combine(result.QuarantinePath!, "HEAD")));
        Assert.False(Directory.Exists(Path.Combine(result.QuarantinePath!, ".git")));

        // Requisito 8: comando di import documentato, mai eseguito automaticamente.
        Assert.Equal($"git fetch \"{result.QuarantinePath}\" rz/m-201:rz/m-201", result.ImportCommand);

        // Requisito 4: il diff dalla quarantena coincide con quello calcolato nel
        // sandbox prima della consegna (stesso contenuto: file aggiunto, stessa riga).
        Assert.Contains("nuovo.txt", result.Diff);
        Assert.Contains("contenuto della missione", result.Diff);
        Assert.Contains("nuovo.txt", preDeliveryDiff);
        Assert.Contains("contenuto della missione", preDeliveryDiff);

        // Il branch rz/m-201 e' arrivato nel repository di quarantena.
        var quarantineRefHead = RunGitCapture(_sourceRepo, "--git-dir=" + result.QuarantinePath, "rev-parse", "rz/m-201").Trim();
        Assert.NotEmpty(quarantineRefHead);
        Assert.NotEqual(handle.BaseSha, quarantineRefHead);

        // Il repository del PROPRIETARIO non e' mai stato toccato: stesso HEAD, stesso status.
        var headAfter = ReadHead(_sourceRepo);
        var statusAfter = RunGitCapture(_sourceRepo, "status", "--porcelain");
        Assert.Equal(headBefore, headAfter);
        Assert.Equal(statusBefore, statusAfter);
        Assert.False(File.Exists(Path.Combine(_sourceRepo, "nuovo.txt")));

        await clones.CleanupAsync(handle, keep: false, CancellationToken.None);
    }

    [Fact]
    public async Task DeliverAsync_rifiuta_un_bundle_manomesso_senza_importarlo()
    {
        var (allowlist, paths, audit) = BuildInfra();
        var innerSandbox = new LocalProcessSandbox();
        var clones = new IsolatedCloneManager(allowlist, paths, audit, innerSandbox, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow);
        var tamperingSandbox = new TamperingBundleSandbox(innerSandbox);
        var quarantine = new MissionQuarantine(allowlist, paths, audit, tamperingSandbox, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow);

        var handle = await CreateCloneWithCommitAsync(clones, "m-202");

        var result = await quarantine.DeliverAsync("test-repo", "m-202", handle.Branch, handle.WorktreePath, handle.BaseSha, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Contains("bundle non valido", result.Error, StringComparison.OrdinalIgnoreCase);

        // Nessun import avvenuto: il repository di quarantena non ha (ancora) il ref della missione.
        var quarantinePath = Path.Combine(paths.RootDirectory, "quarantine", "test-repo.git");
        if (Directory.Exists(quarantinePath))
        {
            var refsOutput = RunGitCapture(_sourceRepo, "--git-dir=" + quarantinePath, "for-each-ref", "refs/heads/rz/m-202");
            Assert.Equal("", refsOutput.Trim());
        }

        await clones.CleanupAsync(handle, keep: false, CancellationToken.None);
    }

    [Fact]
    public async Task ImportCommand_funziona_davvero_su_un_repository_di_prova_del_proprietario()
    {
        var (allowlist, paths, audit) = BuildInfra();
        var sandbox = new LocalProcessSandbox();
        var clones = new IsolatedCloneManager(allowlist, paths, audit, sandbox, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow);
        var quarantine = new MissionQuarantine(allowlist, paths, audit, sandbox, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow);

        var handle = await CreateCloneWithCommitAsync(clones, "m-203");
        var result = await quarantine.DeliverAsync("test-repo", "m-203", handle.Branch, handle.WorktreePath, handle.BaseSha, CancellationToken.None);
        Assert.True(result.Ok, result.Error);

        // Requisito 8: "il proprietario unisce il branch dal repository di quarantena al
        // suo con un comando documentato" — qui simulato con un clone di prova del
        // repository del proprietario (mai il repository sorgente vero: un repository
        // di prova indipendente, come richiesto dal criterio di accettazione).
        var ownerTrialRepo = Path.Combine(Path.GetTempPath(), "rzt-mq-owner-trial-" + Guid.NewGuid());
        try
        {
            RunGit(Path.GetTempPath(), "clone", "--no-hardlinks", "--no-local", _sourceRepo, ownerTrialRepo);

            // Il comando e' esattamente quello restituito (requisito 8: "mai automatico" -
            // qui lo lanciamo noi stessi come farebbe il proprietario, per verificare che
            // funzioni davvero).
            var parts = SplitImportCommand(result.ImportCommand!);
            RunGit(ownerTrialRepo, parts);

            var importedHead = RunGitCapture(ownerTrialRepo, "rev-parse", "rz/m-203").Trim();
            Assert.NotEmpty(importedHead);
            RunGit(ownerTrialRepo, "checkout", "rz/m-203");
            Assert.True(File.Exists(Path.Combine(ownerTrialRepo, "nuovo.txt")));
        }
        finally
        {
            TestDirectories.DeleteRecursive(ownerTrialRepo);
        }

        await clones.CleanupAsync(handle, keep: false, CancellationToken.None);
    }

    /// <summary>Riparte esattamente il comando "git fetch "&lt;percorso&gt;" rz/&lt;id&gt;:rz/&lt;id&gt;" nei suoi argomenti (rispettando le virgolette sul percorso, che puo' contenere spazi).</summary>
    private static string[] SplitImportCommand(string command)
    {
        Assert.StartsWith("git ", command, StringComparison.Ordinal);
        var rest = command[4..];
        var firstQuote = rest.IndexOf('"');
        var secondQuote = rest.IndexOf('"', firstQuote + 1);
        var before = rest[..firstQuote].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var quoted = rest[(firstQuote + 1)..secondQuote];
        var after = rest[(secondQuote + 1)..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return [.. before, quoted, .. after];
    }

    /// <summary>Finto sandbox che esegue davvero 'git bundle create' (via <see cref="LocalProcessSandbox"/>) e poi CORROMPE il file appena scritto — riproduce, per il test, un bundle manomesso/corrotto nella cartella di output prima che l'host lo verifichi (T-061f requisito 3, criterio "bundle manomesso -> rifiutato").</summary>
    private sealed class TamperingBundleSandbox(IExecutionSandbox inner) : IExecutionSandbox
    {
        public async Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct)
        {
            var result = await inner.RunAsync(request, ct).ConfigureAwait(false);
            var bundleCreateIndex = IndexOfBundleCreate(request.Arguments);
            if (bundleCreateIndex >= 0 && result.Started && result.ExitCode == 0 && !string.IsNullOrEmpty(request.OutputDirectory))
            {
                var containerPath = request.Arguments[bundleCreateIndex + 2];
                var realPath = Path.Combine(request.OutputDirectory, Path.GetFileName(containerPath));
                if (File.Exists(realPath))
                {
                    // Altera l'INTESTAZIONE del bundle (firma "# v2 git bundle", prima
                    // riga del formato) — 'git bundle verify' la legge per prima e
                    // rifiuta subito un file che non la rispetta ("not a bundle file"),
                    // prima ancora di controllare prerequisiti/contenuto del pack.
                    var bytes = File.ReadAllBytes(realPath);
                    for (var i = 0; i < Math.Min(16, bytes.Length); i++)
                    {
                        bytes[i] = (byte)'X';
                    }

                    File.WriteAllBytes(realPath, bytes);
                }
            }

            return result;
        }

        private static int IndexOfBundleCreate(IReadOnlyList<string> args)
        {
            for (var i = 0; i < args.Count - 2; i++)
            {
                if (args[i] == "bundle" && args[i + 1] == "create")
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
