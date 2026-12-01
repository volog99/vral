using System.Diagnostics;
using Ryzhuk.Assistant.Core.Broker;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// T-061 REVIEW2 N2 (IMPORTANTE): da quando solo 'git' resta ammesso sull'HOST — ogni
/// altro programma richiede "sandbox": "container" — i test che esercitano la pipeline
/// condivisa di <see cref="CommandBroker.BuildAllowedResult"/> (redazione, troncamento a
/// coda, timeout, ambiente a whitelist) con uno script di shell arbitrario passano ora
/// dal percorso sandbox invece che da quello host diretto. Questo finto
/// <see cref="IExecutionSandbox"/> esegue DAVVERO il programma (nessun demone Docker
/// coinvolto, nessuna vera isolazione — SOLO per verificare la pipeline a valle
/// dell'esecuzione, non l'isolamento in se', gia' coperto da
/// <see cref="Ryzhuk.Assistant.Tests.Broker.DockerSandboxIntegrationTests"/> con Docker
/// vero quando disponibile).
/// </summary>
public sealed class LocalProcessSandbox : IExecutionSandbox
{
    public async Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(request.Program)
        {
            WorkingDirectory = request.WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        // T-061f requisito 3 (ADR-114): un vero contenitore Docker traduce da solo un
        // percorso dentro DockerArgsBuilder.ContainerOutputDir nel mount reale
        // (request.OutputDirectory, --mount bind) — qui non c'e' nessun contenitore
        // reale, quindi si fa la STESSA traduzione a mano prima di lanciare il
        // processo (altrimenti "git bundle create /mission-output/..." fallirebbe: quel
        // percorso non esiste davvero sull'host di test).
        foreach (var arg in request.Arguments)
        {
            psi.ArgumentList.Add(TranslateContainerPath(arg, request));
        }

        // Un vero contenitore Docker non eredita MAI l'ambiente del processo host che
        // lancia 'docker run' (solo le '--env' dichiarate, vedi DockerArgsBuilder) —
        // questo finto sandbox fa lo stesso: rimuove tutto tranne il minimo per poter
        // risolvere/avviare il programma (PATH ecc.), poi applica SOLO l'ambiente
        // dichiarato in request.Environment.
        var keepNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PATH", "PATHEXT", "SystemRoot", "SystemDrive", "windir", "ComSpec", "TEMP", "TMP" };
        foreach (var name in psi.Environment.Keys.Where(name => !keepNames.Contains(name)).ToList())
        {
            psi.Environment.Remove(name);
        }

        foreach (var (key, value) in request.Environment)
        {
            psi.Environment[key] = value;
        }

        var stopwatch = Stopwatch.StartNew();
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("impossibile avviare il processo finto in sandbox");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(request.Timeout);
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // migliore sforzo.
            }

            stopwatch.Stop();
            return new SandboxExecutionResult(true, null, await SafeReadAsync(stdoutTask), await SafeReadAsync(stderrTask), stopwatch.Elapsed, "timeout (finto sandbox di test)", []);
        }

        stopwatch.Stop();
        return new SandboxExecutionResult(true, process.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false), stopwatch.Elapsed, null, []);
    }

    private static string TranslateContainerPath(string arg, SandboxExecutionRequest request)
    {
        if (!string.IsNullOrEmpty(request.OutputDirectory) && arg.StartsWith(DockerArgsBuilder.ContainerOutputDir + "/", StringComparison.Ordinal))
        {
            return Path.Combine(request.OutputDirectory, arg[(DockerArgsBuilder.ContainerOutputDir.Length + 1)..]);
        }

        return arg;
    }

    private static async Task<string> SafeReadAsync(Task<string> task)
    {
        try
        {
            return await task.ConfigureAwait(false);
        }
        catch
        {
            return "";
        }
    }
}
