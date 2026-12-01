using System.Globalization;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Health;

// HEALTH2: the owner checks of the data the assistant keeps (audit chain, SQLite files, approvals waiting too long).
public sealed partial class HealthDoctor
{
    /// <summary>An approval or mission waiting for the owner longer than this is reported.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);

    private const string AuditChainId = "audit_chain";
    private const int MaxListedIds = 5;
    private const int ShortIdLength = 8;

    private Outcome CheckAuditChain()
    {
        if (_options.AuditVerifyProbe is not { } probe)
        {
            return new Outcome(HealthStatus.Unknown, "La verifica del registro delle azioni non è disponibile qui: parte dal servizio in esecuzione.");
        }

        var result = probe();
        if (result.Ok && _options.AuditAnchorLaggingProbe is { } laggingProbe && laggingProbe())
        {
            // HEALTH2B: the chain is intact but its external bookmark is behind the log, so a cut back to the bookmark would not be seen.
            return new Outcome(HealthStatus.Warn,
                "Il segnalibro esterno del registro non si aggiorna. Il registro è integro, ma una cancellazione recente delle ultime righe non verrebbe notata.",
                "Riavvia l'assistente; se l'avviso resta, controlla lo spazio su disco nella cartella dati o chiedi aiuto");
        }

        if (result.Ok)
        {
            return new Outcome(HealthStatus.Ok, string.Create(CultureInfo.InvariantCulture, $"Il registro delle azioni è integro ({result.Lines} righe)."));
        }

        var where = result.BrokenAtLine is { } line ? string.Create(CultureInfo.InvariantCulture, $" (riga {line})") : "";
        return new Outcome(HealthStatus.Fail,
            $"Il registro delle azioni non è integro{where}: {result.Why}.",
            "Non cancellare file nella cartella dati; apri la sezione Recupero o chiedi aiuto: il registro non è più affidabile");
    }

    private Outcome CheckSqliteIntegrity(CancellationToken cancellationToken)
    {
        var paths = _options.SqliteDatabasePaths ?? HealthDataProbes.AssistantDatabasePaths(_options.DataRoot);
        var checkedCount = 0;
        var corrupt = new List<string>();
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(path)) continue;

            checkedCount++;
            if (HealthDataProbes.QuickCheck(path, _options.CheckTimeout) != SqliteIntegrity.Ok)
            {
                // The file name only: a full path would leak the user's directory layout.
                corrupt.Add(Path.GetFileName(path));
            }
        }

        if (corrupt.Count > 0)
        {
            return new Outcome(HealthStatus.Fail,
                $"Un archivio dei dati risulta danneggiato: {string.Join(", ", corrupt)}.",
                "Ripristina dall'ultimo backup (sezione Recupero)");
        }

        return new Outcome(HealthStatus.Ok, checkedCount == 0
            ? "Nessun archivio dei dati da controllare finora."
            : string.Create(CultureInfo.InvariantCulture, $"Gli archivi dei dati sono integri ({checkedCount} controllati)."));
    }

    private Outcome CheckApprovalsWaiting()
    {
        var items = _options.WaitingApprovalsProbe is { } probe
            ? probe()
            : HealthDataProbes.ReadWaitingItems(_options.DatabasePath);
        var now = _options.Clock.GetUtcNow();
        // An approval past its expiry can no longer be decided (the panel hides it, approve answers "scaduta"): not the owner's to clear.
        var stale = items.Where(i => now - i.Since > StaleAfter && !(i.ExpiresAt is { } expiresAt && expiresAt <= now)).OrderBy(i => i.Since).ToList();
        if (stale.Count == 0)
        {
            return new Outcome(HealthStatus.Ok, "Nessuna approvazione aspetta da più di un giorno.");
        }

        // Short ids only, never what the approval would do.
        var ids = string.Join(", ", stale.Take(MaxListedIds).Select(i => ShortId(i.Id)));
        var more = stale.Count > MaxListedIds ? ", ..." : "";
        var noun = stale.Count == 1 ? "approvazione aspetta" : "approvazioni aspettano";
        return new Outcome(HealthStatus.Warn,
            string.Create(CultureInfo.InvariantCulture, $"{stale.Count} {noun} da più di un giorno ({ids}{more})."),
            "Aprile nel pannello e decidi: approva o rifiuta");
    }

    private static string ShortId(string id) => id.Length <= ShortIdLength ? id : id[..ShortIdLength];
}
