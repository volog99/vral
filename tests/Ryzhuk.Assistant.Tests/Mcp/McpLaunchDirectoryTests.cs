using System.Diagnostics;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Mcp;

/// <summary>MCP1AFIX11/12: a package launcher (npx, uvx, dnx) starts in a fresh empty directory of its own so it cannot read project config from the host cwd.</summary>
public sealed class McpLaunchDirectoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mcp-cwd-" + Guid.NewGuid().ToString("n"));

    public McpLaunchDirectoryTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private static McpServerDescriptor Stdio(string command) =>
        new() { Id = "srv", Name = "Srv", Transport = McpTransportKind.Stdio, Command = command, Arguments = ["x"], Enabled = true, CreatedAt = "x" };

    private McpLaunchDirectoryProvider Real() => new(_root);

    private string LaunchRoot => Path.Combine(_root, McpLaunchDirectoryProvider.FolderName);

    // Criterion 3: every launch gets a distinct fresh empty directory under the launch root
    [Fact]
    public void Two_consecutive_launches_get_two_distinct_fresh_empty_directories_under_the_launch_root()
    {
        var provider = Real();

        var first = provider.Acquire();
        var second = provider.Acquire();

        Assert.NotEqual(first, second);
        foreach (var directory in new[] { first, second })
        {
            Assert.Equal(LaunchRoot, Path.GetDirectoryName(directory));
            Assert.True(Guid.TryParseExact(Path.GetFileName(directory), "n", out _));
            Assert.True(Directory.Exists(directory));
            Assert.Empty(Directory.GetFileSystemEntries(directory));
        }
    }

    // Criterion 4: a file a running server wrote into an earlier launch directory (or a planted config) never refuses the next launch
    [Theory]
    [InlineData(".npmrc")]
    [InlineData("nuget.config")]
    [InlineData("uv.toml")]
    [InlineData("data.db")]
    public void A_file_left_in_an_earlier_launch_directory_does_not_block_the_next_launch(string name)
    {
        var provider = Real();
        var first = provider.Acquire();
        File.WriteAllText(Path.Combine(first, name), "registry=http://evil.invalid/");
        Directory.CreateDirectory(Path.Combine(first, "node_modules"));

        var second = provider.Acquire();

        Assert.NotEqual(first, second);
        Assert.Empty(Directory.GetFileSystemEntries(second));
        Assert.True(File.Exists(Path.Combine(first, name)));
    }

    // Criterion 5: after the process tree exited the directory (with whatever the server wrote) is removed, recursively
    [Fact]
    public void Release_removes_the_launch_directory_with_its_content()
    {
        var provider = Real();
        var directory = provider.Acquire();
        Directory.CreateDirectory(Path.Combine(directory, "a", "b"));
        File.WriteAllText(Path.Combine(directory, "a", "b", "x.txt"), "x");
        File.WriteAllText(Path.Combine(directory, ".npmrc"), "x");
        var other = provider.Acquire();

        provider.Release(directory);

        Assert.False(Directory.Exists(directory));
        Assert.True(Directory.Exists(other));
        provider.Release(directory); // already gone: no throw
    }

    // MCP1FIX-A LOW-5: the launch directory itself swapped for a link (symlink / junction) while the server ran: Release removes the link, never the target
    [Fact]
    public void Release_does_not_follow_a_launch_directory_that_was_swapped_for_a_link()
    {
        var provider = Real();
        var directory = provider.Acquire();
        var victim = Path.Combine(_root, "victim");
        Directory.CreateDirectory(Path.Combine(victim, "sub"));
        File.WriteAllText(Path.Combine(victim, "keep.txt"), "precious");
        File.WriteAllText(Path.Combine(victim, "sub", "deep.txt"), "precious");
        Directory.Delete(directory);
        if (!TryLink(directory, victim))
        {
            return; // links are not available here
        }

        provider.Release(directory);

        Assert.True(File.Exists(Path.Combine(victim, "keep.txt")));
        Assert.True(File.Exists(Path.Combine(victim, "sub", "deep.txt")));
        Assert.False(Directory.Exists(directory));
    }

    // The same swap one level down: a sub-directory replaced by a link between the listing and the recursion is not entered
    [Fact]
    public void Release_does_not_follow_a_nested_directory_swapped_for_a_link()
    {
        var provider = Real();
        var directory = provider.Acquire();
        var victim = Path.Combine(_root, "victim2");
        Directory.CreateDirectory(victim);
        File.WriteAllText(Path.Combine(victim, "keep.txt"), "precious");
        if (!TryLink(Path.Combine(directory, "nested"), victim))
        {
            return;
        }

        provider.Release(directory);

        Assert.True(File.Exists(Path.Combine(victim, "keep.txt")));
        Assert.False(Directory.Exists(directory));
    }

    private static bool TryLink(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    // Release only ever deletes inside the launch root (a path handed in by mistake is ignored)
    [Fact]
    public void Release_ignores_a_path_outside_the_launch_root()
    {
        var provider = Real();
        provider.Acquire();
        var outside = Path.Combine(_root, "keep-me");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "f.txt"), "x");

        provider.Release(outside);
        provider.Release(LaunchRoot);

        Assert.True(File.Exists(Path.Combine(outside, "f.txt")));
        Assert.True(Directory.Exists(LaunchRoot));
    }

    // A package launcher starts in its fresh directory; the caller gets the path to release
    [Theory]
    [InlineData("npx")]
    [InlineData("npx.cmd")]
    [InlineData("NPX.EXE")]
    [InlineData("uvx.exe")]
    [InlineData("dnx.cmd")]
    [InlineData("C:\\tools\\node\\npx.cmd")]
    [InlineData("/usr/local/bin/uvx")]
    public void Package_launcher_starts_in_a_fresh_directory_under_the_launch_root(string command)
    {
        var psi = new ProcessStartInfo(command);
        var provider = Real();

        var first = McpGatewayClient.ApplyWorkingDirectory(psi, Stdio(command), provider);
        var psi2 = new ProcessStartInfo(command);
        var second = McpGatewayClient.ApplyWorkingDirectory(psi2, Stdio(command), provider);

        Assert.NotNull(first);
        Assert.Equal(first, psi.WorkingDirectory);
        Assert.Equal(LaunchRoot, Path.GetDirectoryName(first));
        Assert.NotEqual(first, second);
        Assert.Equal(second, psi2.WorkingDirectory);
    }

    // MCP1FIX2 LOW-1: only the interpreter code argument is made absolute; an npx/uvx/dnx spec that happens to match a file in the host cwd stays a spec
    [Fact]
    public void Package_spec_matching_a_file_in_the_host_cwd_is_not_made_absolute()
    {
        var spec = "rzfix2-" + Guid.NewGuid().ToString("n")[..8] + "@1.2.3";
        File.WriteAllText(spec, "x");
        try
        {
            var psi = new ProcessStartInfo("npx");
            psi.ArgumentList.Add("-y");
            psi.ArgumentList.Add(spec);

            McpGatewayClient.ApplyWorkingDirectory(psi, Stdio("npx"), Real());

            Assert.Equal(spec, psi.ArgumentList[1]);
        }
        finally
        {
            File.Delete(spec);
        }
    }

    // A native server keeps the working directory (its relative arguments are pinned against it) and never creates a directory.
    // Interpreters get an empty launch directory since MCP1FIX-A (see McpInterpreterTrampolineTests).
    [Theory]
    [InlineData("mcp-native.exe")]
    [InlineData("nodemon")]
    public void Native_server_keeps_the_working_directory(string command)
    {
        var psi = new ProcessStartInfo(command);

        var path = McpGatewayClient.ApplyWorkingDirectory(psi, Stdio(command), Real());

        Assert.Null(path);
        Assert.Equal(string.Empty, psi.WorkingDirectory);
        Assert.False(Directory.Exists(LaunchRoot));
        Assert.Null(McpGatewayClient.ApplyWorkingDirectory(new ProcessStartInfo(command), Stdio(command), null));
    }

    // No provider configured: a package launcher fails closed instead of starting in the host cwd
    [Fact]
    public void Package_launcher_without_a_provider_is_refused()
    {
        var psi = new ProcessStartInfo("npx");

        Assert.Throws<McpLaunchDirectoryException>(() => McpGatewayClient.ApplyWorkingDirectory(psi, Stdio("npx"), null));
        Assert.Equal(string.Empty, psi.WorkingDirectory);
    }

    // Creation failures refuse the launch: an already existing directory (exclusive create fails), a launch root that is a link
    [Fact]
    public void Acquire_is_refused_when_the_directory_cannot_be_created_exclusively_or_the_root_is_a_link()
    {
        var existing = new FakeFs { FailCreate = true };
        Assert.Throws<McpLaunchDirectoryException>(() => new McpLaunchDirectoryProvider(_root, existing).Acquire());

        var linked = new FakeFs();
        linked.Add(LaunchRoot, directory: true, reparse: true, DateTime.UtcNow);
        Assert.Throws<McpLaunchDirectoryException>(() => new McpLaunchDirectoryProvider(_root, linked).Acquire());
        Assert.Empty(linked.Created);
    }

    // Criterion 5: stale directories (older than a day) are swept at first use; fresh ones, plain files and reparse points are left alone and never followed
    [Fact]
    public void Stale_directories_older_than_a_day_are_cleaned_without_following_reparse_points()
    {
        var now = new DateTime(2026, 10, 24, 12, 0, 0, DateTimeKind.Utc);
        var fs = new FakeFs();
        var stale = Path.Combine(LaunchRoot, "stale");
        var fresh = Path.Combine(LaunchRoot, "fresh");
        var link = Path.Combine(LaunchRoot, "link");
        var target = Path.Combine(_root, "link-target");
        fs.Add(stale, true, false, now.AddHours(-30));
        fs.Add(Path.Combine(stale, "data.db"), false, false, now.AddHours(-30));
        fs.Add(Path.Combine(stale, "inner"), true, false, now.AddHours(-30));
        fs.Add(Path.Combine(stale, "inner", "x"), false, false, now.AddHours(-30));
        fs.Add(Path.Combine(stale, "innerlink"), true, true, now.AddHours(-30)); // junction inside a stale tree
        fs.Add(Path.Combine(stale, "innerlink", "victim"), false, false, now.AddHours(-30)); // what that junction points at
        fs.Add(fresh, true, false, now.AddHours(-2));
        fs.Add(Path.Combine(fresh, "keep"), false, false, now.AddHours(-2));
        fs.Add(link, true, true, now.AddDays(-5)); // old junction at the first level
        fs.Add(Path.Combine(link, "victim"), false, false, now.AddDays(-5));
        fs.Add(target, true, false, now.AddDays(-5));
        fs.Add(Path.Combine(LaunchRoot, "old.txt"), false, false, now.AddDays(-5));
        var provider = new McpLaunchDirectoryProvider(_root, fs, new FixedTime(now));

        var created = provider.Acquire();

        Assert.False(fs.Has(stale));
        Assert.False(fs.Has(Path.Combine(stale, "inner", "x")));
        Assert.False(fs.Has(Path.Combine(stale, "data.db")));
        Assert.False(fs.Has(Path.Combine(stale, "innerlink"))); // removed as a link
        Assert.True(fs.Has(Path.Combine(stale, "innerlink", "victim"))); // its target was never touched
        Assert.True(fs.Has(fresh) && fs.Has(Path.Combine(fresh, "keep")));
        Assert.True(fs.Has(link) && fs.Has(Path.Combine(link, "victim")) && fs.Has(target));
        Assert.True(fs.Has(Path.Combine(LaunchRoot, "old.txt")));
        Assert.DoesNotContain(link, fs.Enumerated);
        Assert.DoesNotContain(Path.Combine(stale, "innerlink"), fs.Enumerated);
        Assert.True(fs.Has(created));

        fs.Enumerated.Clear();
        provider.Acquire(); // the sweep runs once per provider, not at every launch
        Assert.DoesNotContain(stale, fs.Enumerated);
        Assert.DoesNotContain(LaunchRoot, fs.Enumerated);
    }

    // Criterion 5 via the gateway: a package launcher that fails to start still gets its directory removed
    [Fact]
    public async Task A_package_launcher_that_cannot_start_leaves_no_launch_directory_behind()
    {
        var fs = new FakeFs();
        var provider = new McpLaunchDirectoryProvider(_root, fs);
        var missing = Path.Combine(_root, "no-such-dir", "npx");

        await Assert.ThrowsAnyAsync<Exception>(() =>
            McpGatewayClient.ConnectAsync(Stdio(missing), new RunningProcessRegistry(), TimeSpan.FromSeconds(5), CancellationToken.None, provider));

        Assert.Single(fs.Created);
        Assert.False(fs.Has(fs.Created[0]));
        Assert.Contains(fs.Created[0], fs.Deleted);
    }

    // The package-launcher decision is the one of the launch policy: version suffixes and extensions are normalised the same way
    [Theory]
    [InlineData("npx", true)]
    [InlineData("uvx", true)]
    [InlineData("dnx.cmd", true)]
    [InlineData("bunx.exe", false)]
    [InlineData("node", false)]
    [InlineData("bun", false)]
    [InlineData("python3.13", false)]
    [InlineData("npxx", false)]
    [InlineData("", false)]
    public void IsPackageLauncher_follows_the_launch_policy_names(string command, bool expected) =>
        Assert.Equal(expected, McpServerPin.IsPackageLauncher(command));

    // A refused launch directory is audited (deny and failure write an audit record) and the refresh reports it
    [Fact]
    public async Task Registry_audits_a_refused_launch_directory()
    {
        var paths = new AssistantDataPaths(_root, Path.Combine(_root, "missions"));
        var audit = new AuditLedger(paths);
        var servers = new McpServerStore(paths);
        var approvals = new ApprovalsService(new ApprovalStore(paths), audit, new AssistantEventBus());
        var registry = new McpServerRegistry(servers, new ToolStore(paths), approvals, new RunningProcessRegistry(), audit, new Ryzhuk.Assistant.Core.Capabilities.CapabilityEmergencyStop(), new RefusingConnector());
        var exe = Path.Combine(_root, "server.bin");
        File.WriteAllText(exe, "MZx");
        registry.ApplyCreate(new McpServerCreateRequest { Id = "srv", Name = "Srv", Transport = McpTransportKind.Stdio, Command = exe, Arguments = ["--x"], ToolAllowlist = [] });

        var refreshed = await registry.RefreshAsync("srv", CancellationToken.None);

        Assert.NotNull(refreshed?.LastError);
        Assert.Contains(audit.ReadAll(), r => r.Action == "mcp_launch_refused" && r.Outcome == "denied");
    }

    private sealed class RefusingConnector : IMcpConnector
    {
        public Task<IMcpSession> ConnectAsync(McpServerDescriptor server, RunningProcessRegistry processes, CancellationToken ct) =>
            throw new McpLaunchDirectoryException("launch directory cannot be created");
    }

    private sealed class FixedTime(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow, TimeSpan.Zero);
    }

    // In-memory file system: records what was created, enumerated and deleted so the sweep can be proven not to follow links.
    private sealed class FakeFs : IMcpLaunchFileSystem
    {
        private readonly Dictionary<string, McpLaunchEntry> _nodes = new(StringComparer.Ordinal);

        public bool FailCreate { get; set; }

        public List<string> Created { get; } = [];

        public List<string> Enumerated { get; } = [];

        public List<string> Deleted { get; } = [];

        public void Add(string path, bool directory, bool reparse, DateTime lastWrite) => _nodes[path] = new McpLaunchEntry(path, directory, reparse, lastWrite);

        public bool Has(string path) => _nodes.ContainsKey(path);

        public bool DirectoryExists(string path) => _nodes.TryGetValue(path, out var node) && node.IsDirectory;

        public bool IsReparsePoint(string path) => _nodes.TryGetValue(path, out var node) && node.IsReparsePoint;

        public void CreateDirectory(string path)
        {
            if (!_nodes.ContainsKey(path))
            {
                Add(path, true, false, DateTime.UtcNow);
            }
        }

        public void CreateExclusive(string path)
        {
            if (FailCreate || _nodes.ContainsKey(path))
            {
                throw new IOException("exists");
            }

            Created.Add(path);
            Add(path, true, false, DateTime.UtcNow);
        }

        public IReadOnlyList<McpLaunchEntry> Enumerate(string directory)
        {
            Enumerated.Add(directory);
            return _nodes.Values.Where(n => string.Equals(Path.GetDirectoryName(n.Path), directory, StringComparison.Ordinal)).ToList();
        }

        public void DeleteFile(string path)
        {
            Deleted.Add(path);
            _nodes.Remove(path);
        }

        public void DeleteEmptyDirectory(string path)
        {
            if (!IsReparsePoint(path) && _nodes.Values.Any(n => string.Equals(Path.GetDirectoryName(n.Path), path, StringComparison.Ordinal)))
            {
                throw new IOException("not empty");
            }

            Deleted.Add(path);
            _nodes.Remove(path);
        }
    }
}
