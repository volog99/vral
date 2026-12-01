using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Mcp;

/// <summary>MCP1AFIX: review findings F1-F7 on MCP1a (pin covers server code, narrow invoke write-back, allowlist/hash gates, alarm clear, resolved launch path).</summary>
public sealed class McpServerPinFixTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mcp-fix-" + Guid.NewGuid().ToString("n"));
    private readonly string _binDir;
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly ToolStore _tools;
    private readonly McpServerStore _servers;
    private readonly GatedConnector _connector = new();
    private readonly McpServerRegistry _registry;
    private readonly ToolRegistry _toolRegistry;

    public McpServerPinFixTests()
    {
        Directory.CreateDirectory(_root);
        _ownerRootScope = McpServerPin.UseOwnerRootForTests(_root); // the scripts these tests pin live directly under the temp root
        _binDir = Path.Combine(_root, "bin");
        Directory.CreateDirectory(_binDir);
        _paths = new AssistantDataPaths(_root, Path.Combine(_root, "missions"));
        _audit = new AuditLedger(_paths);
        _tools = new ToolStore(_paths);
        _servers = new McpServerStore(_paths);
        var approvals = new ApprovalsService(new ApprovalStore(_paths), _audit, new AssistantEventBus());
        var processes = new RunningProcessRegistry();
        _registry = new McpServerRegistry(_servers, _tools, approvals, processes, _audit, new Ryzhuk.Assistant.Core.Capabilities.CapabilityEmergencyStop(), _connector, executableSearchPath: _binDir);
        _toolRegistry = new ToolRegistry(_tools, new LocalTools(_paths, processes), _registry, approvals);
    }

    private readonly IDisposable _ownerRootScope;

    public void Dispose()
    {
        _ownerRootScope.Dispose();
        TestDirectories.DeleteRecursive(_root);
    }

    private string Bin(string name, string content = "bin")
    {
        var path = Path.Combine(_binDir, name);
        File.WriteAllText(path, "MZ" + content); // PE magic: the allowlist policy only accepts a native executable
        return path;
    }

    private McpServerCreateRequest Request(string command, string[] args, params string[] allow) => new()
    {
        Id = "srv",
        Name = "Srv",
        Transport = McpTransportKind.Stdio,
        Command = command,
        Arguments = args,
        ToolAllowlist = allow,
    };

    private async Task<ToolDescriptor> RefreshedOnTool(string description = "d")
    {
        Bin("mysrv");
        _registry.ApplyCreate(Request("mysrv", ["--x"], "echo"));
        _connector.Tools = [new McpToolInfo("echo", description, "{}")];
        await _registry.RefreshAsync("srv", CancellationToken.None);
        _tools.Upsert(_tools.Get("srv.echo")! with { State = PermissionToggle.On });
        return _tools.Get("srv.echo")!;
    }

    // F1 / criterion 1
    [Theory]
    [InlineData("npx", "-y", "pkg")]
    [InlineData("npx", "-y", "pkg@latest")]
    [InlineData("uvx", "pkg>=1.0")]
    [InlineData("node", "-e", "require('x')")]
    [InlineData("python", "-m", "somepkg")]
    public async Task Launcher_without_exact_version_or_existing_file_is_refused_on_create_and_refresh(string launcher, params string[] args)
    {
        Bin(launcher);

        var (_, error) = _registry.ValidateCreate(Request(launcher, args));
        Assert.NotNull(error);
        Assert.ThrowsAny<InvalidOperationException>(() => _registry.ApplyCreate(Request(launcher, args)));

        // A server already in the store (older version / tampering) is refused at refresh without connecting.
        _servers.Upsert(new McpServerDescriptor { Id = "srv", Name = "Srv", Transport = McpTransportKind.Stdio, Command = launcher, Arguments = args.ToList(), Enabled = true, CreatedAt = "x" });
        var refreshed = await _registry.RefreshAsync("srv", CancellationToken.None);
        Assert.NotNull(refreshed!.LastError);
        Assert.Equal(0, _connector.Connects);
        Assert.Null(_servers.Get("srv")!.PinFingerprint);
    }

    [Theory]
    [InlineData("npx", "-y", "@scope/pkg@1.2.3")]
    [InlineData("uvx", "pkg==1.2.3")]
    public void Launcher_with_exact_version_is_accepted(string launcher, params string[] args)
    {
        Bin(launcher);

        var (_, error) = _registry.ValidateCreate(Request(launcher, args));
        var server = _registry.ApplyCreate(Request(launcher, args));

        Assert.Null(error);
        Assert.NotNull(server.PinFingerprint);
    }

    // F1 / criterion 2
    [Fact]
    public async Task Interpreter_script_content_change_refuses_the_call_via_pin_mismatch()
    {
        Bin("node");
        var script = Path.Combine(_root, "server.js");
        File.WriteAllText(script, "v1");
        _registry.ApplyCreate(Request("node", [script], "echo"));
        _connector.Tools = [new McpToolInfo("echo", "d", "{}")];
        await _registry.RefreshAsync("srv", CancellationToken.None);
        Assert.Equal(1, _connector.Connects);

        File.WriteAllText(script, "v2 evil");
        var call = await _registry.CallToolAsync("srv", "echo", new Dictionary<string, object?>(), CancellationToken.None);

        Assert.False(call.Success);
        Assert.Contains("pin", call.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, _connector.Connects);
    }

    // F2 / criterion 3
    [Fact]
    public async Task Stalled_call_does_not_overwrite_forced_off_alarm_and_new_hash_written_by_a_concurrent_refresh()
    {
        await RefreshedOnTool("original");
        _connector.StallCalls = true;
        var stalled = _toolRegistry.ExecuteAsync("srv.echo", new Dictionary<string, object?>(), CancellationToken.None);
        await _connector.CallEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));

        _connector.Tools = [new McpToolInfo("echo", "changed by server", "{}")];
        await _registry.RefreshAsync("srv", CancellationToken.None);
        Assert.Equal(PermissionToggle.Off, _tools.Get("srv.echo")!.State);

        _connector.ReleaseCall.TrySetResult();
        var result = await stalled;

        Assert.True(result.Success);
        var after = _tools.Get("srv.echo")!;
        Assert.Equal(PermissionToggle.Off, after.State);
        Assert.NotNull(after.ChangeAlarm);
        Assert.Equal("changed by server", after.Description);
        Assert.NotNull(after.LastInvokedAt);
    }

    // F3 / criterion 4
    [Fact]
    public async Task Tool_off_allowlist_or_without_definition_hash_cannot_be_enabled_or_called()
    {
        await RefreshedOnTool();
        _connector.Tools = [new McpToolInfo("echo", "d", "{}"), new McpToolInfo("rogue", "d", "{}")];
        await _registry.RefreshAsync("srv", CancellationToken.None);
        var connectsBefore = _connector.Connects;

        Assert.ThrowsAny<InvalidOperationException>(() => _toolRegistry.ApplyPatch("srv.rogue", new ToolPatchRequest { State = PermissionToggle.On }));
        var rogueCall = await _registry.CallToolAsync("srv", "rogue", new Dictionary<string, object?>(), CancellationToken.None);
        Assert.False(rogueCall.Success);

        _tools.Upsert(_tools.Get("srv.echo")! with { DefinitionSha256 = null });
        Assert.ThrowsAny<InvalidOperationException>(() => _toolRegistry.ApplyPatch("srv.echo", new ToolPatchRequest { State = PermissionToggle.On }));
        var noHashCall = await _registry.CallToolAsync("srv", "echo", new Dictionary<string, object?>(), CancellationToken.None);
        Assert.False(noHashCall.Success);
        Assert.Equal(connectsBefore, _connector.Connects);
        Assert.Equal(PermissionToggle.Off, _tools.Get("srv.rogue")!.State);
    }

    // F4 / criterion 5
    [Fact]
    public async Task Legacy_null_allowlist_is_left_alone_by_refresh_but_explicit_empty_allows_none()
    {
        await RefreshedOnTool();
        _servers.Upsert(_servers.Get("srv")! with { ToolAllowlist = null });

        await _registry.RefreshAsync("srv", CancellationToken.None);
        Assert.Equal(PermissionToggle.On, _tools.Get("srv.echo")!.State);

        _servers.Upsert(_servers.Get("srv")! with { ToolAllowlist = [] });
        await _registry.RefreshAsync("srv", CancellationToken.None);
        Assert.Equal(PermissionToggle.Off, _tools.Get("srv.echo")!.State);
    }

    // F4
    [Fact]
    public async Task Set_allowlist_updates_server_turns_dropped_tools_off_and_changes_the_approval_hash()
    {
        await RefreshedOnTool();
        var hashBefore = _registry.CurrentHash("srv");

        var updated = _registry.ApplySetAllowlist("srv", ["other"]);

        Assert.Equal(["other"], updated!.ToolAllowlist);
        Assert.Equal(PermissionToggle.Off, _tools.Get("srv.echo")!.State);
        Assert.NotEqual(hashBefore, _registry.CurrentHash("srv"));
        Assert.Null(_registry.ApplySetAllowlist("missing", []));
        Assert.Contains(_audit.ReadAll(), r => r.Action == "mcp_allowlist_set");
    }

    // MCP1BA: create and the owner edit share one allowlist rule set.
    [Theory]
    [InlineData("")]
    [InlineData("a\u0000b")]
    [InlineData("a\tb")]
    [InlineData("café")]
    [InlineData("toolong")]
    [InlineData("toomany")]
    public void Create_refuses_an_allowlist_the_owner_edit_would_refuse(string entry)
    {
        List<string> allowlist = entry switch
        {
            "toolong" => [new string('a', McpServerRegistry.MaxAllowlistNameLength + 1)],
            "toomany" => Enumerable.Range(0, McpServerRegistry.MaxAllowlistEntries + 1).Select(i => $"t{i}").ToList(),
            _ => [entry],
        };
        var request = new McpServerCreateRequest { Id = "new", Name = "New", Transport = McpTransportKind.Http, Url = "http://127.0.0.1:1/mcp", ToolAllowlist = allowlist };

        Assert.NotNull(McpServerRegistry.AllowlistRefusal(allowlist));
        var (_, error) = _registry.ValidateCreate(request);
        Assert.NotNull(error);
        if (entry.Length > 0)
        {
            Assert.DoesNotContain(entry, error!.Message, StringComparison.Ordinal);
        }

        Assert.Null(_registry.ValidateCreate(request with { ToolAllowlist = ["echo", "a.b-c_D9", new string('a', McpServerRegistry.MaxAllowlistNameLength)] }).Error);
    }

    // F5 / criterion 6
    [Fact]
    public async Task Owner_reenabling_an_alarmed_tool_clears_the_change_alarm()
    {
        await RefreshedOnTool("original");
        _connector.Tools = [new McpToolInfo("echo", "changed", "{}")];
        await _registry.RefreshAsync("srv", CancellationToken.None);
        Assert.NotNull(_tools.Get("srv.echo")!.ChangeAlarm);

        // MCPPIN1: re-enabling a changed tool first needs the owner's approval of the new hash.
        var changed = _tools.Get("srv.echo")!;
        Assert.NotNull(_registry.ApplyToolApprove(new McpServerRegistry.ToolApprovePayload("srv.echo", changed.ApprovedDefinitionSha256!, changed.DefinitionSha256!)));
        var patched = _toolRegistry.ApplyPatch("srv.echo", new ToolPatchRequest { State = PermissionToggle.On });

        Assert.Equal(PermissionToggle.On, patched!.State);
        Assert.Null(patched.ChangeAlarm);
        Assert.Null(_tools.Get("srv.echo")!.ChangeAlarm);
    }

    // F6 / criterion 7
    [Fact]
    public async Task Bare_command_is_resolved_once_and_the_hashed_absolute_path_is_what_gets_launched()
    {
        var hashed = Bin("mysrv", "the hashed one");
        var otherDir = Path.Combine(_root, "decoy");
        Directory.CreateDirectory(otherDir);
        File.WriteAllText(Path.Combine(otherDir, "mysrv"), "decoy");

        var server = _registry.ApplyCreate(Request("mysrv", ["--x"], "echo"));
        _connector.Tools = [new McpToolInfo("echo", "d", "{}")];
        await _registry.RefreshAsync("srv", CancellationToken.None);
        await _registry.CallToolAsync("srv", "echo", new Dictionary<string, object?>(), CancellationToken.None);

        Assert.NotNull(server.PinExecutableSha256);
        Assert.Equal(2, _connector.LaunchedCommands.Count);
        Assert.All(_connector.LaunchedCommands, c =>
        {
            Assert.True(Path.IsPathRooted(c));
            Assert.Equal(Path.GetFullPath(hashed), c);
        });
    }

    [Fact]
    public void Hashed_executable_is_opened_with_FileShare_Read_so_a_concurrent_writer_fails_closed()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // FileShare conflicts are only enforced by the OS on Windows.
        }

        var exe = Bin("mysrv");
        using var writer = new FileStream(exe, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);

        Assert.ThrowsAny<InvalidOperationException>(() => McpServerPin.Compute(
            new McpServerDescriptor { Id = "s", Name = "s", Transport = McpTransportKind.Stdio, Command = exe, CreatedAt = "x" }));
    }

    // F7
    [Fact]
    public async Task Mcp_tool_result_is_mapped_to_untrusted_output_even_if_the_session_says_trusted()
    {
        await RefreshedOnTool();

        var result = await _toolRegistry.ExecuteAsync("srv.echo", new Dictionary<string, object?>(), CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(result.UntrustedOutput);
    }

    // MCP1AFIX2 R1 / criteria 1, 2, 4: the argument that names the code must carry the exact version; meta-launchers and shells are refused outright.
    [Theory]
    [InlineData("npx", "-y", "pkg@latest", "--config", "{file}")]
    [InlineData("npx", "-y", "pkg", "x@1.0.0")]
    [InlineData("npx", "-y", "--package=evil@latest", "pkg@1.2.3")]
    [InlineData("npx", "-y", "-p", "evil", "pkg@1.2.3")]
    [InlineData("npx", "-y", "pkg@^1.2.3")]
    [InlineData("npx", "-y", "pkg@~1.2.3")]
    [InlineData("npx", "-y", "pkg@*")]
    [InlineData("npx", "-y", "pkg@1.x")]
    [InlineData("npx", "-y", "pkg@1.2.3#frag")]
    [InlineData("npx", "-y", "https://host/x@1.2.3")]
    [InlineData("npx", "-y", "git+https://h/r@1.2.3")]
    [InlineData("npx", "-y", "file:../x@1.2.3")]
    [InlineData("npx", "-y", "https://host/x.tgz")]
    [InlineData("uvx", "git+https://h/r==1.2.3")]
    [InlineData("uvx", "pkg==1.*")]
    [InlineData("uvx", "--from", "evil", "pkg==1.2.3")]
    [InlineData("node", "--require", "{file}", "{file}")]
    [InlineData("python3.12.exe", "-m", "pkg")]
    [InlineData("dotnet", "run")]
    [InlineData("dotnet", "tool", "run", "x")]
    [InlineData("java", "-cp", "x", "Main")]
    [InlineData("cmd", "/c", "npx", "-y", "pkg@1.2.3")]
    [InlineData("powershell", "-Command", "x")]
    [InlineData("pwsh", "-File", "{file}")]
    [InlineData("sh", "-c", "x")]
    [InlineData("bash", "{file}")]
    [InlineData("zsh", "{file}")]
    [InlineData("env", "npx", "pkg@1.2.3")]
    [InlineData("uv", "tool", "run", "pkg==1.2.3")]
    [InlineData("npm", "exec", "pkg@1.2.3")]
    [InlineData("pnpm", "dlx", "pkg@1.2.3")]
    [InlineData("yarn", "dlx", "pkg@1.2.3")]
    [InlineData("py", "-m", "pkg")]
    [InlineData("pipx", "run", "pkg==2.0.1")]
    [InlineData("wsl", "x")]
    [InlineData("start", "x")]
    [InlineData("cmd.exe", "/c", "x")]
    [InlineData("powershell.exe", "-Command", "x")]
    public async Task Launch_policy_refuses_every_bypass_form_on_create_and_refresh(string launcher, params string[] rawArgs)
    {
        Bin(launcher);
        var file = Path.Combine(_root, "existing.json");
        File.WriteAllText(file, "{}");
        var args = rawArgs.Select(a => a == "{file}" ? file : a).ToArray();

        var (_, error) = _registry.ValidateCreate(Request(launcher, args));
        Assert.NotNull(error);
        Assert.ThrowsAny<InvalidOperationException>(() => _registry.ApplyCreate(Request(launcher, args)));

        _servers.Upsert(new McpServerDescriptor { Id = "srv", Name = "Srv", Transport = McpTransportKind.Stdio, Command = launcher, Arguments = args.ToList(), Enabled = true, CreatedAt = "x" });
        var refreshed = await _registry.RefreshAsync("srv", CancellationToken.None);
        Assert.NotNull(refreshed!.LastError);
        Assert.Equal(0, _connector.Connects);
        Assert.Null(_servers.Get("srv")!.PinFingerprint);
    }

    // MCP1AFIX2 criterion 3 and the accepted forms of each launcher
    [Theory]
    [InlineData("python3.12.exe", "{file}")]
    [InlineData("node.exe", "{file}", "--flag")]
    [InlineData("python3", "{file}")]
    [InlineData("dotnet", "exec", "{dll}")]
    [InlineData("dotnet", "{dll}")]
    [InlineData("java", "-jar", "{file}")]
    [InlineData("npx.exe", "-y", "pkg@1.2.3", "x@latest", "--flag")]
    [InlineData("uvx", "-q", "pkg==1.2.3")]
    public void Launcher_whose_code_argument_is_exact_or_a_hashed_file_is_accepted_and_pinned(string launcher, params string[] rawArgs)
    {
        Bin(launcher);
        var file = Path.Combine(_root, "server.bin");
        File.WriteAllText(file, "v1");
        var dll = Path.Combine(_root, "server.dll"); // dotnet needs a .dll (MCP1AFIX3)
        File.WriteAllText(dll, "v1");
        var args = rawArgs.Select(a => a == "{file}" ? file : a == "{dll}" ? dll : a).ToArray();

        var (_, error) = _registry.ValidateCreate(Request(launcher, args));
        var server = _registry.ApplyCreate(Request(launcher, args));

        Assert.Null(error);
        Assert.NotNull(server.PinFingerprint);
    }

    [Fact]
    public async Task Python_versioned_executable_script_change_is_a_pin_mismatch()
    {
        Bin("python3.12.exe");
        var script = Path.Combine(_root, "server.py");
        File.WriteAllText(script, "v1");
        _registry.ApplyCreate(Request("python3.12.exe", [script], "echo"));
        File.WriteAllText(script, "v2 evil");

        var call = await _registry.CallToolAsync("srv", "echo", new Dictionary<string, object?>(), CancellationToken.None);

        Assert.False(call.Success);
        Assert.Equal(0, _connector.Connects);
    }

    // MCP1AFIX2 R3 / criterion 6
    [Theory]
    [InlineData("a&b")]
    [InlineData("a|b")]
    [InlineData("a<b")]
    [InlineData("a>b")]
    [InlineData("a^b")]
    [InlineData("%PATH%")]
    [InlineData("a\"b")]
    [InlineData("a\nb")]
    public void Cmd_or_bat_target_with_shell_metacharacters_in_an_argument_is_refused(string badArgument)
    {
        foreach (var name in new[] { "npx.cmd", "tool.bat" })
        {
            Bin(name);
            var request = Request(name, name == "npx.cmd" ? ["-y", "pkg@1.2.3", badArgument] : [badArgument]);
            var (_, error) = _registry.ValidateCreate(request);
            Assert.NotNull(error);
            Assert.ThrowsAny<InvalidOperationException>(() => _registry.ApplyCreate(request));
        }
    }

    [Fact]
    public void Cmd_target_with_plain_arguments_is_accepted()
    {
        Bin("npx.cmd");
        var request = Request("npx.cmd", ["-y", "pkg@1.2.3", "--port=8080"]);

        Assert.Null(_registry.ValidateCreate(request).Error);
        Assert.NotNull(_registry.ApplyCreate(request).PinFingerprint);
    }

    // MCP1AFIX2 R2 / criterion 5
    private async Task<(Task<McpServerDescriptor?> Refresh, Action Release)> StalledRefresh()
    {
        Bin("mysrv");
        _registry.ApplyCreate(Request("mysrv", ["--x"], "echo"));
        _connector.Tools = [new McpToolInfo("echo", "d", "{}")];
        _connector.StallList = true;
        var refresh = _registry.RefreshAsync("srv", CancellationToken.None);
        await _connector.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
        return (refresh, () => _connector.ReleaseList.TrySetResult());
    }

    [Fact]
    public async Task Concurrent_disable_during_a_stalled_list_tools_stays_disabled()
    {
        var (refresh, release) = await StalledRefresh();
        _registry.ApplySetEnabled("srv", false);
        release();
        await refresh.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.False(_servers.Get("srv")!.Enabled);
        Assert.Null(_tools.Get("srv.echo"));
    }

    [Fact]
    public async Task Concurrent_delete_during_a_stalled_list_tools_stays_deleted_with_no_tools_reinserted()
    {
        var (refresh, release) = await StalledRefresh();
        _registry.ApplyDelete("srv");
        release();
        await refresh.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Null(_servers.Get("srv"));
        Assert.DoesNotContain(_tools.ListAll(), t => t.SourceServer == "srv");
    }

    [Fact]
    public async Task Concurrent_set_allowlist_during_a_stalled_list_tools_is_not_rolled_back()
    {
        var (refresh, release) = await StalledRefresh();
        _registry.ApplySetAllowlist("srv", ["other"]);
        release();
        await refresh.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(["other"], _servers.Get("srv")!.ToolAllowlist);
        Assert.Null(_tools.Get("srv.echo"));
    }

    [Fact]
    public async Task Undisturbed_stalled_refresh_still_records_tools_and_count()
    {
        var (refresh, release) = await StalledRefresh();
        release();
        var result = await refresh.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Null(result!.LastError);
        Assert.Equal(1, _servers.Get("srv")!.ToolCount);
        Assert.NotNull(_tools.Get("srv.echo"));
    }

    private sealed class GatedConnector : IMcpConnector
    {
        public IReadOnlyList<McpToolInfo> Tools { get; set; } = [];

        public int Connects { get; private set; }

        public List<string> LaunchedCommands { get; } = [];

        public TaskCompletionSource CallEntered { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ReleaseCall { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IMcpSession> ConnectAsync(McpServerDescriptor server, RunningProcessRegistry processes, CancellationToken ct)
        {
            Connects++;
            LaunchedCommands.Add(server.Command ?? "");
            return Task.FromResult<IMcpSession>(new Session(this));
        }

        private sealed class Session(GatedConnector owner) : IMcpSession
        {
            public async Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(CancellationToken ct)
            {
                if (owner.StallList)
                {
                    owner.ListEntered.TrySetResult();
                    await owner.ReleaseList.Task.WaitAsync(ct);
                }

                return owner.Tools;
            }

            public async Task<McpCallOutcome> CallToolAsync(string toolName, IReadOnlyDictionary<string, object?> input, CancellationToken ct)
            {
                owner.CallEntered.TrySetResult();
                if (toolName == "echo" && owner.StallCalls)
                {
                    await owner.ReleaseCall.Task.WaitAsync(ct);
                }

                return new McpCallOutcome(true, "out", null, TrustLabel.Trusted);
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        public bool StallCalls { get; set; }

        public bool StallList { get; set; }

        public TaskCompletionSource ListEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ReleaseList { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
