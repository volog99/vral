using System.Diagnostics.CodeAnalysis;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Runtime;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-003c step 3 (spec §8 #25 and #9, runner layer): bounded UTF-8 stdin written after Job
/// assignment and concurrently with the output reads, and a mandatory Job Object (<c>requireJob</c>) whose
/// tree is terminated before <c>SafeProcessRunner.RunAsync</c> returns. Real children (<c>git</c>,
/// <c>findstr.exe</c>/<c>cat</c>) are launched by argument arrays. The Job factory seam is a process-wide
/// static, so this class runs alone (non-parallel collection) and always restores the default.
/// </summary>
[Collection(SafeProcessRunnerJobSeamCollection.Name)]
[Trait("Category", "Slow")]
public sealed class SafeProcessRunnerStdinTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static Task<SafeProcessResult> Run(string program, IReadOnlyList<string> args, string? standardInput = null, bool requireJob = false, ProcessJobLimits? jobLimits = null, TimeSpan? timeout = null, int maxOutputChars = 1_000_000) =>
        SafeProcessRunner.RunAsync(program, args, Path.GetTempPath(), timeout ?? Timeout, CancellationToken.None, maxOutputChars: maxOutputChars, standardInput: standardInput, requireJob: requireJob, jobLimits: jobLimits);

    /// <summary>Git blob id (SHA-1 object format) of <paramref name="content"/>, computed independently of git.</summary>
    [SuppressMessage("Security", "CA5350:Do Not Use Weak Cryptographic Algorithms", Justification = "Git object ids are SHA-1 by the object format; this recomputes one to compare with git, it protects nothing.")]
    private static string GitBlobId(byte[] content)
    {
        var header = Encoding.ASCII.GetBytes($"blob {content.Length}\0");
        return Convert.ToHexStringLower(SHA1.HashData([.. header, .. content]));
    }

    /// <summary>A utility that echoes every stdin line to stdout and exits 0, or null when the OS has none.</summary>
    private static (string Program, string[] Args)? LineEcho()
    {
        if (OperatingSystem.IsWindows())
        {
            var findstr = Path.Combine(Environment.SystemDirectory, "findstr.exe");
            return File.Exists(findstr) ? (findstr, ["/R", "/C:."]) : null;
        }

        foreach (var candidate in new[] { "/bin/cat", "/usr/bin/cat" })
        {
            if (File.Exists(candidate))
            {
                return (candidate, []);
            }
        }

        return null;
    }

    /// <summary>A child that stays alive for ~30 s unless killed, or null when the OS has none.</summary>
    private static (string Program, string[] Args)? LongRunner()
    {
        if (OperatingSystem.IsWindows())
        {
            var ping = Path.Combine(Environment.SystemDirectory, "ping.exe");
            return File.Exists(ping) ? (ping, ["-n", "30", "127.0.0.1"]) : null;
        }

        foreach (var candidate in new[] { "/bin/sleep", "/usr/bin/sleep" })
        {
            if (File.Exists(candidate))
            {
                return (candidate, ["30"]);
            }
        }

        return null;
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    [Fact]
    public async Task Stdin_ExactUtf8NoBom_Delivered()
    {
        const string payload = "àé\n";
        var result = await Run("git", ["hash-object", "--stdin"], payload);

        Assert.True(result.Started, result.Error);
        Assert.Null(result.Error);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(GitBlobId(new UTF8Encoding(false).GetBytes(payload)), result.Stdout.Trim());
    }

    [SkippableFact]
    public async Task Stdin_LargePayloadWithLargeStdout_NoDeadlock()
    {
        var echo = LineEcho();
        Skip.If(echo is null, "no line-echo utility available on this OS");

        // 10 000 lines of "x\n" = exactly 20 000 chars: stdout is as large as stdin, so a runner that
        // writes stdin before (or without) draining stdout deadlocks on the pipe buffers.
        var payload = string.Concat(Enumerable.Repeat("x\n", 10_000));
        Assert.Equal(20_000, payload.Length);

        var result = await Run(echo!.Value.Program, echo.Value.Args, payload, timeout: TimeSpan.FromSeconds(30));

        Assert.True(result.Started, result.Error);
        Assert.Null(result.Error);
        Assert.Equal(0, result.ExitCode);
        Assert.True(result.Duration < TimeSpan.FromSeconds(30));
        Assert.Equal(10_000, result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public async Task Stdin_Null_BehaviourUnchanged()
    {
        // No payload: the child sees EOF immediately and hashes the empty blob.
        var result = await Run("git", ["hash-object", "--stdin"]);

        Assert.True(result.Started, result.Error);
        Assert.Null(result.Error);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(GitBlobId([]), result.Stdout.Trim());
    }

    [Fact]
    public async Task Stdin_AtLimit_IsAccepted()
    {
        var result = await Run("git", ["hash-object", "--stdin"], new string('a', 20_000));

        Assert.True(result.Started, result.Error);
        Assert.Equal(GitBlobId(new byte[20_000].Select(_ => (byte)'a').ToArray()), result.Stdout.Trim());
    }

    [Fact]
    public async Task Stdin_OverLimit_Throws()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Run("git", ["hash-object", "--stdin"], new string('a', 20_001)));
    }

    [SkippableFact]
    public async Task RequireJob_AssignmentFails_ProcessKilled_JobAssignmentFailed()
    {
        var runner = LongRunner();
        Skip.If(runner is null, "no long-running utility available on this OS");

        var pid = 0;
        var original = SafeProcessRunner.JobFactory;
        SafeProcessRunner.JobFactory = (process, _) =>
        {
            pid = process.Id;
            return null;
        };
        try
        {
            var stopwatch = Stopwatch.StartNew();
            var result = await Run(runner!.Value.Program, runner.Value.Args, requireJob: true);
            stopwatch.Stop();

            Assert.False(result.Started);
            Assert.Equal("job_assignment_failed", result.Error);
            Assert.Null(result.ExitCode);
            Assert.NotEqual(0, pid);
            Assert.False(IsAlive(pid), "the unassigned process must be killed before RunAsync returns");
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(20));
        }
        finally
        {
            SafeProcessRunner.JobFactory = original;
        }
    }

    [SkippableFact]
    public async Task RequireJob_AssignmentFails_StdinNeverDelivered()
    {
        var echo = LineEcho();
        Skip.If(echo is null, "no line-echo utility available on this OS");

        var original = SafeProcessRunner.JobFactory;
        SafeProcessRunner.JobFactory = (_, _) => null;
        try
        {
            var result = await Run(echo!.Value.Program, echo.Value.Args, "secret-prompt\n", requireJob: true);

            Assert.False(result.Started);
            Assert.Equal("job_assignment_failed", result.Error);
            Assert.DoesNotContain("secret-prompt", result.Stdout, StringComparison.Ordinal);
        }
        finally
        {
            SafeProcessRunner.JobFactory = original;
        }
    }

    [SkippableFact]
    public async Task RequireJob_JobFactoryThrows_JobAssignmentFailed()
    {
        var runner = LongRunner();
        Skip.If(runner is null, "no long-running utility available on this OS");

        var original = SafeProcessRunner.JobFactory;
        SafeProcessRunner.JobFactory = (_, _) => throw new InvalidOperationException("boom");
        try
        {
            var result = await Run(runner!.Value.Program, runner.Value.Args, requireJob: true);

            Assert.False(result.Started);
            Assert.Equal("job_assignment_failed", result.Error);
        }
        finally
        {
            SafeProcessRunner.JobFactory = original;
        }
    }

    [SkippableFact]
    public async Task RequireJob_ChildSpawnsGrandchild_TreeTerminatedBeforeReturn()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Job Objects are Windows-only");
        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        Skip.IfNot(File.Exists(powershell), "Windows PowerShell not available");

        // The child starts a 300 s grandchild with UseShellExecute=false (so the grandchild inherits the
        // child's inheritable handles, including the stdout/stderr pipe write ends), prints its PID and exits
        // at once. Without the Job being terminated right after the child exits, the output readers never see
        // EOF (the grandchild holds the pipes) and the run only ends at the timeout, with an error.
        // The timeout also has to cover a cold Windows PowerShell start, which on a loaded 2-vCPU CI runner can take
        // well over 10 s: it is generous (120 s) and the grandchild outlives it (300 s), so "no error, back well
        // before the timeout" still proves the tree was terminated, not waited for.
        var ping = Path.Combine(Environment.SystemDirectory, "ping.exe");
        var script = $"$psi = New-Object System.Diagnostics.ProcessStartInfo '{ping}', '-n 300 127.0.0.1'; $psi.UseShellExecute = $false; $p = [System.Diagnostics.Process]::Start($psi); Write-Output \"GRANDCHILD=$($p.Id)\"";

        var result = await Run(powershell, ["-NoProfile", "-NonInteractive", "-Command", script], requireJob: true, jobLimits: ProcessJobLimits.CodingTask, timeout: TimeSpan.FromSeconds(120));

        Assert.True(result.Started, result.Error);
        Assert.Null(result.Error);
        Assert.True(result.Duration < TimeSpan.FromSeconds(110), $"run must end when the tree is terminated, not at the timeout (took {result.Duration})");
        var marker = result.Stdout.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("GRANDCHILD=", StringComparison.Ordinal));
        Assert.True(marker is not null, $"grandchild PID not reported; stdout='{result.Stdout}' stderr='{result.Stderr}'");
        var grandchildPid = int.Parse(marker!["GRANDCHILD=".Length..], System.Globalization.CultureInfo.InvariantCulture);

        Assert.False(IsAlive(grandchildPid), "grandchild must be terminated before RunAsync returns");
    }

    [SkippableFact]
    public async Task JobLimits_ActiveProcessLimit_IsEnforced()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Job Objects are Windows-only");
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        Skip.IfNot(File.Exists(cmd), "cmd.exe not available");

        // cmd is the single allowed process; the ping it launches exceeds ActiveProcessLimit=1.
        string[] args = ["/c", "ping -n 1 127.0.0.1 >nul"];
        var limited = await Run(cmd, args, requireJob: true, jobLimits: new ProcessJobLimits(ProcessJobLimits.CodingTask.JobMemoryBytes, 1));
        var roomy = await Run(cmd, args, requireJob: true, jobLimits: ProcessJobLimits.CodingTask);

        Assert.True(limited.Started, limited.Error);
        Assert.True(roomy.Started, roomy.Error);
        Assert.Equal(0, roomy.ExitCode);
        Assert.NotEqual(0, limited.ExitCode);
    }

    [SkippableFact]
    public async Task CodingAgentExecutor_PassesStdinExtraEnvironmentAndRequireJobThrough()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "requireJob needs a Job Object (Windows-only)");

        var executor = new Ryzhuk.Assistant.Core.CodingAgents.SafeCodingAgentProcessExecutor();
        var result = await executor.RunAsync(
            "git",
            ["hash-object", "--stdin"],
            Path.GetTempPath(),
            Timeout,
            CancellationToken.None,
            maxOutputCharacters: 10_000,
            userHomeDirectory: Path.GetTempPath(),
            standardInput: "àé\n",
            extraEnvironment: new Dictionary<string, string> { ["GIT_CONFIG_NOSYSTEM"] = "1" },
            requireJob: true);

        Assert.True(result.Started, result.Error);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(GitBlobId(new UTF8Encoding(false).GetBytes("àé\n")), result.Stdout.Trim());
    }

    [Fact]
    public void ProcessJobLimits_CodingTask_UsesSpecValues()
    {
        Assert.Equal(4L << 30, ProcessJobLimits.CodingTask.JobMemoryBytes);
        Assert.Equal(64, ProcessJobLimits.CodingTask.ActiveProcessLimit);
    }
}

/// <summary>Serialises tests that swap the process-wide <c>SafeProcessRunner.JobFactory</c> seam.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SafeProcessRunnerJobSeamCollection
{
    public const string Name = "SafeProcessRunnerJobSeam";
}
