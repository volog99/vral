using Ryzhuk.Assistant.Core.Broker;
using Xunit;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// Schema command-allowlist 1.2 con Docker REALE (saltati con motivo dove Docker manca
/// o il motore non e' Linux, vedi <see cref="DockerAvailability"/>): un servizio
/// PostgreSQL fissato per digest e' raggiungibile per nome dal comando sulla rete interna
/// della missione, la rete non ha uscita, la seconda richiesta riusa il servizio, dopo
/// <see cref="DockerSandbox.ReleaseAsync"/> contenitori e rete non esistono piu'.
/// </summary>
[Trait("Category", "Slow")]
public sealed class SandboxServicesDockerIntegrationTests : IAsyncLifetime
{
    /// <summary>postgres:16-alpine fissato per digest (verificato con 'docker pull' il 2026-09-29).</summary>
    private const string PostgresImage = "postgres:16-alpine@sha256:721873c34ceb9f8d8fc265984940dc982404c105f19ad51be9fdc5970a6080ea";

    private readonly string _worktree = Path.Combine(Path.GetTempPath(), "rzt-svc-it-" + Guid.NewGuid());

    /// <summary>Archivio proprio del test: nessuna interferenza con altre istanze/test (pulizia per etichetta).</summary>
    private readonly string _archive = "rzt-svc-" + Guid.NewGuid().ToString("N")[..12];

    private DockerSandbox _sandbox = null!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_worktree);
        RunProcess("git", _worktree, "init", "-q", "-b", "main");
        _sandbox = new DockerSandbox(archiveLabel: _archive);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (DockerAvailability.IsAvailable(out _))
        {
            await _sandbox.ReleaseAsync(_worktree, CancellationToken.None);
        }

        TestDirectories.DeleteRecursive(_worktree);
    }

    private SandboxExecutionRequest Request(params string[] shellScript) => new()
    {
        Image = PostgresImage,
        WorkingDirectory = _worktree,
        Program = "/bin/sh",
        Arguments = ["-c", string.Join('\n', shellScript)],
        Timeout = TimeSpan.FromSeconds(60),
        Environment = new Dictionary<string, string> { ["PGCONNECT_TIMEOUT"] = "5" },
        Services =
        [
            new SandboxServiceSpec
            {
                Name = "postgres",
                Image = PostgresImage,
                Environment = new Dictionary<string, string> { ["POSTGRES_PASSWORD"] = "postgres" },
                ReadinessCommand = ["pg_isready", "-h", "127.0.0.1", "-U", "postgres"],
                ReadinessTimeout = TimeSpan.FromSeconds(90),
            },
        ],
    };

    [SkippableFact]
    public async Task Servizio_postgres_raggiungibile_rete_senza_uscita_riuso_e_rilascio()
    {
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"Docker non disponibile in questo ambiente: {dockerReason}");

        var network = DockerSandbox.MissionNetworkName(_worktree, _archive);
        var serviceContainer = DockerSandbox.ServiceContainerName(network, "postgres");

        // 1) Il comando raggiunge il servizio per nome e l'ambiente dichiarato arriva.
        var first = await _sandbox.RunAsync(Request("pg_isready -h postgres -U postgres && echo TIMEOUT=$PGCONNECT_TIMEOUT"), CancellationToken.None);
        AssertRan(first);
        Assert.Contains("accepting connections", first.Stdout);
        Assert.Contains("TIMEOUT=5", first.Stdout);
        Assert.Contains(first.ServiceDockerArgs!, step => step[0] == "run" && step[1] == "-d");
        var firstId = Inspect("container", "{{.Id}}", serviceContainer);

        // 2) Rete interna: dichiarata --internal e nessuna uscita reale (IP diretto, niente DNS).
        Assert.Equal("true", Inspect("network", "{{.Internal}}", network));
        var noEgress = await _sandbox.RunAsync(Request("wget -q -T 3 -O /dev/null http://1.1.1.1/ >/dev/null 2>&1 && echo RETE-RAGGIUNTA || echo NESSUNA-RETE"), CancellationToken.None);
        AssertRan(noEgress);
        Assert.Contains("NESSUNA-RETE", noEgress.Stdout);
        Assert.DoesNotContain("RETE-RAGGIUNTA", noEgress.Stdout);

        // 3) La seconda (e terza) richiesta della stessa missione riusa il servizio.
        Assert.DoesNotContain(noEgress.ServiceDockerArgs!, step => step[0] == "run");
        Assert.Equal(firstId, Inspect("container", "{{.Id}}", serviceContainer));

        // 4) Dopo il rilascio non esistono piu' ne' il servizio ne' la rete.
        await _sandbox.ReleaseAsync(_worktree, CancellationToken.None);
        Assert.Null(Inspect("container", "{{.Id}}", serviceContainer));
        Assert.Null(Inspect("network", "{{.Id}}", network));
    }

    private static void AssertRan(SandboxExecutionResult result)
    {
        Assert.True(result.Started, $"comando non partito: {result.Error}");
        Assert.True(result.ExitCode == 0, $"exit {result.ExitCode}, stderr: {result.Stderr}, errore: {result.Error}");
    }

    /// <summary><c>docker &lt;kind&gt; inspect</c>: il valore formattato, o <c>null</c> se l'oggetto non esiste.</summary>
    private static string? Inspect(string kind, string format, string name)
    {
        var (exit, stdout) = RunProcess("docker", Path.GetTempPath(), kind, "inspect", "--format", format, name);
        return exit == 0 ? stdout.Trim() : null;
    }

    private static (int ExitCode, string Stdout) RunProcess(string program, string cwd, params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(program) { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = System.Diagnostics.Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (program == "git" && p.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} fallito");
        }

        return (p.ExitCode, stdout);
    }
}
