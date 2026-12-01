using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.RyzhukOs;

/// <summary>Esito di <see cref="LocalModelProfileCache.GetAsync"/>: dalla fonte viva (<see cref="Stale"/> false) o dalla copia su disco.</summary>
public sealed record LocalModelProfilesView
{
    public required IReadOnlyList<RyzhukOsLocalModelProfile> Profiles { get; init; }

    public required bool Stale { get; init; }

    /// <summary>Quando la copia e' stata scritta l'ultima volta (mai quando non e' mai esistita: Ryzhuk OS mai contattato con successo).</summary>
    public string? LastSyncedAt { get; init; }

    /// <summary>Perche' si e' dovuti ricadere sulla copia (null quando Stale e' false).</summary>
    public string? UnavailableReason { get; init; }
}

/// <summary>
/// Copia locale di SOLA LETTURA dei profili dei modelli locali di Ryzhuk OS (T-041b
/// requisito 2; RFC-011 §3.2 "una sola fonte, due pannelli"; RFC-008 D7 "modalita'
/// ridotta quando Ryzhuk OS e' spento"). Ryzhuk OS (tramite l'Adapter, T-040/T-041b
/// requisito 1) resta l'UNICA fonte scrivibile: questa classe legge, tiene una copia su
/// disco per quando Ryzhuk OS non risponde, e non la scrive MAI da una PUT - solo da una
/// GET riuscita contro la fonte viva (<see cref="GetAsync"/>). Scrittura atomica (file
/// temporaneo nella stessa cartella + <see cref="File.Move(string, string, bool)"/>): mai
/// una copia letta a meta' da un altro thread/processo durante l'aggiornamento.
/// </summary>
public sealed class LocalModelProfileCache
{
    private readonly RyzhukOsAdapterClient _adapter;
    private readonly string _path;
    private readonly Lock _fileLock = new();

    public LocalModelProfileCache(RyzhukOsAdapterClient adapter, AssistantDataPaths paths)
    {
        _adapter = adapter;
        _path = paths.LocalModelProfilesCachePath;
    }

    /// <summary>
    /// L'elenco profili: dalla fonte viva quando Ryzhuk OS risponde (e in quel caso
    /// aggiorna la copia su disco), altrimenti dalla copia con <c>Stale=true</c> - MAI
    /// un'eccezione (D7, stesso stile di <see cref="RyzhukOsAdapterClient"/>): un Ryzhuk
    /// OS spento e' un degrado atteso, non un errore di programma.
    /// </summary>
    public async Task<LocalModelProfilesView> GetAsync(CancellationToken ct)
    {
        var result = await _adapter.GetLocalModelProfilesAsync(ct).ConfigureAwait(false);
        if (result.IsOk)
        {
            var syncedAt = DateTimeOffset.UtcNow.ToString("O");
            WriteCache(result.Value!.Profiles, syncedAt);
            return new LocalModelProfilesView { Profiles = result.Value.Profiles, Stale = false, LastSyncedAt = syncedAt };
        }

        var cached = ReadCache();
        var reason = UnavailableReasonFor(result);
        return new LocalModelProfilesView
        {
            Profiles = cached?.Profiles ?? [],
            Stale = true,
            LastSyncedAt = cached?.SyncedAt,
            UnavailableReason = reason,
        };
    }

    /// <summary>Un profilo per id dalla stessa vista di <see cref="GetAsync"/> (una sola chiamata/copia, mai un secondo percorso di staleness).</summary>
    public async Task<(RyzhukOsLocalModelProfile? Profile, bool Stale, string? LastSyncedAt, string? UnavailableReason)> GetOneAsync(string id, CancellationToken ct)
    {
        var view = await GetAsync(ct).ConfigureAwait(false);
        var profile = view.Profiles.FirstOrDefault(p => p.Id == id);
        return (profile, view.Stale, view.LastSyncedAt, view.UnavailableReason);
    }

    private void WriteCache(IReadOnlyList<RyzhukOsLocalModelProfile> profiles, string syncedAt)
    {
        var payload = new CacheFile { SyncedAt = syncedAt, Profiles = profiles };
        var json = JsonSerializer.Serialize(payload, RyzhukJson.Options);
        lock (_fileLock)
        {
            var tmp = _path + ".tmp-" + Guid.NewGuid().ToString("n");
            File.WriteAllText(tmp, json);
            File.Move(tmp, _path, overwrite: true); // scrittura atomica: mai un file a meta'
        }
    }

    private CacheFile? ReadCache()
    {
        lock (_fileLock)
        {
            if (!File.Exists(_path))
            {
                return null;
            }

            try
            {
                var json = File.ReadAllText(_path);
                return JsonSerializer.Deserialize<CacheFile>(json, RyzhukJson.Options);
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                return null;
            }
        }
    }

    private static string UnavailableReasonFor<T>(RyzhukOsAdapterResult<T> result) => result.Outcome switch
    {
        RyzhukOsAdapterOutcome.Unreachable => "Ryzhuk OS e' irraggiungibile",
        RyzhukOsAdapterOutcome.Blocked => "Ryzhuk OS ha bloccato le scritture (emergenza attiva)",
        RyzhukOsAdapterOutcome.Denied => "token peer mancante o errato verso Ryzhuk OS",
        _ => "l'Adapter di Ryzhuk OS ha rifiutato la richiesta: " + (result.Error ?? "errore sconosciuto"),
    };

    private sealed record CacheFile
    {
        public required string SyncedAt { get; init; }

        public required IReadOnlyList<RyzhukOsLocalModelProfile> Profiles { get; init; }
    }
}
