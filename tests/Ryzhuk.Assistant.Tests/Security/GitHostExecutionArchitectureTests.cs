using Xunit;

namespace Ryzhuk.Assistant.Tests.Security;

/// <summary>
/// T-061i (Decisione Director #3, contratto T-061f ADR-114): test di architettura —
/// nel codice di PRODUZIONE <c>git</c> si avvia sull'HOST (<see
/// cref="Broker.SafeProcessRunner.RunAsync"/> con <c>"git"</c> come programma) SOLO
/// in <see cref="Worktree.IsolatedCloneManager"/> (clone iniziale/checkout del
/// repository del PROPRIETARIO, fidato, prima che esista codice non fidato) e in
/// <see cref="Quarantine.MissionQuarantine"/> (repository di quarantena bare, scritto
/// solo dall'host). Da quando <c>GitWorktreeManager</c> e' stato rimosso (T-061i:
/// nessun git worktree del repository del proprietario, nessun gitdir di
/// redirezione da fissare/verificare), questi restano gli UNICI due punti del codice
/// sorgente in cui l'host esegue git — mai dentro la cartella di lavoro di una
/// missione (<see cref="Broker.CommandBroker"/> nega esplicitamente 'git' prima di
/// raggiungere l'esecuzione host generica, vedi <c>CommandBroker.ExecuteAsync</c>).
///
/// Scelta del meccanismo (motivata): un controllo sul CODICE SORGENTE (non
/// NetArchTest/reflection sugli assembly compilati) perche' la garanzia da
/// verificare e' testuale/sintattica — "che stringa letterale viene passata come
/// primo argomento a RunAsync" — non una proprieta' del grafo dei tipi/namespace che
/// NetArchTest sa esprimere bene (dipendenze fra assembly/namespace); un controllo
/// sorgente e' anche piu' diretto da leggere e non richiede una nuova dipendenza NuGet
/// (il progetto di test non ha gia' NetArchTest, e la sandbox non ha sempre accesso
/// di rete per un nuovo pacchetto) per una singola verifica mirata.
/// </summary>
public sealed class GitHostExecutionArchitectureTests
{
    private static readonly string[] AllowedFiles =
    [
        Path.Combine("src", "Ryzhuk.Assistant.Core", "Worktree", "IsolatedCloneManager.cs"),
        Path.Combine("src", "Ryzhuk.Assistant.Core", "Quarantine", "MissionQuarantine.cs"),

        // TASK-003c Task 8: the host-created bare 'trusted.git' used to stage and diff a coding task's result. Its config is
        // host-written and verified byte for byte before every command, and the clone's own .git is never used (see
        // CodingTaskTrustedGitTests and IsolatedCloneGitConfigAttackTests for the attacks it must survive).
        Path.Combine("src", "Ryzhuk.Assistant.Core", "CodingAgents", "Tasks", "CodingTaskTrustedGit.cs"),

        // TASK-011a/011b: the single launch site of the coding-task plumbing (branch commit after a promotion approval, local merge
        // after a separate merge approval). CodingTaskBranchCommitter and CodingTaskBranchMerger never start git themselves: every
        // call goes through CodingTaskGit, i.e. GitHardening plus an explicit --git-dir/--work-tree, a fixed identity and no
        // network command (see CodingTaskBranchCommitterTests, CodingTaskMergeTests and the test below).
        Path.Combine("src", "Ryzhuk.Assistant.Core", "CodingAgents", "Tasks", "CodingTaskGit.cs"),
    ];

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var root = dir;
        while (root is not null && !File.Exists(Path.Combine(root, "Ryzhuk.Assistant.sln")))
        {
            root = Path.GetDirectoryName(root);
        }

