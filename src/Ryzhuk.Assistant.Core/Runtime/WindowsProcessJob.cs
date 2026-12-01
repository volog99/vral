using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>
/// Hard limits applied to a Job Object: <see cref="JobMemoryBytes"/> caps the committed memory of the whole
/// job (<c>JOB_OBJECT_LIMIT_JOB_MEMORY</c>) and <see cref="ActiveProcessLimit"/> the number of simultaneously
/// active processes (<c>JOB_OBJECT_LIMIT_ACTIVE_PROCESS</c>), which bounds fork bombs.
/// </summary>
public sealed record ProcessJobLimits(long JobMemoryBytes, int ActiveProcessLimit)
{
    /// <summary>Limits for a headless coding-agent task (TASK-003c spec §5): 4 GB, 64 processes.</summary>
    public static readonly ProcessJobLimits CodingTask = new(4L << 30, 64);
}

/// <summary>
/// Job Object di Windows (T-016/D, revisione del Direttore, requisito 2 BLOCCANTE:
/// "il processo va terminato e ATTESO, non abbandonato"). <c>Process.Kill(entireProcessTree:
/// true)</c> su Windows enumera i discendenti con un'istantanea (NtQuerySystemInformation)
/// presa nel momento della chiamata: un nipote generato DOPO l'istantanea (es. dalla shell
/// che ha lanciato il comando) sopravvive alla terminazione - causa nota del test che trova
/// la cartella di lavoro "ancora in uso da un altro processo" dopo l'annullamento. Un Job
/// Object con JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE non ha questa finestra di gara: QUALSIASI
/// processo assegnato al job (e i suoi discendenti, che ereditano l'appartenenza salvo
/// CREATE_BREAKAWAY_FROM_JOB, non usato qui) viene terminato da TerminateJobObject
/// indipendentemente da quando e' nato. Su Linux/macOS non esiste equivalente: <see
/// cref="CreateAndAssign"/> restituisce null e i chiamanti ricadono su
/// <c>Process.Kill(entireProcessTree: true)</c>. SECFIX-JOB1: su Windows i chiamanti avviano il figlio
/// tramite <see cref="WindowsJobLauncher"/> (CREATE_SUSPENDED, assegnazione al job, poi ResumeThread):
/// la finestra tra <c>Process.Start</c> e l'assegnazione, in cui un nipote generato prima dell'assegnazione
/// restava fuori dal job, e' chiusa. <see cref="CreateAndAssign"/> su un processo gia' in esecuzione resta
/// disponibile ma NON chiude quella finestra.
/// </summary>
public sealed class WindowsProcessJob : IDisposable
{
    private readonly IntPtr _handle;
    private readonly Lock _lock = new();
    private bool _disposed;

    private WindowsProcessJob(IntPtr handle)
    {
        _handle = handle;
    }

