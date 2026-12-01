using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Ryzhuk.Assistant.Tray;

/// <summary>
/// Windows lookups behind <see cref="ListenerOwnerVerifier"/>: owning pids of every TCP listener on a port (IPv4 and IPv6 tables,
/// any local address, because a wildcard listener also answers on 127.0.0.1) and the full image path of a pid.
/// Errors throw; the verifier turns every throw into "not our host".
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsTcpListeners
{
    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidListener = 3;
    private const int ErrorInsufficientBuffer = 122;
    private const int ErrorNotSupported = 50;
    private const uint ProcessQueryLimitedInformation = 0x1000;

    // MIB_TCPROW_OWNER_PID: state, localAddr, localPort, remoteAddr, remotePort, owningPid (6 DWORDs).
    private const int Row4Size = 24;
    private const int Row4PortOffset = 8;
    private const int Row4PidOffset = 20;

    // MIB_TCP6ROW_OWNER_PID: localAddr[16], scope, localPort, remoteAddr[16], scope, remotePort, state, owningPid.
    private const int Row6Size = 56;
    private const int Row6PortOffset = 20;
    private const int Row6PidOffset = 52;

    public static IReadOnlyList<int> GetOwningProcessIds(int port)
    {
        var owners = new HashSet<int>();
        ReadTable(AfInet, Row4Size, Row4PortOffset, Row4PidOffset, port, owners);
        ReadTable(AfInet6, Row6Size, Row6PortOffset, Row6PidOffset, port, owners);
        return [.. owners];
    }

    /// <summary>Full image path of the process, or null when it cannot be opened or read (system processes, access denied, gone).</summary>
    public static string? TryGetImagePath(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new StringBuilder(32768);
            var size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    private static void ReadTable(int family, int rowSize, int portOffset, int pidOffset, int port, HashSet<int> owners)
    {
        var size = 0;
        var buffer = IntPtr.Zero;
        try
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var result = GetExtendedTcpTable(buffer, ref size, false, family, TcpTableOwnerPidListener, 0);
                if (result == 0)
                {
                    var count = Marshal.ReadInt32(buffer);
                    for (var i = 0; i < count; i++)
                    {
                        var row = IntPtr.Add(buffer, 4 + (i * rowSize));
                        var raw = Marshal.ReadInt32(row, portOffset);
                        // The port sits in the low 16 bits in network byte order.
                        var localPort = ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);
                        if (localPort == port)
                        {
                            owners.Add(Marshal.ReadInt32(row, pidOffset));
                        }
                    }

                    return;
                }

                if (family == AfInet6 && result == ErrorNotSupported)
                {
                    // IPv6 is not available on this machine, so nothing can listen there; the IPv4 table is still checked.
                    return;
                }

                if (result != ErrorInsufficientBuffer)
                {
                    throw new InvalidOperationException("TCP listener table unavailable.");
                }

                if (buffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(buffer);
                    buffer = IntPtr.Zero;
                }

                buffer = Marshal.AllocHGlobal(size);
            }

            throw new InvalidOperationException("TCP listener table kept changing.");
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("iphlpapi.dll", SetLastError = false)]
    private static extern int GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, [MarshalAs(UnmanagedType.Bool)] bool bOrder, int ulAf, int tableClass, int reserved);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, int dwProcessId);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
