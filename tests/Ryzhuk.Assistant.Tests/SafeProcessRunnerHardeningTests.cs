using System.Diagnostics;
using System.Reflection;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-003b (M2/M3 follow-ups of the TASK-003a security review): children of
/// <c>SafeProcessRunner</c> get EOF on stdin, the shared broker/mission environment never carries
/// the coding-agent-only probe variable, and the probe environment cannot be mutated.
/// <c>SafeProcessRunner</c> is <c>internal</c> and reached through <c>InternalsVisibleTo</c>;
/// <c>ProcessEnvironmentAllowlist</c> is still reached by reflection.
/// </summary>
public sealed class SafeProcessRunnerHardeningTests
{
    private const string ProbeVariable = "NoDefaultCurrentDirectoryInExePath";

    private static readonly Assembly CoreAssembly = typeof(SafeProcessResult).Assembly;

    private static Task<SafeProcessResult> RunSafe(string program, string[] args, string workingDirectory, TimeSpan timeout) =>
        SafeProcessRunner.RunAsync(program, args, workingDirectory, timeout, CancellationToken.None, maxOutputChars: 10_000);

    /// <summary>A program that reads stdin until EOF and then exits on its own, or null when the OS has none.</summary>
    private static (string Program, string[] Args)? StdinReader()
    {
        if (OperatingSystem.IsWindows())
        {
            // findstr with a never-matching literal reads stdin to EOF, exits 1 (no match).
            var findstr = Path.Combine(Environment.SystemDirectory, "findstr.exe");
            return File.Exists(findstr) ? (findstr, ["/C:rz-never-matches-9c1f"]) : null;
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

    [SkippableFact]
    public async Task Child_receives_EOF_on_stdin_and_exits_without_hitting_the_timeout()
    {
        var reader = StdinReader();
        Skip.If(reader is null, "no stdin-reading utility available on this OS");

        var stopwatch = Stopwatch.StartNew();
        var result = await RunSafe(reader!.Value.Program, reader.Value.Args, Path.GetTempPath(), TimeSpan.FromSeconds(30));
        stopwatch.Stop();

        Assert.True(result.Started);
        Assert.Null(result.Error); // a timeout/cancel would be reported here
        Assert.NotNull(result.ExitCode);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(25), "child did not see EOF on stdin");
    }

    [Fact]
    public async Task Already_cancelled_token_never_starts_the_process()
    {
        // A program that cannot be launched: if the pre-check were missing, Process.Start would fail and report that
        // error instead of the cancellation. With the pre-check nothing is spawned and the call reports "annullato".
        var missing = Path.Combine(Path.GetTempPath(), "rz-never-launched-" + Guid.NewGuid().ToString("N"));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var result = await SafeProcessRunner.RunAsync(missing, [], Path.GetTempPath(), TimeSpan.FromSeconds(30), cts.Token, maxOutputChars: 1_000);

        Assert.True(result.Started);
        Assert.Null(result.ExitCode);
        Assert.Equal("annullato", result.Error);
    }

    [Fact]
    public void Shared_broker_and_mission_environment_never_carries_the_probe_only_variable()
    {
        var allowlist = CoreAssembly.GetType("Ryzhuk.Assistant.Core.Runtime.ProcessEnvironmentAllowlist", throwOnError: true)!;

        var allowed = (IReadOnlySet<string>)allowlist.GetField("AllowedNames", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        Assert.DoesNotContain(ProbeVariable, allowed);

        // Produced environment: even if the variable were present in the parent, Apply strips it.
        var psi = new ProcessStartInfo("unused") { UseShellExecute = false };
        psi.Environment[ProbeVariable] = "1";
        allowlist.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [psi, null]);
        Assert.DoesNotContain(psi.Environment.Keys, k => string.Equals(k, ProbeVariable, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Probe_extra_environment_is_immutable()
    {
        var env = CodingAgentProbeEnvironment.ExtraEnvironment;

        var mutable = Assert.IsAssignableFrom<IDictionary<string, string>>(env);
        Assert.Throws<NotSupportedException>(() => mutable.Add("X", "1"));
        Assert.Throws<NotSupportedException>(() => mutable[ProbeVariable] = "0");
        Assert.Throws<NotSupportedException>(() => mutable.Remove(ProbeVariable));
        Assert.Equal("1", env[ProbeVariable]);
        Assert.Equal("1", env["nodefaultcurrentdirectoryinexepath"]); // OrdinalIgnoreCase lookup
    }
}
