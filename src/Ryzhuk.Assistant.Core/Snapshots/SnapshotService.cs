using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Snapshots;

/// <summary>
/// Snapshot e rollback (T-016, requisito 7): configurazione, permessi, policy, modelli
/// e tool come JSON canonico + SHA-256. Il ripristino e' un'operazione di Control Plane
/// (chiamata solo tramite ControlPlaneGate, mai direttamente): il chiamante marca la
/// richiesta come distruttiva, cosi' il motore di regole impone comunque uno snapshot
/// automatico dello stato attuale prima di ripristinare (RFC-008 §4.2, D2).
/// </summary>
public enum SnapshotRestoreOutcome
{
    NotFound,
    Restored,

    /// <summary>The emergency stop's audit records are still pending: the restore was refused before touching anything.</summary>
    StopAuditPending,
}

public sealed class SnapshotService
{
    private readonly SnapshotStore _store;
    private readonly AssistantService _assistant;
    private readonly ModelRegistry _models;
    private readonly ToolRegistry _tools;
    private readonly McpServerRegistry _mcpServers;

    public SnapshotService(SnapshotStore store, AssistantService assistant, ModelRegistry models, ToolRegistry tools, McpServerRegistry mcpServers, ApprovalsService approvals)
    {
        _store = store;
        _assistant = assistant;
        _models = models;
        _tools = tools;
        _mcpServers = mcpServers;

        // Il "resource_hash" di uno snapshot e' il proprio sha256, immutabile una volta
        // scritto: un rollback non puo' mai fallire per hash cambiato, solo per scadenza
        // (T-016 requisito 7/6).
        approvals.RegisterHashProvider("snapshot", id => _store.Get(id)?.Sha256);
        approvals.RegisterHandler("snapshot.rollback", (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<RollbackPayload>(payloadJson, RyzhukJson.Options)!;
            var outcome = TryRestore(payload.Id);
            return Task.FromResult<object?>(outcome == SnapshotRestoreOutcome.StopAuditPending
                ? new { restored = false, id = payload.Id, reason = "registro di audit in ritardo: lo stop resta attivo, riprova" }
                : new { restored = outcome == SnapshotRestoreOutcome.Restored, id = payload.Id, reason = string.Empty });
        });
        approvals.RegisterHandler("snapshot.create", async (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<CreatePayload>(payloadJson, RyzhukJson.Options)!;
            return (object?)await CreateAsync(payload.Scope, automatic: false).ConfigureAwait(false);
        });
    }

    public sealed record RollbackPayload(string Id);

    public sealed record CreatePayload(string Scope);

    public Task<SnapshotDto> CreateAsync(string scope, bool automatic)
    {
        var content = new SnapshotContent
        {
            Config = _assistant.GetStoredConfig(),
            Models = _models.List(),
            Tools = _tools.List(),
            McpServers = _mcpServers.List(),
        };
        var contentJson = JsonSerializer.Serialize(content, RyzhukJson.Options);
        var sha256 = CanonicalJson.Sha256Hex(content);

        var record = new SnapshotRecord
        {
            Id = "snap-" + Guid.NewGuid().ToString("n"),
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
            Sha256 = sha256,
            Scope = scope,
            Automatic = automatic,
            ContentJson = contentJson,
        };
        _store.Insert(record);
        return Task.FromResult(record.ToDto());
    }

    public IReadOnlyList<SnapshotDto> List() => _store.ListAll().Select(r => r.ToDto()).ToList();

    public SnapshotDto? Get(string id) => _store.Get(id)?.ToDto();

    /// <summary>Ripristina configurazione, modelli, tool e server MCP dallo snapshot. True solo se ripristinato (false: snapshot assente o stop in attesa dell'audit, vedi <see cref="TryRestore"/>).</summary>
    public bool Restore(string id) => TryRestore(id) == SnapshotRestoreOutcome.Restored;

    /// <summary>
    /// Ripristina configurazione, modelli, tool e server MCP dallo snapshot. Nessuna chiave API viene mai ripristinata (non e' mai stata nello snapshot, T-016 requisito 3): un modello ricreato dopo essere stato eliminato perde la propria chiave.
    /// The configuration goes first and is the only step that can be refused (stop audit still pending, DEC-054): then nothing else is restored.
    /// </summary>
    public SnapshotRestoreOutcome TryRestore(string id)
    {
        var record = _store.Get(id);
        if (record is null)
        {
            return SnapshotRestoreOutcome.NotFound;
        }

        var content = JsonSerializer.Deserialize<SnapshotContent>(record.ContentJson, RyzhukJson.Options)!;
        if (!_assistant.RestoreConfig(content.Config))
        {
            return SnapshotRestoreOutcome.StopAuditPending;
        }

        _models.RestoreFrom(content.Models);
        // Servers first: an MCP tool row is only accepted for a registered server, and a stale server takes its tool rows with it (MCP1FIX-B).
        _mcpServers.RestoreFrom(content.McpServers);
        _tools.RestoreFrom(content.Tools);
        return SnapshotRestoreOutcome.Restored;
    }
}
