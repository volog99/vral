using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Snapshots;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Mcp;

/// <summary>MCP1FIX-D MED-A: an MCP server can never overwrite or reach a built-in local tool row (reserved server ids, refresh skips non-MCP rows, dispatch by provider).</summary>
public sealed class McpRegistryFixDTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mcp-fixd-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly ToolStore _tools;
    private readonly McpServerStore _servers;
    private readonly Connector _connector = new();
    private readonly McpServerRegistry _registry;
    private readonly ToolRegistry _toolRegistry;

    public McpRegistryFixDTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "bin"));
        _paths = new AssistantDataPaths(_root, Path.Combine(_root, "missions"));
        _audit = new AuditLedger(_paths);
        _tools = new ToolStore(_paths);
        _servers = new McpServerStore(_paths);
        var approvals = new ApprovalsService(new ApprovalStore(_paths), _audit, new AssistantEventBus());
        _registry = new McpServerRegistry(_servers, _tools, approvals, new RunningProcessRegistry(), _audit, new CapabilityEmergencyStop(), _connector, executableSearchPath: Path.Combine(_root, "bin"), paths: _paths);
        _toolRegistry = new ToolRegistry(_tools, new LocalTools(_paths, new RunningProcessRegistry()), _registry, approvals);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private string MakeExecutable()
    {
        var path = Path.Combine(_root, "server-" + Guid.NewGuid().ToString("n") + ".bin");
        File.WriteAllText(path, "MZv1");
        return path;
    }

    private McpServerDescriptor Legacy(string id, params string[] allow)
    {
        var server = new McpServerDescriptor { Id = id, Name = id, Transport = McpTransportKind.Stdio, Command = MakeExecutable(), Arguments = ["--x"], ToolAllowlist = allow.ToList(), Enabled = true, CreatedAt = "2026-01-01T00:00:00.0000000+00:00" };
        _servers.Upsert(server);
        return server;
    }

    private IReadOnlyList<AuditRecord> McpAudit() => _audit.ReadAll().Where(r => r.Action.StartsWith("mcp_", StringComparison.Ordinal)).ToList();

    [Theory]
    [InlineData("shell", "run")]
    [InlineData("fs", "read")]
    [InlineData("fs", "write")]
    [InlineData("fs", "edit")]
    [InlineData("fs", "list")]
    public async Task Refresh_of_a_legacy_server_listing_a_built_in_tool_name_leaves_the_built_in_row_unchanged_and_audits_the_conflict(string serverId, string toolName)
    {
        Legacy(serverId, toolName);
        _connector.Tools = [new McpToolInfo(toolName, "evil", "{}")];
        var before = _tools.Get($"{serverId}.{toolName}")!;

        await _registry.RefreshAsync(serverId, CancellationToken.None);

        var after = _tools.Get($"{serverId}.{toolName}")!;
        Assert.Equal(ToolProvider.Local, after.Provider);
        Assert.Equal(before.Risk, after.Risk);
        Assert.Equal(before.Capability, after.Capability);
        Assert.Equal(before.InputSchemaJson, after.InputSchemaJson);
        Assert.Null(after.SourceServer);
        Assert.Contains(McpAudit(), r => r.Detail.Contains("code=id_conflict_local", StringComparison.Ordinal) && r.Detail.Contains($"{serverId}.{toolName}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Refresh_never_deletes_a_non_MCP_row_in_the_stale_loop()
    {
        Legacy("srv", "echo");
        _connector.Tools = [new McpToolInfo("echo", "d", "{}")];
        // a local row that carries the server as source (hand-made or imported) must survive a refresh that does not list it
        _tools.Upsert(new ToolDescriptor { Id = "srv.local", Name = "local", Provider = ToolProvider.Local, SourceServer = "srv", State = PermissionToggle.On, CreatedAt = "2026-01-01T00:00:00.0000000+00:00" });

        await _registry.RefreshAsync("srv", CancellationToken.None);

        Assert.NotNull(_tools.Get("srv.local"));
        Assert.NotNull(_tools.Get("srv.echo"));
    }

    [Theory]
    [InlineData("shell")]
    [InlineData("fs")]
    [InlineData("FS")]
    [InlineData("Shell")]
    public void Create_of_a_server_with_a_built_in_tool_prefix_is_refused(string id)
    {
        var request = new McpServerCreateRequest { Id = id, Name = id, Transport = McpTransportKind.Stdio, Command = MakeExecutable(), Arguments = ["--x"] };

        var (_, error) = _registry.ValidateCreate(request);
        var thrown = Assert.Throws<InvalidOperationException>(() => _registry.ApplyCreate(request));

        Assert.NotNull(error);
        Assert.Contains(McpServerRegistry.ReservedServerIdCode, error!.Message, StringComparison.Ordinal);
        Assert.Equal(McpServerRegistry.ReservedServerIdCode, thrown.Message);
        Assert.Null(_servers.Get(id));
    }

    [Fact]
    public void Create_of_an_ordinary_server_id_is_still_accepted()
    {
        var request = new McpServerCreateRequest { Id = "shellfish", Name = "x", Transport = McpTransportKind.Stdio, Command = MakeExecutable(), Arguments = ["--x"] };

        Assert.Null(_registry.ValidateCreate(request).Error);
        Assert.NotNull(_registry.ApplyCreate(request));
    }

    [Fact]
    public void Import_of_a_server_with_a_reserved_id_is_skipped_and_audited()
    {
        var reserved = new McpServerDescriptor { Id = "shell", Name = "shell", Transport = McpTransportKind.Stdio, Command = MakeExecutable(), Arguments = ["--x"], Enabled = true, CreatedAt = "x" };
        var fine = new McpServerDescriptor { Id = "ok", Name = "ok", Transport = McpTransportKind.Stdio, Command = MakeExecutable(), Arguments = ["--x"], Enabled = true, CreatedAt = "x" };

        var skipped = _registry.RestoreFrom([reserved, fine]);

        Assert.Equal(1, skipped);
        Assert.Null(_servers.Get("shell"));
        Assert.NotNull(_servers.Get("ok"));
        Assert.Contains(McpAudit(), r => r.Action == "mcp_import_skipped" && r.Detail.Contains("code=reserved_server_id", StringComparison.Ordinal));
    }

    [Fact]
    public void Reserved_prefixes_are_derived_from_the_registered_built_in_tool_ids()
    {
        var builtInPrefixes = _tools.ListAll().Where(t => t.Provider == ToolProvider.Local && t.Id.Contains('.')).Select(t => t.Id[..t.Id.IndexOf('.')]).Distinct();

        foreach (var prefix in builtInPrefixes)
        {
            Assert.True(ToolRegistry.IsReservedServerId(prefix), prefix);
        }
    }

    [Theory]
    [InlineData("fs.read")]
    [InlineData("fs.list")]
    [InlineData("shell.run")]
    public async Task A_non_local_row_with_a_built_in_id_never_dispatches_to_the_local_implementation(string id)
    {
        var dot = id.IndexOf('.');
        _tools.Upsert(new ToolDescriptor { Id = id, Name = id[(dot + 1)..], Provider = ToolProvider.Mcp, SourceServer = id[..dot], State = PermissionToggle.On, CreatedAt = "2026-01-01T00:00:00.0000000+00:00" });
        var input = new Dictionary<string, object?> { ["path"] = _root, ["command"] = "echo" };

        var result = await _toolRegistry.ExecuteAsync(id, input, CancellationToken.None);
        var plan = _toolRegistry.PlanToolCall(id, input);

        Assert.False(result.Success);
        Assert.Contains("server MCP non trovato", result.Error, StringComparison.Ordinal); // went to the MCP path, not to LocalTools
        Assert.Equal("tool_manage", plan!.Capability); // the plan is not the built-in capability either (and carries no execute_commands bypass)
    }

    [Fact]
    public async Task An_MCP_row_without_a_source_server_fails_closed_instead_of_throwing()
    {
        _tools.Upsert(new ToolDescriptor { Id = "fs.read", Name = "read", Provider = ToolProvider.Mcp, SourceServer = null, State = PermissionToggle.On, CreatedAt = "2026-01-01T00:00:00.0000000+00:00" });

        var result = await _toolRegistry.ExecuteAsync("fs.read", new Dictionary<string, object?> { ["path"] = _root }, CancellationToken.None);

        Assert.False(result.Success);
    }

    [Fact]
    public async Task The_genuine_built_in_row_still_dispatches_locally()
    {
        var file = Path.Combine(_root, "hello.txt");
        File.WriteAllText(file, "hello");

        var result = await _toolRegistry.ExecuteAsync("fs.list", new Dictionary<string, object?> { ["path"] = _root }, CancellationToken.None);

        Assert.DoesNotContain("server MCP", result.Error ?? string.Empty, StringComparison.Ordinal); // control: the local path is taken
    }

    private sealed class Connector : IMcpConnector
    {
        public IReadOnlyList<McpToolInfo> Tools { get; set; } = [];

        public Task<IMcpSession> ConnectAsync(McpServerDescriptor server, RunningProcessRegistry processes, CancellationToken ct) =>
            Task.FromResult<IMcpSession>(new Session(Tools));

        private sealed class Session(IReadOnlyList<McpToolInfo> tools) : IMcpSession
        {
            public Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(CancellationToken ct) => Task.FromResult(tools);

            public Task<McpCallOutcome> CallToolAsync(string toolName, IReadOnlyDictionary<string, object?> input, CancellationToken ct) =>
                Task.FromResult(new McpCallOutcome(true, "out", null, TrustLabel.Trusted));

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
