using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Ryzhuk.PrivilegedBroker;

/// <summary>
/// Opens the process at the other end of a pipe connection from the connection handle itself (Windows:
/// <c>GetNamedPipeClientProcessId</c> + <c>OpenProcess</c>, B2b). Returns null when the client is already gone.
/// </summary>
public interface IClientProcessInspector
{
    /// <summary>
    /// True only when the client of this connection runs on this machine (Windows: <see cref="PipeClientLocality.IsLocal"/>).
    /// Checked before the process is opened: a PID reported for a remote client names nothing on this machine.
    /// </summary>
    bool IsLocalClient(SafePipeHandle pipe);

    ClientProcess? OpenFromPipe(SafePipeHandle pipe);
}

/// <summary>Whether a pipe client is local, from the connection handle (the NETWORK Deny in the pipe ACL is the first barrier).</summary>
public static class PipeClientLocality
{
    private const int ErrorPipeLocal = 229;

    /// <summary>
    /// <c>GetNamedPipeClientComputerName</c> fails with <c>ERROR_PIPE_LOCAL</c> for a local client and returns the computer
    /// name for a remote one; any other outcome, including success, counts as remote (fail closed).
    /// UNVERIFIED until a Windows run of <c>PipeServerWindowsTests</c>.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static bool IsLocal(SafePipeHandle pipe)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        var name = new char[256];
        return !GetNamedPipeClientComputerName(pipe, name, (uint)(name.Length * sizeof(char)))
            && Marshal.GetLastPInvokeError() == ErrorPipeLocal;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetNamedPipeClientComputerNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientComputerName(SafePipeHandle pipe, [Out] char[] clientComputerName, uint clientComputerNameLength);
}

/// <summary>
/// A client process held open for the whole check and handover: every value is read from this open handle, never
/// again by PID, so a PID reuse cannot swap the process under the check (spec 2026-10-27 §4, "Vincolo all'istanza" point 1).
/// </summary>
public abstract class ClientProcess : IDisposable
{
    /// <summary>Full path of the executable image.</summary>
    public abstract string ImagePath { get; }

    /// <summary>True when the image carries a valid Authenticode signature.</summary>
    public abstract bool IsSigned { get; }

    /// <summary>Thumbprint of the Authenticode signer certificate, or null when unsigned.</summary>
    public abstract string? SignerThumbprint { get; }

    public abstract bool HasExited { get; }

    /// <summary>PID read from the open handle; null when unknown, which <see cref="KeyHandover"/> refuses as not the spawned child.</summary>
    public virtual int? ProcessId => null;

    /// <summary>
    /// Reads the whole environment block of the already opened process, in block order and as written: names keep their
    /// case and a repeated name stays repeated, so the caller can refuse an ambiguous block instead of picking one entry.
    /// </summary>
    public abstract IReadOnlyList<KeyValuePair<string, string>> ReadEnvironmentBlock();

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
    }
}
