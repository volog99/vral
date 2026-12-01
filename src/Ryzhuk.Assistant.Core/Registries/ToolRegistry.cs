using System.Text.Json;
using Json.Schema;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Snapshots;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Registries;

/// <summary>Cosa gating serve per invocare un tool: capability della matrice D8, rischio, se e' un'azione distruttiva (T-016 requisito 4).</summary>
public sealed record ToolGatingPlan(string Capability, RiskClass Risk, bool Destructive, string ResourceHint);

/// <summary>
/// Tool Registry (T-016, requisito 4): i tool locali integrati (fs.list, fs.read,
/// fs.write, fs.edit — INCARICO MIS, stessa capacita' e rischio di fs.write — e shell.run; provider "local", gia' ON tramite la matrice permessi) piu' i
/// tool scoperti dai server MCP (provider "mcp", default OFF, D8/D10). L'esecuzione
/// vera passa da ExecuteAsync, chiamata solo dopo che il motore di regole ha detto
/// allow (o dopo un'approvazione), mai direttamente da un endpoint.
/// </summary>
public sealed class ToolRegistry
{
    private readonly ToolStore _store;
    private readonly LocalTools _localTools;
    private readonly McpServerRegistry _mcpServers;

    public ToolRegistry(ToolStore store, LocalTools localTools, McpServerRegistry mcpServers, ApprovalsService approvals)
    {
        _store = store;
        _localTools = localTools;
        _mcpServers = mcpServers;

        EnsureBuiltInTools();

        approvals.RegisterHashProvider("tool", id => _store.Get(id) is { } tool ? HashOf(tool) : null);
        approvals.RegisterHandler("tool.create", (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<ToolCreateRequest>(payloadJson, RyzhukJson.Options)!;
            return Task.FromResult<object?>(ApplyCreate(payload));
        });
        approvals.RegisterHandler("tool.patch", async (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<PatchPayload>(payloadJson, RyzhukJson.Options)!;
            return (object?)ApplyPatch(payload.Id, payload.Request);
        });
        approvals.RegisterHandler("tool.delete", (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<DeletePayload>(payloadJson, RyzhukJson.Options)!;
            ApplyDelete(payload.Id);
            return Task.FromResult<object?>(new { deleted = payload.Id });
        });
        approvals.RegisterHandler("tool_call.execute", async (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<ToolCallRequest>(payloadJson, RyzhukJson.Options)!;
            return (object?)await ExecuteAsync(payload.ToolId, payload.Input, ct).ConfigureAwait(false);
        });
        approvals.RegisterHandler("tool.import", (payloadJson, ct) =>
        {
            var imported = JsonSerializer.Deserialize<List<ToolDescriptor>>(payloadJson, RyzhukJson.Options)!;
            RestoreFrom(imported);
            return Task.FromResult<object?>(List());
        });
    }

    /// <summary>The ids of the built-in local tools (the only list: <see cref="EnsureBuiltInTools"/> refuses to seed an id that is not here).</summary>
    public static IReadOnlyList<string> BuiltInToolIds { get; } = ["fs.list", "fs.read", "fs.write", "fs.edit", "shell.run"];

