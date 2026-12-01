using System.Diagnostics;

namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>
/// Registro dei processi figli in esecuzione: tool locali (shell.run) e server MCP
/// stdio (revisione del Direttore su T-016, requisito 2 BLOCCANTE — "processi
/// orfani"). Un solo registro condiviso, cosi' emergency_stop e POST /stop possono
/// terminare TUTTO cio' che e' stato avviato dall'assistente, non solo il processo
/// dell'invocazione corrente. Registrazione/deregistrazione sono responsabilita' di
/// chi avvia il processo (LocalTools, McpGatewayClient): questo tipo non avvia o
/// gestisce nulla da solo, tiene solo il libro dei presenti.
/// </summary>
public sealed class RunningProcessRegistry
{
    private sealed record Entry(string Id, string Kind, Process Process, WindowsProcessJob? Job);

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    /// <summary>
    /// Registra un processo appena avviato; restituisce un id da passare a <see
    /// cref="Unregister"/> quando il chiamante lo ha gia' atteso/terminato da solo.
    /// <paramref name="job"/> e' il Job Object Windows (T-016/D) assegnato al processo
    /// da chi lo ha avviato, se presente: <see cref="KillAll"/> lo usa per garantire
    /// che l'intero albero (non solo il processo diretto) sia terminato e atteso.
    /// </summary>
    public string Register(Process process, string kind, WindowsProcessJob? job = null)
    {
        var id = Guid.NewGuid().ToString("n");
        lock (_lock)
        {
            _entries[id] = new Entry(id, kind, process, job);
        }

        return id;
    }

    /// <summary>Rimuove il processo dal registro e dispone il suo Job Object, se presente (chi lo ha avviato lo ha gia' atteso/terminato).</summary>
    public void Unregister(string id)
    {
        Entry? removed = null;
        lock (_lock)
        {
            if (_entries.Remove(id, out var entry))
            {
                removed = entry;
            }
        }

        removed?.Job?.Dispose();
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// PID dei processi attualmente tracciati. Fonte di verita' per i test che
    /// devono provare, indipendentemente dalla piattaforma, che un processo avviato
    /// dall'assistente e' DAVVERO uscito dal sistema operativo (T-016 revisione,
    /// requisito 2): niente piu' bisogno di scandire /proc (solo Linux), i test
    /// ricavano il PID reale da qui e poi interrogano il sistema operativo con
    /// <see cref="Process.GetProcessById(int)"/>, che funziona su ogni piattaforma.
    /// </summary>
    public IReadOnlyCollection<int> Pids
    {
        get
        {
            lock (_lock)
            {
                return _entries.Values.Select(e => e.Process.Id).ToArray();
            }
        }
    }

    /// <summary>
    /// Termina (albero completo, T-016 revisione requisito 2) tutti i processi
    /// tracciati e ne attende l'uscita, poi svuota il registro. Chiamato da
    /// emergency_stop (PATCH /config con autonomy_mode=emergency_stop) e da POST
    /// /stop (AssistantService.Stop). Migliore sforzo: un processo gia' uscito o non
    /// terminabile (accesso negato) non blocca la terminazione degli altri.
    /// </summary>
    public int KillAll()
    {
        List<Entry> snapshot;
        lock (_lock)
        {
            snapshot = _entries.Values.ToList();
            _entries.Clear();
        }

        var killed = 0;
        foreach (var entry in snapshot)
        {
            try
            {
                var wasRunning = entry.Job is not null || !entry.Process.HasExited;
                // Termina e ATTENDE l'intero albero (T-016/D; job Windows + istantanea).
                WindowsProcessJob.KillTreeAndWait(entry.Process, entry.Job, TimeSpan.FromSeconds(5));
                entry.Job?.Dispose();
                if (wasRunning)
                {
                    killed++;
                }
            }
            catch
            {
                // Migliore sforzo: gia' uscito nel frattempo, o accesso negato dal SO.
            }
        }

        return killed;
    }
}
