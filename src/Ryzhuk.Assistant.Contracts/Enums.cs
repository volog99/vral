using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>Origine di un'azione (rz.data.action_origin, D2, RFC-008 §4).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ActionOriginType
{
    [JsonStringEnumMemberName("owner_command")]
    OwnerCommand,

    [JsonStringEnumMemberName("self_initiative")]
    SelfInitiative,

    [JsonStringEnumMemberName("untrusted_content")]
    UntrustedContent,
}

/// <summary>Canale autenticato di un owner_command (rz.data.action_origin).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OriginChannel
{
    [JsonStringEnumMemberName("ryzhuk_os_panel_token")]
    RyzhukOsPanelToken,

    [JsonStringEnumMemberName("assistant_owner_session")]
    AssistantOwnerSession,

    [JsonStringEnumMemberName("local_cli")]
    LocalCli,

    [JsonStringEnumMemberName("voice")]
    Voice,

    /// <summary>Chat relayed by the owner's Telegram bot (owner chat only, authenticated by the owner bearer).</summary>
    [JsonStringEnumMemberName("telegram")]
    Telegram,
}

/// <summary>Modalita' operativa dell'assistente (D6, RFC-008 §4.1).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AutonomyMode
{
    [JsonStringEnumMemberName("locked")]
    Locked,

    [JsonStringEnumMemberName("manual")]
    Manual,

    [JsonStringEnumMemberName("supervised")]
    Supervised,

    [JsonStringEnumMemberName("mission")]
    Mission,

    [JsonStringEnumMemberName("sandbox")]
    Sandbox,

    [JsonStringEnumMemberName("safe_mode")]
    SafeMode,

    [JsonStringEnumMemberName("emergency_stop")]
    EmergencyStop,
}

/// <summary>
/// Modalita' di presenza (RFC-020 "Modalita' di presenza"), ortogonale alla <see cref="AutonomyMode"/>. Solo i valori
/// memorizzati: "emergency" non e' una presenza, e' <see cref="AutonomyMode.EmergencyStop"/> (vedi <see cref="PresenceModes"/>).
/// NOT YET ENFORCED: oggi il valore e' solo configurazione ed evento; il blocco di voce, percezione e modelli cloud
/// e' demandato a task successivi.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PresenceMode
{
    /// <summary>Predefinita.</summary>
    [JsonStringEnumMemberName("work")]
    Work,

    /// <summary>Solo avvisi urgenti.</summary>
    [JsonStringEnumMemberName("focus")]
    Focus,

    /// <summary>Nessuna uscita vocale.</summary>
    [JsonStringEnumMemberName("silent")]
    Silent,

    /// <summary>Nessuna percezione, nessuna scrittura di memoria di sessione, nessun modello cloud.</summary>
    [JsonStringEnumMemberName("private")]
    Private,
}

/// <summary>Etichette di filo (snake_case) della presenza e parsing rigoroso (confronto ordinale, nessun fallback).</summary>
public static class PresenceModes
{
    /// <summary>Etichetta riportata da GET /config mentre l'autonomia e' emergency_stop; mai memorizzata ne' accettata in PATCH.</summary>
    public const string Emergency = "emergency";

    /// <summary>Valore predefinito (RFC-020) e valore delle configurazioni vecchie senza il campo.</summary>
    public const PresenceMode Default = PresenceMode.Work;

    /// <summary>Valore piu' conservativo non-stop: usato (fail closed) quando il valore persistito non e' valido.</summary>
    public const PresenceMode FailClosed = PresenceMode.Private;

    public static string Label(PresenceMode mode) => RyzhukJson.EnumLabel(mode);

    public static bool TryParse(string? label, out PresenceMode mode)
    {
        foreach (var candidate in Enum.GetValues<PresenceMode>())
        {
            if (string.Equals(Label(candidate), label, StringComparison.Ordinal))
            {
                mode = candidate;
                return true;
            }
        }

        mode = default;
        return false;
    }
}

/// <summary>AutonomyClass di Ryzhuk OS (ryzhuk_os/contracts/improvement.py), riusata senza ridefinirla.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RiskClass
{
    [JsonStringEnumMemberName("g0")]
    G0Observation,

    [JsonStringEnumMemberName("g1")]
    G1SafeOptimization,

    [JsonStringEnumMemberName("g2")]
    G2ReversibleExperiment,

    [JsonStringEnumMemberName("g3")]
    G3ControlledChange,

    [JsonStringEnumMemberName("g4")]
    G4CriticalAction,
}

/// <summary>Esito del motore di regole (rz.data.control_plane_decision).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PolicyOutcome
{
    [JsonStringEnumMemberName("allow")]
    Allow,

    [JsonStringEnumMemberName("deny")]
    Deny,

    [JsonStringEnumMemberName("require_approval")]
    RequireApproval,

    [JsonStringEnumMemberName("sandbox_only")]
    SandboxOnly,
}

/// <summary>Stato generale del servizio (AssistantStatus.state).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AssistantState
{
    [JsonStringEnumMemberName("online")]
    Online,

    [JsonStringEnumMemberName("offline")]
    Offline,

    [JsonStringEnumMemberName("starting")]
    Starting,

    /// <summary>
    /// Stato del runtime, indipendente dalla modalita' (RFC-008 §4.3): nessuna azione
    /// viene eseguita salvo le operazioni del proprietario sul Control Plane. Si esce
    /// con POST /resume. Introdotto nella correzione del 2026-09-27 (revisione T-013):
    /// prima la "pausa" degradava la modalita' a safe_mode, creando un blocco permanente.
    /// </summary>
    [JsonStringEnumMemberName("paused")]
    Paused,

    [JsonStringEnumMemberName("error")]
    Error,
}

/// <summary>Stato di un permesso della matrice D8: cosa l'assistente puo' fare in assoluto.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PermissionToggle
{
    [JsonStringEnumMemberName("off")]
    Off,

    [JsonStringEnumMemberName("on")]
    On,
}