    /// <summary>
    /// MCP1FIX-D MED-A: true when <paramref name="serverId"/> equals (any case) the prefix of a built-in tool id (<c>shell</c>, <c>fs</c>): a server of that id would
    /// produce tool ids (<c>shell.run</c>) that collide with the built-in rows. Derived from <see cref="BuiltInToolIds"/>.
    /// </summary>
    public static bool IsReservedServerId(string? serverId) =>
        !string.IsNullOrWhiteSpace(serverId)
        && BuiltInToolIds.Any(id => id.Contains('.') && string.Equals(id[..id.IndexOf('.')], serverId.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>MCP1FIX2 LOW-2: a server id is ASCII <c>[a-z0-9][a-z0-9_-]{0,63}</c>; look-alike ids (zero-width, Cyrillic) would produce tool ids that read as built-in ones.</summary>
    public static bool IsValidServerId(string? serverId) =>
        serverId is { Length: > 0 and <= 64 }
        && serverId[0] is (>= 'a' and <= 'z') or (>= '0' and <= '9')
        && serverId.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-');

    public sealed record PatchPayload(string Id, ToolPatchRequest Request);

    public sealed record DeletePayload(string Id);

    private void EnsureBuiltInTools()
    {
        Seed("fs.list", "fs.list", "read_files", ToolRiskLevel.Low, PermissionToggle.On, confirmation: false,
            schema: """{"type":"object","required":["path"],"properties":{"path":{"type":"string"}}}""");
        Seed("fs.read", "fs.read", "read_files", ToolRiskLevel.Low, PermissionToggle.On, confirmation: false,
            schema: """{"type":"object","required":["path"],"properties":{"path":{"type":"string"}}}""");
        Seed("fs.write", "fs.write", "write_files", ToolRiskLevel.Medium, PermissionToggle.On, confirmation: false,
            schema: """{"type":"object","required":["path","content"],"properties":{"path":{"type":"string"},"content":{"type":"string"}}}""");
        // INCARICO MIS requisito 1: sostituzione esatta in un file esistente — stessa
        // capacita' (write_files), stesso rischio e stesso controllo di percorso di fs.write.
        Seed("fs.edit", "fs.edit", "write_files", ToolRiskLevel.Medium, PermissionToggle.On, confirmation: false,
            schema: """{"type":"object","required":["path","old_str","new_str"],"properties":{"path":{"type":"string"},"old_str":{"type":"string"},"new_str":{"type":"string"},"replace_all":{"type":"boolean"}}}""");
        // confirmation_required parte OFF anche per shell.run (revisione requisito 3):
        // gli ordini del proprietario non chiedono conferma per default, salvo sua scelta
        // esplicita via PATCH /tools/shell.run (confirmation_required: true), che ora e'
        // effettiva (vedi ToolCallsEndpoints, GateRequest.ForceRequireApproval).
        Seed("shell.run", "shell.run", "execute_commands", ToolRiskLevel.High, PermissionToggle.On, confirmation: false,
            schema: """{"type":"object","required":["command"],"properties":{"command":{"type":"string"},"args":{"type":"array","items":{"type":"string"}},"working_directory":{"type":"string"}}}""");

        void Seed(string id, string name, string capability, ToolRiskLevel risk, PermissionToggle state, bool confirmation, string schema)
        {
            if (!BuiltInToolIds.Contains(id))
            {
                throw new InvalidOperationException("built-in tool id not in BuiltInToolIds: " + id);
            }

            if (_store.Get(id) is not null)
            {
                return;
            }

            _store.Upsert(new ToolDescriptor
            {
                Id = id,
                Name = name,
                Provider = ToolProvider.Local,
                Capability = capability,
                InputSchemaJson = schema,
                Risk = risk,
                State = state,
                ConfirmationRequired = confirmation,
                CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
            });
        }
    }

    public static string HashOf(ToolDescriptor tool) => CanonicalJson.Sha256Hex(new
    {
        tool.Id,
        tool.Name,
        tool.Provider,
        tool.Risk,
        tool.State,
        tool.ConfirmationRequired,
    });

    public string? CurrentHash(string id) => _store.Get(id) is { } tool ? HashOf(tool) : null;

    public IReadOnlyList<ToolDescriptor> List() => _store.ListAll();

    public ToolDescriptor? Get(string id) => _store.Get(id);

    public (ToolDescriptor? Tool, ModelMutationError? Error) ValidateCreate(ToolCreateRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Id))
        {
            return (null, new ModelMutationError("id obbligatorio"));
        }

        if (_store.Get(request.Id) is not null)
        {
            return (null, new ModelMutationError($"tool gia' registrato: {request.Id}"));
        }

        if (CreateRefusal(request) is { } refusal)
        {
            return (null, new ModelMutationError(refusal));
        }

        return (null, null);
    }

    // MCPPIN2: an MCP row's id is the one RefreshAsync derives from a real server id, and a create never lands on an id whose
    // approved pin is kept as a tombstone (the write would clear it and the tool would come back as a first sight).
    private string? CreateRefusal(ToolCreateRequest request)
    {
        if (!string.IsNullOrEmpty(request.SourceServer))
        {
            if (!IsValidServerId(request.SourceServer) || IsReservedServerId(request.SourceServer))
            {
                return "source_server non valido";
            }

            if (!string.Equals(request.Id, McpServerRegistry.ToolIdOf(request.SourceServer, request.Name), StringComparison.Ordinal))
            {
                return "id di un tool MCP diverso da <source_server>.<name>";
            }
        }

        return _store.GetTombstone(request.Id).Found ? $"id con un pin MCP conservato: {request.Id}" : null;
    }

