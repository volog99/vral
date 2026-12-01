using Ryzhuk.Assistant.Core.Broker;
using Xunit;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// T-061d, criteri di accettazione: "test d'integrazione reali con Docker dove
/// disponibile (Linux in CI, PC del proprietario), saltati con motivo dove Docker
/// manca". Qui il vero <see cref="RealDockerProcessRunner"/> (nessun finto) — in
/// questo ambiente (client 'docker' presente, NESSUN demone) ogni test lo rileva via
/// <see cref="DockerAvailability"/> e viene SALTATO davvero (T-061 REVIEW2 N10:
/// <c>[SkippableFact]</c>/<c>Skip.If</c> di Xunit.SkippableFact — xunit 2.x non ha
/// <c>Assert.Skip</c> nativo, quello e' xunit v3 — cosi' il rapporto di 'dotnet test'
/// mostra "Skipped", mai "Passed" per un test che non ha eseguito nulla): gireranno
/// per davvero nella CI Linux e sul PC del proprietario con Docker Desktop (WSL2).
/// </summary>
[Trait("Category", "Slow")]
public sealed class DockerSandboxIntegrationTests : IDisposable
{
    private readonly string _worktree = Path.Combine(Path.GetTempPath(), "rzt-docker-it-" + Guid.NewGuid());

    // T-061 diagnosi CI (run 36455205489): senza un '.git' reale qui, il mount di sola
    // lettura di DockerArgsBuilder ("--mount type=bind,source=<worktree>/.git,...", difesa
    // N1 contro la riscrittura del repository dal contenitore) punta a un percorso host
    // INESISTENTE — Docker rifiuta un bind mount con sorgente assente PRIMA di avviare il
    // contenitore ("docker run" esce 125, nessun contenitore, stdout vuoto): esattamente
    // il sintomo osservato (3 test rossi con stringa vuota/ExitCode 125). In produzione
    // questo scenario non si presenta mai: DockerSandbox gira sempre su un worktree creato
    // da GitWorktreeManager, che e' SEMPRE un vero repository git. Si inizializza quindi un
    // repository vero anche qui (nessuna protezione rimossa: il mount readonly del '.git'
    // resta, ora ha semplicemente una sorgente che esiste davvero, come nel caso reale).
    public DockerSandboxIntegrationTests()
    {
        Directory.CreateDirectory(_worktree);
        RunGit(_worktree, "init", "-q", "-b", "main");
        RunGit(_worktree, "config", "user.email", "test@example.com");
        RunGit(_worktree, "config", "user.name", "Test");
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_worktree);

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

    /// <summary>Percorso DENTRO il contenitore di uno script scritto nel worktree host (vedi <see cref="DockerArgsBuilder.ContainerWorkDir"/>) — mai il percorso host, che non esiste nel filesystem del contenitore.</summary>
    private static string ContainerScriptPath(string script) => DockerArgsBuilder.ContainerWorkDir + "/" + script;

    /// <summary>
    /// T-061 diagnosi CI (run 36455205489): quando il demone Docker RIFIUTA "docker run"
    /// prima di eseguire qualunque cosa nel contenitore (exit 125 — mount non valido,
    /// immagine non risolvibile, ecc.), <see cref="SandboxExecutionResult.Started"/> resta
    /// <c>true</c> (il processo CLIENTE 'docker' e' partito) ma stdout e' vuoto: un
    /// <c>Assert.Contains</c> a valle fallisce con un messaggio muto ("Not found in: \"\"")
    /// che obbliga a riscaricare i log della CI per capire il motivo. Si fa emergere qui lo
    /// stderr del client Docker (troncato, redatto quanto basta per restare nell'evidenza
    /// del test) cosi' un 125 si spiega da solo nel log di 'dotnet test'.
    /// </summary>
    private static void AssertContainerRanSuccessfully(SandboxExecutionResult result)
    {
        Assert.True(result.Started, $"'docker run' non e' nemmeno partito come processo: {result.Error}");
        if (result.ExitCode is not (null or 0))
        {
            var stderr = result.Stderr.Length > 2000 ? result.Stderr[..2000] + "…(troncato)" : result.Stderr;
            Assert.Fail($"'docker run' rifiutato dal demone (exit {result.ExitCode}) prima di eseguire alcun comando nel contenitore — stderr: {stderr}");
        }
    }

    [SkippableFact]
    public async Task Build_dentro_il_contenitore_non_ha_rete()
    {
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"Docker non disponibile in questo ambiente: {dockerReason}");

