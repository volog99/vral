using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Core.Broker;
using Xunit;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// Schema command-allowlist 1.3 (incarico VOL): cartelle di dipendenze su volumi Docker
/// nominati per missione. Validazione dei percorsi, argomenti Docker (volumi solo sui
/// comandi non git), nomi stabili, creazione+chown, rilascio e pulizia orfani — tutto con
/// un finto docker (i test con Docker reale sono in <see cref="SandboxVolumesDockerIntegrationTests"/>).
/// </summary>
public sealed class SandboxVolumesTests : IDisposable
{
    private const string Image = "node:22@sha256:1111111111111111111111111111111111111111111111111111111111111111";

    private static readonly string[] SitePaths = ["node_modules", "apps/api/node_modules", "apps/web/node_modules", "packages/config/node_modules", "packages/shared-types/node_modules"];

    private readonly string _worktree = Path.Combine(Path.GetTempPath(), "rzt-vol-wt-" + Guid.NewGuid());

    public SandboxVolumesTests() => Directory.CreateDirectory(_worktree);

    public void Dispose() => TestDirectories.DeleteRecursive(_worktree);

    // ---------- Loader: validazione di containerVolumePaths ----------

    private static CommandAllowlistConfig Load(JsonArray? paths, string version = "1.3")
    {
        var repo = new JsonObject
        {
            ["repositoryId"] = "ryzhukai-net",
            ["containerImage"] = Image,
            ["commands"] = new JsonArray(new JsonObject { ["program"] = "pnpm", ["args"] = new JsonArray("test"), ["sandbox"] = "container" }),
        };
        if (paths is not null)
        {
            repo["containerVolumePaths"] = paths;
        }

        return CommandAllowlistLoader.Parse(new JsonObject { ["schemaVersion"] = version, ["repositories"] = new JsonArray(repo) }.ToJsonString());
    }

    [Fact]
    public void Elenco_1_3_con_i_cinque_percorsi_del_sito_si_carica()
    {
        var config = Load(new JsonArray(SitePaths.Select(p => (JsonNode)p!).ToArray()));

        Assert.Equal(SitePaths, config.Repositories[0].ContainerVolumePaths);
        Assert.Equal("1.3", CommandAllowlistLoader.CurrentSchemaVersion);
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("1.1")]
    [InlineData("1.2")]
    public void Elenchi_precedenti_senza_il_campo_restano_validi(string version)
    {
        var config = Load(null, version);

        Assert.Null(config.Repositories[0].ContainerVolumePaths);
    }

    [Theory]
    [InlineData("node_modules")]
    [InlineData("apps/api/node_modules")]
    [InlineData("packages/shared-types/node_modules")]
    [InlineData(".venv")]
    [InlineData("vendor/@scope+x")]
    public void Percorso_valido(string path)
    {
        Assert.Null(ContainerVolumePathRules.Problem(path));
        Load(new JsonArray(path));
    }

