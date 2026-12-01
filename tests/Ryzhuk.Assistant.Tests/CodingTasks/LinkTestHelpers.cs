using System.Diagnostics;
using System.Runtime.InteropServices;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>Creates the Windows links the clone scans must reject (junction, hard link). Callers guard with <c>Skip.IfNot(OperatingSystem.IsWindows(), ...)</c>.</summary>
internal static class LinkTestHelpers
{
    public static void CreateJunction(string link, string target)
    {
        var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add("mklink");
        psi.ArgumentList.Add("/J");
        psi.ArgumentList.Add(link);
        psi.ArgumentList.Add(target);
        using var process = Process.Start(psi)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, "mklink /J failed: " + output);
    }

    public static bool CreateHardLink(string link, string existingFile) =>
        NativeMethods.CreateHardLink(link, existingFile, IntPtr.Zero);

    private static class NativeMethods
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);
    }
}
