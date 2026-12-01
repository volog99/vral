using System.Diagnostics;
using System.Text;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Broker;

public sealed record SafeProcessResult(bool Started, int? ExitCode, string Stdout, string Stderr, TimeSpan Duration, string? Error);

/// <summary>
/// Punto unico di avvio processo per il Command Broker e per il Worktree Manager
/// (T-061, RFC-020 §4, requisito 2): mai una shell intermedia (<c>UseShellExecute
/// = false</c>, argomenti passati per elemento in <see cref="ProcessStartInfo.ArgumentList"/>,
/// mai concatenati in una stringa), ambiente a WHITELIST (T-061 IMPORTANTE I3: vedi
/// <see cref="ProcessEnvironmentAllowlist"/> — nessuna variabile passa piu' per
/// default, <c>GIT_CONFIG_*</c> mai ereditate), stdout/stderr a coda limitata
/// (IMPORTANTE I2, <see cref="BoundedTailReader"/>), Job
/// Object su Windows per la terminazione dell'intero albero dei processi (stesso
/// meccanismo di <see cref="Runtime.LocalTools"/>/T-016/D — vedi <see
/// cref="Runtime.WindowsProcessJob"/> sul perche' Kill(entireProcessTree) da solo
/// non basta). Non registra i processi in <see cref="RunningProcessRegistry"/>: quel
/// registro serve ai tool AI conversazionali (STOP dal pannello); qui l'annullamento
/// arriva dal timeout del chiamante o dal suo CancellationToken.
/// </summary>
internal static class SafeProcessRunner
{
    /// <summary>Limite predefinito di caratteri conservati per stdout/stderr (T-061 IMPORTANTE I2): senza un tetto, un comando che produce output enorme (accidentale o deliberato) fa crescere la memoria senza limite E rende la redazione a valle (regex su tutto il testo) arbitrariamente lenta. 1_000_000 = 1 MB circa (stesso ordine di grandezza dell'unico altro limite di lettura del progetto, LocalTools.MaxReadBytes).</summary>
    public const int DefaultMaxOutputChars = 1_000_000;

    /// <summary>Maximum characters accepted for <c>standardInput</c> (TASK-003c spec §5: prompt 1-20 000 chars).</summary>
    public const int MaxStandardInputChars = 20_000;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly TimeSpan JobTerminationWait = TimeSpan.FromSeconds(5);

    /// <summary>Test seam: creates the Job Object for a freshly started process. On Windows <see cref="WindowsJobLauncher"/> calls it while the child is still suspended (a null or throwing factory terminates the child unresumed); elsewhere it is called after <c>Process.Start</c> (null = no job). Defaults to <see cref="WindowsProcessJob.CreateAndAssign"/>; tests swap it to simulate an assignment failure and restore it afterwards.</summary>
    internal static Func<Process, ProcessJobLimits?, WindowsProcessJob?> JobFactory = (process, limits) => WindowsProcessJob.CreateAndAssign(process, limits);

    /// <summary>
    /// <paramref name="extraEnv"/> (T-061 B2): variabili impostate DOPO la whitelist
    /// (<see cref="ProcessEnvironmentAllowlist.Apply"/>, mai rimosse da essa perche'
    /// applicate a valle) — uso ristretto all'irrigidimento di git da
    /// <see cref="GitHardening"/>, mai per passare segreti. <paramref name="missionHomeDirectory"/>
    /// (IMPORTANTE I3) reindirizza HOME/USERPROFILE per il processo; <paramref name="maxOutputChars"/>
    /// (IMPORTANTE I2) limita stdout/stderr a coda.
    /// <paramref name="standardInput"/> (TASK-003c, al piu' <see cref="MaxStandardInputChars"/> caratteri, altrimenti
    /// <see cref="ArgumentOutOfRangeException"/>) e' scritto in UTF-8 senza BOM su un task separato, DOPO l'assegnazione
    /// al Job e in parallelo alla lettura di stdout/stderr (nessun deadlock sui buffer della pipe), poi stdin viene
    /// chiuso; <c>null</c> = EOF immediato come sempre. Con <paramref name="requireJob"/> il Job e' obbligatorio:
    /// se non c'e' (assegnazione fallita, o piattaforma senza Job) il processo viene terminato e il risultato e'
    /// <c>Started=false, Error="job_assignment_failed"</c> (su Windows SEMPRE, anche senza requireJob: SECFIX-JOB1, il figlio sospeso
    /// non viene mai ripreso fuori dal Job); a uscita avvenuta l'intero albero e' terminato PRIMA di
    /// ritornare (un nipote non sopravvive al padre). <paramref name="jobLimits"/> aggiunge i tetti memoria/processi al Job.
    /// </summary>
    public static async Task<SafeProcessResult> RunAsync(string program, IReadOnlyList<string> args, string workingDirectory, TimeSpan timeout, CancellationToken ct, IReadOnlyDictionary<string, string>? extraEnv = null, int maxOutputChars = DefaultMaxOutputChars, string? missionHomeDirectory = null, string? standardInput = null, bool requireJob = false, ProcessJobLimits? jobLimits = null)
    {
        if (standardInput is { Length: > MaxStandardInputChars })
        {
            throw new ArgumentOutOfRangeException(nameof(standardInput), $"standard input exceeds {MaxStandardInputChars} characters");
        }

        var psi = new ProcessStartInfo(program)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // Closed right after start so the child never inherits/blocks on the parent's stdin.
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        // T-061 IMPORTANTE I3: whitelist applicata PRIMA — rimuove tutto cio' che non
        // e' esplicitamente consentito e reindirizza HOME/USERPROFILE. extraEnv (B2,
        // es. GIT_CONFIG_NOSYSTEM di GitHardening) e' impostato DOPO, cosi' non viene
        // rimosso dal filtro che precede.
        ProcessEnvironmentAllowlist.Apply(psi, missionHomeDirectory);
        if (extraEnv is not null)
        {
            foreach (var (key, value) in extraEnv)
            {
                psi.Environment[key] = value;
            }
        }

        return await RunCoreAsync(psi, timeout, ct, maxOutputChars, standardInput, requireJob, jobLimits).ConfigureAwait(false);
    }

