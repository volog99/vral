namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>
/// POLICYSIM1: the one place that turns a <c>PolicyDecision.Reason</c> code (the engine's own technical sentence) into a plain-Italian
/// sentence for the owner. Keys are the engine's exact reason strings; PolicySimulateReasonTests scans the engine source and
/// a grid of decisions, so a new reason without a sentence here fails a test. An unknown code falls back to the code itself.
/// </summary>
public static class PolicyReasonText
{
    /// <summary>Reason of the "paused" denial that AssistantService.EvaluateForGate applies before the engine.</summary>
    public const string PausedDenialReason = "runtime in pausa: nessuna azione consentita salvo il Control Plane del proprietario";

    /// <summary>Engine reason of a permission with no real check point (PermissionCatalog.NotYetEnforced).</summary>
    public const string NotYetEnforcedReason = "permesso non ancora applicato: nessun punto di controllo reale";

    private const string OwnerRuleDenyPrefix = "regola del proprietario: vietato (";
    private const string OwnerRuleAskPrefix = "regola del proprietario: conferma richiesta (";
    private const string OwnerRuleCannotAskPrefix = "regola del proprietario: conferma richiesta ma qui non si puo' chiedere (";

    private static readonly IReadOnlyDictionary<string, string> Sentences = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["operazione del proprietario sul Control Plane: sempre consentita (RFC-008 §4.3)"] = "È una tua operazione sulla configurazione dell'assistente: è sempre consentita.",
        ["emergency_stop attivo: iniziativa dell'assistente sul Control Plane negata"] = "L'arresto di emergenza è attivo: l'assistente non può cambiare la propria configurazione da solo.",
        ["iniziativa dell'assistente sul Control Plane: conferma sempre richiesta"] = "L'assistente non può cambiare la propria configurazione da solo: chiederebbe sempre la tua conferma.",
        ["contenuto non fidato: nessuna operazione sul Control Plane"] = "Un contenuto non fidato non può cambiare la configurazione dell'assistente.",
        ["capability sconosciuta"] = "Questo permesso non esiste: per sicurezza è negato.",
        [NotYetEnforcedReason] = "Questo permesso non ha ancora un controllo reale: per sicurezza è sempre negato",
        ["permesso disattivato per questa capability"] = "Il permesso è spento: l'azione è negata finché non lo riattivi.",
        ["emergency_stop attivo: tutto negato salvo le operazioni del proprietario sul Control Plane"] = "L'arresto di emergenza è attivo: tutto è negato, tranne le tue operazioni di configurazione.",
        ["modalita' locked: lettura/osservazione (G0) consentita"] = "In modalità bloccata si può solo leggere: questa è una lettura, quindi è consentita.",
        ["modalita' locked: solo lettura, azione oltre G0 negata"] = "In modalità bloccata si può solo leggere: questa azione è negata.",
        ["modalita' safe_mode: lettura/diagnosi (G0) consentita"] = "In modalità sicura si può solo leggere e diagnosticare: questa è una lettura, quindi è consentita.",
        ["modalita' safe_mode: solo lettura, azione oltre G0 negata"] = "In modalità sicura si può solo leggere e diagnosticare: questa azione è negata.",
        ["modalita' sandbox: nessun effetto sullo stabile"] = "In modalità sandbox l'azione resta in prova, senza effetti sul sistema vero.",
        ["modalita' manual: lettura (G0) consentita senza conferma"] = "In modalità manuale le letture sono consentite senza chiederti nulla.",
        ["modalita' manual: conferma richiesta su ogni azione >= G1"] = "In modalità manuale ogni azione che cambia qualcosa chiede la tua conferma.",
        ["modalita' manual: iniziativa dell'assistente sempre con conferma"] = "In modalità manuale ciò che l'assistente decide da solo chiede sempre la tua conferma.",
        ["modalita' supervised: ordine del proprietario nel perimetro"] = "È un tuo ordine dentro il perimetro concesso: è consentito.",
        ["modalita' supervised: ordine fuori dal perimetro dichiarato"] = "È un tuo ordine fuori dal perimetro concesso: chiederebbe la tua conferma.",
        ["modalita' supervised (default, ADR-079): iniziativa dell'assistente sempre con conferma"] = "Ciò che l'assistente decide da solo chiede sempre la tua conferma.",
        ["modalita' mission: ordine nel perimetro della missione approvata"] = "È un tuo ordine dentro la missione approvata: è consentito.",
        ["modalita' mission: ordine fuori dal perimetro della missione"] = "È un tuo ordine fuori dalla missione approvata: chiederebbe la tua conferma.",
        ["modalita' mission: sotto-azione nel perimetro della missione approvata"] = "È un passo previsto dalla missione che hai approvato: è consentito.",
        ["modalita' mission: fuori dal perimetro della missione, conferma richiesta"] = "È fuori dalla missione che hai approvato: chiederebbe la tua conferma.",
        ["voce sotto la soglia ASR: chiarimento richiesto"] = "Non ho capito bene la tua voce: l'assistente ti chiederebbe di confermare.",
        ["azione irreversibile verso l'esterno: conferma richiesta (authority.confirm_irreversible_external)"] = "L'azione non si può annullare e tocca l'esterno: chiederebbe la tua conferma.",
        ["classe di rischio G4 o promozione a stabile: conferma sempre richiesta"] = "Il rischio è critico: chiederebbe sempre la tua conferma, anche se è un tuo ordine.",
        ["contenuto non fidato: al massimo una proposta, mai un ordine eseguito"] = "Un contenuto non fidato può solo proporre: non viene mai eseguito senza la tua conferma.",
        ["regola dei due: dati privati + input non fidato + effetto esterno, conferma sempre richiesta"] = "L'azione unisce dati privati, un input non fidato e un effetto verso l'esterno: chiederebbe sempre la tua conferma.",
        ["capability vuota"] = "Non è indicato quale permesso serve: per sicurezza è negato.",
        ["modalita' non gestita"] = "La modalità di lavoro dell'assistente non è riconosciuta: per sicurezza è negato.",
        ["contenuto non fidato: nessun permesso concesso"] = "Un contenuto non fidato non riceve permessi: è negato.",
        ["fuori dal perimetro del permesso"] = "L'azione va oltre quanto il permesso consente: è negata.",
        ["permesso acceso e modalita' compatibile"] = "Il permesso è acceso e la modalità di lavoro lo consente.",
        [PausedDenialReason] = "L'assistente è in pausa: nessuna azione è consentita finché non lo riprendi.",
    };

    /// <summary>Plain-Italian sentence for an engine reason code; unknown codes come back unchanged.</summary>
    public static string Italian(string reason)
    {
        if (Sentences.TryGetValue(reason, out var sentence))
        {
            return sentence;
        }

        if (reason.StartsWith(OwnerRuleCannotAskPrefix, StringComparison.Ordinal))
        {
            return "Una tua regola chiede conferma, ma qui non è possibile chiedertela: l'azione è negata.";
        }

        if (reason.StartsWith(OwnerRuleDenyPrefix, StringComparison.Ordinal))
        {
            return "Una tua regola vieta questa azione.";
        }

        return reason.StartsWith(OwnerRuleAskPrefix, StringComparison.Ordinal)
            ? "Una tua regola chiede di confermare questa azione ogni volta."
            : reason;
    }
}