    [Theory]
    [InlineData("", "vuoto")]
    [InlineData("/node_modules", "relativo")]
    [InlineData("/work/node_modules", "relativo")]
    [InlineData("C:/node_modules", "relativo")]
    [InlineData("apps\\api\\node_modules", "relativo")]
    [InlineData("../node_modules", "'..'")]
    [InlineData("apps/../node_modules", "'..'")]
    [InlineData("./node_modules", "'.'")]
    [InlineData("apps//node_modules", "vuoti")]
    [InlineData("node_modules/", "vuoti")]
    [InlineData(".git", "'.git'")]
    [InlineData(".git/hooks", "'.git'")]
    [InlineData("sub/.GIT/objects", "'.git'")]
    [InlineData("node_modules,readonly", "caratteri")]
    [InlineData("node modules", "caratteri")]
    [InlineData("a=b", "caratteri")]
    [InlineData("a\"b", "caratteri")]
    public void Percorso_non_valido_e_rifiutato_con_motivo(string path, string fragment)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Load(new JsonArray(path)));
        Assert.Contains("containerVolumePaths", ex.Message, StringComparison.Ordinal);
        Assert.Contains(fragment, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Duplicati_sovrapposizioni_e_piu_di_20_percorsi_sono_rifiutati()
    {
        Assert.Contains("duplicato", Assert.Throws<InvalidOperationException>(() => Load(new JsonArray("node_modules", "node_modules"))).Message, StringComparison.Ordinal);
        Assert.Contains("duplicato", Assert.Throws<InvalidOperationException>(() => Load(new JsonArray("node_modules", "Node_Modules"))).Message, StringComparison.Ordinal);
        Assert.Contains("padre/figlio", Assert.Throws<InvalidOperationException>(() => Load(new JsonArray("apps", "apps/api/node_modules"))).Message, StringComparison.Ordinal);
        Assert.Contains("padre/figlio", Assert.Throws<InvalidOperationException>(() => Load(new JsonArray("apps/api/node_modules", "apps"))).Message, StringComparison.Ordinal);
        // Prefisso di nome senza '/' NON e' una sovrapposizione.
        Load(new JsonArray("node_modules", "node_modules2"));

        var twenty = Enumerable.Range(0, 20).Select(i => (JsonNode)$"p{i}/node_modules"!).ToArray();
        Load(new JsonArray(twenty));
        var twentyOne = Enumerable.Range(0, 21).Select(i => (JsonNode)$"p{i}/node_modules"!).ToArray();
        Assert.Contains("al massimo 20", Assert.Throws<InvalidOperationException>(() => Load(new JsonArray(twentyOne))).Message, StringComparison.Ordinal);
    }

    // ---------- Nomi stabili ----------

    [Fact]
    public void Nome_del_volume_e_stabile_per_archivio_cartella_e_percorso()
    {
        var a = DockerSandbox.MissionVolumeName(_worktree, "arch1", "node_modules");

        Assert.Matches("^rz-vol-[0-9a-f]{16}$", a);
        Assert.Equal(a, DockerSandbox.MissionVolumeName(_worktree, "arch1", "node_modules"));
        Assert.Equal(a, DockerSandbox.MissionVolumeName(_worktree + Path.DirectorySeparatorChar, "arch1", "node_modules"));
        Assert.NotEqual(a, DockerSandbox.MissionVolumeName(_worktree, "arch1", "apps/api/node_modules"));
        Assert.NotEqual(a, DockerSandbox.MissionVolumeName(_worktree + "-altro", "arch1", "node_modules"));
        Assert.NotEqual(a, DockerSandbox.MissionVolumeName(_worktree, "arch2", "node_modules"));
    }

    // ---------- Argomenti Docker ----------

    private SandboxExecutionRequest Request(bool git = false, bool install = false, params string[] paths) => new()
    {
        Image = Image,
        WorkingDirectory = _worktree,
        Program = git ? "git" : "pnpm",
        Arguments = git ? ["status"] : ["install"],
        Timeout = TimeSpan.FromSeconds(30),
        AllowNetwork = install,
        ProtectGitDirectoryReadOnly = !git,
        VolumePaths = paths,
    };

    [Fact]
    public void BuildRunArgs_monta_i_volumi_dopo_il_clone_e_il_suo_git()
    {
        var mounts = new[] { new MissionVolumeMount("rz-vol-aaaa", "node_modules"), new MissionVolumeMount("rz-vol-bbbb", "apps/api/node_modules") };

        var args = DockerArgsBuilder.BuildRunArgs(Request(), "rz-mission-x", "archivio", missionVolumes: mounts);

        var mountValues = args.Select((a, i) => (a, i)).Where(t => t.a == "--mount").Select(t => args[t.i + 1]).ToList();
        Assert.StartsWith("type=bind,source=" + _worktree + ",target=/work", mountValues[0], StringComparison.Ordinal);
        Assert.EndsWith("target=/work/.git,readonly", mountValues[1], StringComparison.Ordinal);
        Assert.Equal("type=volume,source=rz-vol-aaaa,target=/work/node_modules", mountValues[2]);
        Assert.Equal("type=volume,source=rz-vol-bbbb,target=/work/apps/api/node_modules", mountValues[3]);
    }

    [Fact]
    public void BuildRunArgs_rifiuta_volumi_su_un_comando_git_o_con_percorso_non_valido()
    {
        Assert.Throws<InvalidOperationException>(() => DockerArgsBuilder.BuildRunArgs(Request(git: true), "c", "a", missionVolumes: [new MissionVolumeMount("rz-vol-a", "node_modules")]));
        Assert.Throws<InvalidOperationException>(() => DockerArgsBuilder.BuildRunArgs(Request(), "c", "a", missionVolumes: [new MissionVolumeMount("rz-vol-a", "../x")]));
        Assert.Throws<InvalidOperationException>(() => DockerArgsBuilder.BuildRunArgs(Request(), "c", "a", missionVolumes: [new MissionVolumeMount("rz-vol-a,readonly", "node_modules")]));
    }

    [Fact]
    public void Argomenti_di_creazione_e_chown_del_volume()
    {
        Assert.Equal(
            ["volume", "create", "--label", "rz-archive=archivio", "--label", "rz-mission=rz-net-m", "rz-vol-v"],
            DockerArgsBuilder.BuildVolumeCreateArgs("rz-vol-v", "rz-net-m", "archivio"));

        var chown = DockerArgsBuilder.BuildVolumeChownArgs("rz-vol-v", "rz-volinit-1", "rz-net-m", "archivio", Image, "1000:1000");
        Assert.Equal(["run", "--rm", "--name", "rz-volinit-1"], chown.Take(4));
        AssertPair(chown, "--user", "0");
        AssertPair(chown, "--network", "none");
        AssertPair(chown, "--cap-drop", "ALL");
        AssertPair(chown, "--cap-add", "CHOWN");
        AssertPair(chown, "--security-opt", "no-new-privileges");
        AssertPair(chown, "--label", "rz-archive=archivio");
        AssertPair(chown, "--mount", "type=volume,source=rz-vol-v,target=/v");
        AssertPair(chown, "--entrypoint", "chown");
        Assert.Equal([Image, "1000:1000", "/v"], chown.TakeLast(3));
        // Solo il volume: mai il clone della missione montato nel contenitore root.
        Assert.DoesNotContain(chown, a => a.Contains("type=bind", StringComparison.Ordinal));
    }

    // ---------- DockerSandbox con finto docker ----------

    [Fact]
    public async Task Prima_richiesta_crea_e_rende_scrivibili_i_volumi_la_seconda_li_riusa()
    {
        var docker = new VolumeDocker();
        var sandbox = new DockerSandbox(docker, "archivio", new ContainerUserPolicy("1234:5678", RequiresHostChown: false));
        var missionKey = DockerSandbox.MissionNetworkName(_worktree, "archivio");
        var nm = DockerSandbox.MissionVolumeName(_worktree, "archivio", "node_modules");
        var api = DockerSandbox.MissionVolumeName(_worktree, "archivio", "apps/api/node_modules");

        var first = await sandbox.RunAsync(Request(install: true, paths: ["node_modules", "apps/api/node_modules"]), CancellationToken.None);

        Assert.Equal(0, first.ExitCode);
        AssertPair(first.DockerArgs, "--mount", $"type=volume,source={nm},target=/work/node_modules");
        AssertPair(first.DockerArgs, "--mount", $"type=volume,source={api},target=/work/apps/api/node_modules");
        AssertPair(first.DockerArgs, "--network", "bridge"); // i volumi valgono anche per 'install'
        // Evidenza: creazione e chown di ciascun volume, in ordine.
        Assert.Equal(4, first.ServiceDockerArgs!.Count);
        Assert.Equal(DockerArgsBuilder.BuildVolumeCreateArgs(nm, missionKey, "archivio"), first.ServiceDockerArgs[0]);
        Assert.Equal("run", first.ServiceDockerArgs[1][0]);
        Assert.Equal(["1234:5678", "/v"], first.ServiceDockerArgs[1].TakeLast(2));
        Assert.Equal(DockerArgsBuilder.BuildVolumeCreateArgs(api, missionKey, "archivio"), first.ServiceDockerArgs[2]);
        // Punti di montaggio creati dall'host (anche le cartelle intermedie mancanti).
        Assert.True(Directory.Exists(Path.Combine(_worktree, "apps", "api", "node_modules")));

        docker.Calls.Clear();
        var second = await sandbox.RunAsync(Request(paths: ["node_modules", "apps/api/node_modules"]), CancellationToken.None);

        Assert.Equal(0, second.ExitCode);
        Assert.Empty(second.ServiceDockerArgs!);
        Assert.DoesNotContain(docker.Calls, c => c[0] == "volume" && c[1] == "create");
        AssertPair(second.DockerArgs, "--mount", $"type=volume,source={nm},target=/work/node_modules");
    }

    [Fact]
    public async Task Comando_git_non_monta_ne_crea_volumi()
    {
        var docker = new VolumeDocker();
        var sandbox = new DockerSandbox(docker, "archivio");

        var result = await sandbox.RunAsync(Request(git: true, paths: ["node_modules"]), CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain(result.DockerArgs, a => a.StartsWith("type=volume", StringComparison.Ordinal));
        Assert.DoesNotContain(docker.Calls, c => c[0] == "volume");
        Assert.False(Directory.Exists(Path.Combine(_worktree, "node_modules")));
    }

    [Fact]
    public async Task Broker_passa_i_percorsi_solo_ai_comandi_non_git()
    {
        var repo = new CommandAllowlistRepository
        {
            RepositoryId = "ryzhukai-net",
            ContainerImage = Image,
            ContainerVolumePaths = ["node_modules"],
            Commands =
            [
                new CommandAllowlistEntry { Program = "pnpm", Args = ["install"], Sandbox = "container" },
                new CommandAllowlistEntry { Program = "git", Args = ["status"], Sandbox = "container" },
            ],
        };
        var provider = new CommandAllowlistProvider(new CommandAllowlistConfig { SchemaVersion = "1.3", Repositories = [repo] });
        provider.RegisterTrustedClone(_worktree);
        var dataRoot = Path.Combine(Path.GetTempPath(), "rzt-vol-data-" + Guid.NewGuid());
        try
        {
            var paths = new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(dataRoot);
            var redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));
            var recorder = new RecordingSandbox();
            var broker = new CommandBroker(provider, redactor, new Ryzhuk.Assistant.Core.Audit.AuditLedger(paths), paths, recorder);

            await broker.ExecuteAsync(new CommandExecutionRequest { RepositoryId = "ryzhukai-net", WorktreePath = _worktree, Program = "pnpm", Arguments = ["install"] }, CancellationToken.None);
            await broker.ExecuteAsync(new CommandExecutionRequest { RepositoryId = "ryzhukai-net", WorktreePath = _worktree, Program = "git", Arguments = ["status"] }, CancellationToken.None);

            Assert.Equal(2, recorder.Requests.Count);
            Assert.Equal(["node_modules"], recorder.Requests[0].VolumePaths);
            Assert.Empty(recorder.Requests[1].VolumePaths);
        }
        finally
        {
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Chown_fallito_rimuove_il_volume_e_il_comando_non_parte()
    {
        var docker = new VolumeDocker { ChownExitCode = 1 };
        var sandbox = new DockerSandbox(docker, "archivio");
        var nm = DockerSandbox.MissionVolumeName(_worktree, "archivio", "node_modules");

        var result = await sandbox.RunAsync(Request(paths: ["node_modules"]), CancellationToken.None);

        Assert.False(result.Started);
        Assert.Contains("preparazione del volume", result.Error);
        Assert.Contains(docker.Calls, c => c.SequenceEqual(["volume", "rm", nm]));
        Assert.DoesNotContain(docker.Calls, c => c[0] == "run" && c.Contains("pnpm"));
    }

    [Fact]
    public async Task Punto_di_montaggio_attraverso_un_collegamento_simbolico_e_rifiutato()
    {
        var outside = Path.Combine(Path.GetTempPath(), "rzt-vol-out-" + Guid.NewGuid());
        Directory.CreateDirectory(outside);
        try
        {
            try
            {
                Directory.CreateSymbolicLink(Path.Combine(_worktree, "apps"), outside);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                // Windows senza privilegio di creare collegamenti simbolici: nulla da verificare.
                return;
            }

            var docker = new VolumeDocker();
            var result = await new DockerSandbox(docker, "archivio").RunAsync(Request(paths: ["apps/api/node_modules"]), CancellationToken.None);

            Assert.False(result.Started);
            Assert.Contains("collegamento simbolico", result.Error);
            Assert.Empty(Directory.GetFileSystemEntries(outside));
            Assert.DoesNotContain(docker.Calls, c => c[0] == "volume");
        }
        finally
        {
            TestDirectories.DeleteRecursive(outside);
        }
    }

    [Fact]
    public async Task ReleaseAsync_rimuove_anche_i_volumi_della_missione()
    {
        var docker = new VolumeDocker { VolumeLsOutput = "rz-vol-1\nrz-vol-2\n" };
        var sandbox = new DockerSandbox(docker, "archivio");
        var missionKey = DockerSandbox.MissionNetworkName(_worktree, "archivio");

        await sandbox.ReleaseAsync(_worktree, CancellationToken.None);

        Assert.Contains(docker.Calls, c => c.SequenceEqual(["volume", "ls", "-q", "--filter", $"label=rz-mission={missionKey}"]));
        Assert.Contains(docker.Calls, c => c.SequenceEqual(["volume", "rm", "rz-vol-1"]));
        Assert.Contains(docker.Calls, c => c.SequenceEqual(["volume", "rm", "rz-vol-2"]));
    }

    [Fact]
    public async Task Pulizia_orfani_rimuove_solo_i_volumi_del_proprio_archivio()
    {
        var docker = new VolumeDocker { VolumeLsOutput = "v1\nv2\n" };

        var removed = await DockerOrphanCleanup.CleanupVolumesAsync(docker, "archivio", CancellationToken.None);

        Assert.Equal(2, removed);
        Assert.Equal(["volume", "ls", "-q", "--filter", "label=rz-archive=archivio"], docker.Calls[0]);
        Assert.Equal(["volume", "rm", "v1"], docker.Calls[1]);
        Assert.Equal(["volume", "rm", "v2"], docker.Calls[2]);
    }

    private static void AssertPair(IReadOnlyList<string> args, string flag, string value) =>
        Assert.Contains(Enumerable.Range(0, args.Count - 1), i => args[i] == flag && args[i + 1] == value);

    /// <summary>Finto demone: un volume "esiste" dopo la sua creazione.</summary>
    private sealed class VolumeDocker : IDockerProcessRunner
    {
        private readonly HashSet<string> _volumes = new(StringComparer.Ordinal);

        public List<IReadOnlyList<string>> Calls { get; } = [];

        public int ChownExitCode { get; init; }

        public string VolumeLsOutput { get; init; } = "";

        public Task<SafeProcessResult> RunAsync(IReadOnlyList<string> dockerArgs, TimeSpan timeout, CancellationToken ct)
        {
            Calls.Add(dockerArgs);
            SafeProcessResult Ok(string stdout = "") => new(true, 0, stdout, "", TimeSpan.FromMilliseconds(1), null);
            SafeProcessResult Fail(int code, string stderr) => new(true, code, "", stderr, TimeSpan.FromMilliseconds(1), null);

            var result = dockerArgs switch
            {
                ["volume", "inspect", _, _, var name] => _volumes.Contains(name) ? Ok(name) : Fail(1, "no such volume"),
                ["volume", "create", .., var name] => Add(name),
                ["volume", "ls", ..] => Ok(VolumeLsOutput),
                ["run", "--rm", "--name", var n, ..] when n.StartsWith("rz-volinit-", StringComparison.Ordinal) => ChownExitCode == 0 ? Ok() : Fail(ChownExitCode, "chown: operation not permitted"),
                ["network", "inspect", ..] => Fail(1, "no such network"),
                _ => Ok(),
            };
            return Task.FromResult(result);

            SafeProcessResult Add(string name)
            {
                _volumes.Add(name);
                return Ok(name);
            }
        }
    }

    private sealed class RecordingSandbox : IExecutionSandbox
    {
        public List<SandboxExecutionRequest> Requests { get; } = [];

        public Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(new SandboxExecutionResult(true, 0, "", "", TimeSpan.Zero, null, ["run"]));
        }
    }
}
