using System.Collections.Concurrent;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Safety;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Snapshots;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Mcp;

/// <summary>
/// Registro dei server MCP (T-016, requisito 4): GET/POST /mcp/servers, DELETE e
/// refresh /mcp/servers/{id}. Il refresh si connette davvero al server (stdio o
/// http), elenca i tool e aggiorna il Tool Registry (ToolStore) con quelli scoperti
/// (schema di input, server sorgente, rischio di default "medium", stato "off",
/// D8/D10). Una connessione per chiamata (niente pool persistente): piu' semplice e
/// sufficiente per il volume atteso di un assistente locale (scelta dichiarata nel
/// resoconto, non una limitazione dell'SDK).
/// </summary>
public sealed class McpServerRegistry
{
    private readonly McpServerStore _servers;
    private readonly ToolStore _tools;
    private readonly Runtime.RunningProcessRegistry _processes;
    private readonly AuditLedger _audit;
    private readonly IMcpConnector _connector;
    private readonly ApprovalsService _approvals;

    /// <summary>Stable refusal code of a call to a tool whose definition hash differs from the one the owner approved (MCPPIN1).</summary>
    public const string ToolPinMismatchCode = "mcp_tool_pin_mismatch";

    private const string ToolApproveKind = "mcp.tool.approve_hash";

    private readonly Capabilities.CapabilityEmergencyStop _emergencyStop;
    private readonly string? _ownerRoot;
    private readonly string? _executableSearchPath;
    private readonly Func<string, DriveType>? _driveTypeProbe;

    /// <summary>Test seam (InternalsVisibleTo): runs after the first pin is computed and before it is written, i.e. inside the hashing window.</summary>
    internal Action? BeforeFirstPinWrite { get; set; }

    public McpServerRegistry(McpServerStore servers, ToolStore tools, ApprovalsService approvals, Runtime.RunningProcessRegistry processes, AuditLedger audit, Capabilities.CapabilityEmergencyStop emergencyStop, IMcpConnector? connector = null, string? executableSearchPath = null, Func<string, DriveType>? driveTypeProbe = null, AssistantDataPaths? paths = null)
    {
        ArgumentNullException.ThrowIfNull(emergencyStop); // MCP1FIX-C LOW-4: required, so no wiring can silently leave the registry without the stop
        _emergencyStop = emergencyStop;
        // MCP1FIX-B: the owner root of interpreter scripts follows the registry's own data dir (null: the process default).
        _ownerRoot = paths is null ? null : Path.Combine(paths.RootDirectory, McpServerPin.OwnerRootFolderName);
        _executableSearchPath = executableSearchPath;
        _driveTypeProbe = driveTypeProbe;
        _servers = servers;
        _approvals = approvals;
        _tools = tools;
        _processes = processes;
        _audit = audit;
        _connector = connector ?? new GatewayMcpConnector(paths is null ? null : new McpLaunchDirectoryProvider(paths.RootDirectory));

        approvals.RegisterHashProvider("mcp", id => _servers.Get(id) is { } server ? HashOf(server) : null);
        // MCPPIN1: the approval is bound to the observed definition hash, so a tool that changes again after the request cannot be approved with it.
        approvals.RegisterHashProvider("mcptool", id => _tools.Get(id) is { Provider: ToolProvider.Mcp } tool ? tool.DefinitionSha256 : null);
        approvals.RegisterHandler(ToolApproveKind, (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<ToolApprovePayload>(payloadJson, RyzhukJson.Options)!;
            return Task.FromResult<object?>(ApplyToolApprove(payload));
        });
        approvals.RegisterHandler("mcp.server.create", (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<McpServerCreateRequest>(payloadJson, RyzhukJson.Options)!;
            return Task.FromResult<object?>(ApplyCreate(payload));
        });
        approvals.RegisterHandler("mcp.server.delete", (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<DeletePayload>(payloadJson, RyzhukJson.Options)!;
            ApplyDelete(payload.Id);
            return Task.FromResult<object?>(new { deleted = payload.Id });
        });
        approvals.RegisterHandler("mcp.server.set_enabled", (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<SetEnabledPayload>(payloadJson, RyzhukJson.Options)!;
            return Task.FromResult<object?>(ApplySetEnabled(payload.Id, payload.Enabled));
        });
        approvals.RegisterHandler("mcp.server.set_allowlist", (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<SetAllowlistPayload>(payloadJson, RyzhukJson.Options)!;
            return Task.FromResult<object?>(ApplySetAllowlist(payload.Id, payload.Allowlist ?? []));
        });
        approvals.RegisterHandler("mcp.server.refresh", async (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<RefreshPayload>(payloadJson, RyzhukJson.Options)!;
            return (object?)await RefreshAsync(payload.Id, ct).ConfigureAwait(false);
        });
    }

    public sealed record RefreshPayload(string Id);

    public sealed record ToolApprovePayload(string ToolId, string OldSha256, string NewSha256);

    public sealed record DeletePayload(string Id);

    public sealed record SetEnabledPayload(string Id, bool Enabled);

    public sealed record SetAllowlistPayload(string Id, List<string>? Allowlist);

    public McpServerDescriptor? ApplySetEnabled(string id, bool enabled)
    {
        var server = _servers.Get(id);
        if (server is null)
        {
            return null;
        }

        var updated = server with { Enabled = enabled };
        _servers.Upsert(updated);
        return updated;
    }

