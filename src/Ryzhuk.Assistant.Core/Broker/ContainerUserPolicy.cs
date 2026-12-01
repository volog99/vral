using System.Runtime.InteropServices;

namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>
/// T-061h requisito 1 (diagnosi verificata del Director, 28/09): utente con cui il
/// contenitore Docker di una missione gira (<see cref="DockerArgsBuilder.BuildRunArgs"/>,
/// <c>--user</c>) e se l'host deve preparare (<c>chown -R</c>) la cartella della
/// missione (clone isolato e cartella di output del bundle) PRIMA di montarla —
/// MAI root nel contenitore, in nessun caso. Tre casi, decisi UNA VOLTA nel punto di
/// composizione (<c>DependencyInjection.cs</c>), mai ricalcolati per comando:
/// <list type="bullet">
/// <item>Windows: sempre <see cref="FallbackUser"/> — Docker Desktop rende i bind
/// mount scrivibili indipendentemente dal proprietario sul lato host (verificato dal
/// Director), nessun chown necessario ne' possibile in modo portabile da qui.</item>
/// <item>Linux/macOS, Assistant NON root (<c>getuid() != 0</c>): l'uid:gid REALE
/// dell'utente che esegue l'Assistant — la cartella della missione e' gia' creata da
/// quello stesso utente (host e contenitore coincidono, nessun chown necessario).</item>
/// <item>Linux/macOS, Assistant root (<c>getuid() == 0</c>, tipico di un demone di
/// sistema/CI) o <c>getuid()</c> non disponibile (piattaforma senza libc): <see
/// cref="FallbackUser"/> — l'host DEVE eseguire <c>chown -R 1000:1000</c> sulla
/// cartella della missione (clone e output) al momento della creazione, altrimenti
/// l'utente 1000:1000 nel contenitore non puo' scrivere (indice/oggetti del clone,
/// bundle di output) — causa radice diagnosticata: "il contenitore gira come
/// --user 1000:1000, ma la cartella della missione e' creata dall'host con un altro
/// proprietario".</item>
/// </list>
/// </summary>
public sealed record ContainerUserPolicy(string ContainerUser, bool RequiresHostChown)
{
    /// <summary>uid:gid fisso non privilegiato dentro il contenitore — lo stesso usato dalle immagini ufficiali <c>node</c>/<c>python</c> per il loro utente non-root quando presente, altrimenti un uid/gid semplicemente inesistente nel contenitore (nessun accesso privilegiato comunque). Usato quando l'uid REALE dell'Assistant non e' utilizzabile (root, o piattaforma senza <c>getuid()</c>) o su Windows.</summary>
    public const string FallbackUser = "1000:1000";
}

/// <summary>Calcola <see cref="ContainerUserPolicy"/> UNA VOLTA, nel punto di composizione (<c>DependencyInjection.cs</c>) — mai per comando/missione.</summary>
public static class ContainerUserResolver
{
    public static ContainerUserPolicy Resolve() => Resolve(TryGetRealUnixIds, OperatingSystem.IsWindows());

    /// <summary>Sovraccarico testabile (pubblico per convenzione del Broker: <c>InternalsVisibleTo</c> esiste solo per <c>Ryzhuk.Assistant.Tests</c> e i test del Broker non toccano le classi <c>internal</c>): decisione pura, <paramref name="getUnixIds"/> e <paramref name="isWindows"/> forniti dal chiamante (i test esercitano i tre casi senza dipendere dall'uid reale del processo di test, quasi sempre root in CI/sandbox).</summary>
    public static ContainerUserPolicy Resolve(Func<(uint Uid, uint Gid)?> getUnixIds, bool isWindows)
    {
        if (isWindows)
        {
            return new ContainerUserPolicy(ContainerUserPolicy.FallbackUser, RequiresHostChown: false);
        }

        var ids = getUnixIds();
        if (ids is null)
        {
            // libc non disponibile o chiamata fallita: MAI un crash, MAI root nel
            // contenitore — stesso ripiego prudente del caso "Assistant root".
            return new ContainerUserPolicy(ContainerUserPolicy.FallbackUser, RequiresHostChown: true);
        }

        var (uid, gid) = ids.Value;
        if (uid == 0)
        {
            return new ContainerUserPolicy(ContainerUserPolicy.FallbackUser, RequiresHostChown: true);
        }

        return new ContainerUserPolicy($"{uid}:{gid}", RequiresHostChown: false);
    }

    private static (uint Uid, uint Gid)? TryGetRealUnixIds()
    {
        try
        {
            return (LibC.getuid(), LibC.getgid());
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static class LibC
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        [DllImport("libc", EntryPoint = "getuid")]
        internal static extern uint getuid();

        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        [DllImport("libc", EntryPoint = "getgid")]
        internal static extern uint getgid();
    }
}

/// <summary>
/// T-061h requisito 1: prepara (<c>chown -R</c>) una cartella della missione (clone
/// isolato o cartella di output del bundle) creata dall'host PRIMA che il contenitore
/// (<see cref="ContainerUserPolicy.FallbackUser"/>) la monti in lettura/scrittura —
/// SOLO quando <see cref="ContainerUserPolicy.RequiresHostChown"/> e' vero (Assistant
/// root su Linux/macOS); su Windows e quando l'Assistant gira gia' con l'uid reale
/// non serve (nessuna chiamata). Mai eseguito su <c>git</c>/via <see
/// cref="CommandAllowlistProvider"/>: operazione interna dell'host sulla PROPRIA
/// cartella dati appena creata, non un comando della missione.
/// </summary>
public static class HostMissionFolderOwner
{
    private static readonly TimeSpan ChownTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Se <paramref name="policy"/> lo richiede, esegue <c>chown -R &lt;containerUser&gt; &lt;path&gt;</c> sull'host (SOLO quella cartella, mai ricorsivo su cartelle condivise) — <c>false</c> = chown fallito o non completato: il chiamante NON deve montare la cartella nel contenitore (fallirebbe comunque a scrivere), deve fallire con un motivo esplicito invece di una missione che si blocca in silenzio su "Permission denied".</summary>
    public static async Task<bool> EnsureWritableByContainerAsync(string path, ContainerUserPolicy policy, CancellationToken ct)
    {
        if (!policy.RequiresHostChown)
        {
            return true;
        }

        if (OperatingSystem.IsWindows())
        {
            // Non dovrebbe accadere (Resolve() non richiede mai chown su Windows), ma
            // niente 'chown' su Windows in ogni caso — mai un ripiego silenzioso.
            return true;
        }

        if (!Directory.Exists(path))
        {
            return false;
        }

        var result = await SafeProcessRunner.RunAsync("chown", ["-R", policy.ContainerUser, path], Path.GetTempPath(), ChownTimeout, ct).ConfigureAwait(false);
        return result.Started && result.ExitCode == 0;
    }
}
