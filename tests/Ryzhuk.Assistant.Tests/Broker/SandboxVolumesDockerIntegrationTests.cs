using Ryzhuk.Assistant.Core.Broker;
using Xunit;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// Schema command-allowlist 1.3 con Docker REALE (saltati con motivo dove Docker manca o
/// il motore non e' Linux, vedi <see cref="DockerAvailability"/>): un comando scrive in
/// <c>/work/node_modules/x</c> con l'utente del contenitore, il file non compare nel clone
/// sull'host, un secondo comando della stessa missione lo rilegge dal volume, un comando
/// git non vede il volume, dopo <see cref="DockerSandbox.ReleaseAsync"/> il volume non
/// esiste piu', la pulizia orfani rimuove solo i volumi del proprio archivio.
/// </summary>
[Trait("Category", "Slow")]
public sealed class SandboxVolumesDockerIntegrationTests : IAsyncLifetime
{
    /// <summary>alpine:3 fissato per digest (presente in locale il 2026-09-29, 'docker images --digests').</summary>
    private const string AlpineImage = "alpine:3@sha256:294b683cb724975bec92580e1e685676bd4b50bda910ddb8c51d4cabeaec77e6";

    private readonly string _worktree = Path.Combine(Path.GetTempPath(), "rzt-vol-it-" + Guid.NewGuid());

    /// <summary>Archivio proprio del test: nessuna interferenza con altre istanze/test (pulizia per etichetta).</summary>
    private readonly string _archive = "rzt-vol-" + Guid.NewGuid().ToString("N")[..12];

    private readonly List<string> _foreignVolumes = [];

    private DockerSandbox _sandbox = null!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_worktree);
        // Un clone vero: i comandi non git montano '.git' in sola lettura.
        using (var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", ["init", "-q", "-b", "main", _worktree]) { UseShellExecute = false })!)
        {
            git.WaitForExit();
        }

        _sandbox = new DockerSandbox(archiveLabel: _archive);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (DockerAvailability.IsAvailable(out _))
        {
            await _sandbox.ReleaseAsync(_worktree, CancellationToken.None);
            foreach (var volume in _foreignVolumes)
            {
                Docker("volume", "rm", volume);
            }
        }

        TestDirectories.DeleteRecursive(_worktree);
    }

    private SandboxExecutionRequest Request(string script, bool git = false) => new()
    {
        Image = AlpineImage,
        WorkingDirectory = _worktree,
        Program = "/bin/sh",
        Arguments = ["-c", script],
        Timeout = TimeSpan.FromSeconds(60),
        ProtectGitDirectoryReadOnly = !git,
        VolumePaths = ["node_modules", "apps/api/node_modules"],
    };

    [SkippableFact]
    public async Task Volume_di_missione_scritto_dall_utente_del_contenitore_invisibile_sull_host_riletto_e_rilasciato()
    {
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"Docker non disponibile in questo ambiente: {dockerReason}");
        var volume = DockerSandbox.MissionVolumeName(_worktree, _archive, "node_modules");
        var nested = DockerSandbox.MissionVolumeName(_worktree, _archive, "apps/api/node_modules");

        // 1) Scrittura con l'utente del contenitore (mai root) nei due volumi.
        var write = await _sandbox.RunAsync(Request("echo ciao > /work/node_modules/x && echo annidato > /work/apps/api/node_modules/y && echo UID=$(id -u) && stat -c OWNER=%u:%g /work/node_modules/x"), CancellationToken.None);
        AssertRan(write);
        Assert.Contains("UID=1000", write.Stdout);
        Assert.Contains("OWNER=1000:1000", write.Stdout);
        Assert.Contains(write.ServiceDockerArgs!, step => step.Contains("--entrypoint") && step.Contains("chown"));

        // 2) Il file non compare nel clone sull'host (solo il punto di montaggio vuoto).
        Assert.False(File.Exists(Path.Combine(_worktree, "node_modules", "x")));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_worktree, "node_modules")));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_worktree, "apps", "api", "node_modules")));

        // 3) Un secondo comando della stessa missione lo rilegge dal volume, senza ricrearlo.
        var read = await _sandbox.RunAsync(Request("cat /work/node_modules/x /work/apps/api/node_modules/y"), CancellationToken.None);
        AssertRan(read);
        Assert.Contains("ciao", read.Stdout);
        Assert.Contains("annidato", read.Stdout);
        Assert.Empty(read.ServiceDockerArgs!);

        // 4) Un comando git (ProtectGitDirectoryReadOnly falso) non vede il volume.
        var git = await _sandbox.RunAsync(Request("ls -A /work/node_modules | wc -l", git: true), CancellationToken.None);
        AssertRan(git);
        Assert.Equal("0", git.Stdout.Trim());

        // 5) Dopo il rilascio i volumi non esistono piu'.
        Assert.True(VolumeExists(volume));
        await _sandbox.ReleaseAsync(_worktree, CancellationToken.None);
        Assert.False(VolumeExists(volume));
        Assert.False(VolumeExists(nested));
    }

    [SkippableFact]
    public async Task Pulizia_orfani_rimuove_solo_i_volumi_del_proprio_archivio()
    {
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"Docker non disponibile in questo ambiente: {dockerReason}");
        var foreign = "rzt-vol-foreign-" + Guid.NewGuid().ToString("N")[..12];
        _foreignVolumes.Add(foreign);
        Assert.Equal(0, Docker("volume", "create", "--label", "rz-archive=altro-" + _archive, foreign).ExitCode);

        AssertRan(await _sandbox.RunAsync(Request("true"), CancellationToken.None));
        var own = DockerSandbox.MissionVolumeName(_worktree, _archive, "node_modules");
        Assert.True(VolumeExists(own));

        var removed = await DockerOrphanCleanup.CleanupVolumesAsync(new RealDockerProcessRunner(), _archive, CancellationToken.None);

        Assert.Equal(2, removed);
        Assert.False(VolumeExists(own));
        Assert.True(VolumeExists(foreign));
    }

    private static void AssertRan(SandboxExecutionResult result)
    {
        Assert.True(result.Started, $"comando non partito: {result.Error}");
        Assert.True(result.ExitCode == 0, $"exit {result.ExitCode}, stderr: {result.Stderr}, errore: {result.Error}");
    }

    private static bool VolumeExists(string name) => Docker("volume", "inspect", name).ExitCode == 0;

    private static (int ExitCode, string Stdout) Docker(params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("docker") { WorkingDirectory = Path.GetTempPath(), RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = System.Diagnostics.Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, stdout);
    }
}
