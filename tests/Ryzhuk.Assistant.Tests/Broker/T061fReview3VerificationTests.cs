using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// T-061f (contratto, sezione "## T-061f", requisiti 5/6/7) — VERIFICA del contratto:
/// un test di negazione per ciascun punto elencato (file '.props' ignorato cambiato
/// -&gt; awaiting_approval; 'Package.json' con maiuscole; manifest aggiunto in
/// sottocartella; voce 'Git.exe' rifiutata dal loader; comando in sandbox su copia
/// compromessa negato).
/// </summary>
public sealed class T061fReview3VerificationTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rzt-t061f-data-" + Guid.NewGuid());
    private readonly string _worktree = Path.Combine(Path.GetTempPath(), "rzt-t061f-wt-" + Guid.NewGuid());

    public T061fReview3VerificationTests() => Directory.CreateDirectory(_worktree);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_worktree);
        TestDirectories.DeleteRecursive(_dataRoot);
    }

    private CommandBroker BuildSandboxedBroker(CommandAllowlistConfig config, out CommandAllowlistProvider provider)
    {
        var paths = new AssistantDataPaths(_dataRoot);
        var audit = new AuditLedger(paths);
        var redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));
        provider = new CommandAllowlistProvider(config);
        return new CommandBroker(provider, redactor, audit, paths, new AlwaysSucceedsSandbox());
    }

    private CommandAllowlistConfig InstallConfig() => new()
    {
        SchemaVersion = "1.1",
        Repositories = [new CommandAllowlistRepository
        {
            RepositoryId = "test-repo",
            ContainerImage = "node@sha256:4444444444444444444444444444444444444444444444444444444444444444",
            Commands = [new CommandAllowlistEntry { Program = "pnpm", Args = ["install"], Sandbox = "container", Network = "install" }],
        }],
    };

    private void RegisterTrustedWorktree(CommandAllowlistProvider provider) => provider.RegisterTrustedClone(_worktree);

    // === Requisito 5 (REVIEW3 R3) — ManifestFingerprint ====================

    /// <summary>R3 punto 1: un file '.props' generato dentro 'obj/' (ignorato da git in un repository .NET) e che MSBuild importa automaticamente durante il restore — il vecchio controllo via 'git status' non lo vedeva mai; l'impronta lo vede perche' legge il file system, mai git.</summary>
    [Fact]
    public async Task File_props_ignorato_in_obj_cambiato_porta_ad_awaiting_approval()
    {
        var objDir = Path.Combine(_worktree, "obj");
        Directory.CreateDirectory(objDir);
        var propsPath = Path.Combine(objDir, "project.csproj.nuget.g.props");
        File.WriteAllText(propsPath, "<Project></Project>");
        var baseline = ManifestFingerprint.Compute(_worktree);

        // La missione (o un comando precedente in sandbox senza rete) riscrive il
        // '.props' generato: contenuto diverso, impronta diversa.
        File.WriteAllText(propsPath, "<Project><Target Name=\"Evil\" BeforeTargets=\"Build\"><Exec Command=\"whoami\" /></Target></Project>");

        var broker = BuildSandboxedBroker(InstallConfig(), out var provider);
        RegisterTrustedWorktree(provider);

        var result = await broker.ExecuteAsync(new CommandExecutionRequest
        {
            RepositoryId = "test-repo",
            WorktreePath = _worktree,
            Program = "pnpm",
            Arguments = ["install"],
            ManifestFingerprintJson = ManifestFingerprint.ToJson(baseline),
        }, CancellationToken.None);

        Assert.False(result.Allowed);
        Assert.True(result.RequiresApproval);
        Assert.Contains("project.csproj.nuget.g.props", result.DenyReason);
    }

    /// <summary>R3 punto 2: 'Package.json' (maiuscole) deve essere riconosciuto come manifest esattamente come 'package.json' — confronto dei nomi senza distinzione di maiuscole.</summary>
    [Fact]
    public void Package_json_con_maiuscole_e_riconosciuto_come_manifest()
    {
        Assert.True(ManifestFingerprint.IsManifestFileName("Package.json"));
        Assert.True(ManifestFingerprint.IsManifestFileName("PACKAGE.JSON"));
        Assert.True(ManifestFingerprint.IsManifestFileName("NuGet.Config")); // variante Windows/.NET comune, non solo 'nuget.config'.

        File.WriteAllText(Path.Combine(_worktree, "Package.json"), "{}");
        var fingerprint = ManifestFingerprint.Compute(_worktree);
        Assert.Contains("Package.json", fingerprint.Keys);
    }

    /// <summary>R3 (elenco esteso del contratto, invariante gia' testato per il vecchio controllo): un manifest in una sottocartella del monorepo (es. 'apps/web/package.json') conta comunque — il confronto e' sul NOME, non sulla posizione.</summary>
    [Fact]
    public void Manifest_aggiunto_in_sottocartella_viene_rilevato()
    {
        var baseline = ManifestFingerprint.Compute(_worktree);
        Assert.Empty(baseline);

        var subDir = Path.Combine(_worktree, "apps", "web");
        Directory.CreateDirectory(subDir);
        File.WriteAllText(Path.Combine(subDir, "package.json"), "{\"name\":\"web\"}");

        var current = ManifestFingerprint.Compute(_worktree);
        var changes = ManifestFingerprint.Diff(baseline, current);

        Assert.Contains(changes, c => c.Contains("apps/web/package.json") && c.Contains("aggiunto"));
    }

    /// <summary>R3 punto 3: senza impronta base registrata per la missione, l'install e' NEGATO — mai saltato come accadeva prima quando 'BaseSha' mancava.</summary>
    [Fact]
    public async Task Senza_impronta_base_install_e_negato_mai_saltato()
    {
        var broker = BuildSandboxedBroker(InstallConfig(), out var provider);
        RegisterTrustedWorktree(provider);

        var result = await broker.ExecuteAsync(new CommandExecutionRequest
        {
            RepositoryId = "test-repo",
            WorktreePath = _worktree,
            Program = "pnpm",
            Arguments = ["install"],
            ManifestFingerprintJson = null,
        }, CancellationToken.None);

        Assert.False(result.Allowed);
        Assert.True(result.RequiresApproval);
    }

    // === Requisito 6 (REVIEW3 R2) — loader normalizzato ====================

    /// <summary>R2: una voce 'Git.exe' (non nella forma normalizzata 'git') e' rifiutata dal LOADER, non solo dal Matcher — mai caricata, quindi non puo' bypassare i controlli specifici di git (sottocomandi vietati, GitHardening) che il Matcher/Broker applicano solo al nome canonico.</summary>
    [Theory]
    [InlineData("Git.exe")]
    [InlineData("GIT.EXE")]
    [InlineData("Git")]
    [InlineData("Dotnet")]
    [InlineData("dotnet.exe")]
    public void Voce_non_normalizzata_e_rifiutata_dal_loader(string program)
    {
        var json = $$"""
            {
              "schemaVersion": "1.0",
              "repositories": [
                {
                  "repositoryId": "test-repo",
                  "commands": [
                    { "program": "{{program}}", "args": ["status"] }
                  ]
                }
              ]
            }
            """;

        var ex = Assert.Throws<InvalidOperationException>(() => CommandAllowlistLoader.Parse(json));
        Assert.Contains("forma normalizzata", ex.Message);
    }

    // === T-061 REVIEW4 M2-rev4 — repositoryId non validato ===================

    /// <summary>M2-rev4 (MINORE, difesa in profondita'): 'repositoryId' finisce sia in un percorso di filesystem (cartella di quarantena) sia nel comando di import mostrato al proprietario — un valore con '/', '..' o '"' non deve mai essere caricato, anche se la fonte (configurazione del proprietario) e' fidata.</summary>
    [Theory]
    [InlineData("../fuori")]
    [InlineData("a/b")]
    [InlineData("con\"virgolette")]
    [InlineData("")]
    public void RepositoryId_non_valido_e_rifiutato_dal_loader(string repositoryId)
    {
        var escapedRepositoryId = repositoryId.Replace("\"", "\\\"", StringComparison.Ordinal);
        var json = $$"""
            {
              "schemaVersion": "1.0",
              "repositories": [
                {
                  "repositoryId": "{{escapedRepositoryId}}",
                  "commands": [
                    { "program": "git", "args": ["status"] }
                  ]
                }
              ]
            }
            """;

        var ex = Assert.Throws<InvalidOperationException>(() => CommandAllowlistLoader.Parse(json));
        Assert.Contains("repositoryId", ex.Message);
    }

    /// <summary>Controprova: un 'repositoryId' normale (lettere/cifre/'-'/'_'/'.') resta caricabile — la validazione non deve negare la forma legittima gia' usata da ogni configurazione esistente.</summary>
    [Fact]
    public void RepositoryId_valido_resta_caricabile()
    {
        const string json = """
            {
              "schemaVersion": "1.0",
              "repositories": [
                {
                  "repositoryId": "ryzhuk-assistant.v2_test",
                  "commands": [
                    { "program": "git", "args": ["status"] }
                  ]
                }
              ]
            }
            """;

        var config = CommandAllowlistLoader.Parse(json);
        Assert.Contains(config.Repositories, r => r.RepositoryId == "ryzhuk-assistant.v2_test");
    }

    // === Requisito 7 (REVIEW3 R4) — worktree compromesso ====================

    /// <summary>R4: un worktree gia' contrassegnato compromesso (MarkCompromised) resta bloccato anche per un comando IN SANDBOX — prima della correzione questo ramo non passava affatto dal controllo di registrazione/compromissione e sarebbe ripartito libero.</summary>
    [Fact]
    public async Task Comando_in_sandbox_su_worktree_compromesso_e_negato()
    {
        var config = new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories = [new CommandAllowlistRepository
            {
                RepositoryId = "test-repo",
                ContainerImage = "node@sha256:5555555555555555555555555555555555555555555555555555555555555555",
                Commands = [new CommandAllowlistEntry { Program = "pnpm", Args = ["test"], Sandbox = "container" }],
            }],
        };
        var broker = BuildSandboxedBroker(config, out var provider);
        RegisterTrustedWorktree(provider);
        provider.MarkCompromised(_worktree);

        var result = await broker.ExecuteAsync(new CommandExecutionRequest
        {
            RepositoryId = "test-repo",
            WorktreePath = _worktree,
            Program = "pnpm",
            Arguments = ["test"],
        }, CancellationToken.None);

        Assert.False(result.Allowed);
        Assert.True(result.SecurityIncident);
    }

    private sealed class AlwaysSucceedsSandbox : IExecutionSandbox
    {
        public Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct) =>
            Task.FromResult(new SandboxExecutionResult(true, 0, "ok", "", TimeSpan.FromMilliseconds(1), null, ["run", "--rm", request.Image]));
    }
}
