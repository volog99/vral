using Ryzhuk.Assistant.Core.Broker;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// CLOUD-C1 part B2: DockerSandbox command-line construction only (pure <see cref="DockerArgsBuilder"/>,
/// no Docker daemon, no process). Complements DockerSandboxTests with cross-variant invariants.
/// </summary>
public sealed class DockerSandboxArgsHardeningTests
{
    private static readonly string[] ForbiddenFlags =
    [
        "--privileged", "--cap-add", "--pid", "--ipc", "--uts", "--userns", "--device", "--volumes-from", "--add-host",
        "-v", "--volume", "-e", "--env-file", "--security-opt=seccomp=unconfined", "--entrypoint",
    ];

    private static SandboxExecutionRequest Request(bool network = false, bool protectGit = true, string? output = null, string? cache = null, IReadOnlyDictionary<string, string>? env = null) => new()
    {
        Image = "node@sha256:1111111111111111111111111111111111111111111111111111111111111111",
        WorkingDirectory = "/home/claude/wt/mission-1",
        Program = "pnpm",
        Arguments = ["test"],
        Timeout = TimeSpan.FromSeconds(30),
        AllowNetwork = network,
        ProtectGitDirectoryReadOnly = protectGit,
        OutputDirectory = output,
        CacheVolumeName = cache,
        CacheMountPath = cache is null ? null : "/cache",
        Environment = env ?? new Dictionary<string, string>(StringComparer.Ordinal),
    };

    public static IEnumerable<object[]> Variants()
    {
        yield return [Request()];
        yield return [Request(network: true)];
        yield return [Request(protectGit: false)];
        yield return [Request(output: "/home/claude/out")];
        yield return [Request(cache: "rz-cache-x")];
        yield return [Request(network: true, cache: "rz-cache-x", output: "/home/claude/out", env: new Dictionary<string, string> { ["CI"] = "true" })];
    }

    [Theory]
    [MemberData(nameof(Variants))]
    public void No_privileged_flags_in_any_variant(SandboxExecutionRequest request)
    {
        var args = DockerArgsBuilder.BuildRunArgs(request, "rz-mission-c1", "label");

        foreach (var forbidden in ForbiddenFlags)
        {
            Assert.DoesNotContain(args, a => a == forbidden || a.StartsWith(forbidden + "=", StringComparison.Ordinal));
        }

        Assert.DoesNotContain(args, a => a is "host" || a.Contains("docker.sock", StringComparison.Ordinal));
        Assert.Equal("ALL", ArgAfter(args, "--cap-drop"));
        Assert.Equal("no-new-privileges", ArgAfter(args, "--security-opt"));
        Assert.NotEqual("0", ArgAfter(args, "--user").Split(':')[0]);
    }

    [Fact]
    public void Network_is_none_by_default_and_bridge_only_when_explicitly_allowed()
    {
        Assert.Equal("none", ArgAfter(DockerArgsBuilder.BuildRunArgs(new SandboxExecutionRequest { Image = "i", WorkingDirectory = "/w", Program = "p", Timeout = TimeSpan.FromSeconds(1) }, "n", "l"), "--network"));
        Assert.Equal("bridge", ArgAfter(DockerArgsBuilder.BuildRunArgs(Request(network: true), "n", "l"), "--network"));
    }

    [Fact]
    public void Every_mount_other_than_the_work_tree_and_declared_output_is_readonly_or_a_declared_writable_cache()
    {
        var args = DockerArgsBuilder.BuildRunArgs(Request(cache: "rz-cache-x", output: "/home/claude/out"), "n", "l");
        var mounts = args.Select((a, i) => (a, i)).Where(t => t.a == "--mount").Select(t => args[t.i + 1]).ToList();

        Assert.Equal(4, mounts.Count);
        Assert.Contains(mounts, m => m.EndsWith("target=/work", StringComparison.Ordinal)); // the work tree: writable by design
        Assert.Contains(mounts, m => m.EndsWith("target=/work/.git,readonly", StringComparison.Ordinal));
        Assert.Contains(mounts, m => m.Contains("source=rz-cache-x", StringComparison.Ordinal) && m.EndsWith(",readonly", StringComparison.Ordinal)); // no network: cache read-only
        Assert.Contains(mounts, m => m.EndsWith($"target={DockerArgsBuilder.ContainerOutputDir}", StringComparison.Ordinal)); // declared output
    }

    [Fact]
    public void Output_mount_exists_only_when_declared()
    {
        var args = DockerArgsBuilder.BuildRunArgs(Request(), "n", "l");

        Assert.DoesNotContain(args, a => a.Contains(DockerArgsBuilder.ContainerOutputDir, StringComparison.Ordinal));
    }

    [Fact]
    public void Host_environment_and_secrets_never_appear_in_the_arguments()
    {
        Environment.SetEnvironmentVariable("RZ_C1_HOST_TOKEN", "ghp_hostsecretvalue0123456789abcdefghij");
        try
        {
            var args = DockerArgsBuilder.BuildRunArgs(Request(env: new Dictionary<string, string> { ["CI"] = "true" }), "n", "l");

            Assert.DoesNotContain(args, a => a.Contains("RZ_C1_HOST_TOKEN", StringComparison.Ordinal) || a.Contains("ghp_", StringComparison.Ordinal));
            // only the declared variable and the builder's own HOME are passed, always as KEY=VALUE.
            var envs = args.Select((a, i) => (a, i)).Where(t => t.a == "--env").Select(t => args[t.i + 1]).ToList();
            Assert.Equal(["CI=true", "HOME=/tmp"], envs.OrderBy(e => e, StringComparer.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable("RZ_C1_HOST_TOKEN", null);
        }
    }

    [Theory]
    [InlineData("/w,source=/etc,target=/x")]
    [InlineData("/w\"x")]
    [InlineData("/w=x")]
    public void Mount_option_injection_through_the_work_directory_is_rejected(string workingDirectory)
    {
        var request = Request() with { WorkingDirectory = workingDirectory };

        Assert.Throws<InvalidOperationException>(() => DockerArgsBuilder.BuildRunArgs(request, "n", "l"));
    }

    [Fact]
    public void Mount_option_injection_through_the_output_directory_is_rejected()
    {
        Assert.Throws<InvalidOperationException>(() => DockerArgsBuilder.BuildRunArgs(Request(output: "/o,readonly=false"), "n", "l"));
    }

    private static string ArgAfter(IReadOnlyList<string> args, string flag)
    {
        var i = args.ToList().IndexOf(flag);
        Assert.True(i >= 0 && i < args.Count - 1, $"{flag} missing");
        return args[i + 1];
    }
}
