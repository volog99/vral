using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>
/// I 19 permessi della matrice D8 (RFC-008 §5), piu' `model_route`/`context_build`
/// (T-018a2, RFC-009 §3.3/§3.4 - non fanno parte di D8, ma passano dallo stesso
/// motore di regole) con stato e scope di default. Il freno e' l'origine (RFC-008
/// §4), non lo stato del permesso: qui vive solo "cosa l'assistente puo' fare in
/// assoluto".
/// </summary>
public static class PermissionCatalog
{
    /// <summary>Promozione a stable (RFC-008 §4.2): sempre critico in PolicyEngine.</summary>
    public const string SelfImproveStable = "self_improve_stable";

    /// <summary>
    /// Permessi che nessuna patch puo' mettere a "off" (DEC-040 punto 2, RFC-008 R22): restringerne lo scope resta
    /// ammesso; ogni uso resta require_approval + snapshot nel motore di regole.
    /// </summary>
    public static IReadOnlySet<string> NonDisableable { get; } = new HashSet<string>(StringComparer.Ordinal) { SelfImproveStable };

    public static IReadOnlyDictionary<string, PermissionEntry> Defaults { get; } = BuildDefaults();

    private static IReadOnlyDictionary<string, PermissionEntry> BuildDefaults()
    {
        var entries = new Dictionary<string, PermissionEntry>
        {
            ["read_files"] = On(["owner_linked_folders"]),
            ["write_files"] = On(["owner_linked_folders"]),
            ["delete_files"] = On(["owner_linked_folders"]), // solo verso cestino: cancellazione definitiva = irreversibile esterna
            ["execute_commands"] = On(["owner_linked_folders"]),
            ["network_access"] = On(["*"]), // lista di blocco configurabile
            ["browser_control"] = On([]),
            ["repo_read"] = On(["ryzhuk_repos"]),
            ["repo_write"] = On(["ryzhuk_repos"]),
            ["git_commit"] = On(["ryzhuk_repos:unprotected_branches"]), // push su GitHub = irreversibile esterna
            ["app_control"] = On(["allowed_apps"]),
            ["ryzhuk_os_control"] = On(["ryzhuk_os:*:-governor"]),
            ["memory_read"] = On(["*"]),
            ["memory_write"] = On(["*"]),
            ["memory_delete"] = On(["*:-locked"]), // snapshot obbligatorio
            ["model_manage"] = On([]),
            // T-018a2 (RFC-009 §3.3/§3.4): interrogazioni, mai mutazioni di registro -
            // nessuno scope da restringere, come le altre capacita' senza risorsa propria.
            ["model_route"] = On([]),
            ["context_build"] = On([]),
            // T-018b3a (RFC-009 §3.2, decisione del Director): memoria condivisa via
            // Assistant Adapter - ricerca in sola lettura con l'ACL dell'attore dedicato
            // (mai il proprietario) e proposta che passa SEMPRE dal Memory Curator di
            // Ryzhuk OS, mai una scrittura diretta. Nessuno scope da restringere, come
            // model_route/context_build: non sono una risorsa dell'assistente stesso.
            // T-019b (RFC-008 §7, Mission Control): ciclo di vita di una missione
            // (crea/annulla) - non fa parte dei 19 di D8, stesso trattamento di
            // model_route/context_build sopra (aggiunta successiva, stesso motore).
            ["missions"] = On(["ryzhuk_repos"]),
            ["memory_search"] = On([]),
            ["memory_propose"] = On([]),
            ["tool_manage"] = On([]),
            ["self_improve_experimental"] = On(["sandbox"]),
            [SelfImproveStable] = On([]), // sempre require_approval (§4.2), non disattivabile (NonDisableable)
            ["governor_manage"] = new PermissionEntry { State = PermissionToggle.On, Scope = [], OwnerCommandOnly = true },
        };
        return entries;

        static PermissionEntry On(IReadOnlyList<string> scope) => new() { State = PermissionToggle.On, Scope = scope };
    }

    /// <summary>Tutti i nomi di permesso validi della matrice D8 (per validazione PATCH /config).</summary>
    public static IReadOnlySet<string> Names { get; } = Defaults.Keys.ToHashSet();

    /// <summary>
    /// AUDITFIX1C (GAP-S2): permissions with no enforcement site yet - toggling them changed nothing. <see cref="PolicyEngine"/>
    /// denies them for every origin and mode (owner_command included) until a real site exists; then the name is removed from
    /// here (NotYetEnforcedPermissionSourceRuleTests fails on a stale entry and on a catalog name with neither a site nor a marker).
    /// PERMREAL1A: governor_manage is marked like the others (it has no gate caller, so there is no exemption by name), and GET
    /// /permissions, the graph and the Ryzhuk OS sync show a marked name as not enforced instead of "on" (GET /config and
    /// GET /nodes/permission:* still return the stored state: follow-up, the engine denies either way).
    /// </summary>
    public static IReadOnlySet<string> NotYetEnforced { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "delete_files",
        "browser_control",
        "self_improve_experimental",
        "governor_manage",
    };

    /// <summary>PERMREAL1A: false for a name in <see cref="NotYetEnforced"/> (its toggle changes nothing), true for every other name.</summary>
    public static bool IsEnforced(string name) => !NotYetEnforced.Contains(name);

    /// <summary>
    /// Risolve lo stato effettivo di un permesso per una data origine: governor_manage
    /// e' "on" solo per owner_command (D6, governor_owner_only) — per ogni altra origine
    /// il motore di regole lo deve vedere "off", cioe' vietato in assoluto.
    /// </summary>
    public static PermissionToggle EffectiveState(PermissionEntry entry, ActionOriginType origin)
    {
        if (entry.OwnerCommandOnly && origin != ActionOriginType.OwnerCommand)
        {
            return PermissionToggle.Off;
        }

        return entry.State;
    }
}
