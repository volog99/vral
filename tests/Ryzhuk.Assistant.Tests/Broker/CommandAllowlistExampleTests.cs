using Ryzhuk.Assistant.Core.Broker;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>L'esempio pubblicato in <c>docs/contracts/examples/command-allowlist.example.json</c> (T-061, T-061d) deve restare caricabile dal loader C# — stessa fonte usata nel contratto, verificata solo quando raggiungibile (repository del sito non sempre presente in questo ambiente).</summary>
public sealed class CommandAllowlistExampleTests
{
    [Fact]
    public void Esempio_del_sito_e_valido_per_lo_schema_1_3_se_raggiungibile()
    {
        const string path = "/home/claude/ryzhukai.net/docs/contracts/examples/command-allowlist.example.json";
        if (!File.Exists(path))
        {
            return;
        }

        var config = CommandAllowlistLoader.Load(path);

        Assert.Equal("1.3", config.SchemaVersion);
        Assert.Contains(config.Repositories, r => r.RepositoryId == "ryzhukai-net");
        // Schema 1.3: node_modules del monorepo del sito su volumi di missione.
        Assert.Equal(
            ["node_modules", "apps/api/node_modules", "apps/web/node_modules", "packages/config/node_modules", "packages/shared-types/node_modules"],
            config.Repositories.Single(r => r.RepositoryId == "ryzhukai-net").ContainerVolumePaths);
        Assert.Contains(config.Repositories, r => r.RepositoryId == "ryzhuk-os");
        Assert.Contains(config.Repositories, r => r.RepositoryId == "ryzhuk-assistant");
        Assert.All(config.Repositories, r => Assert.NotEmpty(r.Commands));

        // T-061d/ADR-113: ogni repository dell'esempio dichiara un'immagine per DIGEST
        // (mai un tag mobile) per i comandi 'sandbox: "container"', e ogni programma di
        // ProgramsRequiringContainerSandbox presente lo dichiara davvero — altrimenti
        // l'esempio pubblicato negherebbe se stesso a runtime.
        foreach (var repo in config.Repositories)
        {
            var needsSandbox = repo.Commands.Any(c => ProgramsRequiringContainerSandbox.Names.Contains(c.Program));
            if (!needsSandbox)
            {
                continue;
            }

            Assert.False(string.IsNullOrWhiteSpace(repo.ContainerImage));
            Assert.Contains("@sha256:", repo.ContainerImage);
            Assert.All(
                repo.Commands.Where(c => ProgramsRequiringContainerSandbox.Names.Contains(c.Program)),
                c => Assert.Equal("container", c.Sandbox));
        }
    }

    /// <summary>
    /// T-061 REVIEW4 R2-rev4 (IMPORTANTE, regressione funzionale PROVATA): il test
    /// sopra verifica <see cref="ProgramsRequiringContainerSandbox"/> (pnpm/pip/
    /// dotnet/python), MAI 'git' — e non esercita mai il <see
    /// cref="CommandAllowlistMatcher"/>. 'git' non e' nell'elenco di quella classe
    /// (T-061h requisito 2: <see cref="ProgramsAllowedOnHost"/> e' vuoto in
    /// produzione, quindi OGNI programma — 'git' compreso — richiede "sandbox":
    /// "container" sulla voce che lo ammette, vedi il commento sul Matcher in
    /// CommandAllowlistConfig.cs), quindi una regressione come le voci 'git'
    /// dell'esempio pubblicato senza quella chiave (R2-rev4: negava 'git status'/
    /// 'add'/'commit' a runtime, missione senza consegna) passava inosservata. Qui si
    /// esegue il Matcher per davvero sui comandi 'git' dell'esempio pubblicato.
    /// </summary>
    [Fact]
    public void Esempio_del_sito_ammette_git_status_add_commit_instradati_al_sandbox_se_raggiungibile()
    {
        const string path = "/home/claude/ryzhukai.net/docs/contracts/examples/command-allowlist.example.json";
        if (!File.Exists(path))
        {
            return;
        }

        var config = CommandAllowlistLoader.Load(path);
        var worktreeRealRoot = Path.Combine(Path.GetTempPath(), "rzt-allowlist-example-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(worktreeRealRoot);
        try
        {
            foreach (var repo in config.Repositories)
            {
                var gitCommands = repo.Commands.Where(c => string.Equals(c.Program, "git", StringComparison.Ordinal)).ToList();
                Assert.NotEmpty(gitCommands); // ogni repository dell'esempio dichiara 'git' (RFC-020 §4 requisito 1).

                foreach (var (args, label) in new (string[] Args, string Label)[]
                         {
                             (["status"], "git status"),
                             (["add", "nuovo.txt"], "git add <path>"),
                             (["commit", "-m", "messaggio di prova"], "git commit -m <value>"),
                         })
                {
                    var allowed = CommandAllowlistMatcher.IsAllowed(repo, "git", args, worktreeRealRoot, out var reason, out _, out _, out var matchedEntry);
                    Assert.True(allowed, $"repository '{repo.RepositoryId}', {label} negato: {reason}");
                    Assert.NotNull(matchedEntry);
                    Assert.Equal("container", matchedEntry!.Sandbox);
                }
            }
        }
        finally
        {
            TestDirectories.DeleteRecursive(worktreeRealRoot);
        }
    }

    /// <summary>Controprova (mai un test che passerebbe comunque): senza <c>"sandbox": "container"</c> sulla voce 'git status', il Matcher NEGA — esattamente il comportamento che R2-rev4 ha mostrato per l'esempio pubblicato prima della correzione (<see cref="ProgramsAllowedOnHost"/> vuoto in produzione).</summary>
    [Fact]
    public void Voce_git_senza_sandbox_container_e_negata_dal_matcher()
    {
        var repo = new CommandAllowlistRepository
        {
            RepositoryId = "senza-sandbox",
            SourcePath = "/tmp/irrilevante",
            Commands = [new CommandAllowlistEntry { Program = "git", Args = ["status"] }],
        };
        var worktreeRealRoot = Path.Combine(Path.GetTempPath(), "rzt-allowlist-negation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(worktreeRealRoot);
        try
        {
            var allowed = CommandAllowlistMatcher.IsAllowed(repo, "git", ["status"], worktreeRealRoot, out var reason, out _, out _, out var matchedEntry);

            Assert.False(allowed);
            Assert.Null(matchedEntry);
            Assert.Contains("sandbox", reason, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TestDirectories.DeleteRecursive(worktreeRealRoot);
        }
    }
}
