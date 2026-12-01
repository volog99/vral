using System.ComponentModel;
using System.Diagnostics;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>
/// T-061 REVIEW4 R1-rev4 (IMPORTANTE, PROVATO con <c>mkfifo</c> reale): <see
/// cref="File.GetAttributes"/> non distingue un FIFO/socket/device da un file
/// regolare (restituisce <c>Normal</c> per tutti) — <c>File.OpenRead</c> su un FIFO
/// creato dal codice di missione (es. <c>mkfifo /work/package.json</c>, eseguito nel
/// contenitore, il clone montato in lettura/scrittura) SI BLOCCA indefinitamente
/// sull'host (nessun writer dall'altra parte), appendendo il thread che serve la
/// missione — blocco (DoS) innescabile con una riga di codice nel repository, prima
/// di ogni comando <c>network: "install"</c> (<see cref="ManifestFingerprint"/>) e
/// nella lettura degli untracked per il diff (<see
/// cref="Worktree.IsolatedCloneManager.ComputeDiffAsync"/>).
/// <para>
/// Correzione: determinare il tipo REALE del nodo PRIMA di aprirlo, SENZA mai
/// aprirlo — <c>stat</c> (Linux: <c>-c %F</c>; macOS: <c>-f %HT</c>) come processo
/// separato con argomenti (mai una shell, mai <c>lstat</c> P/Invoke: lo struct
/// <c>stat</c> non e' portabile fra glibc/musl/macOS senza rischiare un layout
/// sbagliato — un processo esterno e' piu' lento ma univoco e senza ambiguita' di
/// interpretazione). Un FIFO/socket/device/qualunque tipo diverso da "file
/// regolare" — o qualunque errore nel determinarlo — e' trattato come "cambiato/non
/// leggibile" (fail-closed), MAI aperto.
/// </para>
/// </summary>
public static class RegularFileGuard
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    /// <summary><c>true</c> SOLO se <paramref name="path"/> e' davvero un file regolare in questo istante (nessuna garanzia dopo — TOCTOU intrinseco a qualunque controllo-poi-apri, mitigato dal fatto che il chiamante apre subito dopo, mai in differita). Su Windows sempre <c>true</c>: NTFS non espone FIFO/socket/device allo stesso percorso di un file ordinario (nessun vettore equivalente qui).</summary>
    public static bool IsRegularFile(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return true;
        }

        Process? process = null;
        try
        {
            var psi = new ProcessStartInfo("stat")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };

            if (OperatingSystem.IsMacOS())
            {
                psi.ArgumentList.Add("-f");
                psi.ArgumentList.Add("%HT");
            }
            else
            {
                psi.ArgumentList.Add("-c");
                psi.ArgumentList.Add("%F");
            }

            psi.ArgumentList.Add(path);

            process = WindowsJobLauncher.StartUncontained(psi);
            if (process is null)
            {
                return false; // fail-closed: mai trattato come file regolare se non si riesce a verificarlo.
            }

            if (!process.WaitForExit((int)ProbeTimeout.TotalMilliseconds))
            {
                TryKill(process);
                return false;
            }

            if (process.ExitCode != 0)
            {
                return false; // sparito/non leggibile fra l'enumerazione e qui: mai trattato come regolare.
            }

            var output = process.StandardOutput.ReadToEnd().Trim();
            return OperatingSystem.IsMacOS()
                ? string.Equals(output, "Regular File", StringComparison.OrdinalIgnoreCase)
                : output.Equals("regular file", StringComparison.OrdinalIgnoreCase)
                    || output.Equals("regular empty file", StringComparison.OrdinalIgnoreCase);
        }
        catch (Win32Exception)
        {
            return false; // 'stat' assente dal PATH: fail-closed, mai un file aperto senza sapere cosa sia.
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            process?.Dispose();
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Migliore sforzo: gia' uscito o accesso negato dal SO.
        }
    }
}
