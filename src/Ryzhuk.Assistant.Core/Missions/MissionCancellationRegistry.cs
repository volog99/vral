using System.Collections.Concurrent;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>
/// Richieste di stop (pausa/annullamento) per una missione che gira in background nel
/// worker della coda (T-019b3 requisito 3). <c>pause</c>/<c>cancel</c> non hanno piu' un
/// turno sincrono da interrompere (RunToCompletionAsync gira nel <see cref="MissionQueueWorker"/>,
/// fuori dalla richiesta HTTP): qui si registra solo l'INTENZIONE — "fermati al primo
/// punto sicuro con questo stato" — e <see cref="MissionRunner"/> la consulta fra un passo
/// e l'altro (mai a meta' di un comando: nessun <see cref="CancellationToken"/> di stop
/// passato a <c>LocalTools.RunAsync</c>/git/shell, quello resta riservato al timeout e allo
/// spegnimento del processo). Un thread-safe dizionario basta: non serve annullare
/// un'operazione in corso, solo farla controllare da sola al prossimo passo.
/// </summary>
public sealed class MissionCancellationRegistry
{
    private readonly ConcurrentDictionary<string, (MissionStatus Target, string Reason)> _pending = new();

    /// <summary>Registra (o sostituisce) la richiesta di stop per una missione; un annullamento gia' pendente non viene mai sostituito da una pausa.</summary>
    public void RequestStop(string missionId, MissionStatus target, string reason) =>
        _pending.AddOrUpdate(missionId, (target, reason), (_, existing) => existing.Target == MissionStatus.Cancelled && target != MissionStatus.Cancelled ? existing : (target, reason));

    /// <summary>Registra la richiesta solo se la missione non ne ha gia' una pendente (la richiesta del proprietario non si sovrascrive). False se ne esiste una.</summary>
    public bool TryRequestStop(string missionId, MissionStatus target, string reason) => _pending.TryAdd(missionId, (target, reason));

    /// <summary>Legge, senza consumarla, la richiesta di stop pendente.</summary>
    public bool TryPeek(string missionId, out MissionStatus target, out string reason)
    {
        if (_pending.TryGetValue(missionId, out var value))
        {
            target = value.Target;
            reason = value.Reason;
            return true;
        }

        target = default;
        reason = "";
        return false;
    }

    /// <summary>Ritira la richiesta pendente solo se e' esattamente quella data (stesso stato e motivo). True se ritirata.</summary>
    public bool TryWithdraw(string missionId, MissionStatus target, string reason) =>
        _pending.TryGetValue(missionId, out var value) && value == (target, reason) && _pending.TryRemove(new KeyValuePair<string, (MissionStatus, string)>(missionId, value));

    /// <summary>Consuma (rimuove) la richiesta di stop pendente per questa missione, se presente.</summary>
    public bool TryConsume(string missionId, out MissionStatus target, out string reason)
    {
        if (_pending.TryRemove(missionId, out var value))
        {
            target = value.Target;
            reason = value.Reason;
            return true;
        }

        target = default;
        reason = "";
        return false;
    }
}
