using System.Diagnostics;

namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>
/// Whitelist delle variabili d'ambiente ereditate dai processi lanciati per conto di
/// una missione (T-061 revisione IMPORTANTE I3): il filtro precedente in
/// <c>SafeProcessRunner</c>/<c>LocalTools</c> era una BLACKLIST per nome (marcatori
/// TOKEN/SECRET/KEY/PASSWORD/CREDENTIAL) che lasciava passare tutto il resto
/// dell'ambiente del processo Assistant — inclusi <c>DATABASE_URL</c>,
/// <c>SSH_AUTH_SOCK</c>, <c>HOME</c>/<c>USERPROFILE</c> (git legge
/// <c>~/.gitconfig</c>/<c>~/.git-credentials</c> da li', un processo di missione
/// poteva leggerli) e <c>GIT_CONFIG_KEY_n</c>/<c>GIT_CONFIG_VALUE_n</c> (in
/// combinazione con un <c>core.fsmonitor</c>/<c>credential.helper</c> iniettato
/// altrove, esecuzione arbitraria — vedi <c>RevAttackTests.A2</c>). Qui si inverte il
/// criterio: whitelist esplicita e motivata, nessun'altra variabile passa MAI, per
/// nessun motivo.
/// </summary>
internal static class ProcessEnvironmentAllowlist
{
    /// <summary>Necessarie al sistema operativo per trovare/eseguire programmi, risolvere temporanei e la localizzazione — indipendenti da qualunque toolchain di missione.</summary>
    private static readonly string[] SystemNames =
    [
        "PATH", "PATHEXT", "SystemRoot", "SystemDrive", "windir", "ComSpec", "TEMP", "TMP", "LANG", "LC_ALL",
    ];

    /// <summary>
    /// dotnet: <c>DOTNET_ROOT</c> (individua il runtime installato senza affidarsi a una
    /// ricerca in PATH che puo' fallire in ambienti containerizzati/non standard);
    /// <c>DOTNET_CLI_TELEMETRY_OPTOUT</c>/<c>DOTNET_NOLOGO</c>/<c>DOTNET_SKIP_FIRST_TIME_EXPERIENCE</c>
    /// (output deterministico: niente telemetria o banner extra che finirebbero
    /// nell'evidenza del Broker); <c>DOTNET_MULTILEVEL_LOOKUP</c> (compatibilita' con la
    /// risoluzione runtime legacy usata da alcuni SDK ospitati).
    /// </summary>
    private static readonly string[] DotnetNames =
    [
        "DOTNET_ROOT", "DOTNET_CLI_TELEMETRY_OPTOUT", "DOTNET_NOLOGO", "DOTNET_SKIP_FIRST_TIME_EXPERIENCE", "DOTNET_MULTILEVEL_LOOKUP",
    ];

    /// <summary>node/npm/npx/pnpm/yarn: <c>NODE_PATH</c> (risoluzione moduli quando il progetto lo richiede). La cache/i token utente (<c>npm_config_cache</c>, <c>.npmrc</c>) NON sono nella whitelist: si leggono da <c>HOME</c>, che qui e' reindirizzata a una cartella temporanea della missione (vedi <see cref="Apply"/>), mai la home reale.</summary>
    private static readonly string[] NodeNames = ["NODE_PATH"];

    /// <summary>python/pytest: <c>PYTHONIOENCODING</c>/<c>PYTHONUNBUFFERED</c> (output deterministico e leggibile per l'evidenza), <c>PYTHONDONTWRITEBYTECODE</c> (nessun <c>.pyc</c> residuo scritto nel worktree della missione).</summary>
    private static readonly string[] PythonNames = ["PYTHONIOENCODING", "PYTHONUNBUFFERED", "PYTHONDONTWRITEBYTECODE"];

    public static readonly IReadOnlySet<string> AllowedNames = new HashSet<string>(
        SystemNames.Concat(DotnetNames).Concat(NodeNames).Concat(PythonNames),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Applica la whitelist a un <see cref="ProcessStartInfo"/> gia' popolato con
    /// l'ambiente del processo Assistant corrente (accedere a <c>psi.Environment</c> lo
    /// popola cosi', .NET, quando <c>UseShellExecute=false</c>): rimuove tutto cio' che
    /// non e' in <see cref="AllowedNames"/>, poi — se <paramref name="missionHomeDirectory"/>
    /// e' presente — reindirizza <c>HOME</c>/<c>USERPROFILE</c> li' (mai la home reale:
    /// impedisce a dotnet/npm/pip di leggere config o credenziali dell'utente). Qualunque
    /// <c>GIT_CONFIG_*</c> ereditata dall'ambiente e' rimossa SEMPRE, anche se il nome
    /// fosse aggiunto per errore alla whitelist in futuro: il chiamante (Broker/Worktree
    /// Manager) genera la propria configurazione git via <c>-c</c>/<c>--git-dir</c>/
    /// <c>--work-tree</c>, mai da variabili d'ambiente ereditate (T-061 B1/B2).
    /// </summary>
    public static void Apply(ProcessStartInfo psi, string? missionHomeDirectory)
    {
        var toRemove = psi.Environment.Keys
            .Where(name => !AllowedNames.Contains(name) || name.StartsWith("GIT_CONFIG_", StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var name in toRemove)
        {
            psi.Environment.Remove(name);
        }

        if (!string.IsNullOrEmpty(missionHomeDirectory))
        {
            psi.Environment["HOME"] = missionHomeDirectory;
            psi.Environment["USERPROFILE"] = missionHomeDirectory;
        }
    }
}
