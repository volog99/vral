using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>The contained child could not be put in its Job Object (or resumed): it was terminated before it ran a single instruction.</summary>
internal sealed class JobAssignmentException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

/// <summary>
/// A started child with the Job Object that contains it (null outside Windows) and the standard streams the caller asked to
/// redirect. <see cref="Dispose"/> closes the streams and the <see cref="Process"/> object; the job is owned by the caller
/// (RunningProcessRegistry, or an explicit <c>Dispose</c>).
/// </summary>
internal sealed class LaunchedProcess(Process process, WindowsProcessJob? job, StreamWriter? standardInput, StreamReader? standardOutput, StreamReader? standardError) : IDisposable
{
    public Process Process { get; } = process;

    public WindowsProcessJob? Job { get; } = job;

    public StreamWriter? StandardInput { get; } = standardInput;

    public StreamReader? StandardOutput { get; } = standardOutput;

    public StreamReader? StandardError { get; } = standardError;

    /// <summary>Each member is disposed on its own: a StreamWriter over a broken pipe throws on its final flush, and that must not leak the readers or the Process handle.</summary>
    public void Dispose()
    {
        DisposeQuietly(StandardInput);
        DisposeQuietly(StandardOutput);
        DisposeQuietly(StandardError);
        DisposeQuietly(Process);
    }

    private static void DisposeQuietly(IDisposable? disposable)
    {
        try
        {
            disposable?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // Broken pipe on the final flush / already torn down: nothing left to release for this member.
        }
    }
}

/// <summary>
/// SECFIX-JOB1. <c>Process.Start</c> followed by <c>AssignProcessToJobObject</c> is not atomic: on a loaded machine a child can spawn
/// (and exit) grandchildren before the assignment, and those stay OUTSIDE the job (CI7: a detached grandchild survived the job kill).
/// On Windows this launcher calls <c>CreateProcessW</c> itself with CREATE_SUSPENDED, assigns the still-suspended child to the job and
/// only then calls <c>ResumeThread</c>: the child never runs a single instruction outside the job. If the assignment (or the resume)
/// fails, the suspended child is terminated and the launch fails closed with <see cref="JobAssignmentException"/>; it is never
/// resumed outside the job. Handle inheritance is restricted to exactly the three standard handles (PROC_THREAD_ATTRIBUTE_HANDLE_LIST);
/// a stream that is not redirected gets the NUL device, so the child never inherits the host's own handles. Every handle is created
/// NON-inheritable; only the three child ends are made inheritable, right before CreateProcessW and under <see cref="LaunchLock"/>, and
/// closed right after it. Every other Windows <c>Process.Start</c> of the host goes through <see cref="StartUncontained"/>, which takes the
/// same lock: a sibling started concurrently (which .NET creates with bInheritHandles=TRUE and no handle list) can never inherit a
/// contained child's pipe ends and hold its stdout open from outside the job.
/// Outside Windows this is a plain <c>Process.Start</c> (no job; callers keep <c>Kill(entireProcessTree)</c>).
/// </summary>
internal static class WindowsJobLauncher
{
    /// <summary>CreateProcess limit for the command line, terminating NUL included.</summary>
    private const int MaxCommandLineChars = 32_767;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly Lock LaunchLock = new();

