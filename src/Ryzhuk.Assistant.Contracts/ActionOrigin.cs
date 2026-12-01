namespace Ryzhuk.Assistant.Contracts;

/// <summary>
/// rz.data.action_origin 1.0 (D2, RFC-008). Origine di un'azione secondo la regola
/// di autorita' ADR-079: owner_command (ordine autenticato, eseguito senza conferma
/// nel perimetro), self_initiative (decisione dell'assistente, sempre require_approval),
/// untrusted_content (mai un ordine, al massimo un'informazione/proposta).
/// </summary>
public sealed record ActionOrigin
{
    public required ActionOriginType Type { get; init; }

    /// <summary>Richiesto quando Type == OwnerCommand.</summary>
    public OriginChannel? Channel { get; init; }

    /// <summary>Id dell'azione owner_command da cui una sotto-azione eredita l'origine (missioni).</summary>
    public string? InheritedFrom { get; init; }

    /// <summary>Richiesto quando Channel == Voice: confidenza ASR in [0,1].</summary>
    public double? AsrConfidence { get; init; }

    /// <summary>true se AsrConfidence era sotto la soglia configurata (authority.asr_min_confidence).</summary>
    public bool? BelowConfidenceThreshold { get; init; }

    /// <summary>Richiesto quando Type == UntrustedContent: riferimento alla fonte per l'audit.</summary>
    public string? SourceRef { get; init; }

    public static ActionOrigin OwnerCommandFrom(OriginChannel channel, string? commandId = null) => new()
    {
        Type = ActionOriginType.OwnerCommand,
        Channel = channel,
        InheritedFrom = commandId,
    };
}
