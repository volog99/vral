namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>
/// Coda dei turni di missione da eseguire in background (T-019b3 requisito 1, E-16 punto
/// di estensione: un motore diverso — per esempio la coda di Ryzhuk OS — si collega con
/// una nuova implementazione registrata nel punto di composizione DI, E-04). Le quattro
/// operazioni del contratto: accoda (<see cref="EnqueueAsync"/>), prendi
/// (<see cref="DequeueAsync"/>), conferma (<see cref="CompleteAsync"/>), riprova
/// (<see cref="ReclaimLeasedAsync"/>).
/// </summary>
public interface IMissionQueue
{
    /// <summary>Accoda una missione perche' <see cref="MissionQueueWorker"/> la esegua fino a uno stato
    /// terminale del turno. Idempotente (E-13, requisito 6): se la missione e' gia' in coda
    /// (accodata o presa in carico da un worker) non fa nulla — accodarla due volte non la
    /// esegue due volte.</summary>
    Task EnqueueAsync(string missionId, CancellationToken ct);

    /// <summary>Prende il prossimo elemento pronto (FIFO per data di accodamento), marcandolo
    /// "in carico" cosi' un altro worker non lo riprende mentre e' gia' in esecuzione. Null se
    /// la coda e' vuota.</summary>
    Task<MissionQueueItem?> DequeueAsync(CancellationToken ct);

    /// <summary>Segna l'elemento come concluso (rimosso dalla coda) dopo che
    /// <see cref="MissionRunner.RunToCompletionAsync"/> ha raggiunto uno stato terminale del
    /// turno corrente (running/draft esclusi).</summary>
    Task CompleteAsync(string missionId, CancellationToken ct);

    /// <summary>Rimette in coda ("riprova") gli elementi rimasti "in carico" senza essere mai
    /// stati conclusi — un worker o il processo terminato fra <see cref="DequeueAsync"/> e
    /// <see cref="CompleteAsync"/>. Chiamato all'avvio dell'host (requisito 4) prima di
    /// riaccodare le missioni <c>running</c> lette da <see cref="MissionStore"/>, cosi' un
    /// elemento orfano non resta bloccato per sempre (una voce "in carico" non viene mai
    /// ripresa da <see cref="DequeueAsync"/>). Ritorna quanti elementi sono stati recuperati.</summary>
    Task<int> ReclaimLeasedAsync(CancellationToken ct);
}

/// <summary>Un elemento preso dalla coda: id della missione e numero di tentativi (incluso questo).</summary>
public sealed record MissionQueueItem(string MissionId, int Attempts);
