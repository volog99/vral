using System.Diagnostics;
using System.Reflection;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Tests.Runtime;

/// <summary>
/// SECFIX-JOB1: on Windows the child is created suspended, put in the Job Object and only then resumed, so the
/// Process.Start -> AssignProcessToJobObject window (a grandchild spawned before the assignment escaped the job) is closed.
/// The pure builders are platform-neutral and tested everywhere; the launch itself is Windows-only (CI windows-latest).
/// </summary>
public sealed class WindowsJobLauncherTests
{
    // .NET's own rule (PasteArguments, internal): the oracle for "the same string as Process.Start would pass to CreateProcess".
    private static string DotNetArguments(IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo("x");
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        var method = typeof(ProcessStartInfo).GetMethod("BuildArguments", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        return (string)method!.Invoke(psi, null)!;
    }

    public static TheoryData<string[], string> QuotingCases => new()
    {
        { ["plain"], "plain" },
        { ["a b"], "\"a b\"" },
        { ["say \"hi\""], "\"say \\\"hi\\\"\"" },
        { ["C:\\dir with space\\"], "\"C:\\dir with space\\\\\"" },
        { ["C:\\dir\\"], "C:\\dir\\" },
        { ["a\\\\\"b"], "\"a\\\\\\\\\\\"b\"" },
        { [""], "\"\"" },
        { ["one", "", "two words", "tab\tsep"], "one \"\" \"two words\" \"tab\tsep\"" },
        { ["--flag=\u00e9\u4e2d \u2028x"], "\"--flag=\u00e9\u4e2d \u2028x\"" },
    };

    [Theory]
    [MemberData(nameof(QuotingCases))]
    public void CommandLineQuoting_MatchesDotNet(string[] args, string expectedArguments)
    {
        var line = WindowsJobLauncher.BuildCommandLine(@"C:\tools\prog.exe", args);

        Assert.Equal("\"C:\\tools\\prog.exe\" " + expectedArguments, line);
        Assert.Equal(DotNetArguments(args), expectedArguments);
    }

    [Fact]
    public void CommandLine_NoArguments_IsJustTheQuotedExecutable()
    {
        Assert.Equal("\"C:\\tools\\prog.exe\"", WindowsJobLauncher.BuildCommandLine(@"C:\tools\prog.exe", []));
        Assert.Equal("\"C:\\tools\\prog.exe\"", WindowsJobLauncher.BuildCommandLine("\"C:\\tools\\prog.exe\"", []));
        // .NET trims both ends of FileName before quoting it.
        Assert.Equal("\"C:\\tools\\prog.exe\"", WindowsJobLauncher.BuildCommandLine("  C:\\tools\\prog.exe \t", []));
    }

    [Theory]
    [InlineData("a\0b")]
    [InlineData("\0")]
    public void CommandLine_NulCharacter_IsRefused(string bad)
    {
        Assert.Throws<ArgumentException>(() => WindowsJobLauncher.BuildCommandLine(@"C:\tools\prog.exe", [bad]));
        Assert.Throws<ArgumentException>(() => WindowsJobLauncher.BuildCommandLine(bad, []));
    }

    [Theory]
    [InlineData("C:\\a\"b.exe")]
    [InlineData("\"C:\\a\" b.exe\"")]
    [InlineData("\"")]
    [InlineData("prog.exe\"")]
    public void CommandLine_QuoteInsideTheExecutable_IsRefused(string fileName)
    {
        // Only a fully wrapped "C:\x.exe" is accepted: a quote inside the name would end argv[0] early and smuggle arguments.
        Assert.Throws<ArgumentException>(() => WindowsJobLauncher.BuildCommandLine(fileName, []));
    }

    [Fact]
    public void Start_AnotherUserAccount_IsRefused()
    {
        var psi = new ProcessStartInfo(OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh")
        {
            UserName = "someone-else",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(OperatingSystem.IsWindows() ? "/c" : "-c");
        psi.ArgumentList.Add(OperatingSystem.IsWindows() ? "exit 0" : "true");

        Assert.Throws<InvalidOperationException>(() => WindowsJobLauncher.Start(psi));

        if (OperatingSystem.IsWindows())
        {
            psi.UserName = "";
            psi.Domain = "CONTOSO";
            Assert.Throws<InvalidOperationException>(() => WindowsJobLauncher.Start(psi));
            psi.Domain = "";
            psi.LoadUserProfile = true;
            Assert.Throws<InvalidOperationException>(() => WindowsJobLauncher.Start(psi));
            psi.LoadUserProfile = false;
            psi.PasswordInClearText = "not-a-real-password";
            Assert.Throws<InvalidOperationException>(() => WindowsJobLauncher.Start(psi));
        }
    }

    [Fact]
    public void CommandLine_BeyondTheCreateProcessLimit_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => WindowsJobLauncher.BuildCommandLine(@"C:\tools\prog.exe", [new string('a', 40_000)]));
    }

    [Fact]
    public void EnvironmentBlock_IsSortedAndDoubleNullTerminated()
    {
        var env = new Dictionary<string, string?>
        {
            ["b"] = "2",
            ["PATH"] = @"C:\Windows",
            ["A"] = "1",
            ["empty"] = "",
            ["nullvalue"] = null,
            ["\u00e9t\u00e9"] = "caf\u00e9 \u4e2d",
        };

        var block = WindowsJobLauncher.BuildEnvironmentBlock(env);

        // A null value omits the variable, as .NET's own block builder does.
        Assert.Equal("A=1\0b=2\0empty=\0PATH=C:\\Windows\0\u00e9t\u00e9=caf\u00e9 \u4e2d\0\0", block);
        Assert.EndsWith("\0\0", block, StringComparison.Ordinal);
    }

    [Fact]
    public void EnvironmentBlock_Empty_IsTwoNulCharacters()
    {
        Assert.Equal("\0\0", WindowsJobLauncher.BuildEnvironmentBlock(new Dictionary<string, string?>()));
    }

    [Theory]
    [InlineData("", "v")]
    [InlineData("a=b", "v")]
    [InlineData("a\0b", "v")]
    [InlineData("k", "v\0w")]
    public void EnvironmentBlock_InvalidEntry_IsRefused(string key, string value)
    {
        Assert.Throws<ArgumentException>(() => WindowsJobLauncher.BuildEnvironmentBlock(new Dictionary<string, string?> { [key] = value }));
    }

    [Fact]
    public void Start_ArgumentsString_IsRefused_OnlyArgumentListIsHonoured()
    {
        // Production caller shape (psi built like SafeProcessRunner's), but with a pasted Arguments string that Windows would drop.
        var psi = new ProcessStartInfo(OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh")
        {
            Arguments = OperatingSystem.IsWindows() ? "/c exit 0" : "-c true",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };

        var ex = Assert.Throws<InvalidOperationException>(() => WindowsJobLauncher.Start(psi));
        Assert.Contains("ArgumentList", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LaunchedProcess_Dispose_SurvivesABrokenStdinPipe_AndStillReleasesEveryMember()
    {
        using var server = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.Out);
        var client = new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.In, server.ClientSafePipeHandle);
        var stdin = new StreamWriter(server) { AutoFlush = false };
        var stdout = new StreamReader(new MemoryStream([1, 2, 3]));
        var stderr = new StreamReader(new MemoryStream([4, 5, 6]));
        var process = new TrackingProcess();
        stdin.Write(new string('x', 64));
        client.Dispose();                // the child end is gone: the final flush of stdin hits a broken pipe
        server.DisposeLocalCopyOfClientHandle();

        var launched = new LaunchedProcess(process, null, stdin, stdout, stderr);
        var thrown = Record.Exception(launched.Dispose);

        Assert.Null(thrown);
        Assert.Throws<ObjectDisposedException>(() => stdout.Peek());
        Assert.Throws<ObjectDisposedException>(() => stderr.Peek());
        Assert.True(process.WasDisposed, "the Process object must be disposed even after the stdin flush failed");
    }

    private sealed class TrackingProcess : Process
    {
        public bool WasDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
            base.Dispose(disposing);
        }
    }

    private const int ProcessWaitSeconds = 30;

    private static readonly TimeSpan SuspendedObservationLimit = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Records, BEFORE the assignment, whether every thread of the launched root is suspended: red if CREATE_SUSPENDED is dropped or ResumeThread
    /// moves before the factory (a running thread never reports WaitReason.Suspended). Polled up to 2 s because a freshly created suspended thread
    /// reports Wait:Suspended only after its first dispatch, which a saturated runner can delay.
    /// </summary>
    private static bool AllThreadsSuspended(Process process)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            process.Refresh();
            var threads = process.Threads.Cast<ProcessThread>().ToArray();
            if (threads.Length > 0 && threads.All(t => t.ThreadState == System.Diagnostics.ThreadState.Wait && t.WaitReason == ThreadWaitReason.Suspended))
            {
                return true;
            }

            Thread.Sleep(10);
        }
        while (clock.Elapsed < SuspendedObservationLimit);

