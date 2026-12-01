using System.Diagnostics;
using System.Text;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Capabilities;

public static class WindowsCapabilityFactory
{
    public static IReadOnlyList<ICapability> CreateDefaults(CapabilityScope scope) =>
    [
        new WindowsSystemStatusCapability(),
        new WindowsFileReadCapability(scope),
        new WindowsFileWriteCapability(scope),
        new WindowsProcessStartCapability(scope),
        new WindowsProcessStopCapability(scope),
        new WindowsPowerShellCapability(),
        new WindowsGitCapability(scope)
    ];
}

internal static class CapabilityParameters
{
    public static string Required(CapabilityRequest request, string name)
    {
        if (request.Parameters is null || !request.Parameters.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"Missing required parameter '{name}'.", name);
        return value;
    }

    public static int PositiveInt(CapabilityRequest request, string name, int max)
    {
        var raw = Required(request, name);
        if (!int.TryParse(raw, out var value) || value <= 0 || value > max)
            throw new ArgumentException($"Parameter '{name}' must be an integer between 1 and {max}.", name);
        return value;
    }
}

public sealed class WindowsSystemStatusCapability : ICapability
{
    public CapabilityDescriptor Descriptor => new(Capabilities.ReadSystemStatus, "System status", CapabilityRisk.Safe, false, "Read basic local Windows system status.");

    public Task<object?> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        object result = new
        {
            platform = Environment.OSVersion.Platform.ToString(),
            os = Environment.OSVersion.VersionString,
            machine = Environment.MachineName,
            processorCount = Environment.ProcessorCount,
            processId = Environment.ProcessId,
            processArchitecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
            workingSetBytes = Environment.WorkingSet,
            dotnet = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            isWindows = OperatingSystem.IsWindows()
        };
        return Task.FromResult<object?>(result);
    }
}

public sealed class WindowsFileReadCapability(CapabilityScope scope) : ICapability
{
    public CapabilityDescriptor Descriptor => new(Capabilities.FilesRead, "Read files", CapabilityRisk.Safe, false, "Read a UTF-8 text file inside the configured filesystem scope, excluding the assistant secret stores.");

    public async Task<object?> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken = default)
    {
        var path = scope.RequireReadPath(CapabilityParameters.Required(request, "path"));
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("File not found.", path);
        if (info.Length > 4 * 1024 * 1024) throw new InvalidOperationException("File exceeds the 4 MiB text-read limit.");
        var content = await File.ReadAllTextAsync(path, cancellationToken);
        return new { path, bytes = info.Length, content };
    }
}

public sealed class WindowsFileWriteCapability(CapabilityScope scope) : ICapability
{
    public CapabilityDescriptor Descriptor => new(Capabilities.FilesWrite, "Write files", CapabilityRisk.Sensitive, true, "Create or replace a UTF-8 text file inside the configured filesystem scope.");

    public async Task<object?> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken = default)
    {
        var path = scope.RequirePath(CapabilityParameters.Required(request, "path"));
        var content = CapabilityParameters.Required(request, "content");
        if (content.Length > 4 * 1024 * 1024) throw new InvalidOperationException("File content exceeds the 4 MiB write limit.");

        var parent = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(parent)) throw new InvalidOperationException("The target path has no parent directory.");

        Directory.CreateDirectory(parent);
        scope.RequirePath(parent, mustExist: true);
        await File.WriteAllTextAsync(path, content, new UTF8Encoding(false), cancellationToken);
        return new { path, bytes = new FileInfo(path).Length };
    }
}

/// <summary>
/// Runs an executable from the process allowlist to completion: argument array (no shell, one argument per line of <c>arguments</c>), a minimal
/// environment (nothing inherited except the OS locations below), a 30 s timeout that kills the whole process tree (Job Object on Windows, so an orphaned grandchild dies too), capped output. It can run an
/// arbitrary allowlisted binary with arbitrary arguments, so it is approval-gated like <c>process.stop</c>. (Not <c>SafeProcessRunner</c>:
/// the Capabilities module may not depend on Broker, which already depends on Capabilities.)
/// </summary>
public sealed class WindowsProcessStartCapability(CapabilityScope scope, TimeSpan? runTimeout = null) : ICapability
{
    private const int MaxArgumentChars = 8 * 1024;
    private const int MaxArguments = 64;
    private const int MaxOutputChars = 64 * 1024;
    private static readonly TimeSpan DefaultRunTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan KillGrace = TimeSpan.FromSeconds(5);
    private static readonly string[] InheritedVariables = ["SystemRoot", "windir", "PATH", "TEMP", "TMP"];

    public CapabilityDescriptor Descriptor => new(Capabilities.ProcessStart, "Start process", CapabilityRisk.Sensitive, true, "Run an executable present in the configured process allowlist (owner approval required).");

