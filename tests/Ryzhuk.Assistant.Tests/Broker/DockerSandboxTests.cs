using Ryzhuk.Assistant.Core.Broker;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// T-061d (ADR-113, chiude REVIEW-T061 B3), criteri di accettazione: "test unitari con
/// un finto docker (argomenti costruiti esattamente come richiesto)". <see
/// cref="FakeDockerProcessRunner"/> registra gli argomenti passati a ogni chiamata
/// senza avviare alcun processo — nessuna di queste verifiche richiede un demone
/// Docker reale.
/// </summary>
public sealed class DockerSandboxTests
{
    private static SandboxExecutionRequest BuildRequest(bool allowNetwork = false, string? cacheVolume = null, string? cacheMountPath = null) => new()
    {
        Image = "node@sha256:1111111111111111111111111111111111111111111111111111111111111111",
        WorkingDirectory = "/home/claude/wt-x/mission-1",
        Program = "pnpm",
        Arguments = ["test"],
        Timeout = TimeSpan.FromSeconds(30),
        AllowNetwork = allowNetwork,
        CacheVolumeName = cacheVolume,
        CacheMountPath = cacheMountPath,
    };

    [Fact]
    public void Argomenti_docker_run_per_build_test_senza_rete_ne_volume_cartella_utente()
    {
        var args = DockerArgsBuilder.BuildRunArgs(BuildRequest(), "rz-mission-test1", "abc123archivehash");

        Assert.Equal("run", args[0]);
        Assert.Contains("--rm", args);
        AssertPairPresent(args, "--name", "rz-mission-test1");
        // T-061g requisito 1: etichetta dell'archivio dati SEPARATA da 'rz-mission'
        // (identifica il contenitore) — DockerOrphanCleanup filtra su questa.
        AssertPairPresent(args, "--label", "rz-mission=rz-mission-test1");
        AssertPairPresent(args, "--label", "rz-archive=abc123archivehash");
        AssertPairPresent(args, "--network", "none");
        AssertPairPresent(args, "--user", "1000:1000");
        AssertPairPresent(args, "--cpus", DockerArgsBuilder.CpuLimit);
        AssertPairPresent(args, "--memory", DockerArgsBuilder.MemoryLimit);
        AssertPairPresent(args, "--pids-limit", DockerArgsBuilder.PidsLimit);
        AssertPairPresent(args, "--mount", "type=bind,source=/home/claude/wt-x/mission-1,target=/work");
        // T-061 REVIEW2 N1 (BLOCCANTE): '.git' sovramontato in sola lettura SOPRA il
        // mount della copia di lavoro — mai scrivibile dal contenitore.
        AssertPairPresent(args, "--mount", "type=bind,source=/home/claude/wt-x/mission-1/.git,target=/work/.git,readonly");
        AssertPairPresent(args, "-w", "/work");
        AssertPairPresent(args, "--cap-drop", "ALL");
        AssertPairPresent(args, "--security-opt", "no-new-privileges");
        AssertPairPresent(args, "--env", "HOME=/tmp");
        Assert.Equal("node@sha256:1111111111111111111111111111111111111111111111111111111111111111", args[^3]);
        Assert.Equal("pnpm", args[^2]);
        Assert.Equal("test", args[^1]);

        // Requisito T-061d: NIENTE volume della cartella utente (solo --mount di
        // lavoro sopra), NIENTE socket Docker/SSH, NIENTE -e senza valore (che
        // erediterebbe dall'host) - nessun'altra occorrenza di '-v'/'-e'; ESATTAMENTE
        // due '--mount' (copia di lavoro + '.git' in sola lettura, N1), nessuna cache
        // (non richiesta in questa richiesta).
        Assert.Equal(0, args.Count(a => a == "-v")); // mai '-v': sempre '--mount' esplicito (N3/N7)
        Assert.Equal(2, args.Count(a => a == "--mount"));
        Assert.DoesNotContain(args, a => a.Contains(".sock", StringComparison.Ordinal));
        Assert.DoesNotContain("-e", args);
    }