    public ToolDescriptor ApplyCreate(ToolCreateRequest request)
    {
        // Also reached from the approved tool.create handler, which does not run ValidateCreate: the id may have been taken meanwhile.
        var refusal = CreateRefusal(request) ?? (_store.Get(request.Id) is not null ? $"tool gia' registrato: {request.Id}" : null);
        if (refusal is not null)
        {
            throw new InvalidOperationException(refusal);
        }

        var tool = new ToolDescriptor
        {
            Id = request.Id,
            Name = request.Name,
            Provider = string.IsNullOrEmpty(request.SourceServer) ? ToolProvider.Local : ToolProvider.Mcp,
            SourceServer = request.SourceServer,
            InputSchemaJson = request.InputSchemaJson,
            Risk = request.Risk,
            State = PermissionToggle.Off, // default OFF (D8/D10)
            ConfirmationRequired = request.ConfirmationRequired,
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
        };
        _store.Upsert(tool);
        return tool;
    }

    /// <summary>Refusal reason for a patch that would turn an MCP tool On while it is not on its server allowlist or has no stored definition hash; null when allowed.</summary>
    public string? ValidatePatch(ToolDescriptor current, ToolPatchRequest request) =>
        request.State == PermissionToggle.On && current.Provider == ToolProvider.Mcp
            ? _mcpServers.CheckToolUsable(current.SourceServer ?? string.Empty, current.Name)
            : null;

    public ToolDescriptor? ApplyPatch(string id, ToolPatchRequest request)
    {
        var current = _store.Get(id);
        if (current is null)
        {
            return null;
        }

        if (ValidatePatch(current, request) is { } refusal)
        {
            throw new InvalidOperationException(refusal);
        }

        var updated = current with
        {
            Risk = request.Risk ?? current.Risk,
            State = request.State ?? current.State,
            ConfirmationRequired = request.ConfirmationRequired ?? current.ConfirmationRequired,
            InputSchemaJson = request.InputSchemaJson ?? current.InputSchemaJson,
            // The owner re-enabling the tool acknowledges the changed definition: the alarm is cleared.
            ChangeAlarm = request.State == PermissionToggle.On ? null : current.ChangeAlarm,
        };
        _store.Upsert(updated);
        return updated;
    }

    public bool ApplyDelete(string id) => _store.Delete(id);

    /// <summary>Rischio calcolato per turnare ON un tool ad alto rischio (T-016, scelta esplicita per l'engine): armare un tool high/critical e' un cambio controllato (G3).</summary>
    public RiskClass RiskForStateChange(ToolDescriptor tool, PermissionToggle? newState) =>
        newState == PermissionToggle.On && tool.Risk is ToolRiskLevel.High or ToolRiskLevel.Critical
            ? RiskClass.G3ControlledChange
            : RiskClass.G1SafeOptimization;

    /// <summary>Cosa serve al motore di regole per decidere l'invocazione di questo tool (T-016 requisito 4: capability read_files/write_files/execute_commands per i 4 built-in).</summary>
    public ToolGatingPlan? PlanToolCall(string toolId, IReadOnlyDictionary<string, object?> input)
    {
        var tool = _store.Get(toolId);
        if (tool is null)
        {
            return null;
        }

        if (tool.Provider == ToolProvider.Local)
        {
            return tool.Id switch
            {
                "fs.list" => new ToolGatingPlan("read_files", RiskClass.G0Observation, false, PathHint(input)),
                "fs.read" => new ToolGatingPlan("read_files", RiskClass.G1SafeOptimization, false, PathHint(input)),
                "fs.write" => new ToolGatingPlan("write_files", RiskClass.G1SafeOptimization,
                    TryGetString(input, "path", out var path) && _localTools.FileExists(path), PathHint(input)),
                "fs.edit" => new ToolGatingPlan("write_files", RiskClass.G1SafeOptimization,
                    TryGetString(input, "path", out var editPath) && _localTools.FileExists(editPath), PathHint(input)),
                "shell.run" => new ToolGatingPlan("execute_commands", RiskClass.G2ReversibleExperiment, false, CommandHint(input)),
                _ => new ToolGatingPlan("tool_manage", RiskClass.G1SafeOptimization, false, toolId),
            };
        }

        var risk = tool.Risk switch
        {
            ToolRiskLevel.Low => RiskClass.G1SafeOptimization,
            ToolRiskLevel.Medium => RiskClass.G2ReversibleExperiment,
            ToolRiskLevel.High => RiskClass.G3ControlledChange,
            ToolRiskLevel.Critical => RiskClass.G4CriticalAction,
            _ => RiskClass.G2ReversibleExperiment,
        };
        return new ToolGatingPlan("tool_manage", risk, false, toolId);
    }

