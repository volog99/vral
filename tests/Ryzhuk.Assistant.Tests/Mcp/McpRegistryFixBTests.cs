using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Mcp;

/// <summary>MCP1FIX-B: owner-root wiring, import hardening (MED-2), legacy hashless tools (MED-4), insert-only create (LOW-6), audit detail (LOW-7), emergency stop (LOW-8).</summary>
public sealed class McpRegistryFixBTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mcp-fixb-" + Guid.NewGuid().ToString("n"));
    private readonly string _binDir;
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly ToolStore _tools;
    private readonly McpServerStore _servers;
    private readonly CountingConnector _connector = new();
    private readonly CapabilityEmergencyStop _stop = new();
    private readonly McpServerRegistry _registry;
    private readonly ToolRegistry _toolRegistry;

    public McpRegistryFixBTests()
    {
        Directory.CreateDirectory(_root);
        _binDir = Path.Combine(_root, "bin");
        Directory.CreateDirectory(_binDir);
        File.WriteAllText(Path.Combine(_binDir, "node"), "MZx");
        _paths = new AssistantDataPaths(_root, Path.Combine(_root, "missions"));
        _audit = new AuditLedger(_paths);
        _tools = new ToolStore(_paths);
        _servers = new McpServerStore(_paths);
        var approvals = new ApprovalsService(new ApprovalStore(_paths), _audit, new AssistantEventBus());
        _registry = new McpServerRegistry(_servers, _tools, approvals, new RunningProcessRegistry(), _audit, _stop, _connector, executableSearchPath: _binDir, paths: _paths);
        _toolRegistry = new ToolRegistry(_tools, new LocalTools(_paths, new RunningProcessRegistry()), _registry, approvals);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private string MakeExecutable(string content = "v1")
    {
        var path = Path.Combine(_root, "server-" + Guid.NewGuid().ToString("n") + ".bin");
        File.WriteAllText(path, "MZ" + content);
        return path;
    }

    private McpServerDescriptor Create(string id, string exe, params string[] allow) =>
        _registry.ApplyCreate(new McpServerCreateRequest { Id = id, Name = id, Transport = McpTransportKind.Stdio, Command = exe, Arguments = ["--x"], ToolAllowlist = allow });

    private IReadOnlyList<AuditRecord> McpAudit() => _audit.ReadAll().Where(r => r.Action.StartsWith("mcp_", StringComparison.Ordinal)).ToList();

    private static ToolDescriptor McpTool(string server, string name, PermissionToggle state, string? hash, string? alarm) => new()
    {
        Id = $"{server}.{name}",
        Name = name,
        Provider = ToolProvider.Mcp,
        SourceServer = server,
        State = state,
        DefinitionSha256 = hash,
        ChangeAlarm = alarm,
        Description = "d",
        InputSchemaJson = "{}",
        CreatedAt = "2026-01-01T00:00:00.0000000+00:00",
    };

    // ---- WIRING: the owner root is <data>/mcp-servers of the registry's own AssistantDataPaths ----

    [Fact]
    public void Interpreter_script_is_accepted_under_the_data_dir_owner_root_and_refused_elsewhere()
    {
        var owner = Path.Combine(_root, "mcp-servers");
        Directory.CreateDirectory(owner);
        var inside = Path.Combine(owner, "s.js");
        File.WriteAllText(inside, "v1");
        var outside = Path.Combine(_root, "elsewhere.js");
        File.WriteAllText(outside, "v1");

        McpServerCreateRequest Request(string script) => new() { Id = "node-srv", Name = "n", Transport = McpTransportKind.Stdio, Command = "node", Arguments = [script], ToolAllowlist = [] };

        Assert.Null(_registry.ValidateCreate(Request(inside)).Error);
        Assert.NotNull(_registry.ValidateCreate(Request(outside)).Error);

        var created = _registry.ApplyCreate(Request(inside));
        Assert.NotNull(created.PinFingerprint);
    }

    [Fact]
    public void Interpreter_script_is_refused_when_the_data_dir_has_no_owner_root_folder()
    {
        var script = Path.Combine(_root, "mcp-servers", "s.js"); // folder not created: fail closed
        var error = _registry.ValidateCreate(new McpServerCreateRequest { Id = "n", Name = "n", Transport = McpTransportKind.Stdio, Command = "node", Arguments = [script] }).Error;
        Assert.NotNull(error);
    }

    // ---- MCP1FIX2 LOW-2: server id charset ^[a-z0-9][a-z0-9_-]{0,63}$ ----

    [Theory]
    [InlineData("shell​")]
    [InlineData("ѕhell")]
    [InlineData("Srv")]
    [InlineData("a b")]
    [InlineData("a.b")]
    [InlineData("-srv")]
    [InlineData("_srv")]
    [InlineData("srv\n")]
    [InlineData("x012345678901234567890123456789012345678901234567890123456789012345")]
    public void Server_id_outside_the_charset_is_refused_on_create_and_import(string id)
    {
        var request = new McpServerCreateRequest { Id = id, Name = "n", Transport = McpTransportKind.Stdio, Command = MakeExecutable(), Arguments = ["--x"] };

        Assert.NotNull(_registry.ValidateCreate(request).Error);
        Assert.Throws<InvalidOperationException>(() => _registry.ApplyCreate(request));
        Assert.Null(_servers.Get(id));

        var row = new McpServerDescriptor { Id = id, Name = "n", Transport = McpTransportKind.Stdio, Command = MakeExecutable(), Arguments = ["--x"], Enabled = false, CreatedAt = "x" };
        Assert.Equal(1, _registry.RestoreFrom([row]));
        Assert.Null(_servers.Get(id));
    }

    [Theory]
    [InlineData("srv")]
    [InlineData("my-srv_1")]
    [InlineData("0abc")]
    public void Server_id_inside_the_charset_is_accepted(string id)
    {
        var request = new McpServerCreateRequest { Id = id, Name = "n", Transport = McpTransportKind.Stdio, Command = MakeExecutable(), Arguments = ["--x"] };

        Assert.Null(_registry.ValidateCreate(request).Error);
    }

    // ---- MCP1FIX2 LOW-3: import keeps the existing risk / confirmation of an MCP row or takes the stricter ----

    [Fact]
    public void Import_cannot_lower_the_risk_or_drop_the_confirmation_of_an_existing_MCP_row()
    {
        Create("srv", MakeExecutable(), "echo");
        _tools.Upsert(McpTool("srv", "echo", PermissionToggle.Off, "h", null) with { Risk = ToolRiskLevel.High, ConfirmationRequired = true });

        _toolRegistry.RestoreFrom([McpTool("srv", "echo", PermissionToggle.Off, null, null) with { Risk = ToolRiskLevel.Low, ConfirmationRequired = false }]);

        var after = _tools.Get("srv.echo")!;
        Assert.Equal(ToolRiskLevel.High, after.Risk);
        Assert.True(after.ConfirmationRequired);
    }

    [Fact]
    public void Import_may_raise_the_risk_and_add_a_confirmation_of_an_existing_MCP_row()
    {
        Create("srv", MakeExecutable(), "echo");
        _tools.Upsert(McpTool("srv", "echo", PermissionToggle.Off, "h", null) with { Risk = ToolRiskLevel.Low, ConfirmationRequired = false });

        _toolRegistry.RestoreFrom([McpTool("srv", "echo", PermissionToggle.Off, null, null) with { Risk = ToolRiskLevel.Critical, ConfirmationRequired = true }]);

        var after = _tools.Get("srv.echo")!;
        Assert.Equal(ToolRiskLevel.Critical, after.Risk);
        Assert.True(after.ConfirmationRequired);
    }

    [Fact]
    public void Import_with_an_undefined_risk_number_is_skipped_and_never_stored()
    {
        Create("srv", MakeExecutable(), "echo");
        _tools.Upsert(McpTool("srv", "echo", PermissionToggle.Off, "h", null) with { Risk = ToolRiskLevel.Critical });

        var skipped = _toolRegistry.RestoreFrom([McpTool("srv", "echo", PermissionToggle.Off, null, null) with { Risk = (ToolRiskLevel)4 }]);

        Assert.Equal(1, skipped);
        Assert.Equal(ToolRiskLevel.Critical, _tools.Get("srv.echo")!.Risk);
        Assert.Contains(McpAudit(), r => r.Action == "mcp_import_skipped" && r.Detail.Contains("invalid_risk", StringComparison.Ordinal));
    }

    // ---- MED-2: /tools/import must not carry state, hash, alarm into MCP rows ----

    [Fact]
    public void Older_export_saying_ON_with_an_old_hash_does_not_re_enable_or_overwrite_an_alarmed_tool()
    {
        Create("srv", MakeExecutable(), "echo");
        _tools.Upsert(McpTool("srv", "echo", PermissionToggle.Off, "new-hash", "ALARM"));
        var older = McpTool("srv", "echo", PermissionToggle.On, "old-hash", null);

        var skipped = _toolRegistry.RestoreFrom([older]);

        var after = _tools.Get("srv.echo")!;
        Assert.Equal(0, skipped);
        Assert.Equal(PermissionToggle.Off, after.State);
        Assert.Equal("new-hash", after.DefinitionSha256);
        Assert.Equal("ALARM", after.ChangeAlarm);
    }

    [Fact]
    public void Imported_new_MCP_row_comes_in_off_with_null_hash_and_alarm_and_cannot_be_called_before_a_refresh()
    {
        Create("srv", MakeExecutable(), "echo");

        _toolRegistry.RestoreFrom([McpTool("srv", "echo", PermissionToggle.On, "forged", "forged alarm")]);

        var stored = _tools.Get("srv.echo")!;
        Assert.Equal(PermissionToggle.Off, stored.State);
        Assert.Null(stored.DefinitionSha256);
        Assert.Null(stored.ChangeAlarm);
        Assert.NotNull(_registry.CheckToolUsable("srv", "echo")); // no stored hash: refresh first
    }

    [Fact]
    public void Imported_MCP_row_for_an_unknown_server_or_with_a_mismatched_id_is_skipped_and_counted()
    {
        Create("srv", MakeExecutable(), "echo");
        var orphan = McpTool("ghost", "echo", PermissionToggle.On, null, null);
        var mismatched = McpTool("srv", "echo", PermissionToggle.On, null, null) with { Id = "srv.other" };
        var local = McpTool("srv", "echo", PermissionToggle.On, null, null) with { Id = "fs.read", Provider = ToolProvider.Mcp }; // would replace a built-in

        var skipped = _toolRegistry.RestoreFrom([orphan, mismatched, local]);

        Assert.Equal(3, skipped);
        Assert.Null(_tools.Get("ghost.echo"));
        Assert.Null(_tools.Get("srv.other"));
        Assert.Equal(ToolProvider.Local, _tools.Get("fs.read")!.Provider);
    }

    [Fact]
    public void Import_still_restores_built_in_local_tools_verbatim()
    {
        var read = _tools.Get("fs.read")!;
        _toolRegistry.RestoreFrom([read with { State = PermissionToggle.Off }]);
        Assert.Equal(PermissionToggle.Off, _tools.Get("fs.read")!.State);
    }

    [Fact]
    public void Server_import_with_a_null_pin_keeps_the_existing_pin_and_never_enables_a_disabled_server()
    {
        var exe = MakeExecutable();
        var created = Create("srv", exe, "echo");
        Assert.NotNull(created.PinFingerprint);
        _servers.Upsert(created with { Enabled = false });

        var skipped = _registry.RestoreFrom([created with { PinFingerprint = null, PinExecutableSha256 = null, Enabled = true }]);

        var after = _servers.Get("srv")!;
        Assert.Equal(0, skipped);
        Assert.Equal(created.PinFingerprint, after.PinFingerprint);
        Assert.Equal(created.PinExecutableSha256, after.PinExecutableSha256);
        Assert.False(after.Enabled);
    }

    [Fact]
    public void Server_import_with_a_changed_launch_identity_comes_in_disabled_and_unpinned_and_a_forged_pin_is_dropped()
    {
        var created = Create("srv", MakeExecutable(), "echo");
        var other = MakeExecutable("v2");

        _registry.RestoreFrom([created with { Command = other, PinFingerprint = "forged", PinExecutableSha256 = "forged", Enabled = true }]);

        var after = _servers.Get("srv")!;
        Assert.Equal(other, after.Command);
        Assert.Null(after.PinFingerprint);
        Assert.Null(after.PinExecutableSha256);
        Assert.False(after.Enabled);
    }

    [Fact]
    public void Server_import_of_a_row_failing_the_create_validation_is_skipped_counted_and_audited_with_codes_only()
    {
        var bad = new McpServerDescriptor { Id = "bad", Name = "bad", Transport = McpTransportKind.Stdio, Command = "node", Arguments = [Path.Combine(_root, "not-in-owner-root.js")], CreatedAt = "x" };
        var noCommand = new McpServerDescriptor { Id = "nocmd", Name = "n", Transport = McpTransportKind.Stdio, CreatedAt = "x" };

        var skipped = _registry.RestoreFrom([bad, noCommand]);

        Assert.Equal(2, skipped);
        Assert.Null(_servers.Get("bad"));
        Assert.Null(_servers.Get("nocmd"));
        var records = McpAudit().Where(r => r.Action == "mcp_import_skipped").ToList();
        Assert.Equal(2, records.Count);
        Assert.DoesNotContain(records, r => r.Detail.Contains("not-in-owner-root", StringComparison.Ordinal));
    }

    // ---- MED-4: a legacy ON tool without a stored hash is forced OFF at the first refresh ----

    [Fact]
    public async Task Legacy_tool_on_without_a_stored_hash_is_forced_off_at_first_refresh_with_hash_and_alarm()
    {
        Create("srv", MakeExecutable(), "echo");
        _tools.Upsert(McpTool("srv", "echo", PermissionToggle.On, null, null));
        _connector.Tools = [new McpToolInfo("echo", "Repeats", "{}")];

        await _registry.RefreshAsync("srv", CancellationToken.None);

        var after = _tools.Get("srv.echo")!;
        Assert.Equal(PermissionToggle.Off, after.State);
        Assert.NotNull(after.DefinitionSha256);
        Assert.NotNull(after.ChangeAlarm);
        Assert.Contains("approval", after.ChangeAlarm, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(McpAudit(), r => r.Action == "mcp_tool_changed" && r.Detail.Contains("srv.echo", StringComparison.Ordinal));
    }

    // ---- LOW-6: create is insert-only ----

    [Fact]
    public void Second_create_for_an_existing_id_is_refused_with_a_closed_set_code_and_keeps_command_and_pin()
    {
        var first = Create("srv", MakeExecutable(), "echo");
        var second = MakeExecutable("v2");

        var ex = Assert.Throws<InvalidOperationException>(() => Create("srv", second, "echo"));

        Assert.Equal("mcp_server_exists", ex.Message);
        var stored = _servers.Get("srv")!;
        Assert.Equal(first.Command, stored.Command);
        Assert.Equal(first.PinFingerprint, stored.PinFingerprint);
        Assert.Contains(McpAudit(), r => r.Action == "mcp_create_refused");
    }

    // ---- LOW-7: audit detail carries ids and closed-set codes, never exception text ----

    [Fact]
    public async Task Refresh_failure_with_free_text_in_the_exception_is_audited_with_a_code_and_not_the_text()
    {
        Create("srv", MakeExecutable(), "echo");
        _connector.Throw = new InvalidOperationException("boom at C:\\Users\\victim\\secret.txt token=abc123");

        await _registry.RefreshAsync("srv", CancellationToken.None);

        var records = McpAudit();
        Assert.Contains(records, r => r.Action == "mcp_refresh_failed" && r.Detail.Contains("code=", StringComparison.Ordinal));
        Assert.DoesNotContain(records, r => r.Detail.Contains("victim", StringComparison.Ordinal) || r.Detail.Contains("abc123", StringComparison.Ordinal) || r.Reason.Contains("victim", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Launch_directory_refusal_and_unverifiable_pin_are_audited_without_the_exception_text()
    {
        Create("srv", MakeExecutable(), "echo");
        _connector.Throw = new McpLaunchDirectoryException("no launch dir at /home/victim/private");
        await _registry.RefreshAsync("srv", CancellationToken.None);

        var exe = _servers.Get("srv")!.Command!;
        File.Delete(exe); // the pin can no longer be computed
        await _registry.RefreshAsync("srv", CancellationToken.None);

        var records = McpAudit();
        Assert.Contains(records, r => r.Action == "mcp_launch_refused");
        Assert.Contains(records, r => r.Action == "mcp_pin_mismatch" && r.Reason == "pin cannot be computed");
        Assert.DoesNotContain(records, r => r.Detail.Contains("victim", StringComparison.Ordinal) || r.Detail.Contains(exe, StringComparison.Ordinal));
    }

    // ---- LOW-8: emergency stop ----

    [Fact]
    public async Task Emergency_stop_refuses_refresh_and_call_without_connecting()
    {
        Create("srv", MakeExecutable(), "echo");
        _connector.Tools = [new McpToolInfo("echo", "d", "{}")];
        await _registry.RefreshAsync("srv", CancellationToken.None);
        Assert.Equal(1, _connector.Connects);

        _stop.Engage();
        var refreshed = await _registry.RefreshAsync("srv", CancellationToken.None);
        var call = await _registry.CallToolAsync("srv", "echo", new Dictionary<string, object?>(), CancellationToken.None);

        Assert.Equal(1, _connector.Connects);
        Assert.False(call.Success);
        Assert.NotNull(refreshed!.LastError);
        Assert.Equal(2, McpAudit().Count(r => r.Action == "mcp_emergency_stop"));
    }

    [Fact]
    public async Task Emergency_stop_engaged_during_the_connect_writes_no_tool_rows()
    {
        Create("srv", MakeExecutable(), "echo");
        _connector.Tools = [new McpToolInfo("echo", "d", "{}")];
        _connector.OnConnect = _stop.Engage;

        await _registry.RefreshAsync("srv", CancellationToken.None);

        Assert.Null(_tools.Get("srv.echo"));
    }

    private sealed class CountingConnector : IMcpConnector
    {
        public IReadOnlyList<McpToolInfo> Tools { get; set; } = [];

        public int Connects { get; private set; }

        public Exception? Throw { get; set; }

        public Action? OnConnect { get; set; }

        public Task<IMcpSession> ConnectAsync(McpServerDescriptor server, RunningProcessRegistry processes, CancellationToken ct)
        {
            Connects++;
            if (Throw is not null)
            {
                throw Throw;
            }

            OnConnect?.Invoke();
            return Task.FromResult<IMcpSession>(new Session(Tools));
        }

        private sealed class Session(IReadOnlyList<McpToolInfo> tools) : IMcpSession
        {
            public Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(CancellationToken ct) => Task.FromResult(tools);

            public Task<McpCallOutcome> CallToolAsync(string toolName, IReadOnlyDictionary<string, object?> input, CancellationToken ct) =>
                Task.FromResult(new McpCallOutcome(true, "out", null, TrustLabel.Trusted));

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