    private static async Task<SafeProcessResult> RunCoreAsync(ProcessStartInfo psi, TimeSpan timeout, CancellationToken ct, int maxOutputChars, string? standardInput, bool requireJob, ProcessJobLimits? jobLimits)
    {
        var stopwatch = Stopwatch.StartNew();
        LaunchedProcess? launched = null;
        Process? process = null;
        WindowsProcessJob? job = null;
        // T-061 MINOR M8: dichiarati FUORI dal try (non solo assegnati dentro) cosi' il
        // blocco catch sotto puo' recuperare cio' che era gia' stato letto prima del
        // timeout/annullamento - BoundedTailReader cattura la cancellazione al suo
        // interno e ritorna il parziale invece di rilanciare, quindi questi Task non
        // falliscono piu' quando il chiamante annulla.
        Task<Runtime.BoundedReadResult>? stdoutTask = null;
        Task<Runtime.BoundedReadResult>? stderrTask = null;
        try
        {
            // A caller that was cancelled (or stopped) before the launch must not spawn anything at all.
            ct.ThrowIfCancellationRequested();
            // SECFIX-JOB1: on Windows the child is created suspended, put in the Job Object (JobFactory) and only then resumed, so
            // there is NO window in which it (or a grandchild it spawns first) runs outside the job; a failed assignment terminates
            // the suspended child and throws JobAssignmentException (fail closed, requireJob or not). Elsewhere: plain Process.Start.
            launched = WindowsJobLauncher.Start(psi, jobLimits, JobFactory);
            process = launched.Process;
            job = launched.Job;
            if (!OperatingSystem.IsWindows())
            {
                // No Job Object outside Windows (JobFactory is null there by default; tests swap it to simulate a failed assignment).
                try
                {
                    job = JobFactory(process, jobLimits);
                }
                catch when (requireJob)
                {
                    // A required Job that cannot even be created is the same fail-closed outcome as a null one.
                    job = null;
                }
            }

            if (requireJob && job is null)
            {
                // Fail closed (non-Windows: a requireJob caller on a platform without Jobs): an uncontained process must never run, nor receive its stdin. The kill is
                // best-effort (KillAndWaitAsync swallows OS errors, e.g. access denied): in that case the
                // process may survive, but it has received no input and the caller gets the failure.
                await KillAndWaitAsync(process, null).ConfigureAwait(false);
                stopwatch.Stop();
                return new SafeProcessResult(false, null, "", "", stopwatch.Elapsed, "job_assignment_failed");
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);

            // Lettura a coda limitata (T-061 IMPORTANTE I2): mai piu' di maxOutputChars
            // caratteri tenuti in memoria per flusso, gli ultimi (la coda), scartando i
            // piu' vecchi via via che arrivano — non un troncamento a posteriori su un
            // buffer gia' cresciuto senza limite.
            stdoutTask = BoundedTailReader.ReadAllAsync(launched.StandardOutput!, maxOutputChars, timeoutCts.Token);
            stderrTask = BoundedTailReader.ReadAllAsync(launched.StandardError!, maxOutputChars, timeoutCts.Token);
            // Only after the child is inside the job: delivering stdin / closing it gives the child
            // input/EOF, which can let it proceed (and spawn children) — it must already be contained
            // by then. The write runs on its own task, concurrently with the reads above.
            var stdinTask = WriteStandardInputAndCloseAsync(launched.StandardInput!, standardInput, timeoutCts.Token);
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            if (requireJob)
            {
                // The main process is gone but descendants may still hold the output pipes (and run on):
                // terminate the whole Job before waiting for the readers so none outlives this call.
                // Best-effort: TerminateAndWait returns after JobTerminationWait even if processes remain;
                // KILL_ON_JOB_CLOSE (the Job is disposed in the finally below) is the backstop. Only processes
                // inside the Job are terminated: on Windows that is every descendant (the child was in the Job before it ran).
                await Task.Run(() => job!.TerminateAndWait(JobTerminationWait), CancellationToken.None).ConfigureAwait(false);
            }

            await stdinTask.ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            stopwatch.Stop();
            return new SafeProcessResult(true, process.ExitCode, stdout.Text, stderr.Text, stopwatch.Elapsed, null);
        }
        catch (JobAssignmentException)
        {
            // The launcher already terminated the suspended child: it never ran, nor received any input.
            stopwatch.Stop();
            return new SafeProcessResult(false, null, "", "", stopwatch.Elapsed, "job_assignment_failed");
        }
        catch (OperationCanceledException)
        {
            await KillAndWaitAsync(process, job).ConfigureAwait(false);
            stopwatch.Stop();
            var (partialStdout, partialStderr) = await ReadPartialOutputAsync(stdoutTask, stderrTask).ConfigureAwait(false);
            return new SafeProcessResult(true, null, partialStdout, partialStderr, stopwatch.Elapsed, ct.IsCancellationRequested ? "annullato" : $"timeout ({timeout.TotalSeconds}s)");
        }
        catch (Exception ex)
        {
            await KillAndWaitAsync(process, job).ConfigureAwait(false);
            stopwatch.Stop();
            var (partialStdout, partialStderr) = await ReadPartialOutputAsync(stdoutTask, stderrTask).ConfigureAwait(false);
            return new SafeProcessResult(false, null, partialStdout, partialStderr, stopwatch.Elapsed, ex.Message);
        }
        finally
        {
            job?.Dispose();
            launched?.Dispose();
        }
    }