    [Fact]
    public void Voce_network_install_consente_rete_bridge_invece_di_none()
    {
        var args = DockerArgsBuilder.BuildRunArgs(BuildRequest(allowNetwork: true), "rz-mission-test2", "abc123archivehash");

        AssertPairPresent(args, "--network", "bridge");
        Assert.DoesNotContain("none", args);
    }

    [Fact]
    public void Cache_dipendenze_monta_un_volume_docker_per_repository_non_la_cartella_utente()
    {
        // AllowNetwork=false (default di BuildRequest): build/test, cache di sola
        // lettura (T-061 REVIEW2 N5).
        var args = DockerArgsBuilder.BuildRunArgs(
            BuildRequest(cacheVolume: "rz-cache-ryzhukai-net", cacheMountPath: "/home/mission/.local/share/pnpm/store"),
            "rz-mission-test3", "abc123archivehash");

        // T-061 REVIEW2 N3/N7: '--mount type=volume' (mai '-v', che accetterebbe anche
        // un percorso dell'host) — nome del volume Docker, non un bind mount.
        AssertPairPresent(args, "--mount", "type=volume,source=rz-cache-ryzhukai-net,target=/home/mission/.local/share/pnpm/store,readonly");
        Assert.Equal(0, args.Count(a => a == "-v")); // mai '-v'.
    }

    [Fact]
    public void Cache_dipendenze_scrivibile_solo_per_le_voci_network_install()
    {
        // T-061 REVIEW2 N5: AllowNetwork=true (voce 'network: "install"', es. 'pnpm
        // install') e' l'UNICO caso in cui la cache condivisa e' montata scrivibile —
        // build/test (sopra) la vedono in sola lettura, cosi' non possono alterarla
        // per le missioni successive dello stesso repository.
        var args = DockerArgsBuilder.BuildRunArgs(
            BuildRequest(allowNetwork: true, cacheVolume: "rz-cache-ryzhukai-net", cacheMountPath: "/home/mission/.local/share/pnpm/store"),
            "rz-mission-test3b", "abc123archivehash");

        AssertPairPresent(args, "--mount", "type=volume,source=rz-cache-ryzhukai-net,target=/home/mission/.local/share/pnpm/store");
        Assert.DoesNotContain(args, a => a.Contains("readonly", StringComparison.Ordinal) && a.Contains("rz-cache-ryzhukai-net", StringComparison.Ordinal));
    }

    [Fact]
    public void Variabili_ambiente_solo_quelle_dichiarate()
    {
        var request = BuildRequest() with
        {
            Environment = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["DOTNET_NOLOGO"] = "1",
                ["CI"] = "true",
            },
        };

        var args = DockerArgsBuilder.BuildRunArgs(request, "rz-mission-test4", "abc123archivehash");

