namespace Ryzhuk.Assistant.Core.Runtime;

public sealed record BoundedReadResult(string Text, bool Truncated);

/// <summary>
/// Lettura di un <see cref="TextReader"/> (stdout/stderr di un processo) con un
/// tetto sul numero di caratteri TENUTI IN MEMORIA (T-061 IMPORTANTE I2): non un
/// troncamento a posteriori su un buffer gia' cresciuto senza limite (che lascerebbe
/// comunque crescere la memoria e il tempo di redazione a valle senza tetto), ma uno
/// scarto via via che i dati piu' vecchi eccedono <c>maxChars</c> — cosi' resta solo
/// la CODA dell'output (le righe piu' recenti sono in genere le piu' utili per
/// capire come un comando e' finito). Letto a blocchi (mai un carattere alla volta).
/// </summary>
internal static class BoundedTailReader
{
    private const int ChunkSize = 16 * 1024;

    public static async Task<BoundedReadResult> ReadAllAsync(TextReader reader, int maxChars, CancellationToken ct)
    {
        if (maxChars <= 0)
        {
            maxChars = 1;
        }

        var chunks = new List<string>();
        long total = 0;
        var truncated = false;

        // T-061 MINOR M8: un timeout/annullamento CANCELLA questo ReadAsync (il
        // chiamante lega ct al proprio timeout) - prima, l'eccezione risaliva al
        // chiamante e QUALUNQUE output gia' letto andava perso (SafeProcessRunner
        // restituiva stringhe vuote su timeout, anche se il comando aveva gia' scritto
        // righe utili a capire cosa stava facendo). Qui la cancellazione e' catturata
        // e l'output raccolto FINO A QUEL MOMENTO e' comunque restituito (Truncated=true
        // segnala che la lettura non e' arrivata alla fine naturale del flusso).
        var buffer = new char[ChunkSize];
        try
        {
            int read;
            while ((read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
            {
                chunks.Add(new string(buffer, 0, read));
                total += read;
                if (total > maxChars)
                {
                    truncated = true;
                }

                // Scarta i blocchi piu' vecchi non appena non servono piu' per ricostruire
                // gli ultimi maxChars caratteri: la memoria del processo NON cresce oltre
                // ~2*maxChars, indipendentemente da quanto e' grande l'output totale.
                while (chunks.Count > 1 && total - chunks[0].Length >= maxChars)
                {
                    total -= chunks[0].Length;
                    chunks.RemoveAt(0);
                }
            }
        }
        catch (OperationCanceledException)
        {
            truncated = true;
        }
        catch (IOException)
        {
            // Il processo e' stato terminato (KillAndWaitAsync) mentre la lettura era in
            // corso: lo stream si chiude sotto i piedi - stesso trattamento del timeout,
            // si restituisce cio' che si era gia' raccolto.
            truncated = true;
        }

        var combined = chunks.Count == 1 ? chunks[0] : string.Concat(chunks);
        if (combined.Length > maxChars)
        {
            combined = combined[^maxChars..];
            truncated = true;
        }

        return new BoundedReadResult(combined, truncated);
    }
}
