using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// T-061d (ADR-113, chiude REVIEW-T061 B3): il Command Broker instrada a <see
/// cref="IExecutionSandbox"/> i comandi che eseguono codice del repository
/// (<see cref="ProgramsRequiringContainerSandbox"/>), non piu' direttamente sull'host.
/// </summary>
public sealed class CommandBrokerSandboxTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rzt-broker-sbx-data-" + Guid.NewGuid());
    private readonly string _worktree = Path.Combine(Path.GetTempPath(), "rzt-broker-sbx-wt-" + Guid.NewGuid());

    public CommandBrokerSandboxTests() => Directory.CreateDirectory(_worktree);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_worktree);
        TestDirectories.DeleteRecursive(_dataRoot);
    }

    /// <summary>T-061f REVIEW3 R4: OGNI comando in sandbox richiede ora un worktree REGISTRATO come attendibile (non solo "non compromesso") — stesso pattern di <c>Git_status_resta_sull_host_anche_con_sandbox_configurato</c> sotto (file '.git' reale + impronta registrata), cosi' anche i test che instradano a <see cref="IExecutionSandbox"/> passano questo controllo.</summary>
    private CommandBroker BuildBroker(CommandAllowlistConfig config, IExecutionSandbox sandbox)
    {
        var paths = new AssistantDataPaths(_dataRoot);
        var audit = new AuditLedger(paths);
        var redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));
        var provider = new CommandAllowlistProvider(config);
        provider.RegisterTrustedClone(_worktree);
        return new CommandBroker(provider, redactor, audit, paths, sandbox);
    }

    [Fact]
    public async Task Dotnet_build_senza_sandbox_nell_elenco_e_negato_anche_con_docker_disponibile()
    {
        // Un elenco 1.0 (senza 'sandbox') resta VALIDO da caricare (compatibilita'
        // dichiarata), ma un programma che esegue codice del repository senza
        // "sandbox": "container" e' negato dal Matcher - PRIMA ancora di interrogare
        // IExecutionSandbox (qui un finto sandbox che farebbe fallire il test se
        // interpellato, a riprova che non lo e' mai).
        var config = new CommandAllowlistConfig
        {
            SchemaVersion = "1.0",
            Repositories = [new CommandAllowlistRepository
            {
                RepositoryId = "test-repo",
                Commands = [new CommandAllowlistEntry { Program = "dotnet", Args = ["build"] }],
            }],
        };
        var broker = BuildBroker(config, new NeverCalledSandbox());

        var result = await broker.ExecuteAsync(new CommandExecutionRequest
        {
            RepositoryId = "test-repo",
            WorktreePath = _worktree,
            Program = "dotnet",
            Arguments = ["build"],
        }, CancellationToken.None);

        Assert.False(result.Allowed);
        Assert.Contains("sandbox", result.DenyReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Dotnet_build_con_sandbox_container_ma_senza_containerImage_e_negato()
    {
        var config = new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories = [new CommandAllowlistRepository
            {
                RepositoryId = "test-repo",
                // Nessuna ContainerImage dichiarata: configurazione incompleta.
                Commands = [new CommandAllowlistEntry { Program = "dotnet", Args = ["build"], Sandbox = "container" }],
            }],
        };
        var broker = BuildBroker(config, new NeverCalledSandbox());

        var result = await broker.ExecuteAsync(new CommandExecutionRequest
        {
            RepositoryId = "test-repo",
            WorktreePath = _worktree,
            Program = "dotnet",
            Arguments = ["build"],
        }, CancellationToken.None);

        Assert.False(result.Allowed);
        Assert.Contains("containerImage", result.DenyReason);
    }

    [Fact]
    public async Task Dotnet_build_con_sandbox_container_instrada_a_IExecutionSandbox_con_immagine_e_argomenti_giusti()
    {
        var config = new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories = [new CommandAllowlistRepository
            {
                RepositoryId = "test-repo",
                ContainerImage = "mcr.microsoft.com/dotnet/sdk@sha256:2222222222222222222222222222222222222222222222222222222222222222",
                Commands = [new CommandAllowlistEntry { Program = "dotnet", Args = ["build"], Sandbox = "container" }],
            }],
        };
        var fake = new RecordingSandbox();
        var broker = BuildBroker(config, fake);

        var result = await broker.ExecuteAsync(new CommandExecutionRequest
        {
            RepositoryId = "test-repo",
            WorktreePath = _worktree,
            Program = "dotnet",
            Arguments = ["build"],
            Timeout = TimeSpan.FromSeconds(42),
        }, CancellationToken.None);

        Assert.True(result.Allowed);
        Assert.True(result.Success);
        Assert.NotNull(fake.LastRequest);
        Assert.Equal("mcr.microsoft.com/dotnet/sdk@sha256:2222222222222222222222222222222222222222222222222222222222222222", fake.LastRequest!.Image);
        Assert.Equal("dotnet", fake.LastRequest.Program);
        Assert.Equal(["build"], fake.LastRequest.Arguments);
        Assert.False(fake.LastRequest.AllowNetwork); // nessun 'network: install' su questa voce.
        Assert.Equal(TimeSpan.FromSeconds(42), fake.LastRequest.Timeout);
        Assert.Contains("image=", result.EvidenceLine); // requisito 4: evidenza include l'immagine del sandbox.
    }

    [Fact]
    public async Task Voce_network_install_consente_rete_al_sandbox()
    {
        var config = new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories = [new CommandAllowlistRepository
            {
                RepositoryId = "test-repo",
                ContainerImage = "node@sha256:3333333333333333333333333333333333333333333333333333333333333333",
                Commands = [new CommandAllowlistEntry { Program = "pnpm", Args = ["install", "--frozen-lockfile"], Sandbox = "container", Network = "install" }],
            }],
        };
        var fake = new RecordingSandbox();
        var broker = BuildBroker(config, fake);

        var result = await broker.ExecuteAsync(new CommandExecutionRequest
        {
            RepositoryId = "test-repo",
            WorktreePath = _worktree,
            Program = "pnpm",
            Arguments = ["install", "--frozen-lockfile"],
            // T-061f REVIEW3 R3: 'network: "install"' richiede ORA una baseline
            // dell'impronta manifest registrata (mai saltato) — "{}" perche' il
            // worktree di test non contiene alcun manifest, quindi la baseline
            // vuota corrisponde all'impronta corrente (nessuna differenza).
            ManifestFingerprintJson = "{}",
        }, CancellationToken.None);

        Assert.True(result.Allowed);
        Assert.True(fake.LastRequest!.AllowNetwork);
    }

    [Fact]
    public async Task Git_senza_sandbox_container_e_negato_ProgramsAllowedOnHost_vuoto()
    {
        // T-061h requisito 2 (ADR-114): ProgramsAllowedOnHost e' ora VUOTO in
        // produzione — 'git' NON gira piu' sull'host a prescindere dalla voce
        // dell'elenco (comportamento invertito rispetto a prima di T-061h, quando
        // 'git' era l'UNICO programma ammesso sull'host: vedi il commento rimosso su
        // ProgramsAllowedOnHost). Una voce 'git' SENZA "sandbox": "container" e' ora
        // negata dal Matcher stesso, PRIMA di interpellare IExecutionSandbox (finto
        // sandbox che fallirebbe il test se interpellato, a riprova che non lo e'
        // mai) — l'unico modo per una missione di eseguire 'git' resta la voce
        // dichiarata "sandbox": "container" (vedi CommandBrokerTests.
        // Comando_consentito_con_forma_esatta_viene_eseguito).
        var config = new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories = [new CommandAllowlistRepository
            {
                RepositoryId = "test-repo",
                Commands = [new CommandAllowlistEntry { Program = "git", Args = ["status"] }],
            }],
        };
        var provider = new CommandAllowlistProvider(config);
        var paths = new AssistantDataPaths(_dataRoot);
        var audit = new AuditLedger(paths);
        var redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));
        var broker = new CommandBroker(provider, redactor, audit, paths, new NeverCalledSandbox());
        provider.RegisterTrustedClone(_worktree);

        var result = await broker.ExecuteAsync(new CommandExecutionRequest
        {
            RepositoryId = "test-repo",
            WorktreePath = _worktree,
            Program = "git",
            Arguments = ["status"],
        }, CancellationToken.None);

        Assert.False(result.Allowed);
    }

    private sealed class NeverCalledSandbox : IExecutionSandbox
    {
        public Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct) =>
            throw new InvalidOperationException("IExecutionSandbox non doveva essere interpellato per questo comando");
    }

    private sealed class RecordingSandbox : IExecutionSandbox
    {
        public SandboxExecutionRequest? LastRequest { get; private set; }

        public Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct)
        {
            LastRequest = request;
            return Task.FromResult(new SandboxExecutionResult(true, 0, "ok", "", TimeSpan.FromSeconds(1), null, ["run", "--rm", request.Image]));
        }
    }
}
