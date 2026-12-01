using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Xunit;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// Schema command-allowlist 1.2 (incarico SVC): immagine locale per ID, timeout per voce,
/// ambiente del repository, servizi su rete Docker interna per missione, rilascio. Tutto
/// con un finto docker: nessun demone richiesto (i test con Docker reale sono in
/// <see cref="SandboxServicesDockerIntegrationTests"/>).
/// </summary>
public sealed class SandboxServicesTests : IDisposable
{
    private const string Digest = "sha256:1111111111111111111111111111111111111111111111111111111111111111";
    private const string PgImage = "postgres:16-alpine@" + Digest;

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rzt-svc-data-" + Guid.NewGuid());
    private readonly string _worktree = Path.Combine(Path.GetTempPath(), "rzt-svc-wt-" + Guid.NewGuid());

    public SandboxServicesTests() => Directory.CreateDirectory(_worktree);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_worktree);
        TestDirectories.DeleteRecursive(_dataRoot);
    }

    // ---------- Loader: validazione dei campi 1.2 ----------

    private static JsonObject ValidRepo() => new()
    {
        ["repositoryId"] = "ryzhukai-net",
        ["containerImage"] = "node:22@" + Digest,
        ["containerEnvironment"] = new JsonObject { ["NODE_ENV"] = "test", ["DATABASE_URL"] = "postgres://postgres:postgres@postgres:5432/test" },
        ["containerServices"] = new JsonArray(new JsonObject
        {
            ["name"] = "postgres",
            ["image"] = PgImage,
            ["environment"] = new JsonObject { ["POSTGRES_PASSWORD"] = "postgres", ["POSTGRES_DB"] = "test" },
            ["readinessCommand"] = new JsonArray("pg_isready", "-U", "postgres"),
            ["readinessTimeoutSeconds"] = 60,
        }),
        ["commands"] = new JsonArray(
            new JsonObject { ["program"] = "pnpm", ["args"] = new JsonArray("install", "--frozen-lockfile"), ["sandbox"] = "container", ["network"] = "install", ["timeoutSeconds"] = 900 },
            new JsonObject { ["program"] = "pnpm", ["args"] = new JsonArray("test"), ["sandbox"] = "container", ["timeoutSeconds"] = 1800, ["services"] = new JsonArray("postgres") }),
    };

    private static CommandAllowlistConfig Load(JsonObject repo, string version = "1.2") =>
        CommandAllowlistLoader.Parse(new JsonObject { ["schemaVersion"] = version, ["repositories"] = new JsonArray(repo) }.ToJsonString());

    private static void AssertInvalid(Action<JsonObject> mutate, string expectedFragment)
    {
        var repo = ValidRepo();
        mutate(repo);
        var ex = Assert.Throws<InvalidOperationException>(() => Load(repo));
        Assert.Contains(expectedFragment, ex.Message, StringComparison.Ordinal);
    }

    private static JsonObject Service(JsonObject repo) => (JsonObject)repo["containerServices"]![0]!;

    private static JsonObject Command(JsonObject repo, int index) => (JsonObject)repo["commands"]![index]!;

    [Fact]
    public void Elenco_1_2_completo_si_carica_con_tutti_i_campi_nuovi()
    {
        var config = Load(ValidRepo());

        var repo = Assert.Single(config.Repositories);
        Assert.Equal("test", repo.ContainerEnvironment!["NODE_ENV"]);
        var service = Assert.Single(repo.ContainerServices!);
        Assert.Equal("postgres", service.Name);
        Assert.Equal(["pg_isready", "-U", "postgres"], service.ReadinessCommand);
        Assert.Equal(60, service.ReadinessTimeoutSeconds);
        Assert.Equal(1800, repo.Commands[1].TimeoutSeconds);
        Assert.Equal(["postgres"], repo.Commands[1].Services);
        Assert.Equal("1.3", CommandAllowlistLoader.CurrentSchemaVersion);
    }

    [Fact]
    public void Elenco_1_1_senza_campi_nuovi_resta_valido()
    {
        var repo = ValidRepo();
        repo.Remove("containerEnvironment");
        repo.Remove("containerServices");
        Command(repo, 0).Remove("timeoutSeconds");
        repo["commands"]!.AsArray().RemoveAt(1);

        var config = Load(repo, "1.1");

        Assert.Null(config.Repositories[0].ContainerEnvironment);
        Assert.Null(config.Repositories[0].ContainerServices);
        Assert.Null(config.Repositories[0].Commands[0].TimeoutSeconds);
    }

    [Theory]
    [InlineData("sha256:e03f62f40038bae4f19b4206aead7e1f21c7d0dcc7636ef302fbbb9724d506dc", true)]
    [InlineData("node:22@sha256:363e1587494626837fa7f9a23bdb453d13b0ff3c67c705c2805cfc69c2d2fad7", true)]
    [InlineData("node:22", false)]
    [InlineData("rz-sandbox-node22-pnpm:local", false)]
    [InlineData("sha256:e03f62f4", false)]
    [InlineData("sha256:E03F62F40038BAE4F19B4206AEAD7E1F21C7D0DCC7636EF302FBBB9724D506DC", false)]
    public void ContainerImage_accetta_digest_o_ID_immagine_locale_mai_un_tag_mobile(string image, bool valid)
    {
        var repo = ValidRepo();
        repo["containerImage"] = image;
        Service(repo)["image"] = image;

        if (valid)
        {
            Assert.Equal(image, Load(repo).Repositories[0].ContainerServices![0].Image);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => Load(repo));
        }
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(3600, true)]
    [InlineData(3601, false)]
    public void TimeoutSeconds_per_voce_nell_intervallo_5_3600(int seconds, bool valid)
    {
        var repo = ValidRepo();
        Command(repo, 1)["timeoutSeconds"] = seconds;

        if (valid)
        {
            Assert.Equal(seconds, Load(repo).Repositories[0].Commands[1].TimeoutSeconds);
        }
        else
        {
            AssertInvalid(r => Command(r, 1)["timeoutSeconds"] = seconds, "timeoutSeconds");
        }
    }

    [Theory]
    [InlineData("node_env", "chiave non valida")]
    [InlineData("1VAR", "chiave non valida")]
    [InlineData("HOME", "chiave riservata")]
    [InlineData("PATH", "chiave riservata")]
    [InlineData("GIT_DIR", "chiave riservata")]
    [InlineData("GIT_CONFIG_GLOBAL", "chiave riservata")]
    public void ContainerEnvironment_rifiuta_chiavi_non_valide_o_riservate(string key, string fragment)
    {
        AssertInvalid(r => ((JsonObject)r["containerEnvironment"]!)[key] = "x", fragment);
        AssertInvalid(r => ((JsonObject)Service(r)["environment"]!)[key] = "x", fragment);
    }

    [Theory]
    [InlineData("API_KEY", "sk-abcdefghijklmnopqrstuvwxyz0123")]
    [InlineData("GH", "ghp_abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("DB_PASSWORD", "abcdefghijklmnop")]
    [InlineData("X", "-----BEGIN RSA PRIVATE KEY-----")]
    public void ContainerEnvironment_rifiuta_valori_che_sembrano_segreti(string key, string value)
    {
        AssertInvalid(r => ((JsonObject)r["containerEnvironment"]!)[key] = value, "pattern di segreto");
        AssertInvalid(r => ((JsonObject)Service(r)["environment"]!)[key] = value, "pattern di segreto");
    }

    [Fact]
    public void Servizi_rifiutati_se_nome_immagine_prontezza_o_riferimenti_non_validi()
    {
        AssertInvalid(r => Service(r)["name"] = "Postgres", "'name' non valido");
        AssertInvalid(r => Service(r)["name"] = "pg_main", "'name' non valido");
        AssertInvalid(r => Service(r)["name"] = "a" + new string('b', 31), "'name' non valido");
        AssertInvalid(r => r["containerServices"]!.AsArray().Add(Service(r).DeepClone()), "nome duplicato");
        AssertInvalid(r => Service(r)["image"] = "postgres:16-alpine", "'image' non fissata");
        AssertInvalid(r => Service(r).Remove("readinessCommand"), "'readinessCommand' obbligatorio");
        AssertInvalid(r => Service(r)["readinessCommand"] = new JsonArray(), "'readinessCommand' obbligatorio");
        AssertInvalid(r => Service(r)["readinessTimeoutSeconds"] = 4, "readinessTimeoutSeconds");
        AssertInvalid(r => Service(r)["readinessTimeoutSeconds"] = 301, "readinessTimeoutSeconds");
        AssertInvalid(r => Command(r, 1)["services"] = new JsonArray("redis"), "servizio 'redis' non dichiarato");
        AssertInvalid(r => Command(r, 0)["services"] = new JsonArray("postgres"), "non sono combinabili");
        AssertInvalid(r => Command(r, 1).Remove("sandbox"), "'services' richiede");
        AssertInvalid(r => r["commands"]!.AsArray().Add(new JsonObject { ["program"] = "git", ["args"] = new JsonArray("status"), ["sandbox"] = "container", ["services"] = new JsonArray("postgres") }), "voce git");
    }

    [Fact]
    public void Valori_di_test_ordinari_sono_ammessi_e_readinessTimeout_ha_default_60()
    {
        var repo = ValidRepo();
        Service(repo).Remove("readinessTimeoutSeconds");

        var service = Load(repo).Repositories[0].ContainerServices![0];

        Assert.Null(service.ReadinessTimeoutSeconds);
        Assert.Equal(60, CommandAllowlistService.DefaultReadinessTimeoutSeconds);
        Assert.Equal("postgres", service.Environment!["POSTGRES_PASSWORD"]);
    }

    // ---------- Argomenti Docker ----------

    private static SandboxServiceSpec PgSpec(TimeSpan? readiness = null) => new()
    {
        Name = "postgres",
        Image = PgImage,
        Environment = new Dictionary<string, string> { ["POSTGRES_PASSWORD"] = "postgres" },
        ReadinessCommand = ["pg_isready", "-U", "postgres"],
        ReadinessTimeout = readiness ?? TimeSpan.FromSeconds(30),
    };

    private SandboxExecutionRequest CommandRequest(bool withServices = true, TimeSpan? readiness = null) => new()
    {
        Image = "sha256:e03f62f40038bae4f19b4206aead7e1f21c7d0dcc7636ef302fbbb9724d506dc",
        WorkingDirectory = _worktree,
        Program = "pnpm",
        Arguments = ["test"],
        Timeout = TimeSpan.FromSeconds(30),
        Environment = new Dictionary<string, string> { ["DATABASE_URL"] = "postgres://postgres:postgres@postgres:5432/test", ["NODE_ENV"] = "test" },
        Services = withServices ? [PgSpec(readiness)] : [],
    };

    [Fact]
    public void Comando_con_servizi_usa_la_rete_interna_e_passa_env_dichiarato()
    {
        var args = DockerArgsBuilder.BuildRunArgs(CommandRequest(), "rz-mission-x", "archivio", serviceNetwork: "rz-net-0123456789abcdef");

        AssertPair(args, "--network", "rz-net-0123456789abcdef");
        Assert.DoesNotContain("none", args);
        Assert.DoesNotContain("bridge", args);
        AssertPair(args, "--env", "DATABASE_URL=postgres://postgres:postgres@postgres:5432/test");
        AssertPair(args, "--env", "NODE_ENV=test");
        AssertPair(args, "--env", "HOME=/tmp");
        Assert.Equal("sha256:e03f62f40038bae4f19b4206aead7e1f21c7d0dcc7636ef302fbbb9724d506dc", args[^3]);
    }

    [Fact]
    public void Comando_con_servizi_senza_rete_o_con_rete_di_installazione_e_rifiutato()
    {
        Assert.Throws<InvalidOperationException>(() => DockerArgsBuilder.BuildRunArgs(CommandRequest(), "rz-mission-x", "archivio"));
        Assert.Throws<InvalidOperationException>(() => DockerArgsBuilder.BuildRunArgs(CommandRequest() with { AllowNetwork = true }, "rz-mission-x", "archivio", serviceNetwork: "rz-net-x"));
    }

    [Fact]
    public void Comando_senza_servizi_resta_con_rete_none_o_bridge()
    {
        AssertPair(DockerArgsBuilder.BuildRunArgs(CommandRequest(withServices: false), "rz-mission-x", "archivio", serviceNetwork: "rz-net-x"), "--network", "none");
        AssertPair(DockerArgsBuilder.BuildRunArgs(CommandRequest(withServices: false) with { AllowNetwork = true }, "rz-mission-x", "archivio"), "--network", "bridge");
    }

    [Fact]
    public void Rete_e_servizio_hanno_argomenti_attesi()
    {
        Assert.Equal(
            ["network", "create", "--internal", "--label", "rz-archive=archivio", "--label", "rz-mission=rz-net-a", "rz-net-a"],
            DockerArgsBuilder.BuildNetworkCreateArgs("rz-net-a", "archivio"));

        var run = DockerArgsBuilder.BuildServiceRunArgs(PgSpec(), "rz-svc-a-postgres", "rz-net-a", "archivio");
        Assert.Equal(["run", "-d"], run.Take(2));
        AssertPair(run, "--name", "rz-svc-a-postgres");
        AssertPair(run, "--label", "rz-mission=rz-net-a");
        AssertPair(run, "--label", "rz-archive=archivio");
        AssertPair(run, "--network", "rz-net-a");
        AssertPair(run, "--network-alias", "postgres");
        AssertPair(run, "--restart", "no");
        AssertPair(run, "--security-opt", "no-new-privileges");
        AssertPair(run, "--cpus", DockerArgsBuilder.ServiceCpuLimit);
        AssertPair(run, "--memory", DockerArgsBuilder.ServiceMemoryLimit);
        AssertPair(run, "--pids-limit", DockerArgsBuilder.ServicePidsLimit);
        AssertPair(run, "--env", "POSTGRES_PASSWORD=postgres");
        Assert.Equal(PgImage, run[^1]);
        Assert.DoesNotContain("-e", run);

        Assert.Equal(["exec", "rz-svc-a-postgres", "pg_isready", "-U", "postgres"], DockerArgsBuilder.BuildServiceReadinessArgs("rz-svc-a-postgres", ["pg_isready", "-U", "postgres"]));
    }

    [Fact]
    public void Nome_della_rete_e_stabile_per_cartella_e_archivio()
    {
        var a = DockerSandbox.MissionNetworkName(_worktree, "arch1");
        Assert.Equal(a, DockerSandbox.MissionNetworkName(_worktree + Path.DirectorySeparatorChar, "arch1"));
        Assert.NotEqual(a, DockerSandbox.MissionNetworkName(_worktree + "-altro", "arch1"));
        Assert.NotEqual(a, DockerSandbox.MissionNetworkName(_worktree, "arch2"));
        Assert.Matches("^rz-net-[0-9a-f]{16}$", a);
        Assert.Equal("rz-svc-" + a["rz-net-".Length..] + "-postgres", DockerSandbox.ServiceContainerName(a, "postgres"));
    }

    // ---------- Ciclo di vita dei servizi (finto docker) ----------

    [Fact]
    public async Task Prima_richiesta_crea_rete_e_servizio_la_seconda_li_riusa()
    {
        var docker = new ScriptedDocker();
        var sandbox = new DockerSandbox(docker, "archivio") { ReadinessPollInterval = TimeSpan.FromMilliseconds(10) };
        var network = DockerSandbox.MissionNetworkName(_worktree, "archivio");
        var service = DockerSandbox.ServiceContainerName(network, "postgres");

        var first = await sandbox.RunAsync(CommandRequest(), CancellationToken.None);

        Assert.True(first.Started);
        Assert.Equal(0, first.ExitCode);
        Assert.Contains(docker.Calls, c => c.SequenceEqual(DockerArgsBuilder.BuildNetworkCreateArgs(network, "archivio")));
        Assert.Contains(docker.Calls, c => c.Count > 3 && c[0] == "run" && c[1] == "-d" && c.Contains(service));
        AssertPair(first.DockerArgs, "--network", network);
        Assert.Equal(3, first.ServiceDockerArgs!.Count); // rete, avvio, prontezza
        Assert.Equal("network", first.ServiceDockerArgs[0][0]);
        Assert.Equal("run", first.ServiceDockerArgs[1][0]);
        Assert.Equal("exec", first.ServiceDockerArgs[2][0]);

        docker.Calls.Clear();
        var second = await sandbox.RunAsync(CommandRequest(), CancellationToken.None);

        Assert.Equal(0, second.ExitCode);
        Assert.DoesNotContain(docker.Calls, c => c[0] == "network" && c[1] == "create");
        Assert.DoesNotContain(docker.Calls, c => c[0] == "run" && c[1] == "-d");
        Assert.Single(second.ServiceDockerArgs!); // solo la prova di prontezza
        AssertPair(second.DockerArgs, "--network", network);
    }

    [Fact]
    public async Task Servizio_mai_pronto_da_esito_esplicito_entro_il_timeout_e_il_comando_non_parte()
    {
        var docker = new ScriptedDocker { ReadinessExitCode = 2 };
        var time = new VirtualTimeProvider();
        var sandbox = new DockerSandbox(docker, "archivio") { ReadinessPollInterval = TimeSpan.FromMilliseconds(20), Time = time };

        // SANDBOXLOAD1: the readiness budget is measured on the injected clock, so the number of probes is exact and independent of CPU load.
        var result = await sandbox.RunAsync(CommandRequest(readiness: TimeSpan.FromSeconds(2)), CancellationToken.None);

        Assert.False(result.Started);
        Assert.Contains("non pronto entro", result.Error);
        Assert.DoesNotContain(docker.Calls, c => c[0] == "run" && c[1] == "--rm");
        Assert.Equal(100, docker.Calls.Count(c => c[0] == "exec")); // probes at 0, 20 ... 1980 ms; at 2000 ms the budget is spent
        Assert.Equal(TimeSpan.FromSeconds(2), time.Elapsed);
    }

    [Fact]
    public async Task Servizio_mai_pronto_sotto_carico_resta_deterministico()
    {
        // Each probe stalls for real (a loaded runner) while a CPU burner runs: the virtual budget must still give the same exact count every time.
        using var stop = new CancellationTokenSource();
        // Dedicated threads, not Task.Run: spinning pool workers would starve the thread pool the code under test runs on.
        var burners = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                Thread.SpinWait(1000);
            }
        })
        { IsBackground = true }).ToArray();
        foreach (var burner in burners)
        {
            burner.Start();
        }

        var wall = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var runs = await Task.WhenAll(Enumerable.Range(0, 50).Select(async _ =>
            {
                var docker = new StallingDocker(new ScriptedDocker { ReadinessExitCode = 2 }, TimeSpan.FromMilliseconds(25));
                var sandbox = new DockerSandbox(docker, "archivio") { ReadinessPollInterval = TimeSpan.FromMilliseconds(20), Time = new VirtualTimeProvider() };
                var result = await sandbox.RunAsync(CommandRequest(readiness: TimeSpan.FromMilliseconds(100)), CancellationToken.None);
                return (result, probes: docker.Inner.Calls.Count(c => c[0] == "exec"), started: docker.Inner.Calls.Any(c => c[0] == "run" && c[1] == "--rm"));
            }));

            Assert.All(runs, r =>
            {
                Assert.False(r.result.Started);
                Assert.Contains("non pronto entro", r.result.Error);
                Assert.False(r.started);
                Assert.Equal(5, r.probes); // probes at 0, 20, 40, 60, 80 ms of virtual time
            });
        }
        finally
        {
            await stop.CancelAsync();
            foreach (var burner in burners)
            {
                burner.Join();
            }
        }

        Assert.True(wall.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Servizio_fermo_viene_ricreato()
    {
        var docker = new ScriptedDocker { NetworkExists = true, ServiceState = "false" };
        var sandbox = new DockerSandbox(docker, "archivio") { ReadinessPollInterval = TimeSpan.FromMilliseconds(10) };
        var service = DockerSandbox.ServiceContainerName(DockerSandbox.MissionNetworkName(_worktree, "archivio"), "postgres");

        await sandbox.RunAsync(CommandRequest(), CancellationToken.None);

        Assert.Contains(docker.Calls, c => c.SequenceEqual(["rm", "-f", service]));
        Assert.Contains(docker.Calls, c => c[0] == "run" && c[1] == "-d");
    }

    [Fact]
    public async Task ReleaseAsync_rimuove_servizi_e_rete_della_missione()
    {
        var docker = new ScriptedDocker { NetworkExists = true, PsOutput = "abc\ndef\n" };
        var sandbox = new DockerSandbox(docker, "archivio");
        var network = DockerSandbox.MissionNetworkName(_worktree, "archivio");

        await sandbox.ReleaseAsync(_worktree, CancellationToken.None);

        Assert.Equal(["ps", "-aq", "--filter", $"label=rz-mission={network}"], docker.Calls[0]);
        Assert.Contains(docker.Calls, c => c.SequenceEqual(["rm", "-f", "abc"]));
        Assert.Contains(docker.Calls, c => c.SequenceEqual(["rm", "-f", "def"]));
        Assert.Equal(["network", "rm", network], docker.Calls[^1]);
    }

    [Fact]
    public async Task Pulizia_orfani_rimuove_solo_le_reti_del_proprio_archivio()
    {
        var docker = new ScriptedDocker { NetworkLsOutput = "n1\nn2\n" };

        var removed = await DockerOrphanCleanup.CleanupNetworksAsync(docker, "archivio", CancellationToken.None);

        Assert.Equal(2, removed);
        Assert.Equal(["network", "ls", "-q", "--filter", "label=rz-archive=archivio"], docker.Calls[0]);
        Assert.Equal(["network", "rm", "n1"], docker.Calls[1]);
        Assert.Equal(["network", "rm", "n2"], docker.Calls[2]);
    }

    [Fact]
    public async Task Sandbox_senza_ReleaseAsync_proprio_usa_il_predefinito_che_non_fa_nulla()
    {
        IExecutionSandbox denied = new DeniedSandbox("test");
        await denied.ReleaseAsync(_worktree, CancellationToken.None);
    }

    // ---------- Command Broker ----------

    private (CommandBroker Broker, AuditLedger Audit) BuildBroker(CommandAllowlistRepository repo, IExecutionSandbox sandbox)
    {
        var paths = new AssistantDataPaths(_dataRoot);
        var audit = new AuditLedger(paths);
        var redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));
        var provider = new CommandAllowlistProvider(new CommandAllowlistConfig { SchemaVersion = "1.2", Repositories = [repo] });
        provider.RegisterTrustedClone(_worktree);
        return (new CommandBroker(provider, redactor, audit, paths, sandbox), audit);
    }

    private static CommandAllowlistRepository BrokerRepo() => Load(ValidRepo()).Repositories[0] with
    {
        Commands =
        [
            new CommandAllowlistEntry { Program = "pnpm", Args = ["test"], Sandbox = "container", TimeoutSeconds = 1800, Services = ["postgres"] },
            new CommandAllowlistEntry { Program = "pnpm", Args = ["lint"], Sandbox = "container" },
            new CommandAllowlistEntry { Program = "git", Args = ["status"], Sandbox = "container" },
        ],
    };

    private CommandExecutionRequest Request(string program, string arg, TimeSpan? timeout = null) => new()
    {
        RepositoryId = "ryzhukai-net",
        WorktreePath = _worktree,
        Program = program,
        Arguments = [arg],
        Timeout = timeout,
    };

    [Fact]
    public async Task Broker_usa_timeoutSeconds_della_voce_se_la_richiesta_non_ne_porta_uno()
    {
        var sandbox = new RecordingSandbox();
        var (broker, _) = BuildBroker(BrokerRepo(), sandbox);

        await broker.ExecuteAsync(Request("pnpm", "test"), CancellationToken.None);
        Assert.Equal(TimeSpan.FromSeconds(1800), sandbox.Requests[^1].Timeout);

        await broker.ExecuteAsync(Request("pnpm", "test", TimeSpan.FromSeconds(42)), CancellationToken.None);
        Assert.Equal(TimeSpan.FromSeconds(42), sandbox.Requests[^1].Timeout);

        await broker.ExecuteAsync(Request("pnpm", "lint"), CancellationToken.None);
        Assert.Equal(TimeSpan.FromSeconds(120), sandbox.Requests[^1].Timeout);
    }

    [Fact]
    public async Task Broker_passa_ambiente_e_servizi_ai_comandi_non_git_mai_a_git()
    {
        var sandbox = new RecordingSandbox();
        var (broker, _) = BuildBroker(BrokerRepo(), sandbox);

        await broker.ExecuteAsync(Request("pnpm", "test"), CancellationToken.None);
        var test = sandbox.Requests[^1];
        Assert.Equal("test", test.Environment["NODE_ENV"]);
        var service = Assert.Single(test.Services);
        Assert.Equal("postgres", service.Name);
        Assert.Equal(PgImage, service.Image);
        Assert.Equal(TimeSpan.FromSeconds(60), service.ReadinessTimeout);
        Assert.Equal("postgres", service.Environment["POSTGRES_PASSWORD"]);

        await broker.ExecuteAsync(Request("pnpm", "lint"), CancellationToken.None);
        Assert.Empty(sandbox.Requests[^1].Services);
        Assert.Equal("test", sandbox.Requests[^1].Environment["NODE_ENV"]);

        await broker.ExecuteAsync(Request("git", "status"), CancellationToken.None);
        Assert.Empty(sandbox.Requests[^1].Services);
        Assert.False(sandbox.Requests[^1].Environment.ContainsKey("NODE_ENV"));
    }

    [Fact]
    public async Task Argomenti_docker_dei_servizi_finiscono_redatti_nell_evidenza_e_nell_audit()
    {
        const string token = "ghp_abcdefghijklmnopqrstuvwxyz0123456789";
        var sandbox = new RecordingSandbox { ServiceSteps = [["network", "create", "--internal", "rz-net-x"], ["run", "-d", "--env", "T=" + token, PgImage]] };
        var (broker, audit) = BuildBroker(BrokerRepo(), sandbox);

        var result = await broker.ExecuteAsync(Request("pnpm", "test"), CancellationToken.None);

        Assert.Contains("services=\"network create --internal rz-net-x ; run -d --env T=[REDACTED", result.EvidenceLine);
        Assert.DoesNotContain(token, result.EvidenceLine);
        var record = audit.ReadAll()[^1];
        Assert.Contains("sandboxServiceDockerArgs", record.Detail);
        Assert.Contains("rz-net-x", record.Detail);
        Assert.DoesNotContain(token, record.Detail);
    }

    // ---------- Rilascio dal Worktree Manager ----------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CleanupAsync_rilascia_sempre_le_risorse_del_sandbox(bool keep)
    {
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        var provider = new CommandAllowlistProvider(new CommandAllowlistConfig { SchemaVersion = "1.2", Repositories = [BrokerRepo()] });
        var sandbox = new RecordingSandbox();
        var manager = new IsolatedCloneManager(provider, paths, new AuditLedger(paths), sandbox, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow);

        await manager.CleanupAsync(new WorktreeHandle { RepositoryId = "ryzhukai-net", MissionId = "m1", Branch = "rz/m1", WorktreePath = _worktree, SourceRepoPath = "" }, keep, CancellationToken.None);

        var released = Assert.Single(sandbox.Released);
        Assert.Equal(Path.GetFileName(_worktree), Path.GetFileName(released));
        Assert.Equal(keep, Directory.Exists(_worktree));
    }

    private static void AssertPair(IReadOnlyList<string> args, string flag, string value)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == flag && args[i + 1] == value)
            {
                return;
            }
        }

        Assert.Fail($"coppia '{flag} {value}' assente in: {string.Join(' ', args)}");
    }

    private sealed class RecordingSandbox : IExecutionSandbox
    {
        public List<SandboxExecutionRequest> Requests { get; } = [];

        public List<string> Released { get; } = [];

        public IReadOnlyList<IReadOnlyList<string>>? ServiceSteps { get; init; }

        public Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(new SandboxExecutionResult(true, 0, "ok", "", TimeSpan.FromMilliseconds(5), null, ["run", "--rm", request.Image], ServiceSteps));
        }

        public Task ReleaseAsync(string workingDirectory, CancellationToken ct)
        {
            Released.Add(workingDirectory);
            return Task.CompletedTask;
        }
    }

    /// <summary>Delegates to a scripted docker after a real stall, to model a loaded runner (the sandbox must not depend on that wall-clock time).</summary>
    private sealed class StallingDocker(ScriptedDocker inner, TimeSpan stall) : IDockerProcessRunner
    {
        public ScriptedDocker Inner { get; } = inner;

        public async Task<SafeProcessResult> RunAsync(IReadOnlyList<string> dockerArgs, TimeSpan timeout, CancellationToken ct)
        {
            if (dockerArgs is ["exec", ..])
            {
                await Task.Delay(stall, CancellationToken.None);
            }

            return await Inner.RunAsync(dockerArgs, timeout, ct);
        }
    }

    /// <summary>Virtual clock: a timer advances it by its due time and fires at once, so a poll delay costs no real time and the elapsed time is exact.</summary>
    private sealed class VirtualTimeProvider : TimeProvider
    {
        private long _ticks;

        public TimeSpan Elapsed => TimeSpan.FromTicks(Interlocked.Read(ref _ticks));

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime > TimeSpan.Zero && dueTime != Timeout.InfiniteTimeSpan)
            {
                Interlocked.Add(ref _ticks, dueTime.Ticks);
            }

            ThreadPool.UnsafeQueueUserWorkItem(_ => callback(state), null);
            return new NoopTimer();
        }

        private sealed class NoopTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    /// <summary>Finto demone Docker con stato minimo: rete e servizio "esistono" dopo la loro creazione.</summary>
    private sealed class ScriptedDocker : IDockerProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public bool NetworkExists { get; set; }

        /// <summary><c>null</c> = contenitore del servizio inesistente; "true"/"false" = esiste, in esecuzione o no.</summary>
        public string? ServiceState { get; set; }

        public int ReadinessExitCode { get; init; }

        public string PsOutput { get; init; } = "";

        public string NetworkLsOutput { get; init; } = "";

        public Task<SafeProcessResult> RunAsync(IReadOnlyList<string> dockerArgs, TimeSpan timeout, CancellationToken ct)
        {
            Calls.Add(dockerArgs);
            SafeProcessResult Ok(string stdout = "") => new(true, 0, stdout, "", TimeSpan.FromMilliseconds(1), null);
            SafeProcessResult Fail(int code, string stderr) => new(true, code, "", stderr, TimeSpan.FromMilliseconds(1), null);

            var result = dockerArgs switch
            {
                ["network", "inspect", ..] => NetworkExists ? Ok("rz-net") : Fail(1, "no such network"),
                ["network", "create", ..] => SetNetwork(),
                ["network", "ls", ..] => Ok(NetworkLsOutput),
                ["container", "inspect", ..] => ServiceState is null ? Fail(1, "no such container") : Ok(ServiceState + "\n"),
                ["run", "-d", ..] => StartService(),
                ["exec", ..] => ReadinessExitCode == 0 ? Ok("accepting connections") : Fail(ReadinessExitCode, "no response"),
                ["ps", ..] => Ok(PsOutput),
                _ => Ok(),
            };
            return Task.FromResult(result);

            SafeProcessResult SetNetwork()
            {
                NetworkExists = true;
                return Ok("id");
            }

            SafeProcessResult StartService()
            {
                ServiceState = "true";
                return Ok("id");
            }
        }
    }
}