        var script = "print-net.sh";
        var scriptPath = Path.Combine(_worktree, script);
        File.WriteAllText(scriptPath, "#!/bin/sh\nwget -q -T 3 -O- https://example.com > /dev/null 2>&1 && echo RETE-RAGGIUNTA || echo NESSUNA-RETE\n");

        var sandbox = new DockerSandbox();
        var result = await sandbox.RunAsync(new SandboxExecutionRequest
        {
            Image = "node:22-alpine",
            WorkingDirectory = _worktree,
            Program = "/bin/sh",
            // Bug preesistente scoperto verificando il fix con un vero demone Docker: lo
            // script va indicato con il percorso DENTRO il contenitore (DockerArgsBuilder
            // monta il worktree su ContainerWorkDir="/work", mai al percorso host) — un
            // percorso host qui fa fallire '/bin/sh' con "No such file or directory"
            // (exit 2), mascherato finora dal fallimento precedente del mount '.git' (che
            // impediva a 'docker run' di arrivare persino a lanciare la shell).
            Arguments = [ContainerScriptPath(script)],
            Timeout = TimeSpan.FromSeconds(30),
            AllowNetwork = false,
        }, CancellationToken.None);

        AssertContainerRanSuccessfully(result);
        Assert.Contains("NESSUNA-RETE", result.Stdout);
        Assert.DoesNotContain("RETE-RAGGIUNTA", result.Stdout);
    }

    [SkippableFact]
    public async Task Nessuna_variabile_segreta_dell_host_e_visibile_nel_contenitore()
    {
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"Docker non disponibile in questo ambiente: {dockerReason}");

        Environment.SetEnvironmentVariable("RZT_SEGRETO_HOST", "non-deve-comparire-mai");
        try
        {
            var script = "print-env.sh";
            var scriptPath = Path.Combine(_worktree, script);
            File.WriteAllText(scriptPath, "#!/bin/sh\nenv\n");
    
            var sandbox = new DockerSandbox();
            var result = await sandbox.RunAsync(new SandboxExecutionRequest
            {
                Image = "node:22-alpine",
                WorkingDirectory = _worktree,
                Program = "/bin/sh",
                Arguments = [ContainerScriptPath(script)],
                Timeout = TimeSpan.FromSeconds(30),
                AllowNetwork = false,
            }, CancellationToken.None);

            AssertContainerRanSuccessfully(result);
            Assert.DoesNotContain("RZT_SEGRETO_HOST", result.Stdout);
            Assert.DoesNotContain("non-deve-comparire-mai", result.Stdout);
        }
        finally
        {
            Environment.SetEnvironmentVariable("RZT_SEGRETO_HOST", null);
        }
    }

    [SkippableFact]
    public async Task Nessun_file_fuori_dalla_copia_di_lavoro_e_scrivibile()
    {
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"Docker non disponibile in questo ambiente: {dockerReason}");

        var script = "prova-scrittura.sh";
        var scriptPath = Path.Combine(_worktree, script);
        File.WriteAllText(scriptPath, "#!/bin/sh\ntouch /etc/rzt-scrittura-vietata 2>&1 && echo SCRITTURA-RIUSCITA || echo SCRITTURA-NEGATA\n");

        var sandbox = new DockerSandbox();
        var result = await sandbox.RunAsync(new SandboxExecutionRequest
        {
            Image = "node:22-alpine",
            WorkingDirectory = _worktree,
            Program = "/bin/sh",
            Arguments = [ContainerScriptPath(script)],
            Timeout = TimeSpan.FromSeconds(30),
            AllowNetwork = false,
        }, CancellationToken.None);

        AssertContainerRanSuccessfully(result);
        Assert.Contains("SCRITTURA-NEGATA", result.Stdout);
    }

    [SkippableFact]
    public async Task Timeout_termina_davvero_il_contenitore_con_docker_kill()
    {
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"Docker non disponibile in questo ambiente: {dockerReason}");

        var sandbox = new DockerSandbox();
        var result = await sandbox.RunAsync(new SandboxExecutionRequest
        {
            Image = "node:22-alpine",
            WorkingDirectory = _worktree,
            Program = "/bin/sh",
            Arguments = ["-c", "sleep 60"],
            Timeout = TimeSpan.FromSeconds(3),
            AllowNetwork = false,
        }, CancellationToken.None);

        // Stesso controllo diagnostico degli altri test: se 'docker run' viene rifiutato
        // subito (exit 125) invece di andare davvero in timeout, lo stderr del client
        // Docker compare qui invece di un 'Assert.Null' muto con solo "Actual: 125".
        AssertContainerRanSuccessfully(result);
        Assert.Null(result.ExitCode);
        Assert.NotNull(result.Error);
    }
}