        return root ?? throw new InvalidOperationException("Ryzhuk.Assistant.sln non trovato risalendo da " + dir);
    }

    [Fact]
    public void Solo_IsolatedCloneManager_e_MissionQuarantine_avviano_git_sull_host()
    {
        var repoRoot = RepoRoot();
        var srcRoot = Path.Combine(repoRoot, "src");
        Assert.True(Directory.Exists(srcRoot), "cartella 'src' non trovata: " + srcRoot);

        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(repoRoot, file);
            var isAllowed = AllowedFiles.Any(allowed => relative.Equals(allowed, StringComparison.Ordinal));

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                // Cerca esattamente il pattern con cui SafeProcessRunner viene invocato
                // per lanciare 'git' sull'HOST — non un uso di IExecutionSandbox (quello
                // e' il contenitore, mai l'host) ne' una stringa "git" usata altrove
                // (nomi di sottocomandi, elenco consentito, documentazione).
                if (lines[i].Contains("SafeProcessRunner.RunAsync(\"git\"", StringComparison.Ordinal) && !isAllowed)
                {
                    offenders.Add($"{relative}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "git avviato sull'host fuori da IsolatedCloneManager/MissionQuarantine (ADR-114): " + string.Join(" | ", offenders));
    }

    /// <summary>Controllo di sanita' del test sopra: se nessuno dei due file attesi esiste piu' o non contiene affatto l'invocazione cercata, il test sopra passerebbe per il motivo SBAGLIATO (elenco 'AllowedFiles' obsoleto, non perche' l'invariante regge davvero) — verifica che l'elenco degli ammessi sia ancora accurato.</summary>
    [Fact]
    public void Elenco_file_ammessi_e_ancora_accurato()
    {
        var repoRoot = RepoRoot();
        foreach (var allowed in AllowedFiles)
        {
            var fullPath = Path.Combine(repoRoot, allowed);
            Assert.True(File.Exists(fullPath), "file atteso non trovato: " + allowed);
            var content = File.ReadAllText(fullPath);
            Assert.Contains("SafeProcessRunner.RunAsync(\"git\"", content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The trusted-git runner has exactly one launch site, and it must pass through the shared hardening (explicit git dir,
    /// hardened config options, clean environment) and the byte-for-byte integrity check; removing either would silently
    /// re-open the clone-config attacks.
    /// </summary>
    [Fact]
    public void CodingTaskTrustedGit_launches_git_only_through_hardening_and_integrity_check()
    {
        var content = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ryzhuk.Assistant.Core", "CodingAgents", "Tasks", "CodingTaskTrustedGit.cs"));

        Assert.Equal(1, CountOccurrences(content, "SafeProcessRunner.RunAsync(\"git\""));
        Assert.Contains("GitHardening.HardenArgs(", content, StringComparison.Ordinal);
        Assert.Contains("GitHardening.ExtraEnvironment(_dataRoot)", content, StringComparison.Ordinal);
        Assert.Contains("GitHardening.WithExplicitBareGitDir(", content, StringComparison.Ordinal);
        Assert.Contains("GitHardening.WithExplicitGitDir(", content, StringComparison.Ordinal);
        Assert.Contains("!IntegrityOk()", content, StringComparison.Ordinal);
    }

    /// <summary>
    /// TASK-011a/011b: the shared coding-task git runner has exactly one launch site, goes through the hardening and carries no
    /// network verb; the committer and the merger only reach git through it and never name a transport command.
    /// </summary>
    [Fact]
    public void CodingTaskGit_has_one_hardened_launch_site_and_no_network_or_porcelain_verbs()
    {
        var tasks = Path.Combine(RepoRoot(), "src", "Ryzhuk.Assistant.Core", "CodingAgents", "Tasks");
        var git = File.ReadAllText(Path.Combine(tasks, "CodingTaskGit.cs"));
        Assert.Equal(1, CountOccurrences(git, "SafeProcessRunner.RunAsync(\"git\""));
        Assert.Contains("GitHardening.HardenArgs(", git, StringComparison.Ordinal);
        Assert.Contains("GitHardening.ExtraEnvironment(_dataRoot)", git, StringComparison.Ordinal);
        Assert.Contains("\"--git-dir=\" + gitDir", git, StringComparison.Ordinal);

        foreach (var name in new[] { "CodingTaskGit.cs", "CodingTaskBranchCommitter.cs", "CodingTaskBranchMerger.cs" })
        {
            var content = File.ReadAllText(Path.Combine(tasks, name));
            foreach (var verb in new[] { "\"push\"", "\"fetch\"", "\"pull\"", "\"clone\"", "\"remote\"", "\"ls-remote\"", "\"checkout\"", "\"merge\"", "\"switch\"", "\"reset\"", "\"add\"", "\"stash\"" })
            {
                Assert.False(content.Contains(verb, StringComparison.Ordinal), name + " names a forbidden git verb: " + verb);
            }
        }
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
