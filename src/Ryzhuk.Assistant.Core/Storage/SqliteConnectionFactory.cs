using Microsoft.Data.Sqlite;

namespace Ryzhuk.Assistant.Core.Storage;

/// <summary>
/// Apertura uniforme di ogni connessione SQLite del servizio (T-016 revisione,
/// requisito 4): WAL + busy_timeout 5000 ms + foreign_keys attive, come in Ryzhuk OS
/// (ryzhuk_os usa lo stesso schema di pragma sul proprio database). WAL consente a
/// piu' Store (un file assistant.db condiviso, una connessione per chiamata) di
/// scrivere in parallelo senza SQLITE_BUSY entro la finestra di busy_timeout, invece
/// di fallire subito.
/// </summary>
public static class SqliteConnectionFactory
{
    public static SqliteConnection Open(string connectionString, bool recursiveTriggers = false)
    {
        // Pooling=false (forzato qui, non lasciato alla stringa del chiamante): ogni
        // Store apre una connessione per chiamata e la Dispose subito dopo (vedi
        // sopra), quindi il pooling non porta benefici di riuso reali ma su Windows
        // tiene aperto l'handle nativo sqlite3* oltre la Dispose() gestita, cosi'
        // Directory.Delete(dataRoot) del chiamante (test o prodotto) fallisce con
        // IOException "il file e' in uso da un altro processo" anche se la connessione
        // ADO.NET risulta chiusa. Con Pooling=false, Dispose() chiude per davvero il
        // file nativo (checkpoint WAL incluso) prima di restituire il controllo.
        var effectiveConnectionString = new SqliteConnectionStringBuilder(connectionString) { Pooling = false }.ToString();
        var connection = new SqliteConnection(effectiveConnectionString);
        try
        {
            connection.Open();

            using var pragma = connection.CreateCommand();
            // recursive_triggers is opt-in (MEMARCH1T): SQLite fires the delete triggers of a REPLACE conflict only with it on. MemoryStore asks
            // for it so a REPLACE cannot delete a memory row behind its D6 triggers; every other store keeps the default (off).
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000; PRAGMA foreign_keys=ON;" + (recursiveTriggers ? " PRAGMA recursive_triggers=ON;" : "");
            pragma.ExecuteNonQuery();
        }
        catch
        {
            // A file that is not a database fails the first pragma with the native handle already open; without this Dispose the handle
            // stays locked on Windows until the finalizer runs, and the caller that repairs or deletes the file gets a sharing violation.
            connection.Dispose();
            throw;
        }

        return connection;
    }
}