        return false;
    }

    private static ProcessStartInfo CmdScript(string workDir, string scriptName)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            WorkingDirectory = workDir,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add(scriptName);
        psi.Environment.Clear();
        psi.Environment["SystemRoot"] = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
        psi.Environment["PATH"] = Environment.SystemDirectory;
        return psi;
    }

    private static void KillByName(string name)
    {
        foreach (var p in Process.GetProcessesByName(name))
        {
            try { p.Kill(); } catch { }
            p.Dispose();
        }
    }

    [Fact]
    [Trait("Category", "Slow")]
    public async Task ChildIsInJobBeforeItRuns()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // Job Objects and CreateProcess are Windows-only; the pure builders above run everywhere.
        }

        var dir = Path.Combine(Path.GetTempPath(), "rz-jobl-" + Guid.NewGuid().ToString("N"));
        var childName = "rzj" + Guid.NewGuid().ToString("N")[..8];
        Directory.CreateDirectory(dir);
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), Path.Combine(dir, childName + ".exe"));
        // The very first action of the launched cmd.exe is to start the long-running child.
        File.WriteAllText(Path.Combine(dir, "s.cmd"), $"@{childName}.exe -n 30 127.0.0.1\r\n");
        LaunchedProcess? launched = null;
        try
        {
            bool? suspendedAtAssignment = null;
            launched = WindowsJobLauncher.Start(CmdScript(dir, "s.cmd"), ProcessJobLimits.CodingTask, (process, limits) =>
            {
                suspendedAtAssignment = AllThreadsSuspended(process);
                return WindowsProcessJob.CreateAndAssign(process, limits);
            });
            Assert.True(suspendedAtAssignment, "the root must still be suspended when it is put in the job");
            Assert.NotNull(launched.Job);
            var job = launched.Job!;

            var deadline = Stopwatch.StartNew();
            Process[] children;
            while ((children = Process.GetProcessesByName(childName)).Length == 0 && deadline.Elapsed < TimeSpan.FromSeconds(ProcessWaitSeconds))
            {
                await Task.Delay(50);
            }

            Assert.NotEmpty(children);
            Assert.True(job.Contains(launched.Process.Handle), "the launched root must be in the job");
            Assert.All(children, c => Assert.True(job.Contains(c.Handle), "a child spawned by the root's first action must be in the job"));

            job.TerminateAndWait(TimeSpan.FromSeconds(10));

            Assert.True(launched.Process.WaitForExit(TimeSpan.FromSeconds(10)), "the root must be dead after TerminateAndWait");
            Assert.All(children, c => Assert.True(c.WaitForExit(TimeSpan.FromSeconds(10)), "the child must be dead after TerminateAndWait"));
            foreach (var c in children)
            {
                c.Dispose();
            }
        }
        finally
        {
            launched?.Job?.Dispose();
            launched?.Dispose();
            KillByName(childName);
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void AssignmentFailure_TerminatesTheSuspendedChild_WhichNeverRuns()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // Windows-only: elsewhere the launcher does not create a suspended child.
        }

        var dir = Path.Combine(Path.GetTempPath(), "rz-jobl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "s.cmd"), "@echo ran> marker.txt\r\n");
        var pid = 0;
        bool? suspendedAtAssignment = null;
        try
        {
            var ex = Assert.Throws<JobAssignmentException>(() => WindowsJobLauncher.Start(
                CmdScript(dir, "s.cmd"),
                null,
                (process, _) =>
                {
                    pid = process.Id;
                    suspendedAtAssignment = AllThreadsSuspended(process);
                    return null; // simulated assignment failure
                }));

            Assert.True(suspendedAtAssignment, "the child must still be suspended when the assignment fails");

            Assert.Contains("job_assignment_failed", ex.Message, StringComparison.Ordinal);
            Assert.NotEqual(0, pid);
            Assert.True(IsGone(pid), "the suspended child must be terminated before Start returns");
            Assert.False(File.Exists(Path.Combine(dir, "marker.txt")), "the child must never have run");

            // A throwing factory fails closed the same way.
            pid = 0;
            Assert.Throws<JobAssignmentException>(() => WindowsJobLauncher.Start(
                CmdScript(dir, "s.cmd"),
                null,
                (process, _) =>
                {
                    pid = process.Id;
                    throw new InvalidOperationException("boom");
                }));
            Assert.True(IsGone(pid));
            Assert.False(File.Exists(Path.Combine(dir, "marker.txt")));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }

        static bool IsGone(int id)
        {
            try
            {
                using var p = Process.GetProcessById(id);
                return p.HasExited;
            }
            catch (ArgumentException)
            {
                return true;
            }
        }
    }

    private const int MaxSiblings = 200;

    private static readonly TimeSpan PipeEofDeadline = TimeSpan.FromSeconds(10);

    [Fact]
    [Trait("Category", "Slow")]
    public async Task ConcurrentUncontainedSibling_NeverHoldsTheContainedChildPipe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // Handle inheritance across CreateProcess calls is the Windows-only hazard tested here.
        }

        var dir = Path.Combine(Path.GetTempPath(), "rz-jobl-" + Guid.NewGuid().ToString("N"));
        var siblingName = "rzs" + Guid.NewGuid().ToString("N")[..8];
        Directory.CreateDirectory(dir);
        var siblingExe = Path.Combine(dir, siblingName + ".exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), siblingExe);
        File.WriteAllText(Path.Combine(dir, "s.cmd"), "@echo contained\r\n");
        using var stop = new CancellationTokenSource();
        var siblings = new System.Collections.Concurrent.ConcurrentBag<Process>();
        // Siblings that live ~10 min (far beyond the EOF deadline, killed in the finally), started through the host's uncontained door in a
        // tight loop for as long as the contained launches run: a sibling that inherited a child pipe end would hold it past the deadline.
        var starter = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested && siblings.Count < MaxSiblings)
            {
                var psi = new ProcessStartInfo(siblingExe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                psi.ArgumentList.Add("-n");
                psi.ArgumentList.Add("600");
                psi.ArgumentList.Add("127.0.0.1");
                var sibling = WindowsJobLauncher.StartUncontained(psi);
                if (sibling is not null)
                {
                    siblings.Add(sibling);
                }
            }
        });
        try
        {
            for (var i = 0; i < 20; i++)
            {
                using var launched = WindowsJobLauncher.Start(CmdScript(dir, "s.cmd"));
                using var job = launched.Job;
                launched.StandardInput!.Close();
                var stdout = launched.StandardOutput!.ReadToEndAsync();
                var stderr = launched.StandardError!.ReadToEndAsync();
                // EOF on both pipes while the siblings are alive: no sibling inherited a write end of this child's pipes.
                var both = Task.WhenAll(stdout, stderr);
                var finished = await Task.WhenAny(both, Task.Delay(PipeEofDeadline));
                Assert.True(finished == both, $"launch {i}: the contained child's pipes must reach EOF on exit (a concurrent sibling holds them)");
                Assert.Contains("contained", await stdout, StringComparison.Ordinal);
            }

            Assert.Contains(siblings, s => !s.HasExited);
        }
        finally
        {
            await stop.CancelAsync();
            await starter;
            foreach (var sibling in siblings)
            {
                try { sibling.Kill(); } catch { }
                sibling.Dispose();
            }

            KillByName(siblingName);
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
