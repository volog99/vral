namespace Ryzhuk.Assistant.Contracts;

/// <summary>
/// Una regola del motore di policy del Control Plane condiviso (GET /policies, T-016
/// requisito 5). RFC-008 §4.3: "le policy espongono authority.confirm_irreversible_external,
/// authority.asr_min_confidence e la modalita'". Le regole vive sono quindi solo queste
/// tre; il resto del motore (RiskClass, PermissionCatalog) e' codice, non configurazione
/// runtime, e non ha senso esporlo come "regola modificabile".
/// </summary>
public sealed record PolicyRuleDto
{
    public required string Id { get; init; }

    public required string Description { get; init; }

    public required object Value { get; init; }

    /// <summary>Vero per autonomy_mode: modificabile solo con la stessa capacita' di Control Plane di PATCH /config (RFC-008 §4.3), mai una capability della matrice D8.</summary>
    public bool ControlPlane { get; init; }
}

/// <summary>Corpo di PATCH /policies/{id}: un solo valore, tipizzato secondo la regola.</summary>
public sealed record PolicyPatchRequest
{
    public required System.Text.Json.JsonElement Value { get; init; }
}
