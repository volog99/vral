namespace Ryzhuk.Assistant.Contracts;

/// <summary>Un permesso della matrice D8 (RFC-008 §5): stato + scope.</summary>
public sealed record PermissionEntry
{
    public required PermissionToggle State { get; init; }

    public IReadOnlyList<string> Scope { get; init; } = [];

    /// <summary>Vero solo per governor_manage: "on" ha effetto solo per owner_command (D6, governor_owner_only).</summary>
    public bool OwnerCommandOnly { get; init; }
}

/// <summary>Configurazione corrente del servizio (GET/PATCH /config).</summary>
public sealed record ConfigDto
{
    public required AutonomyMode AutonomyMode { get; init; }

    public AuthorityConfig Authority { get; init; } = AuthorityConfig.Default;

    public required IReadOnlyDictionary<string, PermissionEntry> Permissions { get; init; }

    /// <summary>
    /// Modalita' di presenza (work|focus|silent|private), "emergency" in GET mentre l'autonomia e' emergency_stop (il
    /// valore memorizzato resta intatto). Stringa, non enum, proprio per poter riportare "emergency". Vedi <see cref="PresenceModes"/>.
    /// </summary>
    public string PresenceMode { get; init; } = PresenceModes.Label(PresenceModes.Default);
}

/// <summary>Corpo di PATCH /config: solo i campi che cambiano.</summary>
public sealed record ConfigPatch
{
    public AutonomyMode? AutonomyMode { get; init; }

    public bool? ConfirmIrreversibleExternal { get; init; }

    public double? AsrMinConfidence { get; init; }

    /// <summary>work|focus|silent|private; "emergency" e valori ignoti sono rifiutati (400) dal servizio.</summary>
    public string? PresenceMode { get; init; }

    /// <summary>Chiave = nome permesso (es. "write_files"); solo i permessi da cambiare.</summary>
    public IReadOnlyDictionary<string, PermissionEntry>? Permissions { get; init; }
}