    /// <summary>
    /// Delivers <paramref name="standardInput"/> as UTF-8 WITHOUT BOM straight to the child's stdin stream (bytes,
    /// so no <see cref="StreamWriter"/> preamble/encoder is involved) and then closes it so the child gets EOF.
    /// <c>null</c> closes at once (the historical behaviour). The write runs on its own task: a child that
    /// answers while still reading would otherwise deadlock against the full stdout/stderr pipes. A child that
    /// exits or closes stdin early is not an error here (broken pipe); the caller judges the exit code.
    /// </summary>
    private static Task WriteStandardInputAndCloseAsync(StreamWriter stdin, string? standardInput, CancellationToken ct)
    {
        if (standardInput is null)
        {
            CloseStandardInput(stdin);
            return Task.CompletedTask;
        }

        return Task.Run(async () =>
        {
            try
            {
                var stream = stdin.BaseStream;
                await stream.WriteAsync(Utf8NoBom.GetBytes(standardInput), ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
            {
                // Child gone / stdin closed / run cancelled: the exit path of the caller reports it.
                // InvalidOperationException: after a timeout kill the process object can be disposed or
                // detached while this task still touches StandardInput.
            }
            finally
            {
                CloseStandardInput(stdin);
            }
        }, CancellationToken.None);
    }

    private static void CloseStandardInput(StreamWriter stdin)
    {
        try
        {
            stdin.Close();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // Already closed or the process was torn down concurrently.
        }
    }

    /// <summary>T-061 MINOR M8: recupera cio' che BoundedTailReader aveva gia' raccolto prima di un timeout/annullamento/errore - se il Task non e' mai partito (il processo non si e' nemmeno avviato) o fallisce comunque per un motivo imprevisto (BoundedTailReader e' comunque previsto non rilanciare piu', ma qui e' l'ultima rete di sicurezza), si torna a "" invece di far fallire la risposta al chiamante.</summary>
    private static async Task<(string Stdout, string Stderr)> ReadPartialOutputAsync(Task<Runtime.BoundedReadResult>? stdoutTask, Task<Runtime.BoundedReadResult>? stderrTask)
    {
        var stdout = await SafeAwaitAsync(stdoutTask).ConfigureAwait(false);
        var stderr = await SafeAwaitAsync(stderrTask).ConfigureAwait(false);
        return (stdout, stderr);

        static async Task<string> SafeAwaitAsync(Task<Runtime.BoundedReadResult>? task)
        {
            if (task is null)
            {
                return "";
            }

            try
            {
                return (await task.ConfigureAwait(false)).Text;
            }
            catch
            {
                return "";
            }
        }
    }

    /// <summary>Termina il processo e ATTENDE l'intero albero (stessa regola T-016/D, requisito 2 BLOCCANTE): mai abbandonato.</summary>
    private static async Task KillAndWaitAsync(Process? process, WindowsProcessJob? job)
    {
        if (process is null)
        {
            return;
        }

        try
        {
            WindowsProcessJob.KillTreeAndWait(process, job, TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync().ConfigureAwait(false);
        }
        catch
        {
            // Migliore sforzo: gia' uscito o accesso negato dal SO.
        }
    }
}
