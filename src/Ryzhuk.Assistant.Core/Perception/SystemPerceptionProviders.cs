using System.Diagnostics;

namespace Ryzhuk.Assistant.Core.Perception;

// Thin adapters over the operating system, selected only by Perception:Provider = "system". UNTESTED by design (tests never make real
// OS calls): they only read what System.Diagnostics.Process exposes, start nothing, and every call is still gated by PerceptionService.

/// <summary>Running processes by name and id (no command line, no path, no environment).</summary>
public sealed class SystemProcessProvider : IProcessProvider
{
    public Task<IReadOnlyList<ProcessEntry>> ListAsync(CancellationToken ct) => Task.Run<IReadOnlyList<ProcessEntry>>(() =>
    {
        var list = new List<ProcessEntry>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                ct.ThrowIfCancellationRequested();
                list.Add(new ProcessEntry(process.Id, SafeName(process)));
            }
        }

        return list;
    }, ct);

    private static string SafeName(Process process)
    {
        try
        {
            return process.ProcessName;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }
}

/// <summary>Top-level windows with a title, via the main window of each process. Windows only; empty elsewhere.</summary>
public sealed class SystemWindowProvider : IWindowProvider
{
    public Task<IReadOnlyList<WindowEntry>> ListAsync(CancellationToken ct) => Task.Run<IReadOnlyList<WindowEntry>>(() =>
    {
        var list = new List<WindowEntry>();
        if (!OperatingSystem.IsWindows())
            return list;

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (!string.IsNullOrEmpty(process.MainWindowTitle))
                        list.Add(new WindowEntry(process.Id, process.MainWindowTitle, Focused: false));
                }
                catch (Exception)
                {
                    // A process that exited or denies access is simply not listed.
                }
            }
        }

        return list;
    }, ct);
}
