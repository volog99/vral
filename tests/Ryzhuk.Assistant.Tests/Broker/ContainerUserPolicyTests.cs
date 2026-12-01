using Ryzhuk.Assistant.Core.Broker;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// T-061h requisito 1 (diagnosi del Director, 28/09): utente del contenitore Docker
/// di una missione — MAI root, scelto UNA VOLTA nel punto di composizione. <see
/// cref="ContainerUserResolver.Resolve(Func{ValueTuple{uint, uint}?}, bool)"/> separa
/// la decisione PURA (testata qui, per i tre casi) dalla vera chiamata a
/// <c>getuid()</c>/<c>getgid()</c> (P/Invoke, non simulabile in un test unitario) —
/// stesso schema di <see cref="DockerSandboxTests"/> per <see
/// cref="DockerArgsBuilder"/> (argomenti costruiti esattamente come richiesto, senza
/// dipendere da un demone/una piattaforma reale).
/// </summary>
public sealed class ContainerUserPolicyTests
{
    [Fact]
    public void Windows_usa_sempre_lutente_di_ripiego_senza_chown()
    {
        var policy = ContainerUserResolver.Resolve(getUnixIds: () => (Uid: 501u, Gid: 20u), isWindows: true);

        Assert.Equal(ContainerUserPolicy.FallbackUser, policy.ContainerUser);
        Assert.False(policy.RequiresHostChown);
    }

    [Fact]
    public void Linux_macOS_Assistant_non_root_usa_luid_gid_reale_senza_chown()
    {
        var policy = ContainerUserResolver.Resolve(getUnixIds: () => (Uid: 1001u, Gid: 1001u), isWindows: false);

        Assert.Equal("1001:1001", policy.ContainerUser);
        Assert.False(policy.RequiresHostChown);
    }

    [Fact]
    public void Linux_macOS_Assistant_root_usa_lutente_di_ripiego_e_richiede_chown()
    {
        var policy = ContainerUserResolver.Resolve(getUnixIds: () => (Uid: 0u, Gid: 0u), isWindows: false);

        Assert.Equal(ContainerUserPolicy.FallbackUser, policy.ContainerUser);
        Assert.True(policy.RequiresHostChown);
    }

    [Fact]
    public void Linux_macOS_senza_libc_disponibile_usa_lutente_di_ripiego_e_richiede_chown()
    {
        // T-061h requisito 1: mai un crash, mai root nel contenitore — stesso
        // ripiego prudente del caso "Assistant root" quando getuid()/getgid() non
        // sono disponibili (piattaforma senza libc).
        var policy = ContainerUserResolver.Resolve(getUnixIds: () => null, isWindows: false);

        Assert.Equal(ContainerUserPolicy.FallbackUser, policy.ContainerUser);
        Assert.True(policy.RequiresHostChown);
    }

    [Fact]
    public void DockerArgsBuilder_usa_lutente_del_contenitore_passato_esplicitamente()
    {
        var request = new SandboxExecutionRequest
        {
            Image = "node@sha256:1111111111111111111111111111111111111111111111111111111111111111",
            WorkingDirectory = "/home/claude/wt-x/mission-1",
            Program = "pnpm",
            Arguments = ["test"],
            Timeout = TimeSpan.FromSeconds(30),
        };

        var args = DockerArgsBuilder.BuildRunArgs(request, "rz-mission-test", "abc123archivehash", containerUser: "1001:1001");

        var userIndex = args.ToList().IndexOf("--user");
        Assert.True(userIndex >= 0 && userIndex + 1 < args.Count);
        Assert.Equal("1001:1001", args[userIndex + 1]);
    }

    [Fact]
    public void DockerArgsBuilder_ripiega_su_1000_1000_se_lutente_non_e_passato()
    {
        var request = new SandboxExecutionRequest
        {
            Image = "node@sha256:1111111111111111111111111111111111111111111111111111111111111111",
            WorkingDirectory = "/home/claude/wt-x/mission-1",
            Program = "pnpm",
            Arguments = ["test"],
            Timeout = TimeSpan.FromSeconds(30),
        };

        var args = DockerArgsBuilder.BuildRunArgs(request, "rz-mission-test", "abc123archivehash");

        var userIndex = args.ToList().IndexOf("--user");
        Assert.Equal(ContainerUserPolicy.FallbackUser, args[userIndex + 1]);
    }

