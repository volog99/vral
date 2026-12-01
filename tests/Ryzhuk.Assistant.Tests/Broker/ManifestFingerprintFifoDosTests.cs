using System.Diagnostics;
using Ryzhuk.Assistant.Core.Broker;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// T-061 REVIEW4 R1-rev4 (IMPORTANTE, PROVATO — scratchpad/p3 della revisione: <c>mkfifo
/// /work/package.json</c> dal codice di missione in sandbox, poi <see
/// cref="ManifestFingerprint.Compute"/> sull'host si bloccava indefinitamente su
/// <c>File.OpenRead</c> del FIFO, nessun writer dall'altra parte, nessun timeout —
/// blocco (DoS) dell'elaborazione delle missioni innescabile con una riga di codice
/// nel repository). Verifica con un FIFO REALE (<c>mkfifo</c>): <see
/// cref="RegularFileGuard"/> ora determina il tipo del nodo PRIMA di aprirlo, SENZA
/// mai aprirlo, e tratta un FIFO come "cambiato/non leggibile" (fail-closed), mai
/// come un manifest da leggere.
/// </summary>
public sealed class ManifestFingerprintFifoDosTests
{
    [Fact]
    public async Task Compute_su_fifo_con_nome_di_manifest_non_si_blocca_e_non_lo_apre()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return; // 'mkfifo' non esiste come concetto di filesystem su Windows (RegularFileGuard e' no-op li', vedi il commento sul metodo).
        }

        var worktree = Path.Combine(Path.GetTempPath(), "rzt-fifo-manifest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(worktree);
        var fifoPath = Path.Combine(worktree, "package.json");
        try
        {
            RunMkfifo(fifoPath);

            // Prova diretta di "non si blocca": se RegularFileGuard non facesse il suo
            // lavoro, questo Task.Run resterebbe appeso su File.OpenRead del FIFO (nessun
            // writer dall'altra parte) e Task.WhenAny scadrebbe sul Task.Delay.
            var computeTask = Task.Run(() => ManifestFingerprint.Compute(worktree));
            var winner = await Task.WhenAny(computeTask, Task.Delay(TimeSpan.FromSeconds(15)));

            Assert.Same(computeTask, winner); // mai il timeout: la prova che Compute e' tornato per davvero.

            var fingerprint = await computeTask;
            Assert.True(fingerprint.TryGetValue("package.json", out var hash));
            Assert.Equal("NON-FILE-REGOLARE", hash); // mai un hash reale: il FIFO non e' mai stato aperto.
        }
        finally
        {
            TestDirectories.DeleteRecursive(worktree);
        }
    }

    [Fact]
    public void IsRegularFile_distingue_un_file_vero_da_un_fifo()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return;
        }

        var worktree = Path.Combine(Path.GetTempPath(), "rzt-fifo-guard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(worktree);
        var regularPath = Path.Combine(worktree, "x.csproj");
        var fifoPath = Path.Combine(worktree, "fifo.csproj");
        try
        {
            File.WriteAllText(regularPath, "<Project></Project>");
            RunMkfifo(fifoPath);

            Assert.True(RegularFileGuard.IsRegularFile(regularPath));
            Assert.False(RegularFileGuard.IsRegularFile(fifoPath));
        }
        finally
        {
            TestDirectories.DeleteRecursive(worktree);
        }
    }

    private static void RunMkfifo(string path)
    {
        var psi = new ProcessStartInfo("mkfifo") { UseShellExecute = false, RedirectStandardError = true };
        psi.ArgumentList.Add(path);
        using var process = Process.Start(psi)!;
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("mkfifo fallito: " + stderr);
        }
    }
}