    private static readonly TimeSpan TerminateWait = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Starts <paramref name="psi"/> (redirection flags, <c>ArgumentList</c>, <c>Environment</c>, working directory, <c>CreateNoWindow</c> are honoured;
    /// <c>UseShellExecute</c> must be false). On Windows the child is contained before it runs: <paramref name="jobFactory"/> (test seam, default
    /// creates the job from <paramref name="limits"/> and assigns the child) receives the suspended child as a <see cref="Process"/>; a null or throwing
    /// factory terminates the child and throws <see cref="JobAssignmentException"/>.
    /// </summary>
    public static LaunchedProcess Start(ProcessStartInfo psi, ProcessJobLimits? limits = null, Func<Process, ProcessJobLimits?, WindowsProcessJob?>? jobFactory = null)
    {
        ArgumentNullException.ThrowIfNull(psi);
        if (psi.UseShellExecute)
        {
            throw new InvalidOperationException("UseShellExecute is not supported by the contained launcher");
        }

        // Only ArgumentList is honoured (one element per argument, never a pasted string): a non-empty Arguments would be silently
        // dropped on Windows, so it is refused on every platform. Same for a different user account, which the launcher does not support.
        if (!string.IsNullOrEmpty(psi.Arguments))
        {
            throw new InvalidOperationException("ProcessStartInfo.Arguments is not supported by the contained launcher: use ArgumentList");
        }

        if (!string.IsNullOrEmpty(psi.UserName))
        {
            throw new InvalidOperationException("starting a process as another user is not supported by the contained launcher");
        }

        if (limits is not null)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limits.JobMemoryBytes, nameof(limits));
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limits.ActiveProcessLimit, nameof(limits));
        }

        if (!OperatingSystem.IsWindows())
        {
            var process = Process.Start(psi) ?? throw new InvalidOperationException("impossibile avviare il processo");
            return new LaunchedProcess(
                process,
                null,
                psi.RedirectStandardInput ? process.StandardInput : null,
                psi.RedirectStandardOutput ? process.StandardOutput : null,
                psi.RedirectStandardError ? process.StandardError : null);
        }

        return StartWindows(psi, limits, jobFactory);
    }

    /// <summary>
    /// <c>Process.Start</c> for the host's starters that are NOT contained in a job (git/PowerShell capabilities, ssh, docker probe, stat):
    /// on Windows it takes <see cref="LaunchLock"/>, so the child it creates (bInheritHandles=TRUE, no handle list) can never inherit the
    /// inheritable child ends of a contained launch in progress. Elsewhere a plain <c>Process.Start</c>.
    /// </summary>
    public static Process? StartUncontained(ProcessStartInfo psi)
    {
        ArgumentNullException.ThrowIfNull(psi);
        if (!OperatingSystem.IsWindows())
        {
            return Process.Start(psi);
        }

        lock (LaunchLock)
        {
            return Process.Start(psi);
        }
    }

    /// <summary>
    /// The command line .NET would hand to CreateProcess for <c>FileName</c> + <c>ArgumentList</c>: the executable always quoted (unless it already is),
    /// each argument pasted with the CommandLineToArgvW rules (PasteArguments). NUL characters and lengths beyond the CreateProcess limit are refused.
    /// </summary>
    internal static string BuildCommandLine(string fileName, IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(arguments);
        var executable = fileName.Trim();
        if (executable.Length == 0)
        {
            throw new ArgumentException("the executable name is empty", nameof(fileName));
        }

        RejectNul(executable, nameof(fileName));
        var builder = new StringBuilder();
        var quoted = executable.StartsWith('"') && executable.EndsWith('"') && executable.Length > 1;
        // Only a fully wrapped "C:\x.exe" may carry quotes: one inside the name would end argv[0] early and turn the rest into arguments.
        if ((quoted ? executable[1..^1] : executable).Contains('"'))
        {
            throw new ArgumentException("a quote inside the executable name is not allowed", nameof(fileName));
        }

        if (!quoted)
        {
            builder.Append('"');
        }

        builder.Append(executable);
        if (!quoted)
        {
            builder.Append('"');
        }

        foreach (var argument in arguments)
        {
            RejectNul(argument, nameof(arguments));
            builder.Append(' ');
            AppendArgument(builder, argument);
        }

        if (builder.Length >= MaxCommandLineChars)
        {
            throw new ArgumentException("the command line exceeds the CreateProcess limit", nameof(arguments));
        }

        return builder.ToString();
    }

    /// <summary>The CREATE_UNICODE_ENVIRONMENT block: <c>name=value\0</c> entries sorted case-insensitively (as CreateProcess requires), ended by an extra NUL (an empty environment is two NULs). A null value omits the variable, as .NET does.</summary>
    internal static string BuildEnvironmentBlock(IDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var names = new List<string>(environment.Count);
        foreach (var (name, value) in environment)
        {
            if (string.IsNullOrEmpty(name) || name.Contains('=') || name.Contains('\0'))
            {
                throw new ArgumentException("invalid environment variable name", nameof(environment));
            }

            if (value is not null)
            {
                names.Add(name);
            }
        }

        names.Sort(StringComparer.OrdinalIgnoreCase);
        var builder = new StringBuilder();
        foreach (var name in names)
        {
            var value = environment[name]!;
            RejectNul(value, nameof(environment));
            builder.Append(name).Append('=').Append(value).Append('\0');
        }

        // An empty environment is two NULs: the (absent) first entry's terminator plus the block terminator.
        if (names.Count == 0)
        {
            builder.Append('\0');
        }

        return builder.Append('\0').ToString();
    }

    private static void RejectNul(string value, string parameter)
    {
        if (value.Contains('\0'))
        {
            throw new ArgumentException("a NUL character would truncate the value handed to CreateProcess", parameter);
        }
    }

    // Same rules as .NET's internal PasteArguments.AppendArgument.
    private static void AppendArgument(StringBuilder builder, string argument)
    {
        if (argument.Length != 0 && !argument.Any(static c => char.IsWhiteSpace(c) || c == '"'))
        {
            builder.Append(argument);
            return;
        }

        builder.Append('"');
        var index = 0;
        while (index < argument.Length)
        {
            var c = argument[index++];
            if (c == '\\')
            {
                var backslashes = 1;
                while (index < argument.Length && argument[index] == '\\')
                {
                    index++;
                    backslashes++;
                }

                if (index == argument.Length)
                {
                    builder.Append('\\', backslashes * 2);
                }
                else if (argument[index] == '"')
                {
                    builder.Append('\\', (backslashes * 2) + 1);
                    builder.Append('"');
                    index++;
                }
                else
                {
                    builder.Append('\\', backslashes);
                }

                continue;
            }

            if (c == '"')
            {
                builder.Append('\\').Append('"');
                continue;
            }

            builder.Append(c);
        }

        builder.Append('"');
    }

    [SupportedOSPlatform("windows")]
    private static LaunchedProcess StartWindows(ProcessStartInfo psi, ProcessJobLimits? limits, Func<Process, ProcessJobLimits?, WindowsProcessJob?>? jobFactory)
    {
        if (!string.IsNullOrEmpty(psi.Domain) || psi.LoadUserProfile || psi.Password is not null || !string.IsNullOrEmpty(psi.PasswordInClearText))
        {
            throw new InvalidOperationException("starting a process as another user is not supported by the contained launcher");
        }

        var commandLine = BuildCommandLine(psi.FileName, psi.ArgumentList);
        var environment = BuildEnvironmentBlock(psi.Environment);
        var workingDirectory = string.IsNullOrEmpty(psi.WorkingDirectory) ? null : psi.WorkingDirectory;
        if (workingDirectory is not null)
        {
            RejectNul(workingDirectory, nameof(psi));
        }

        SafePipeHandle? parentIn = null;
        SafePipeHandle? parentOut = null;
        SafePipeHandle? parentErr = null;
        var hProcess = IntPtr.Zero;
        var hThread = IntPtr.Zero;
        uint processId = 0;
        try
        {
            // One launch at a time among our own launches: the inheritable child ends exist only inside this lock and are closed before it ends.
            lock (LaunchLock)
            {
                (hProcess, hThread, processId) = CreateSuspended(psi, commandLine, environment, workingDirectory, out parentIn, out parentOut, out parentErr);
            }
        }
        catch
        {
            parentIn?.Dispose();
            parentOut?.Dispose();
            parentErr?.Dispose();
            throw;
        }

        Process? process = null;
        WindowsProcessJob? job = null;
        StreamWriter? stdin = null;
        StreamReader? stdout = null;
        StreamReader? stderr = null;
        try
        {
            // While we hold hProcess the pid cannot be reused: open the Process object's own handle before releasing ours.
            process = Process.GetProcessById((int)processId);
            _ = process.SafeHandle;

            try
            {
                job = jobFactory is null ? CreateAndAssign(limits, hProcess) : jobFactory(process, limits);
            }
            catch (Exception ex) when (ex is not JobAssignmentException)
            {
                throw new JobAssignmentException("job_assignment_failed", ex);
            }

            if (job is null)
            {
                throw new JobAssignmentException("job_assignment_failed");
            }

            stdin = parentIn is null ? null : new StreamWriter(new AnonymousPipeClientStream(PipeDirection.Out, parentIn), Utf8NoBom) { AutoFlush = true };
            stdout = parentOut is null ? null : new StreamReader(new AnonymousPipeClientStream(PipeDirection.In, parentOut), psi.StandardOutputEncoding ?? Utf8NoBom, detectEncodingFromByteOrderMarks: true);
            stderr = parentErr is null ? null : new StreamReader(new AnonymousPipeClientStream(PipeDirection.In, parentErr), psi.StandardErrorEncoding ?? Utf8NoBom, detectEncodingFromByteOrderMarks: true);

            if (ResumeThread(hThread) == uint.MaxValue)
            {
                throw new JobAssignmentException("job_assignment_failed: the contained child could not be resumed", new Win32Exception(Marshal.GetLastPInvokeError()));
            }

            return new LaunchedProcess(process, job, stdin, stdout, stderr);
        }
        catch
        {
            // Fail closed: the child is still suspended (or already terminated); it must die without ever having run outside the job.
            _ = TerminateProcess(hProcess, 1);
            _ = WaitForSingleObject(hProcess, (uint)TerminateWait.TotalMilliseconds);
            stdin?.Dispose();
            stdout?.Dispose();
            stderr?.Dispose();
            parentIn?.Dispose();
            parentOut?.Dispose();
            parentErr?.Dispose();
            job?.Dispose();
            process?.Dispose();
            throw;
        }
        finally
        {
            CloseHandle(hThread);
            CloseHandle(hProcess);
        }
    }

    [SupportedOSPlatform("windows")]
    private static WindowsProcessJob? CreateAndAssign(ProcessJobLimits? limits, IntPtr processHandle)
    {
        var job = WindowsProcessJob.Create(limits);
        if (job is null)
        {
            return null;
        }

        if (!job.Assign(processHandle))
        {
            job.Dispose();
            return null;
        }

        return job;
    }

    [SupportedOSPlatform("windows")]
    private static (IntPtr Process, IntPtr Thread, uint ProcessId) CreateSuspended(
        ProcessStartInfo psi,
        string commandLine,
        string environment,
        string? workingDirectory,
        out SafePipeHandle? parentIn,
        out SafePipeHandle? parentOut,
        out SafePipeHandle? parentErr)
    {
        parentIn = null;
        parentOut = null;
        parentErr = null;
        var childEnds = new List<IntPtr>(3);
        var attributeList = IntPtr.Zero;
        var attributeListInitialized = false;
        var handleList = IntPtr.Zero;
        var commandLinePtr = IntPtr.Zero;
        var environmentPtr = IntPtr.Zero;
        try
        {
            IntPtr childIn;
            IntPtr childOut;
            IntPtr childErr;
            if (psi.RedirectStandardInput)
            {
                CreatePipeEnds(childReads: true, out childIn, out var parentEnd);
                childEnds.Add(childIn);
                parentIn = new SafePipeHandle(parentEnd, ownsHandle: true);
            }
            else
            {
                childIn = OpenNul(forRead: true);
                childEnds.Add(childIn);
            }

            if (psi.RedirectStandardOutput)
            {
                CreatePipeEnds(childReads: false, out childOut, out var parentEnd);
                childEnds.Add(childOut);
                parentOut = new SafePipeHandle(parentEnd, ownsHandle: true);
            }
            else
            {
                childOut = OpenNul(forRead: false);
                childEnds.Add(childOut);
            }

            if (psi.RedirectStandardError)
            {
                CreatePipeEnds(childReads: false, out childErr, out var parentEnd);
                childEnds.Add(childErr);
                parentErr = new SafePipeHandle(parentEnd, ownsHandle: true);
            }
            else
            {
                childErr = OpenNul(forRead: false);
                childEnds.Add(childErr);
            }

            // Exactly the three standard handles are inherited (PROC_THREAD_ATTRIBUTE_HANDLE_LIST), nothing else the host holds open.
            var listSize = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref listSize);
            attributeList = Marshal.AllocHGlobal(listSize);
            if (!InitializeProcThreadAttributeList(attributeList, 1, 0, ref listSize))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            attributeListInitialized = true;
            handleList = Marshal.AllocHGlobal(childEnds.Count * IntPtr.Size);
            for (var i = 0; i < childEnds.Count; i++)
            {
                Marshal.WriteIntPtr(handleList, i * IntPtr.Size, childEnds[i]);
            }

            if (!UpdateProcThreadAttribute(attributeList, 0, ProcThreadAttributeHandleList, handleList, (IntPtr)(childEnds.Count * IntPtr.Size), IntPtr.Zero, IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            var startup = new STARTUPINFOEX
            {
                StartupInfo = new STARTUPINFO
                {
                    cb = Marshal.SizeOf<STARTUPINFOEX>(),
                    dwFlags = StartfUseStdHandles,
                    hStdInput = childIn,
                    hStdOutput = childOut,
                    hStdError = childErr,
                },
                lpAttributeList = attributeList,
            };

            // CreateProcessW may write into the command line buffer: unmanaged copy, never the managed string.
            commandLinePtr = Marshal.StringToHGlobalUni(commandLine);
            environmentPtr = Marshal.StringToHGlobalUni(environment);
            var flags = CreateSuspendedFlag | CreateUnicodeEnvironment | ExtendedStartupInfoPresent | (psi.CreateNoWindow ? CreateNoWindowFlag : 0);

            // The handle list requires inheritable handles: only the three child ends become inheritable, only now (inside LaunchLock),
            // and the finally below closes them as soon as CreateProcessW has returned. The parent ends are never inheritable.
            foreach (var end in childEnds)
            {
                if (!SetHandleInformation(end, HandleFlagInherit, HandleFlagInherit))
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                }
            }

            if (!CreateProcessW(null, commandLinePtr, IntPtr.Zero, IntPtr.Zero, true, flags, environmentPtr, workingDirectory, ref startup, out var info))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            return (info.hProcess, info.hThread, info.dwProcessId);
        }
        finally
        {
            foreach (var end in childEnds)
            {
                CloseHandle(end);
            }

            if (attributeListInitialized)
            {
                DeleteProcThreadAttributeList(attributeList);
            }

            if (attributeList != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(attributeList);
            }

            if (handleList != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(handleList);
            }

            if (commandLinePtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(commandLinePtr);
            }

            if (environmentPtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(environmentPtr);
            }
        }
    }

    /// <summary>An anonymous pipe with BOTH ends non-inheritable; the caller makes the child end inheritable right before CreateProcessW.</summary>
    [SupportedOSPlatform("windows")]
    private static void CreatePipeEnds(bool childReads, out IntPtr childEnd, out IntPtr parentEnd)
    {
        var security = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), bInheritHandle = 0 };
        if (!CreatePipe(out var readEnd, out var writeEnd, ref security, 0))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        childEnd = childReads ? readEnd : writeEnd;
        parentEnd = childReads ? writeEnd : readEnd;
    }

    /// <summary>The NUL device for a stream that is not redirected, non-inheritable like the pipes (made inheritable right before CreateProcessW).</summary>
    [SupportedOSPlatform("windows")]
    private static IntPtr OpenNul(bool forRead)
    {
        var security = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), bInheritHandle = 0 };
        var handle = CreateFileW("NUL", forRead ? GenericRead : GenericWrite, FileShareRead | FileShareWrite, ref security, OpenExisting, 0, IntPtr.Zero);
        if (handle == InvalidHandleValue)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        return handle;
    }

    private const uint CreateSuspendedFlag = 0x00000004;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const uint CreateNoWindowFlag = 0x08000000;
    private const int StartfUseStdHandles = 0x00000100;
    private const uint HandleFlagInherit = 0x1;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x1;
    private const uint FileShareWrite = 0x2;
    private const uint OpenExisting = 3;
    private static readonly IntPtr ProcThreadAttributeHandleList = (IntPtr)0x00020002;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        public int bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFO
    {
        public int cb;
        public IntPtr lpReserved;
        public IntPtr lpDesktop;
        public IntPtr lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public IntPtr lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public uint dwProcessId;
        public uint dwThreadId;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string? lpApplicationName, IntPtr lpCommandLine, IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles, uint dwCreationFlags, IntPtr lpEnvironment, string? lpCurrentDirectory, ref STARTUPINFOEX lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out IntPtr hReadPipe, out IntPtr hWritePipe, ref SECURITY_ATTRIBUTES lpPipeAttributes, uint nSize);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, ref SECURITY_ATTRIBUTES lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr lpAttributeList, int dwAttributeCount, int dwFlags, ref IntPtr lpSize);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr lpAttributeList, uint dwFlags, IntPtr attribute, IntPtr lpValue, IntPtr cbSize, IntPtr lpPreviousValue, IntPtr lpReturnSize);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr hThread);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
