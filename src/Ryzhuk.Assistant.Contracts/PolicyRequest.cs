namespace Ryzhuk.Assistant.Contracts;

/// <summary>Impostazioni di autorita' configurabili (RFC-008 §4.2, punto aperto §14.1).</summary>
public sealed record AuthorityConfig
{
    /// <summary>Default true (proposto): azioni irreversibili verso l'esterno chiedono conferma anche su owner_command.</summary>
    public bool ConfirmIrreversibleExternal { get; init; } = true;

    /// <summary>Default 0.85: soglia ASR sotto cui un ordine vocale diventa richiesta di chiarimento.</summary>
    public double AsrMinConfidence { get; init; } = 0.85;

    public static AuthorityConfig Default { get; } = new();
}

/// <summary>
/// Corpo di POST /v1/assistant/policy/evaluate (components.schemas.PolicyRequest,
/// assistant-control.openapi.yaml, aggiornato nella revisione T-013 del 2026-09-27).
/// Solo i campi specifici dell'azione: modalita', permesso e autorita' correnti del
/// servizio vengono uniti a questi dall'Assistant Service (mai passati dal chiamante),
/// cosi' un dry-run riflette sempre lo stato reale del servizio al momento della richiesta.
/// </summary>
public sealed record PolicyRequest
{
    /// <summary>Permesso della matrice RFC-008 §5 (es. write_files) o capacita' di Control Plane (es. assistant_lifecycle, config_change).</summary>
    public required string Capability { get; init; }

    public required RiskClass RiskClass { get; init; }

    /// <summary>Cancellazione definitiva, pagamenti, messaggi a terzi, pubblicazione, modifica credenziali (RFC-008 §4.2).</summary>
    public bool IrreversibleExternal { get; init; }

    /// <summary>Azione distruttiva (RFC-008 §4.2): forza snapshot_required.</summary>
    public bool Destructive { get; init; }

    /// <summary>Vero se l'azione rientra nel perimetro dell'ordine o della missione.</summary>
    public bool InScope { get; init; }

    /// <summary>
    /// Omesso = il chiamante e' gia' autenticato come proprietario su questa API
    /// (ownerBearer, tutta l'API): si assume owner_command via assistant_owner_session.
    /// </summary>
    public ActionOrigin? Origin { get; init; }
}