    [Fact]
    public async Task EnsureWritableByContainerAsync_non_chiama_chown_se_non_richiesto()
    {
        // RequiresHostChown=false: nessun 'chown' lanciato — un percorso inesistente
        // non deve far fallire nulla (mai un tentativo per un'istanza gia' allineata,
        // vedi il commento su ContainerUserPolicy).
        var policy = new ContainerUserPolicy("1001:1001", RequiresHostChown: false);

        var ok = await HostMissionFolderOwner.EnsureWritableByContainerAsync("/percorso/che/non/esiste/di/proposito", policy, CancellationToken.None);

        Assert.True(ok);
    }

    [Fact]
    public async Task EnsureWritableByContainerAsync_prepara_davvero_una_cartella_reale()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return; // 'chown' non e' applicabile fuori da Linux/macOS (vedi il commento sul metodo).
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "rz-chown-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // T-061k (diagnosi CI ubuntu-latest): il runner GitHub Actions gira come
            // utente 'runner' NON root — 'chown -R 1000:1000' su una cartella che
            // possiede gia' fallirebbe (CAP_CHOWN mancante), a differenza di questo
            // sandbox locale dell'agente (root). Usiamo la stessa risoluzione VERA di
            // produzione (ContainerUserResolver.Resolve(), mai una policy inventata):
            // non root -> RequiresHostChown e' false per costruzione (uid/gid reali
            // gia' coincidenti con l'host, vedi Linux_macOS_Assistant_non_root_...
            // sopra) -> EnsureWritableByContainerAsync ritorna true SENZA tentare
            // alcun chown (comportamento gia' coperto da
            // EnsureWritableByContainerAsync_non_chiama_chown_se_non_richiesto).
            // Root -> RequiresHostChown e' true e il chown VERO deve riuscire ed
            // essere verificato per davvero (requisito T-061h 1).
            var policy = ContainerUserResolver.Resolve();
            var ok = await HostMissionFolderOwner.EnsureWritableByContainerAsync(tempDir, policy, CancellationToken.None);

            Assert.True(ok);

            if (policy.RequiresHostChown)
            {
                var owner = await StatOwnerAsync(tempDir);
                Assert.Equal(ContainerUserPolicy.FallbackUser, owner);
            }
        }
        finally
        {
            TestDirectories.DeleteRecursive(tempDir);
        }
    }

    /// <summary>`uid:gid` reale della cartella, per verificare che il chown (ramo root) sia avvenuto DAVVERO — non solo che il processo sia uscito con successo. Sintassi 'stat' diversa fra GNU (Linux, '-c') e BSD (macOS, '-f').</summary>
    private static async Task<string> StatOwnerAsync(string path)
    {
        var (program, args) = OperatingSystem.IsMacOS()
            ? ("stat", new[] { "-f", "%u:%g", path })
            : ("stat", new[] { "-c", "%u:%g", path });

        var psi = new System.Diagnostics.ProcessStartInfo(program)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = System.Diagnostics.Process.Start(psi)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return output.Trim();
    }

    [Fact]
    public async Task EnsureWritableByContainerAsync_fallisce_se_la_cartella_non_esiste()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            // T-061k (diagnosi CI windows-latest, run 36469593716): su Windows il metodo
            // ritorna SEMPRE true prima di controllare l'esistenza della cartella (nessun
            // 'chown' li' in nessun caso, vedi il commento sul metodo) — "la cartella non
            // esiste quindi fallisce" e' un comportamento del ramo Linux/macOS, non
            // applicabile qui: verificarlo su Windows sarebbe testare un caso che il
            // codice dichiara volutamente diverso, non un difetto.
            return;
        }

        var policy = new ContainerUserPolicy(ContainerUserPolicy.FallbackUser, RequiresHostChown: true);

        var ok = await HostMissionFolderOwner.EnsureWritableByContainerAsync(
            Path.Combine(Path.GetTempPath(), "rz-chown-inesistente-" + Guid.NewGuid().ToString("N")), policy, CancellationToken.None);

        Assert.False(ok);
    }
}