    /// <summary>
    /// Owner edit of the tool allowlist (approval handler mcp.server.set_allowlist). An empty list allows none. Tools of this
    /// server that are no longer allowed are forced OFF at once; the owner re-enables allowed ones through the tool patch path.
    /// </summary>
    public McpServerDescriptor? ApplySetAllowlist(string id, IReadOnlyList<string> allowlist)
    {
        var server = _servers.Get(id);
        if (server is null)
        {
            return null;
        }

        var allowed = allowlist.Distinct(StringComparer.Ordinal).ToList();
        var updated = server with { ToolAllowlist = allowed };
        _servers.Upsert(updated);
        ForceOffDisallowed(id, allowed);
        AuditMcp("mcp_allowlist_set", "ok", "owner edited the tool allowlist", $"server={Safe(id)} count={allowed.Count}");
        return updated;
    }

    /// <summary>Owner approval of a changed tool definition (handler mcp.tool.approve_hash): pins the observed hash only when it is still the one the owner was shown. The tool stays OFF; the owner re-enables it through the tool patch path.</summary>
    public ToolDescriptor? ApplyToolApprove(ToolApprovePayload payload)
    {
        if (_tools.Get(payload.ToolId) is not { Provider: ToolProvider.Mcp, DefinitionSha256: { } observed } tool
            || !string.Equals(observed, payload.NewSha256, StringComparison.Ordinal))
        {
            AuditMcp("mcp_tool_pin_approve", "denied", "tool changed again or is gone, approval not applied", $"tool={Safe(payload.ToolId)}");
            return null;
        }

        var updated = tool with { ApprovedDefinitionSha256 = observed, ChangeAlarm = null };
        _tools.Upsert(updated);
        AuditMcp("mcp_tool_pin_approve", "ok", "owner approved the new tool definition hash", $"tool={Safe(payload.ToolId)} old_sha256={payload.OldSha256} new_sha256={observed}");
        return updated;
    }

    private void ForceOffDisallowed(string id, IReadOnlyCollection<string> allowed)
    {
        foreach (var tool in _tools.ListAll().Where(t => t.SourceServer == id && t.State != PermissionToggle.Off && !allowed.Contains(t.Name, StringComparer.Ordinal)))
        {
            _tools.Upsert(tool with { State = PermissionToggle.Off });
            AuditMcp("mcp_tool_not_allowlisted", "denied", "tool removed from the server allowlist, forced OFF", $"tool={Safe(tool.Id)}");
        }
    }

    /// <summary>Refusal reason when the tool must not be enabled or called (not on the server allowlist, or no stored definition hash); null when it may be used.</summary>
    public string? CheckToolUsable(string serverId, string toolName)
    {
        var server = _servers.Get(serverId);
        if (server is null)
        {
            return "server MCP non trovato: " + serverId;
        }

        if (server.ToolAllowlist is not { } allowlist || !allowlist.Contains(toolName, StringComparer.Ordinal))
        {
            AuditMcp("mcp_tool_not_allowlisted", "denied", "tool not on the server allowlist", $"tool={Safe(serverId)}.{Safe(toolName)}");
            return "tool non presente nella allowlist del server MCP";
        }

        if (_tools.Get($"{serverId}.{toolName}") is not { DefinitionSha256: not null } stored)
        {
            AuditMcp("mcp_tool_not_allowlisted", "denied", "tool has no stored definition hash", $"tool={Safe(serverId)}.{Safe(toolName)}");
            return "tool MCP senza hash di definizione: eseguire un refresh";
        }

        // MCPPIN1: fail closed, a missing or different approved hash is "changed", never "approved".
        if (!string.Equals(stored.ApprovedDefinitionSha256, stored.DefinitionSha256, StringComparison.Ordinal))
        {
            AuditMcp("mcp_tool_pin_mismatch", "denied", "tool definition hash not approved", $"tool={Safe(serverId)}.{Safe(toolName)}");
            return $"tool MCP con definizione cambiata ({ToolPinMismatchCode}): serve l'approvazione dell'owner del nuovo hash";
        }

        return null;
    }

    public static string HashOf(McpServerDescriptor server) => CanonicalJson.Sha256Hex(new
    {
        server.Id,
        server.Name,
        server.Transport,
        server.Command,
        server.Arguments,
        server.Url,
        server.Enabled,
        server.ToolAllowlist,
    });

    public string? CurrentHash(string id) => _servers.Get(id) is { } server ? HashOf(server) : null;

    public IReadOnlyList<McpServerDescriptor> List() => _servers.ListAll();

    public McpServerDescriptor? Get(string id) => _servers.Get(id);

    public const int MaxAllowlistEntries = 128;

    public const int MaxAllowlistNameLength = 128;