    /// <summary>Valida l'input di un tool-call contro il proprio JSON Schema (T-016 requisito 4, POST /tool-calls/preview: "argomenti validati sullo schema").</summary>
    public static (bool Valid, string? Error) ValidateInput(ToolDescriptor tool, IReadOnlyDictionary<string, object?> input)
    {
        if (string.IsNullOrWhiteSpace(tool.InputSchemaJson))
        {
            return (true, null);
        }

        try
        {
            var schema = JsonSchema.FromText(tool.InputSchemaJson);
            var instance = JsonSerializer.SerializeToElement(input, RyzhukJson.Options);
            var result = schema.Evaluate(instance);
            return result.IsValid ? (true, null) : (false, "input non conforme allo schema del tool");
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return (false, "schema del tool non valido: " + ex.Message);
        }
    }

    public async Task<ToolCallResult> ExecuteAsync(string toolId, IReadOnlyDictionary<string, object?> input, CancellationToken ct)
    {
        var tool = _store.Get(toolId);
        if (tool is null)
        {
            return new ToolCallResult { Success = false, Error = "tool non trovato: " + toolId };
        }

        if (tool.State != PermissionToggle.On)
        {
            return new ToolCallResult { Success = false, Error = "tool disattivato" };
        }

        // MCP1FIX-D MED-A: built-ins are matched by id ONLY for a Local row; a row of any other provider with a built-in id never reaches local code.
        var isLocal = tool.Provider == ToolProvider.Local;
        if (!isLocal && (tool.Provider != ToolProvider.Mcp || string.IsNullOrEmpty(tool.SourceServer)))
        {
            return new ToolCallResult { Success = false, Error = "tool non eseguibile: provider o server sorgente non validi" };
        }

        LocalToolOutcome? local = !isLocal ? null : tool.Id switch
        {
            "fs.list" when TryGetString(input, "path", out var path0) => _localTools.List(path0),
            "fs.read" when TryGetString(input, "path", out var path1) => _localTools.Read(path1),
            "fs.write" when TryGetString(input, "path", out var path2) && TryGetString(input, "content", out var content2) =>
                _localTools.Write(path2, content2),
            "fs.edit" when TryGetString(input, "path", out var path3) && TryGetString(input, "old_str", out var old3) && TryGetString(input, "new_str", out var new3) =>
                await _localTools.EditAsync(path3, old3, new3, TryGetBool(input, "replace_all"), ct).ConfigureAwait(false),
            "shell.run" when TryGetString(input, "command", out var command) =>
                await _localTools.RunAsync(
                    command,
                    TryGetStringList(input, "args"),
                    TryGetString(input, "working_directory", out var wd) ? wd : null,
                    ct).ConfigureAwait(false),
            _ when tool.Provider == ToolProvider.Local => new LocalToolOutcome(false, null, "input non valido per " + tool.Id),
            _ => null,
        };

        ToolCallResult result;
        if (local is not null)
        {
            result = new ToolCallResult { Success = local.Success, OutputExcerpt = local.OutputExcerpt, Error = local.Error };
        }
        else
        {
            var mcpResult = await _mcpServers.CallToolAsync(tool.SourceServer!, tool.Name, input, ct).ConfigureAwait(false);
            result = new ToolCallResult { Success = mcpResult.Success, OutputExcerpt = mcpResult.OutputExcerpt, Error = mcpResult.Error, UntrustedOutput = mcpResult.Trust == Core.Policy.TrustLabel.Untrusted };
        }

        // Narrow update: the MCP await may have been overtaken by a refresh (forced OFF, alarm, new definition hash).
        _store.RecordInvocation(tool.Id, DateTimeOffset.UtcNow.ToString("O"), result.Success ? null : result.Error);
        return result;
    }

