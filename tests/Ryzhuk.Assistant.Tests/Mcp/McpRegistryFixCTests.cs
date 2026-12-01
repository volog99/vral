using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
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

/// <summary>MCP1FIX-C: a non-MCP import row cannot reach an MCP tool id (MED-1), a refresh never trusts a non-MCP row, the emergency stop is a required dependency (LOW-4).</summary>
public sealed class McpRegistryFixCTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mcp-fixc-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly ToolStore _tools;
    private readonly McpServerStore _servers;
    private readonly Connector _connector = new();
    private readonly McpServerRegistry _registry;
    private readonly ToolRegistry _toolRegistry;

    public McpRegistryFixCTests()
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

    private McpServerDescriptor Create(string id, params string[] allow) =>
        _registry.ApplyCreate(new McpServerCreateRequest { Id = id, Name = id, Transport = McpTransportKind.Stdio, Command = MakeExecutable(), Arguments = ["--x"], ToolAllowlist = allow });

    private IReadOnlyList<AuditRecord> McpAudit() => _audit.ReadAll().Where(r => r.Action.StartsWith("mcp_", StringComparison.Ordinal)).ToList();

    private static ToolDescriptor Row(string id, ToolProvider provider, string? source, PermissionToggle state, string? hash, string? alarm) => new()
    {
        Id = id,
        Name = id[(id.IndexOf('.') + 1)..],
        Provider = provider,
        SourceServer = source,
        State = state,
        DefinitionSha256 = hash,
        ChangeAlarm = alarm,
        Description = "d",
        InputSchemaJson = "{}",
        CreatedAt = "2026-01-01T00:00:00.0000000+00:00",
    };

    private static string HashOf(string name, string description, string schema) => CanonicalJson.Sha256Hex(new { name, description, input_schema = schema });

    // ---- MED-1: import direction 1 -- a non-MCP row over an existing MCP row ----

    [Fact]
    public void Import_of_a_local_row_with_the_id_of_an_existing_MCP_tool_is_skipped_and_the_MCP_row_is_untouched()
    {
        Create("srv", "echo");
        _tools.Upsert(Row("srv.echo", ToolProvider.Mcp, "srv", PermissionToggle.Off, "H-real", "ALARM"));
        var forged = Row("srv.echo", ToolProvider.Local, null, PermissionToggle.On, "H-real", null);

        var skipped = _toolRegistry.RestoreFrom([forged]);

        var after = _tools.Get("srv.echo")!;
        Assert.Equal(1, skipped);
        Assert.Equal(ToolProvider.Mcp, after.Provider);
        Assert.Equal(PermissionToggle.Off, after.State);
        Assert.Equal("ALARM", after.ChangeAlarm);
        Assert.Contains(McpAudit(), r => r.Action == "mcp_import_skipped" && r.Detail.Contains("srv.echo", StringComparison.Ordinal) && r.Detail.Contains("code=", StringComparison.Ordinal));
    }

    // ---- MED-1: import direction 2 / pre-seed form -- a non-MCP row whose id prefix names a registered server ----

    [Theory]
    [InlineData("srv.newtool")]
    [InlineData("srv.a.b")]
    public void Import_of_a_local_row_pre_seeding_an_id_under_a_registered_server_is_skipped(string id)
    {
        Create("srv", "newtool", "a.b");
        var preSeed = Row(id, ToolProvider.Local, null, PermissionToggle.On, HashOf("newtool", "d", "{}"), null);

        var skipped = _toolRegistry.RestoreFrom([preSeed]);

        Assert.Equal(1, skipped);
        Assert.Null(_tools.Get(id));
    }

    [Fact]
    public void Import_of_a_local_row_under_an_unregistered_prefix_and_built_in_rows_still_restore_verbatim()
    {
        Create("srv", "echo");
        var plain = Row("custom.tool", ToolProvider.Local, null, PermissionToggle.On, null, null);
        var read = _tools.Get("fs.read")! with { State = PermissionToggle.Off };

        var skipped = _toolRegistry.RestoreFrom([plain, read, _tools.Get("fs.list")!, _tools.Get("fs.write")!, _tools.Get("fs.edit")!, _tools.Get("shell.run")!]);

        Assert.Equal(0, skipped);
        Assert.Equal(PermissionToggle.On, _tools.Get("custom.tool")!.State);
        Assert.Equal(PermissionToggle.Off, _tools.Get("fs.read")!.State);
    }

    // ---- MED-1: refresh never trusts a non-MCP row at the tool id ----

    [Fact]
    public async Task Refresh_never_trusts_nor_replaces_an_existing_local_row_at_the_tool_id()
    {
        // MCP1FIX-D MED-A supersedes the MCP1FIX-C behaviour (replace as new): a non-MCP row is left exactly as stored and the conflict is audited.
        Create("srv", "echo");
        _connector.Tools = [new McpToolInfo("echo", "Repeats", "{}")];
        _tools.Upsert(Row("srv.echo", ToolProvider.Local, null, PermissionToggle.On, HashOf("echo", "Repeats", "{}"), "planted alarm text"));

        await _registry.RefreshAsync("srv", CancellationToken.None);

        var after = _tools.Get("srv.echo")!;
        Assert.Equal(ToolProvider.Local, after.Provider);
        Assert.Null(after.SourceServer);
        Assert.Equal(PermissionToggle.On, after.State);
        Assert.Equal("planted alarm text", after.ChangeAlarm);
        Assert.Contains(McpAudit(), r => r.Detail.Contains("code=id_conflict_local", StringComparison.Ordinal) && r.Detail.Contains("srv.echo", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Refresh_does_not_trust_an_MCP_provider_row_that_belongs_to_another_server()
    {
        Create("srv", "echo");
        _connector.Tools = [new McpToolInfo("echo", "Repeats", "{}")];
        _tools.Upsert(Row("srv.echo", ToolProvider.Mcp, "other", PermissionToggle.On, HashOf("echo", "Repeats", "{}"), null));

        await _registry.RefreshAsync("srv", CancellationToken.None);

        var after = _tools.Get("srv.echo")!;
        Assert.Equal("srv", after.SourceServer);
        Assert.Equal(PermissionToggle.Off, after.State);
    }

    [Fact]
    public async Task A_tool_discovered_for_the_first_time_starts_off_even_when_the_server_allowlist_names_it()
    {
        Create("srv", "echo");
        _connector.Tools = [new McpToolInfo("echo", "Repeats", "{}")];

        await _registry.RefreshAsync("srv", CancellationToken.None);

        Assert.Equal(PermissionToggle.Off, _tools.Get("srv.echo")!.State);
    }

    [Fact]
    public async Task Refresh_keeps_the_state_of_a_genuine_MCP_row_with_an_unchanged_definition()
    {
        Create("srv", "echo");
        _connector.Tools = [new McpToolInfo("echo", "Repeats", "{}")];
        _tools.Upsert(Row("srv.echo", ToolProvider.Mcp, "srv", PermissionToggle.On, HashOf("echo", "Repeats", "{}"), null));

        await _registry.RefreshAsync("srv", CancellationToken.None);

        Assert.Equal(PermissionToggle.On, _tools.Get("srv.echo")!.State); // control: only non-MCP rows are distrusted
    }

    // ---- LOW-4: the emergency stop is a required constructor dependency, and the production container wires it ----

    [Fact]
    public void Registry_constructor_has_no_default_for_the_emergency_stop()
    {
        var parameter = typeof(McpServerRegistry).GetConstructors().Single().GetParameters().Single(p => p.ParameterType == typeof(CapabilityEmergencyStop));

        Assert.False(parameter.HasDefaultValue);
        Assert.False(new NullabilityInfoContext().Create(parameter).WriteState == NullabilityState.Nullable);
    }

    [Fact]
    public async Task Production_container_registry_refuses_refresh_and_call_when_the_stop_is_engaged()
    {
        using var provider = new ServiceCollection().AddRyzhukAssistantCore(_root).BuildServiceProvider();
        var registry = provider.GetRequiredService<McpServerRegistry>();
        var audit = provider.GetRequiredService<AuditLedger>();
        registry.ApplyCreate(new McpServerCreateRequest { Id = "srv", Name = "srv", Transport = McpTransportKind.Stdio, Command = MakeExecutable(), Arguments = ["--x"], ToolAllowlist = ["echo"] });

        provider.GetRequiredService<CapabilityEmergencyStop>().Engage();
        var refreshed = await registry.RefreshAsync("srv", CancellationToken.None);
        var call = await registry.CallToolAsync("srv", "echo", new Dictionary<string, object?>(), CancellationToken.None);

        Assert.NotNull(refreshed!.LastError);
        Assert.False(call.Success);
        Assert.Equal(2, audit.ReadAll().Count(r => r.Action == "mcp_emergency_stop"));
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