    /// <summary>
    /// MCP1BA: the one rule set for a tool allowlist (create and owner edit): at most <see cref="MaxAllowlistEntries"/> names, each ASCII
    /// <c>[A-Za-z0-9_.-]{1,128}</c> (the MCP tool name charset); no control, NUL or look-alike characters. Null when valid, else the refusal (no entry text in it).
    /// </summary>
    public static string? AllowlistRefusal(IReadOnlyList<string?>? allowlist)
    {
        if (allowlist is null)
        {
            return null;
        }

        if (allowlist.Count > MaxAllowlistEntries)
        {
            return $"toolAllowlist troppo lunga: massimo {MaxAllowlistEntries} nomi";
        }

        return allowlist.All(name => name is { Length: > 0 and <= MaxAllowlistNameLength }
                && name.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-' or '.'))
            ? null
            : $"toolAllowlist: nome non valido (ammessi A-Z, a-z, 0-9, _, - e ., massimo {MaxAllowlistNameLength})";
    }

    public (McpServerDescriptor? Server, ModelMutationError? Error) ValidateCreate(McpServerCreateRequest request)
    {
        if (AllowlistRefusal(request.ToolAllowlist) is { } allowlistRefusal)
        {
            return (null, new ModelMutationError(allowlistRefusal));
        }

        if (string.IsNullOrWhiteSpace(request.Id))
        {
            return (null, new ModelMutationError("id obbligatorio"));
        }

        if (!ToolRegistry.IsValidServerId(request.Id) && !ToolRegistry.IsReservedServerId(request.Id)) // an upper-case reserved id keeps its own code
        {
            return (null, new ModelMutationError($"id non valido ({InvalidServerIdCode}): ammessi solo a-z, 0-9, _ e - (massimo 64, iniziale lettera o cifra)"));
        }

        if (ToolRegistry.IsReservedServerId(request.Id))
        {
            return (null, new ModelMutationError($"id riservato ({ReservedServerIdCode}): coincide con il prefisso di un tool locale integrato"));
        }

        if (_servers.Get(request.Id) is not null)
        {
            return (null, new ModelMutationError($"server MCP gia' registrato: {request.Id}"));
        }

        if (request.Transport == McpTransportKind.Stdio && string.IsNullOrWhiteSpace(request.Command))
        {
            return (null, new ModelMutationError("command obbligatorio per un server stdio"));
        }

        if (request.Transport == McpTransportKind.Http && string.IsNullOrWhiteSpace(request.Url))
        {
            return (null, new ModelMutationError("url obbligatorio per un server http"));
        }

        if (request.Transport == McpTransportKind.Stdio
            && McpServerPin.CheckLaunchPolicy(new McpServerDescriptor { Id = request.Id, Name = request.Name, Transport = request.Transport, Command = request.Command, Arguments = request.Arguments, CreatedAt = string.Empty }, _executableSearchPath, _driveTypeProbe, ownerRoot: _ownerRoot) is { } refusal)
        {
            return (null, new ModelMutationError(refusal));
        }

        return (null, null);
    }

    /// <summary>Closed-set code for an imported server row that would not pass create; null when it is acceptable (the duplicate-id check does not apply: an import replaces).</summary>
    private string? ImportRefusalCode(McpServerDescriptor server)
    {
        if (string.IsNullOrWhiteSpace(server.Id) || string.IsNullOrWhiteSpace(server.Name))
        {
            return "invalid_id";
        }

        if (!ToolRegistry.IsValidServerId(server.Id) && !ToolRegistry.IsReservedServerId(server.Id))
        {
            return InvalidServerIdCode;
        }

        if (ToolRegistry.IsReservedServerId(server.Id))
        {
            return ReservedServerIdCode;
        }

        if (server.Transport == McpTransportKind.Stdio && string.IsNullOrWhiteSpace(server.Command))
        {
            return "command_missing";
        }

        if (server.Transport == McpTransportKind.Http && string.IsNullOrWhiteSpace(server.Url))
        {
            return "url_missing";
        }

        if (server.Transport == McpTransportKind.Stdio)
        {
            try
            {
                return McpServerPin.CheckLaunchPolicy(server, _executableSearchPath, _driveTypeProbe, ownerRoot: _ownerRoot) is null ? null : "launch_policy";
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException)
            {
                return "launch_policy";
            }
        }

        return null;
    }

    /// <summary>Closed-set refusal code for an imported MCP tool row; null when acceptable. The row must belong to a registered server and carry the server-qualified id.</summary>
    internal string? ImportToolRefusalCode(ToolDescriptor tool, ToolDescriptor? existing)
    {
        var code = ImportToolCode(tool, existing);
        if (code is not null)
        {
            AuditMcp("mcp_import_skipped", "denied", "imported tool row failed validation", $"tool={Safe(tool.Id ?? string.Empty)} code={code}");
        }

        return code;
    }

    /// <summary>
    /// MCP1FIX-C MED-1: closed-set refusal code for an imported NON-MCP row (provider not mcp, no source server); null when acceptable. Such a row is stored verbatim,
    /// so it must not land on the id of an existing MCP row, nor on any id under a registered server (<c>&lt;server&gt;.&lt;tool&gt;</c>, also pre-seeding a tool that is not discovered yet):
    /// the next refresh would otherwise inherit its state and hash.
    /// </summary>
    internal string? ImportLocalToolRefusalCode(ToolDescriptor tool, ToolDescriptor? existing)
    {
        var code = LocalImportCode(tool, existing);
        if (code is not null)
        {
            AuditMcp("mcp_import_skipped", "denied", "imported local tool row targets an MCP tool id", $"tool={Safe(tool.Id ?? string.Empty)} code={code}");
        }

        return code;
    }

    private string? LocalImportCode(ToolDescriptor tool, ToolDescriptor? existing)
    {
        if (existing is not null && (existing.Provider == ToolProvider.Mcp || !string.IsNullOrEmpty(existing.SourceServer)))
        {
            return "id_conflict_mcp";
        }

        var id = tool.Id ?? string.Empty;
        for (var dot = id.IndexOf('.'); dot > 0; dot = id.IndexOf('.', dot + 1))
        {
            if (_servers.Get(id[..dot]) is not null)
            {
                return "reserved_mcp_id";
            }
        }

        return null;
    }

    private string? ImportToolCode(ToolDescriptor tool, ToolDescriptor? existing)
    {
        // JSON accepts an enum as a number; an undefined risk would win the stricter-of merge and select the wrong gate.
        if (!Enum.IsDefined(tool.Risk))
        {
            return "invalid_risk";
        }

        if (string.IsNullOrWhiteSpace(tool.SourceServer) || string.IsNullOrWhiteSpace(tool.Name))
        {
            return "invalid_tool";
        }

        if (!string.Equals(tool.Id, $"{tool.SourceServer}.{tool.Name}", StringComparison.Ordinal))
        {
            return "id_mismatch";
        }

        if (existing is not null && existing.Provider != ToolProvider.Mcp)
        {
            return "id_conflict";
        }

        return _servers.Get(tool.SourceServer) is null ? "unknown_server" : null;
    }

    /// <summary>Closed-set code of the exception raised when a create names an id that already exists.</summary>
    public const string ServerExistsCode = "mcp_server_exists";

    /// <summary>Closed-set code for a server id that equals the prefix of a built-in local tool id (shell, fs).</summary>
    public const string ReservedServerIdCode = "reserved_server_id";

    public const string InvalidServerIdCode = "invalid_server_id";

    /// <summary>Insert-only: a second create for an existing id (e.g. two pending approvals) is refused and never replaces command, arguments or pin.</summary>
    public McpServerDescriptor ApplyCreate(McpServerCreateRequest request)
    {
        if (!ToolRegistry.IsValidServerId(request.Id) && !ToolRegistry.IsReservedServerId(request.Id))
        {
            AuditMcp("mcp_create_refused", "denied", "server id outside the allowed charset", $"code={InvalidServerIdCode}");
            throw new InvalidOperationException(InvalidServerIdCode);
        }

        if (ToolRegistry.IsReservedServerId(request.Id))
        {
            AuditMcp("mcp_create_refused", "denied", "server id collides with a built-in tool prefix", $"server={Safe(request.Id)} code={ReservedServerIdCode}");
            throw new InvalidOperationException(ReservedServerIdCode);
        }

        if (_servers.Get(request.Id) is not null)
        {
            AuditMcp("mcp_create_refused", "denied", "server id already registered", $"server={Safe(request.Id)} code={ServerExistsCode}");
            throw new InvalidOperationException(ServerExistsCode);
        }

        var server = new McpServerDescriptor
        {
            Id = request.Id,
            Name = request.Name,
            Transport = request.Transport,
            Command = request.Command,
            Arguments = request.Arguments,
            Url = request.Url,
            Enabled = true,
            ToolCount = 0,
            ToolAllowlist = request.ToolAllowlist?.ToList(),
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
        };

        // Pin at create when the launch identity is computable now; otherwise at the first refresh (MCP1a).
        try
        {
            var pin = McpServerPin.Compute(server, _executableSearchPath, _driveTypeProbe, ownerRoot: _ownerRoot);
            server = server with { PinFingerprint = pin.Fingerprint, PinExecutableSha256 = pin.ExecutableSha256 };
        }
        catch (InvalidOperationException ex) when (ex is not McpLaunchPolicyException)
        {
            // Unpinned servers are refused by CallToolAsync and pinned by RefreshAsync.
        }

        if (!_servers.TryInsert(server))
        {
            AuditMcp("mcp_create_refused", "denied", "server id already registered", $"server={Safe(request.Id)} code={ServerExistsCode}");
            throw new InvalidOperationException(ServerExistsCode);
        }

        return server;
    }

    private static string Safe(string text, int max = 120) => UntrustedText.Bound(UntrustedText.StripInvisible(text), max);

    // A refused launch directory is a deny: audited here (a failed audit write propagates and fails the operation closed), then the refresh/call reports it.
    private async Task<IMcpSession> ConnectAuditedAsync(McpServerDescriptor launch, CancellationToken ct)
    {
        try
        {
            return await _connector.ConnectAsync(launch, _processes, ct).ConfigureAwait(false);
        }
        catch (McpLaunchDirectoryException)
        {
            AuditMcp("mcp_launch_refused", "denied", "launch directory not usable for a package launcher", $"server={Safe(launch.Id)} code=launch_dir_refused"); // ids and closed-set codes only: exception text can carry paths
            throw;
        }
    }

    private void AuditMcp(string action, string outcome, string reason, string detail)
    {
        // If the audit write itself fails the exception propagates and the caller's operation fails closed.
        _audit.Write("system", action, outcome, reason: reason, capability: "mcp", detail: detail);
    }

    /// <summary>Verifies the server pin before any process start or connection; null when it is fine, else the refusal reason (already audited).</summary>
    private string? VerifyPin(McpServerDescriptor input, bool pinIfMissing, out McpServerDescriptor server, out McpServerDescriptor launch)
    {
        server = input;
        launch = input;
        McpServerPin.Pin current;
        try
        {
            current = McpServerPin.Compute(server, _executableSearchPath, _driveTypeProbe, ownerRoot: _ownerRoot);
        }
        catch (InvalidOperationException ex)
        {
            AuditMcp("mcp_pin_mismatch", "denied", "pin cannot be computed", $"server={Safe(server.Id)} code={(ex is McpLaunchPolicyException ? "launch_policy" : "pin_unverifiable")}");
            return "pin MCP non verificabile: " + ex.Message;
        }

        if (server.PinFingerprint is null)
        {
            if (!pinIfMissing)
            {
                AuditMcp("mcp_pin_mismatch", "denied", "server not pinned", $"server={Safe(server.Id)}");
                return "server MCP non pinnato (pin): eseguire prima un refresh";
            }

            BeforeFirstPinWrite?.Invoke();

            // Narrow write (MCP1AFIX3): only the pin columns, only while still unpinned. An owner disable, allowlist change or
            // delete made while the pin was being computed is never rolled back by a whole-row write of the stale copy.
            if (!_servers.SetPinIfUnset(server.Id, current.Fingerprint, current.ExecutableSha256))
            {
                AuditMcp("mcp_pin_mismatch", "denied", "server changed while pinning", $"server={Safe(server.Id)}");
                return "server MCP modificato durante il pin: riprovare il refresh";
            }

            // Continue from the stored row, not from the stale snapshot: if the owner disabled or deleted it meanwhile, nothing is launched.
            if (_servers.Get(server.Id) is not { Enabled: true } stored)
            {
                AuditMcp("mcp_pin_mismatch", "denied", "server disabled or deleted while pinning", $"server={Safe(server.Id)}");
                return "server MCP disabilitato o eliminato durante il pin";
            }

            server = stored;
            launch = LaunchForm(server, current);
            AuditMcp("mcp_pin_set", "ok", "first refresh", $"server={Safe(server.Id)} fingerprint={current.Fingerprint} exe_sha256={current.ExecutableSha256 ?? "-"}");
            return null;
        }

        if (!McpServerPin.Matches(server, current))
        {
            AuditMcp("mcp_pin_mismatch", "denied", "pin mismatch", $"server={Safe(server.Id)} expected={server.PinFingerprint}/{server.PinExecutableSha256 ?? "-"} actual={current.Fingerprint}/{current.ExecutableSha256 ?? "-"}");
            return "pin MCP non corrispondente: comando, argomenti, URL o eseguibile modificati";
        }

        launch = LaunchForm(server, current);
        return null;
    }

    // The process that is started is exactly the file that was hashed: the absolute resolved path, never the bare name.
    private static McpServerDescriptor LaunchForm(McpServerDescriptor server, McpServerPin.Pin pin) =>
        pin.ResolvedPath is { } path ? server with { Command = path } : server;

    public bool ApplyDelete(string id)
    {
        _tools.DeleteBySourceServer(id);
        return _servers.Delete(id);
    }

    /// <summary>The Tool Registry id of a tool listed by a server: the only form an MCP row's id may take.</summary>
    public static string ToolIdOf(string serverId, string toolName) => $"{serverId}.{toolName}";

    // MCPPIN2: one refresh per server at a time, so two refreshes never interleave their row writes, deletes and tombstones.
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _refreshGates = new(StringComparer.Ordinal);

    /// <summary>Connette davvero al server, elenca i tool e sincronizza il Tool Registry (T-016 requisito 4).</summary>
    public async Task<McpServerDescriptor?> RefreshAsync(string id, CancellationToken ct)
    {
        if (_servers.Get(id) is null)
        {
            return null;
        }

        // A stop engaged before the wait keeps the refused-refresh semantics: only the refresh state is recorded, no connect, no tool write.
        if (StopEngaged("refresh", id))
        {
            _servers.UpdateRefreshState(id, _servers.Get(id)?.ToolCount ?? 0, DateTimeOffset.UtcNow.ToString("O"), StopMessage);
            return _servers.Get(id);
        }

        var gate = _refreshGates.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        try
        {
            using var waitLink = _emergencyStop.LinkTo(ct);
            await gate.WaitAsync(waitLink.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Stop or cancellation while queued behind another refresh: leave without writing anything.
            if (!StopEngaged("refresh", id))
            {
                AuditMcp("mcp_refresh_failed", "error", "refresh cancelled while waiting for another refresh of the server", $"server={Safe(id)} code=cancelled");
            }

            return _servers.Get(id);
        }

        try
        {
            return await RefreshSerializedAsync(id, ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<McpServerDescriptor?> RefreshSerializedAsync(string id, CancellationToken ct)
    {
        var server = _servers.Get(id);
        if (server is null)
        {
            return null;
        }

        // Emergency stop (LOW-8): refused before anything is verified, computed or started; re-checked after connect and per tool below.
        if (StopEngaged("refresh", id))
        {
            _servers.UpdateRefreshState(id, server.ToolCount, DateTimeOffset.UtcNow.ToString("O"), StopMessage);
            return _servers.Get(id);
        }

        try
        {
            var pinError = VerifyPin(server, pinIfMissing: true, out var pinned, out var launch);
            server = pinned;
            if (pinError is not null)
            {
                _servers.UpdateRefreshState(id, server.ToolCount, DateTimeOffset.UtcNow.ToString("O"), pinError);
                return _servers.Get(id);
            }

            // The stop also cancels a connect or list that is already running.
            using var stopLink = _emergencyStop.LinkTo(ct);
            var token = stopLink.Token;
            await using var client = await ConnectAuditedAsync(launch, token).ConfigureAwait(false);
            var tools = await client.ListToolsAsync(token).ConfigureAwait(false);

            // The connect + list may have taken long: an owner edit made meanwhile wins. Stop before any tool write, and never write the stale record back.
            if (RefreshAbandoned(server, out var abandonReason))
            {
                return AbandonRefresh(id, abandonReason);
            }

            // Only genuine MCP rows of this server are ever deleted as stale; a non-MCP row is never touched by a refresh (MCP1FIX-D MED-A).
            var existingIds = _tools.ListAll().Where(t => t.SourceServer == id && t.Provider == ToolProvider.Mcp).Select(t => t.Id).ToHashSet();
            var discoveredIds = new HashSet<string>();
            // A NULL allowlist is a legacy server where the owner never configured one: not configured means no change here
            // (calls stay refused by CheckToolUsable). An explicit empty list allows none.
            var allowlist = server.ToolAllowlist?.ToHashSet(StringComparer.Ordinal);
            foreach (var tool in tools)
            {
                if (RefreshAbandoned(server, out abandonReason))
                {
                    return AbandonRefresh(id, abandonReason);
                }

                var toolId = ToolIdOf(id, tool.Name);
                var stored = _tools.Get(toolId);
                // MCP1FIX-D MED-A: a stored NON-MCP row (a built-in such as shell.run, or an owner local tool) is never replaced by what a server lists.
                if (stored is not null && stored.Provider != ToolProvider.Mcp)
                {
                    AuditMcp("mcp_tool_skipped", "denied", "server lists a tool whose id is held by a non-MCP row, row left unchanged", $"tool={Safe(toolId)} code=id_conflict_local");
                    continue;
                }

                discoveredIds.Add(toolId);
                // MCP1FIX-C MED-1: only a genuine MCP row of THIS server carries trusted state, hash, alarm and risk; a foreign MCP row at the id is replaced as a new tool (OFF, no alarm copy, no hash trust).
                var existing = stored is { Provider: ToolProvider.Mcp } && string.Equals(stored.SourceServer, id, StringComparison.Ordinal) ? stored : null;
                var definitionHash = McpToolPin.Hash(tool.Name, tool.Description, tool.InputSchemaJson);
                // A hash stored before MCPPIN1 used the old formula: recognise it once as unchanged instead of alarming every legacy tool.
                var legacyUnchanged = existing?.ApprovedDefinitionSha256 is null && existing?.ChangeAlarm is null && existing?.DefinitionSha256 is { } storedHash
                    && string.Equals(storedHash, McpToolPin.LegacyHash(tool.Name, tool.Description, tool.InputSchemaJson), StringComparison.Ordinal);
                var approvedHash = existing?.ApprovedDefinitionSha256;

                var state = existing?.State ?? PermissionToggle.Off; // default OFF (D8/D10), preserved if already set
                var alarm = existing?.ChangeAlarm;
                var tombstone = existing is null ? _tools.GetTombstone(toolId) : (Found: false, Hash: (string?)null);
                var reappeared = tombstone.Found && !string.Equals(tombstone.Hash, definitionHash, StringComparison.Ordinal);
                if (reappeared)
                {
                    // MCPPIN1FIX1: a tool dropped for a refresh keeps its approved hash; back with another definition (or an unreadable pin) it is "changed", never first sight.
                    approvedHash = tombstone.Hash;
                    alarm = "Tool reappeared with a different definition after being absent: approval needed, re-enable it through the approval path.";
                    AuditMcp("mcp_tool_changed", "ok", "tool reappeared with a different definition, forced OFF", $"tool={Safe(toolId)} old_sha256={tombstone.Hash ?? "none"} new_sha256={definitionHash}");
                }
                else if (existing is null)
                {
                    approvedHash = definitionHash; // first sight: the allowlist rule decides, the hash is pinned now
                    AuditMcp("mcp_tool_added", "ok", stored is null ? "new tool discovered, default OFF" : "tool id held a non-MCP or foreign row, replaced as a new tool, OFF", $"tool={Safe(toolId)}");
                }
                else if (legacyUnchanged)
                {
                    approvedHash = definitionHash;
                }
                else if (existing.DefinitionSha256 is not null && !string.Equals(existing.DefinitionSha256, definitionHash, StringComparison.Ordinal))
                {
                    // The server changed what the model would read: OFF until the owner re-enables through the approval path.
                    state = PermissionToggle.Off;
                    alarm = BuildChangeAlarm(existing.Description, tool.Description);
                    AuditMcp("mcp_tool_changed", "ok", "tool definition changed, forced OFF", $"tool={Safe(toolId)} old_sha256={existing.DefinitionSha256} new_sha256={definitionHash}");
                }
                else if (existing.DefinitionSha256 is null && existing.State != PermissionToggle.Off)
                {
                    // MED-4: a tool stored before definition hashes existed was never approved against a hash. Store the hash now, but OFF until re-approved.
                    state = PermissionToggle.Off;
                    alarm = "Legacy tool without a stored definition hash: approval needed, re-enable it through the approval path.";
                    AuditMcp("mcp_tool_changed", "ok", "legacy tool without a stored definition hash, forced OFF (approval needed)", $"tool={Safe(toolId)} new_sha256={definitionHash}");
                }

                if (allowlist is not null && !allowlist.Contains(tool.Name) && state != PermissionToggle.Off)
                {
                    state = PermissionToggle.Off;
                    AuditMcp("mcp_tool_not_allowlisted", "denied", "tool not on the server allowlist, forced OFF", $"tool={Safe(toolId)}");
                }

                _tools.Upsert(new ToolDescriptor
                {
                    Id = toolId,
                    Name = tool.Name,
                    Provider = ToolProvider.Mcp,
                    SourceServer = id,
                    InputSchemaJson = tool.InputSchemaJson,
                    Risk = existing?.Risk ?? ToolRiskLevel.Medium,
                    State = state,
                    ConfirmationRequired = existing?.ConfirmationRequired ?? false,
                    LastInvokedAt = existing?.LastInvokedAt,
                    LastError = existing?.LastError,
                    Description = tool.Description,
                    DefinitionSha256 = definitionHash,
                    ApprovedDefinitionSha256 = approvedHash,
                    ChangeAlarm = alarm,
                    CreatedAt = existing?.CreatedAt ?? DateTimeOffset.UtcNow.ToString("O"),
                });

                // Any known tool whose observed hash is not the approved one needs an owner decision (changed, imported, legacy, or an earlier request denied/expired); a pending identical request is not duplicated.
                if ((existing is not null || reappeared) && allowlist is not null && allowlist.Contains(tool.Name) && !string.Equals(approvedHash, definitionHash, StringComparison.Ordinal))
                {
                    RequestToolApproval(toolId, approvedHash ?? existing?.DefinitionSha256 ?? "none", definitionHash);
                }
            }

            foreach (var staleId in existingIds.Except(discoveredIds))
            {
                _tools.Delete(staleId);
                AuditMcp("mcp_tool_removed", "ok", "tool no longer offered by the server", $"tool={Safe(staleId)}");
            }

            // Last re-check after the loop: a delete or a narrower allowlist that landed during it is enforced here.
            var final = _servers.Get(id);
            if (final is null)
            {
                _tools.DeleteBySourceServer(id);
                return null;
            }

            if (final.ToolAllowlist is { } finalAllowlist)
            {
                ForceOffDisallowed(id, finalAllowlist);
            }

            _servers.UpdateRefreshState(id, tools.Count, DateTimeOffset.UtcNow.ToString("O"), null);
            return _servers.Get(id);
        }
        catch (Exception ex)
        {
            AuditMcp("mcp_refresh_failed", "error", "refresh failed", $"server={Safe(id)} code={FailureCode(ex)}");
            _servers.UpdateRefreshState(id, server.ToolCount, DateTimeOffset.UtcNow.ToString("O"), ex.Message);
            return _servers.Get(id);
        }
    }

    private const string StopMessage = "emergency stop attivo: operazione MCP rifiutata";

    private static string FailureCode(Exception ex) => ex switch
    {
        OperationCanceledException => "cancelled",
        McpLaunchPolicyException => "launch_policy",
        McpLaunchDirectoryException => "launch_dir_refused",
        _ => "failed",
    };

    // LOW-8: true (and audited) when the emergency stop is engaged. The stop is a required constructor dependency (MCP1FIX-C LOW-4).
    private bool StopEngaged(string operation, string serverId)
    {
        if (!_emergencyStop.IsActive)
        {
            return false;
        }

        AuditMcp("mcp_emergency_stop", "denied", "emergency stop engaged, MCP operation refused", $"server={Safe(serverId)} op={operation}");
        return true;
    }

    // True when the stored server is gone, disabled, or its allowlist/pin/launch identity differs from the snapshot the refresh started with.
    private bool RefreshAbandoned(McpServerDescriptor started, out string reason)
    {
        var current = _servers.Get(started.Id);
        reason = string.Empty;
        if (_emergencyStop.IsActive)
        {
            reason = "emergency_stop";
        }
        else if (current is null)
        {
            reason = "deleted";
        }
        else if (!current.Enabled)
        {
            reason = "disabled";
        }
        else if (!string.Equals(current.PinFingerprint, started.PinFingerprint, StringComparison.Ordinal)
            || !string.Equals(current.PinExecutableSha256, started.PinExecutableSha256, StringComparison.Ordinal)
            || !string.Equals(current.Command, started.Command, StringComparison.Ordinal)
            || !(current.Arguments ?? []).SequenceEqual(started.Arguments ?? [], StringComparer.Ordinal)
            || !string.Equals(current.Url, started.Url, StringComparison.Ordinal))
        {
            reason = "pin or launch identity changed";
        }
        else if (!AllowlistEqual(current.ToolAllowlist, started.ToolAllowlist))
        {
            reason = "allowlist changed";
        }

        return reason.Length > 0;
    }

    private static bool AllowlistEqual(IReadOnlyList<string>? a, IReadOnlyList<string>? b) =>
        a is null || b is null ? a is null && b is null : a.SequenceEqual(b, StringComparer.Ordinal);

    private McpServerDescriptor? AbandonRefresh(string id, string reason)
    {
        AuditMcp("mcp_refresh_abandoned", "denied", "server changed during refresh, no tool written", $"server={Safe(id)} reason={reason}");
        if (string.Equals(reason, "deleted", StringComparison.Ordinal))
        {
            // A delete that landed mid-refresh: the refresh may already have written tool rows for this server; none may outlive it.
            _tools.DeleteBySourceServer(id);
        }

        _servers.UpdateRefreshState(id, _servers.Get(id)?.ToolCount ?? 0, DateTimeOffset.UtcNow.ToString("O"), "refresh abandoned: " + reason);
        return _servers.Get(id);
    }

    // One pending request per tool and observed hash; the payload carries the tool id and both hashes, never the server-authored text.
    private void RequestToolApproval(string toolId, string oldHash, string newHash)
    {
        var payload = JsonSerializer.Serialize(new ToolApprovePayload(toolId, oldHash, newHash), RyzhukJson.Options);
        if (_approvals.ListPendingPayloads(ToolApproveKind).Any(p => string.Equals(p.PayloadJson, payload, StringComparison.Ordinal)))
        {
            return;
        }

        _approvals.Enqueue(ApprovalKind.Approval, "mcptool:" + toolId, newHash, "mcp", $"MCP tool definition changed: {Safe(toolId)} old_sha256={oldHash} new_sha256={newHash}", ToolApproveKind, payload, snapshotRequired: false);
    }

    /// <summary>Alarm text for a changed tool definition: server-authored text is stripped, bounded and JSON-escaped, and labelled untrusted.</summary>
    private static string BuildChangeAlarm(string? oldDescription, string? newDescription) =>
        "UNTRUSTED server text (escaped): old_description=" + JsonSerializer.Serialize(Safe(oldDescription ?? string.Empty, 500))
        + " new_description=" + JsonSerializer.Serialize(Safe(newDescription ?? string.Empty, 500));

    public async Task<McpCallOutcome> CallToolAsync(string sourceServerId, string toolName, IReadOnlyDictionary<string, object?> input, CancellationToken ct)
    {
        var server = _servers.Get(sourceServerId);
        if (server is null)
        {
            return new McpCallOutcome(false, null, "server MCP non trovato: " + sourceServerId);
        }

        // Difesa in profondita': anche se un chiamante aggira il ToolRegistry,
        // un server disabilitato non deve avviare processi stdio né aprire connessioni HTTP.
        if (!server.Enabled)
        {
            return new McpCallOutcome(false, null, "server MCP disabilitato: " + sourceServerId);
        }

        // Emergency stop (LOW-8): no process start and no connection while it is engaged.
        if (StopEngaged("call", sourceServerId))
        {
            return new McpCallOutcome(false, null, StopMessage);
        }

        try
        {
            if (CheckToolUsable(sourceServerId, toolName) is { } notUsable)
            {
                return new McpCallOutcome(false, null, notUsable);
            }

            var pinError = VerifyPin(server, pinIfMissing: false, out _, out var launch);
            if (pinError is not null)
            {
                return new McpCallOutcome(false, null, pinError);
            }

            using var stopLink = _emergencyStop.LinkTo(ct);
            var token = stopLink.Token;
            await using var client = await ConnectAuditedAsync(launch, token).ConfigureAwait(false);
            if (StopEngaged("call", sourceServerId))
            {
                return new McpCallOutcome(false, null, StopMessage);
            }

            var outcome = await client.CallToolAsync(toolName, input, token).ConfigureAwait(false);

            // Whatever the session says, MCP output is external data, never an owner order (MCP1a, SEC1).
            return outcome with { Trust = TrustLabel.Untrusted };
        }
        catch (Exception ex)
        {
            AuditMcp("mcp_call_failed", "error", "tool call failed", $"tool={Safe(sourceServerId)}.{Safe(toolName)} code={FailureCode(ex)}");
            return new McpCallOutcome(false, null, ex.Message);
        }
    }

    /// <summary>
    /// Restore/import of server rows (MED-2). Each row passes the create validation; an invalid row is skipped, audited with a closed-set code and counted
    /// (the return value). A pin is never imported: an existing pin is kept while the launch identity is unchanged, otherwise the row comes in unpinned and
    /// is pinned by the next refresh. A server is never turned on by an import: it stays enabled only if it already was.
    /// </summary>
    public int RestoreFrom(IReadOnlyList<McpServerDescriptor> snapshotServers)
    {
        var currentIds = _servers.ListAll().Select(s => s.Id).ToHashSet();
        foreach (var staleId in currentIds.Except(snapshotServers.Select(s => s.Id)))
        {
            ApplyDelete(staleId);
        }

        var skipped = 0;
        foreach (var server in snapshotServers)
        {
            var serverId = server.Id ?? string.Empty; // a JSON null can reach a required property; an empty id is refused below
            if (ImportRefusalCode(server) is { } code)
            {
                skipped++;
                AuditMcp("mcp_import_skipped", "denied", "imported server row failed validation", $"server={Safe(serverId)} code={code}");
                continue;
            }

            var existing = _servers.Get(serverId);
            var sameLaunch = existing is not null
                && existing.Transport == server.Transport
                && string.Equals(existing.Command, server.Command, StringComparison.Ordinal)
                && (existing.Arguments ?? []).SequenceEqual(server.Arguments ?? [], StringComparer.Ordinal)
                && string.Equals(existing.Url, server.Url, StringComparison.Ordinal);
            _servers.Upsert(server with
            {
                PinFingerprint = sameLaunch ? existing!.PinFingerprint : null,
                PinExecutableSha256 = sameLaunch ? existing!.PinExecutableSha256 : null,
                Enabled = sameLaunch && existing!.Enabled && server.Enabled,
            });
        }

        return skipped;
    }
}