    /// <summary>
    /// Crea il Job Object e vi assegna un processo GIA' avviato (non chiude la finestra Start -> assegnazione: per quello usare <see cref="WindowsJobLauncher"/>). Null fuori da Windows o se il SO rifiuta l'operazione.
    /// <paramref name="limits"/> (opzionale) aggiunge i tetti di memoria del job e di processi attivi; senza, solo KILL_ON_JOB_CLOSE come prima.
    /// </summary>
    public static WindowsProcessJob? CreateAndAssign(Process process, ProcessJobLimits? limits = null)
    {
        if (limits is not null)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limits.JobMemoryBytes, nameof(limits));
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limits.ActiveProcessLimit, nameof(limits));
        }

        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        return CreateAndAssignWindows(process, limits);
    }

    /// <summary>
    /// Punto unico per terminare un processo avviato dall'assistente con TUTTI i suoi
    /// discendenti e attenderne l'uscita, su ogni piattaforma. Ordine voluto:
    /// (1) <c>Kill(entireProcessTree: true)</c> mentre la radice e' ancora viva, per
    /// prendere anche un eventuale figlio nato nell'istante tra <c>Process.Start</c> e
    /// l'assegnazione al job (finestra ormai chiusa dal <see cref="WindowsJobLauncher"/>, resta per i processi assegnati a posteriori); (2) su Windows
    /// <see cref="TerminateAndWait"/>, che termina chi e' nato dopo l'istantanea e
    /// attende che il job sia vuoto; (3) attesa della radice.
    /// </summary>
    public static void KillTreeAndWait(Process process, WindowsProcessJob? job, TimeSpan timeout)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Gia' uscito tra il controllo e la terminazione.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Accesso negato dal SO su un discendente: il job (Windows) lo copre comunque.
        }

        job?.TerminateAndWait(timeout);

        try
        {
            process.WaitForExit((int)timeout.TotalMilliseconds);
        }
        catch (InvalidOperationException)
        {
            // Nessun processo associato: niente da attendere.
        }
    }

    /// <summary>Termina l'intero albero del job e ATTENDE (poll su ActiveProcesses) che sia davvero uscito, entro il tetto indicato. No-op fuori da Windows.</summary>
    public void TerminateAndWait(TimeSpan timeout)
    {
        if (OperatingSystem.IsWindows())
        {
            TerminateAndWaitWindows(timeout);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        if (OperatingSystem.IsWindows())
        {
            CloseHandleWindows();
        }
    }

    [SupportedOSPlatform("windows")]
    private static WindowsProcessJob? CreateAndAssignWindows(Process process, ProcessJobLimits? limits)
    {
        var job = CreateWindows(limits);
        if (job is null)
        {
            return null;
        }

        if (!job.AssignWindows(process.Handle))
        {
            job.Dispose();
            return null;
        }

        return job;
    }

    /// <summary>Creates the Job Object with its limits and NO process in it (the launcher assigns a suspended child). Null outside Windows or when the OS refuses.</summary>
    internal static WindowsProcessJob? Create(ProcessJobLimits? limits)
    {
        if (limits is not null)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limits.JobMemoryBytes, nameof(limits));
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limits.ActiveProcessLimit, nameof(limits));
        }

        return OperatingSystem.IsWindows() ? CreateWindows(limits) : null;
    }

    /// <summary>Assigns the process behind <paramref name="processHandle"/> (needs PROCESS_SET_QUOTA | PROCESS_TERMINATE) to the job. False when the OS refuses (e.g. an outer job without nesting).</summary>
    internal bool Assign(IntPtr processHandle) => OperatingSystem.IsWindows() && AssignWindows(processHandle);

    /// <summary>True when the process behind <paramref name="processHandle"/> belongs to this job (tests and diagnostics).</summary>
    internal bool Contains(IntPtr processHandle) =>
        OperatingSystem.IsWindows() && IsProcessInJob(processHandle, _handle, out var result) && result;

    [SupportedOSPlatform("windows")]
    private bool AssignWindows(IntPtr processHandle) => AssignProcessToJobObject(_handle, processHandle);

    [SupportedOSPlatform("windows")]
    private static WindowsProcessJob? CreateWindows(ProcessJobLimits? limits)
    {
        var handle = CreateJobObject(IntPtr.Zero, null);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                LimitFlags = JobObjectLimitKillOnJobClose,
            },
        };
        if (limits is not null)
        {
            info.BasicLimitInformation.LimitFlags |= JobObjectLimitJobMemory | JobObjectLimitActiveProcess;
            info.BasicLimitInformation.ActiveProcessLimit = (uint)limits.ActiveProcessLimit;
            info.JobMemoryLimit = (UIntPtr)(ulong)limits.JobMemoryBytes;
        }

        var length = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var infoPtr = Marshal.AllocHGlobal(length);
        try
        {
            Marshal.StructureToPtr(info, infoPtr, fDeleteOld: false);
            if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, infoPtr, (uint)length))
            {
                CloseHandle(handle);
                return null;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(infoPtr);
        }

        return new WindowsProcessJob(handle);
    }

    [SupportedOSPlatform("windows")]
    private void TerminateAndWaitWindows(TimeSpan timeout)
    {
        TerminateJobObject(_handle, uExitCode: 1);

        WaitUntil(() => ActiveProcessCountWindows() == 0, timeout, TimeProvider.System, Thread.Sleep);
    }

    /// <summary>
    /// Polls <paramref name="done"/> until it is true or <paramref name="timeout"/> has elapsed on the monotonic clock of
    /// <paramref name="time"/> (a wall-clock jump never ends the wait). <paramref name="done"/> is checked at least once and once
    /// more at expiry; false means the budget is spent and <paramref name="done"/> was still false.
    /// </summary>
    internal static bool WaitUntil(Func<bool> done, TimeSpan timeout, TimeProvider time, Action<TimeSpan> sleep)
    {
        ArgumentNullException.ThrowIfNull(done);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(sleep);

        var start = time.GetTimestamp();
        while (true)
        {
            if (done())
            {
                return true;
            }

            if (time.GetElapsedTime(start) >= timeout)
            {
                return done();
            }

            sleep(TimeSpan.FromMilliseconds(20));
        }
    }

    [SupportedOSPlatform("windows")]
    private int ActiveProcessCountWindows()
    {
        var size = Marshal.SizeOf<JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            if (!QueryInformationJobObject(_handle, JobObjectBasicAccountingInformation, ptr, (uint)size, out _))
            {
                return 0; // migliore sforzo: query fallita, non blocchiamo il chiamante.
            }

            var info = Marshal.PtrToStructure<JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>(ptr);
            return (int)info.ActiveProcesses;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    [SupportedOSPlatform("windows")]
    private void CloseHandleWindows() => CloseHandle(_handle);

    private const uint JobObjectLimitActiveProcess = 0x8;
    private const uint JobObjectLimitJobMemory = 0x200;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;
    private const int JobObjectExtendedLimitInformation = 9;
    private const int JobObjectBasicAccountingInformation = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_ACCOUNTING_INFORMATION
    {
        public long TotalUserTime;
        public long TotalKernelTime;
        public long ThisPeriodTotalUserTime;
        public long ThisPeriodTotalKernelTime;
        public uint TotalPageFaultCount;
        public uint TotalProcesses;
        public uint ActiveProcesses;
        public uint TotalTerminatedProcesses;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string? lpName);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr hJob, int JobObjectInfoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(IntPtr hJob, int JobObjectInfoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength, out uint lpReturnLength);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsProcessInJob(IntPtr hProcess, IntPtr hJob, [MarshalAs(UnmanagedType.Bool)] out bool result);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(IntPtr hJob, uint uExitCode);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