    public async Task<object?> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var fileName = scope.RequireProcess(CapabilityParameters.Required(request, "fileName"));
        var rawArgs = request.Parameters?.TryGetValue("arguments", out var value) == true ? value : string.Empty;
        if (rawArgs.Length > MaxArgumentChars) throw new InvalidOperationException($"Process arguments exceed the {MaxArgumentChars} character limit.");
        var arguments = rawArgs.Split('\n').Select(a => a.TrimEnd('\r')).Where(a => a.Length > 0).ToArray();
        if (arguments.Length > MaxArguments) throw new InvalidOperationException($"Process arguments exceed the {MaxArguments} argument limit.");

        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = Path.GetDirectoryName(fileName) ?? throw new InvalidOperationException("The executable has no parent directory."),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) psi.ArgumentList.Add(argument);
        var inherited = InheritedVariables
            .Select(name => (name, value: Environment.GetEnvironmentVariable(name)))
            .Where(v => v.value is not null)
            .ToArray();
        psi.Environment.Clear();
        foreach (var (name, inheritedValue) in inherited) psi.Environment[name] = inheritedValue!;

        // Windows: created suspended, put in the Job Object (KILL_ON_JOB_CLOSE) and only then resumed (SECFIX-JOB1), so every descendant, also one orphaned by an exited parent, dies with the job and none is ever born outside it.
        // A failed assignment terminates the unresumed child and throws (fail closed). Elsewhere: Process.Start, no job (Kill(entireProcessTree)).
        using var launched = WindowsJobLauncher.Start(psi);
        using var job = launched.Job;
        var process = launched.Process;
        launched.StandardInput!.Close();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(runTimeout ?? DefaultRunTimeout);
        var stdoutTask = ReadCappedAsync(launched.StandardOutput!, timeout.Token);
        var stderrTask = ReadCappedAsync(launched.StandardError!, timeout.Token);
        try
        {
            // Exit AND both pipes at EOF, all under the one deadline: a detached grandchild that keeps a pipe open after the root exited cannot extend the run.
            await Task.WhenAll(process.WaitForExitAsync(timeout.Token), stdoutTask, stderrTask).WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            await Task.Run(() => WindowsProcessJob.KillTreeAndWait(process, job, KillGrace), CancellationToken.None);
            _ = Task.WhenAll(stdoutTask, stderrTask).ContinueWith(static t => t.Exception, TaskScheduler.Default);   // observe the cancelled reads
            if (cancellationToken.IsCancellationRequested) throw;
            throw new TimeoutException("The process exceeded the execution time limit.");
        }

        return new { fileName, exitCode = process.ExitCode, stdout = await stdoutTask, stderr = await stderrTask };
    }

    // Reads to the end but keeps only the first MaxOutputChars characters (the rest is drained so the child never blocks on a full pipe).
    private static async Task<string> ReadCappedAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var kept = new StringBuilder();
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
        {
            var room = MaxOutputChars - kept.Length;
            if (room > 0) kept.Append(buffer, 0, Math.Min(read, room));
        }

        return kept.ToString();
    }
}

public sealed class WindowsProcessStopCapability(CapabilityScope scope) : ICapability
{
    public CapabilityDescriptor Descriptor => new(Capabilities.ProcessStop, "Stop process", CapabilityRisk.Sensitive, true, "Stop a local process by PID.");

    public async Task<object?> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken = default)
    {
        var pid = CapabilityParameters.PositiveInt(request, "processId", int.MaxValue);
        if (pid == Environment.ProcessId) throw new InvalidOperationException("The assistant cannot stop its own host process through this capability.");
        using var process = Process.GetProcessById(pid);
        var executable = process.MainModule?.FileName
            ?? throw new UnauthorizedAccessException("The target process executable path could not be determined.");
        scope.RequireProcess(executable);
        var name = process.ProcessName;
        process.Kill(entireProcessTree: false);
        await process.WaitForExitAsync(cancellationToken);
        return new { processId = pid, processName = name, stopped = true };
    }
}

public sealed class WindowsPowerShellCapability : ICapability
{
    public CapabilityDescriptor Descriptor => new(Capabilities.TerminalExecute, "Execute PowerShell", CapabilityRisk.Critical, true, "Execute an explicitly supplied PowerShell command.");

    public async Task<object?> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("PowerShell capability is currently Windows-only.");
        var command = CapabilityParameters.Required(request, "command");
        if (command.Length > 16 * 1024) throw new InvalidOperationException("PowerShell command exceeds the 16 KiB limit.");

        var psi = new ProcessStartInfo { FileName = "powershell.exe", UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add("-NoLogo"); psi.ArgumentList.Add("-NoProfile"); psi.ArgumentList.Add("-NonInteractive"); psi.ArgumentList.Add("-Command"); psi.ArgumentList.Add(command);

        using var process = WindowsJobLauncher.StartUncontained(psi) ?? throw new InvalidOperationException("Unable to start PowerShell.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException("PowerShell command exceeded the 30 second execution limit.");
        }

        return new { exitCode = process.ExitCode, stdout = await stdoutTask, stderr = await stderrTask };
    }
}

public sealed class WindowsGitCapability(CapabilityScope scope) : ICapability
{
    private static readonly HashSet<string> AllowedOperations = new(StringComparer.OrdinalIgnoreCase) { "status", "diff", "log", "branch" };

    public CapabilityDescriptor Descriptor => new(Capabilities.GitOperate, "Operate Git", CapabilityRisk.Sensitive, true, "Run approved read-only Git inspection operations inside the configured workspace scope.");

    public async Task<object?> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken = default)
    {
        var operation = CapabilityParameters.Required(request, "operation");
        if (!AllowedOperations.Contains(operation)) throw new InvalidOperationException($"Git operation '{operation}' is not enabled by this adapter.");

        var workingDirectory = scope.RequireDirectory(CapabilityParameters.Required(request, "workingDirectory"));
        var psi = new ProcessStartInfo { FileName = "git", WorkingDirectory = workingDirectory, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add(operation);
        if (operation.Equals("log", StringComparison.OrdinalIgnoreCase)) { psi.ArgumentList.Add("-n"); psi.ArgumentList.Add("20"); }

        using var process = WindowsJobLauncher.StartUncontained(psi) ?? throw new InvalidOperationException("Unable to start Git.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return new { operation, workingDirectory, exitCode = process.ExitCode, stdout = await stdoutTask, stderr = await stderrTask };
    }
}