    /// <summary>
    /// Restore/import of tool rows (MED-2). Local rows are written as given. An MCP row (provider mcp or a source server) never carries State On, a definition
    /// hash, a change alarm or the server-authored definition of an existing row: it comes in OFF; a new row has a null hash and alarm (the next refresh stores
    /// the hash), an existing row keeps its own hash, alarm and definition. A row that fails validation is skipped and counted (the return value).
    /// </summary>
    public int RestoreFrom(IReadOnlyList<ToolDescriptor> snapshotTools)
    {
        var currentIds = _store.ListAll().Select(t => t.Id).ToHashSet();
        foreach (var staleId in currentIds.Except(snapshotTools.Select(t => t.Id)))
        {
            _store.Delete(staleId);
        }

        var skipped = 0;
        foreach (var tool in snapshotTools)
        {
            var existing = _store.Get(tool.Id);
            if (tool.Provider != ToolProvider.Mcp && string.IsNullOrEmpty(tool.SourceServer))
            {
                // MCP1FIX-C MED-1: a non-MCP row never lands on an MCP tool id (existing MCP row, or any id under a registered server).
                if (_mcpServers.ImportLocalToolRefusalCode(tool, existing) is not null)
                {
                    skipped++;
                    continue;
                }

                _store.Upsert(tool);
                continue;
            }

            if (_mcpServers.ImportToolRefusalCode(tool, existing) is not null) // also refuses (and audits) an undefined risk number
            {
                skipped++;
                continue;
            }

            _store.Upsert(existing is null
                ? tool with { Provider = ToolProvider.Mcp, State = PermissionToggle.Off, DefinitionSha256 = null, ApprovedDefinitionSha256 = null, ChangeAlarm = null, LastInvokedAt = null, LastError = null }
                // MCP1FIX2 LOW-3: an import never lowers the risk or drops the confirmation of an existing row (the stricter of the two wins).
                : existing with { Risk = (ToolRiskLevel)Math.Max((int)existing.Risk, (int)tool.Risk), ConfirmationRequired = existing.ConfirmationRequired || tool.ConfirmationRequired, State = PermissionToggle.Off });
        }

        return skipped;
    }

    private static string PathHint(IReadOnlyDictionary<string, object?> input) =>
        TryGetString(input, "path", out var p) ? p : "";

    private static string CommandHint(IReadOnlyDictionary<string, object?> input) =>
        TryGetString(input, "command", out var c) ? c : "";

    /// <summary>
    /// L'input di un tool-call arriva dal filo come JSON: i valori del dizionario sono
    /// JsonElement (System.Text.Json), non gia' string/IEnumerable come se venissero
    /// costruiti in memoria. Questi due helper normalizzano entrambi i casi (usati anche
    /// dai test unitari che costruiscono l'input direttamente in C#).
    /// </summary>
    private static bool TryGetString(IReadOnlyDictionary<string, object?> input, string key, out string value)
    {
        value = "";
        if (!input.TryGetValue(key, out var raw) || raw is null)
        {
            return false;
        }

        switch (raw)
        {
            case string s:
                value = s;
                return true;
            case JsonElement { ValueKind: JsonValueKind.String } je:
                value = je.GetString() ?? "";
                return true;
            default:
                return false;
        }
    }

    private static bool TryGetBool(IReadOnlyDictionary<string, object?> input, string key) =>
        input.TryGetValue(key, out var raw) && raw switch
        {
            bool b => b,
            JsonElement { ValueKind: JsonValueKind.True } => true,
            _ => false,
        };

    private static IReadOnlyList<string>? TryGetStringList(IReadOnlyDictionary<string, object?> input, string key)
    {
        if (!input.TryGetValue(key, out var raw) || raw is null)
        {
            return null;
        }

        return raw switch
        {
            JsonElement { ValueKind: JsonValueKind.Array } je => je.EnumerateArray().Select(x => x.GetString() ?? "").ToList(),
            IEnumerable<object?> list => list.Select(x => x?.ToString() ?? "").ToList(),
            _ => null,
        };
    }
}
