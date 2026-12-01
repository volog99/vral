using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Ryzhuk.PrivilegedBroker;

/// <summary>
/// <c>CreateProcessAsUser</c> with the request exactly as the Broker built it: no handle inheritance, Unicode environment
/// block, hidden window on the interactive desktop. A native failure throws <see cref="System.ComponentModel.Win32Exception"/>.
/// UNVERIFIED until a Windows run of <c>ProcessSpawnerWindowsTests</c>.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsProcessCreator : IProcessCreator
{
    private const int StartfUseShowWindow = 0x00000001;
    private const short SwHide = 0;
    private const uint WaitObject0 = 0;
    private const uint WaitFailed = 0xFFFFFFFF;

    public CreatedProcess Create(ProcessCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var environment = Marshal.StringToHGlobalUni(request.EnvironmentBlock);
        var desktop = Marshal.StringToHGlobalUni(@"winsta0\default");
        try
        {
            var startup = new StartupInfo
            {
                Cb = Marshal.SizeOf<StartupInfo>(),
                Desktop = desktop,
                Flags = request.HideWindow ? StartfUseShowWindow : 0,
                ShowWindow = SwHide,
            };
            var commandLine = (request.CommandLine + "\0").ToCharArray();
            if (!CreateProcessAsUser(request.Token, request.ImagePath, commandLine, IntPtr.Zero, IntPtr.Zero, request.InheritHandles,
                    request.CreationFlags, environment, request.WorkingDirectory, ref startup, out var info))
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
            }

            return new CreatedProcess(info.ProcessId, new SafeProcessHandle(info.Process, ownsHandle: true), new SafeWaitHandle(info.Thread, ownsHandle: true));
        }
        finally
        {
            Marshal.FreeHGlobal(environment);
            Marshal.FreeHGlobal(desktop);
        }
    }

    public bool HasExited(SafeHandle process)
    {
        ArgumentNullException.ThrowIfNull(process);
        // WAIT_FAILED throws: both callers then fail closed (not the child for the key, still alive for a replacement).
        var result = WaitForSingleObject(process, 0);
        return result == WaitFailed ? throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError()) : result == WaitObject0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Cb;
        public IntPtr Reserved;
        public IntPtr Desktop;
        public IntPtr Title;
        public int X;
        public int Y;
        public int XSize;
        public int YSize;
        public int XCountChars;
        public int YCountChars;
        public int FillAttribute;
        public int Flags;
        public short ShowWindow;
        public short Reserved2Size;
        public IntPtr Reserved2;
        public IntPtr StdInput;
        public IntPtr StdOutput;
        public IntPtr StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public int ProcessId;
        public int ThreadId;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateProcessAsUserW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessAsUser(
        SafeHandle token,
        string applicationName,
        [In, Out] char[] commandLine,
        IntPtr processAttributes,
        IntPtr threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
        uint creationFlags,
        IntPtr environment,
        string currentDirectory,
        ref StartupInfo startupInfo,
        out ProcessInformation processInformation);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeHandle handle, uint milliseconds);
}
