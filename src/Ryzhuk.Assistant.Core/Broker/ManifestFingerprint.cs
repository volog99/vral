using System.Security.Cryptography;
using System.Text.Json;

namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>
/// T-061f requisito 5 (REVIEW3 R3, IMPORTANTE): impronta SHA-256 dei file che
/// DICHIARANO dipendenze o build in una copia di lavoro — SOLO lettura di file, MAI
/// git. Sostituisce <c>CommandBroker.FindChangedManifestFileAsync</c> (rimosso), che
/// usava <c>git status</c>/<c>git diff</c> e quindi non vedeva i file ignorati da
/// <c>.gitignore</c> (R3 punto 1: un manifest generato in <c>obj/</c> durante il
/// restore NuGet, tipicamente ignorato, passava inosservato), confrontava i nomi con
/// distinzione di maiuscole (R3 punto 2) e saltava del tutto il controllo quando
/// mancava un <c>BaseSha</c> (R3 punto 3). Calcolata dalla creazione della missione
/// (baseline immutabile salvata in <see cref="Missions.MissionRecord.ManifestFingerprintJson"/>,
/// migrazione E-09) e ricalcolata da <see cref="CommandBroker"/> prima di ogni comando
/// <c>network: "install"</c> per il confronto: senza baseline registrata l'install e'
/// negato, mai saltato (R3).
/// </summary>
public static class ManifestFingerprint
{
    // T-061f contratto requisito 5, ELENCO ESATTO (mai da modificare senza aggiornare
    // il contratto): nomi letterali confrontati senza distinzione di maiuscole (R3
    // punto 2 — su un file system non sensibile alle maiuscole, o per un contributo
    // scritto con 'Package.json'/'NuGet.Config', il manifest non deve sfuggire).
    private static readonly string[] ExactNames =
    [
        "nuget.config", "global.json", "package.json", "pnpm-lock.yaml",
        "pnpm-workspace.yaml", ".npmrc", ".pnpmfile.cjs", "pyproject.toml",
        "setup.py", "setup.cfg",
    ];

    private static readonly string[] Extensions = [".csproj", ".fsproj", ".vbproj", ".props", ".targets"];

    /// <summary>
    /// T-061f/R3: <c>node_modules</c>, <c>bin</c>, <c>obj</c> contengono tipicamente
    /// migliaia di file generati/vendored che una missione non scrive mai a mano —
    /// scendere per intero renderebbe l'impronta lenta e rumorosa (falsi "cambiato" a
    /// ogni restore/build). Escluse quindi per il resto dell'elenco, MA MSBuild
    /// importa automaticamente i file <c>*.props</c>/<c>*.targets</c> che il restore
    /// NuGet genera dentro <c>obj/</c> (es. <c>obj/project.csproj.nuget.g.props</c>,
    /// <c>obj/project.assets.json</c> di riferimento) — escludere l'intera cartella
    /// nasconderebbe esattamente il vettore che il contratto vuole coprire (un
    /// comando precedente in sandbox, senza rete, potrebbe scriverci un
    /// <c>.props</c> che il restore successivo importerebbe silenziosamente). Quindi:
    /// dentro queste cartelle si cercano SOLO <c>*.props</c>/<c>*.targets</c>
    /// (ricorsivamente), nessun altro nome dell'elenco.
    /// </summary>
    private static readonly string[] GeneratedOrVendoredDirNames = ["node_modules", "bin", "obj"];