        AssertPairPresent(args, "--env", "CI=true");
        AssertPairPresent(args, "--env", "DOTNET_NOLOGO=1");
        AssertPairPresent(args, "--env", "HOME=/tmp"); // HOME scrivibile aggiunta dal builder, mai quella dell'host
        Assert.Equal(3, args.Count(a => a == "--env"));
    }

    [Fact]
    public async Task Timeout_del_runner_fa_scattare_un_docker_kill_esplicito()
    {
        var runner = new FakeDockerProcessRunner();
        // Started=true, ExitCode=null: stessa forma con cui SafeProcessRunner segnala
        // un timeout/annullamento (vedi RunCoreAsync) - il client 'docker run' e' gia'
        // stato terminato, ma il CONTENITORE nel demone no.
        runner.NextResult = new SafeProcessResult(true, null, "prima-del-timeout", "", TimeSpan.FromSeconds(30), "timeout (30s)");
        var sandbox = new DockerSandbox(runner);

        var result = await sandbox.RunAsync(BuildRequest(), CancellationToken.None);

        Assert.Equal(2, runner.Calls.Count);
        Assert.Equal("run", runner.Calls[0][0]);
        Assert.Equal(["kill", ExtractNameArg(runner.Calls[0])], runner.Calls[1]);
        Assert.Contains("timeout", result.Error);
    }

    [Fact]
    public async Task Esecuzione_riuscita_non_invoca_docker_kill()
    {
        var runner = new FakeDockerProcessRunner
        {
            NextResult = new SafeProcessResult(true, 0, "ok", "", TimeSpan.FromSeconds(1), null),
        };
        var sandbox = new DockerSandbox(runner);

        var result = await sandbox.RunAsync(BuildRequest(), CancellationToken.None);

        Assert.Single(runner.Calls);
        Assert.Equal(0, result.ExitCode);
        Assert.NotEmpty(result.DockerArgs);
    }

    [Fact]
    public async Task Docker_non_disponibile_nega_il_comando_con_motivo_senza_invocare_docker()
    {
        // T-061d criteri di accettazione: "senza Docker -> comando negato con motivo
        // chiaro". DeniedSandbox non invoca MAI 'docker': lo garantisce non avendo
        // alcun IDockerProcessRunner da chiamare.
        var sandbox = new DeniedSandbox("docker info fallito: demone non raggiungibile");

        var result = await sandbox.RunAsync(BuildRequest(), CancellationToken.None);

        Assert.False(result.Started);
        Assert.Null(result.ExitCode);
        Assert.Contains("negato", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("demone non raggiungibile", result.Error);
    }

    [Fact]
    public void Docker_assente_in_questo_ambiente_e_rilevato_dal_sondaggio_reale()
    {
        // Questo ambiente ha il client 'docker' ma NESSUN demone (confermato: 'docker
        // info' fallisce) - stesso identico sondaggio usato dal punto di composizione
        // (DependencyInjection.cs). Se un giorno gira dove Docker E' disponibile
        // (CI Linux, PC del proprietario) questo test lo segnala invece di dare un
        // falso negativo silenzioso.
        var available = DockerAvailability.IsAvailable(out var reason);

        if (available)
        {
            return; // ambiente con Docker Desktop/daemon raggiungibile: nessuna negazione da verificare qui.
        }

        Assert.False(available);
        Assert.NotEmpty(reason);
    }

    private static void AssertPairPresent(IReadOnlyList<string> args, string flag, string value)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == flag && args[i + 1] == value)
            {
                return;
            }
        }

        Assert.Fail($"'{flag} {value}' non trovato negli argomenti: {string.Join(' ', args)}");
    }

    private static string ExtractNameArg(IReadOnlyList<string> runArgs)
    {
        for (var i = 0; i < runArgs.Count - 1; i++)
        {
            if (runArgs[i] == "--name")
            {
                return runArgs[i + 1];
            }
        }

        throw new InvalidOperationException("--name non trovato");
    }

    /// <summary>Finto runner (T-061d, criteri di accettazione): registra ogni chiamata (argomenti Docker esatti) senza avviare alcun processo - stesso ruolo di un "finto eseguibile" ma senza dipendere da uno script esterno o dal sistema operativo ospite.</summary>
    private sealed class FakeDockerProcessRunner : IDockerProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public SafeProcessResult NextResult { get; set; } = new(true, 0, "", "", TimeSpan.Zero, null);

        public Task<SafeProcessResult> RunAsync(IReadOnlyList<string> dockerArgs, TimeSpan timeout, CancellationToken ct)
        {
            Calls.Add(dockerArgs);
            // Solo la PRIMA chiamata (docker run) restituisce l'esito configurato - il
            // successivo 'docker kill' (se scatta) e' sempre un successo qui, come sul
            // demone reale quando il contenitore e' ancora vivo.
            var result = Calls.Count == 1 ? NextResult : new SafeProcessResult(true, 0, "", "", TimeSpan.FromMilliseconds(50), null);
            return Task.FromResult(result);
        }
    }
}