    public static bool IsManifestFileName(string fileName)
    {
        if (ExactNames.Contains(fileName, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        if (fileName.StartsWith("requirements", StringComparison.OrdinalIgnoreCase)
            && fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Extensions.Any(ext => fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsPropsOrTargets(string fileName) =>
        fileName.EndsWith(".props", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".targets", StringComparison.OrdinalIgnoreCase);

    /// <summary>Impronta: percorso relativo POSIX (dalla radice della copia di lavoro, ordinato) -&gt; SHA-256 esadecimale minuscolo del contenuto. Cerca ricorsivamente, file ignorati da git compresi (nessuna chiamata git). Un link simbolico non e' mai seguito (ne' come file ne' come cartella): mai uscire dalla copia di lavoro.</summary>
    public static IReadOnlyDictionary<string, string> Compute(string workingCopyRoot)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        ScanDirectory(workingCopyRoot, workingCopyRoot, insideGeneratedOrVendored: false, result);
        return result;
    }

    private static void ScanDirectory(string root, string currentDir, bool insideGeneratedOrVendored, SortedDictionary<string, string> result)
    {
        IEnumerable<string> entries;
        try
        {
            entries = Directory.EnumerateFileSystemEntries(currentDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // cartella non (piu') leggibile: nessun file da questa parte dell'albero, mai un'eccezione che blocca l'intera impronta.
        }

        foreach (var entry in entries)
        {
            FileAttributes attrs;
            try
            {
                attrs = File.GetAttributes(entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue; // sparito/non leggibile fra l'enumerazione e qui: salta, non blocca il resto.
            }

            if (attrs.HasFlag(FileAttributes.ReparsePoint))
            {
                continue; // mai seguire un link simbolico (potrebbe puntare fuori dalla copia di lavoro).
            }

            if (attrs.HasFlag(FileAttributes.Directory))
            {
                var dirName = Path.GetFileName(entry);
                var nowInsideGeneratedOrVendored = insideGeneratedOrVendored || GeneratedOrVendoredDirNames.Contains(dirName, StringComparer.OrdinalIgnoreCase);
                ScanDirectory(root, entry, nowInsideGeneratedOrVendored, result);
                continue;
            }

            var fileName = Path.GetFileName(entry);
            var isManifest = insideGeneratedOrVendored ? IsPropsOrTargets(fileName) : IsManifestFileName(fileName);
            if (!isManifest)
            {
                continue;
            }

            string hash;
            if (!RegularFileGuard.IsRegularFile(entry))
            {
                // T-061 REVIEW4 R1-rev4 (IMPORTANTE, PROVATO): un FIFO/socket/device con
                // nome di manifest (es. 'mkfifo package.json' dal codice di missione in
                // sandbox, clone montato r/w) bloccherebbe qui indefinitamente un
                // File.OpenRead sull'host — MAI aperto. Sentinella diversa da
                // "ILLEGGIBILE" cosi' il motivo del diniego resta distinguibile nei log.
                hash = "NON-FILE-REGOLARE";
            }
            else
            {
                try
                {
                    hash = ComputeSha256(entry);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    hash = "ILLEGGIBILE"; // mai saltare in silenzio un manifest che esiste ma non si riesce a leggere: conta comunque come "presente" e diverso da qualunque hash reale, quindi il confronto lo segnala.
                }
            }

            var relative = Path.GetRelativePath(root, entry).Replace(Path.DirectorySeparatorChar, '/');
            result[relative] = hash;
        }
    }

    private static string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>Serializza l'impronta per <see cref="Missions.MissionRecord.ManifestFingerprintJson"/> (E-09).</summary>
    public static string ToJson(IReadOnlyDictionary<string, string> fingerprint) => JsonSerializer.Serialize(fingerprint);

    /// <summary>Deserializza l'impronta salvata. Non cattura <see cref="JsonException"/>: un valore corrotto nel record della missione deve fermare il chiamante (fail-closed), mai essere trattato come "nessuna baseline" silenziosamente.</summary>
    public static IReadOnlyDictionary<string, string> FromJson(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();

    /// <summary>File aggiunti, tolti o con hash diverso fra <paramref name="baseline"/> (alla creazione della missione) e <paramref name="current"/> (appena ricalcolata) — un elenco descrittivo pronto per il motivo di un diniego, MAI solo il primo trovato (il proprietario deve vedere tutto cio' che e' cambiato in un colpo solo). Vuoto = nessuna differenza.</summary>
    public static IReadOnlyList<string> Diff(IReadOnlyDictionary<string, string> baseline, IReadOnlyDictionary<string, string> current)
    {
        var changed = new List<string>();
        foreach (var (path, hash) in current)
        {
            if (!baseline.TryGetValue(path, out var baseHash))
            {
                changed.Add($"{path} (aggiunto)");
            }
            else if (!string.Equals(baseHash, hash, StringComparison.Ordinal))
            {
                changed.Add($"{path} (modificato)");
            }
        }

        foreach (var path in baseline.Keys)
        {
            if (!current.ContainsKey(path))
            {
                changed.Add($"{path} (rimosso)");
            }
        }

        changed.Sort(StringComparer.Ordinal);
        return changed;
    }
}
