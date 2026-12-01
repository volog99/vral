using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Fabric;

public enum PeerNonceOutcome
{
    /// <summary>First use of the nonce: recorded.</summary>
    Recorded,

    /// <summary>The nonce of this sender was already recorded.</summary>
    Replayed,

    /// <summary>A cap on live rows is reached; the nonce was not recorded. Fail closed: unexpired rows are never evicted.</summary>
    CacheFull,

    /// <summary>The store could not be read or written. Fail closed.</summary>
    Unavailable,
}

/// <summary>Anti-replay memory of the peer envelope verifier (TASK-019b).</summary>
public interface IPeerNonceStore
{
    /// <summary>
    /// Atomically records <paramref name="nonce"/> of <paramref name="senderFingerprint"/> unless it was seen. Never throws for store failures.
    /// <paramref name="now"/> is the verifier's own reading of the clock, so freshness and purging cannot disagree about the time.
    /// </summary>
    Task<PeerNonceOutcome> TryRecordAsync(string senderFingerprint, string nonce, DateTimeOffset expiresAt, DateTimeOffset now, CancellationToken cancellationToken = default);
}

/// <summary>
/// Persistent nonce memory in <c>assistant.db</c> table <c>peer_nonces</c> (primary key sender fingerprint + nonce), so a restart
/// does not reopen the replay window. Bounded: rows are purged on every write once they are older than expiry + clock skew + the
/// maximum envelope lifetime (a margin, so a row is never dropped while any envelope with that nonce could still be fresh), and unexpired rows are capped per sender and globally; at the cap new nonces are refused rather than
/// older ones evicted (an attacker flooding valid envelopes must not be able to push out a nonce and replay it).
/// </summary>
public sealed class SqlitePeerNonceStore : IPeerNonceStore
{
    public const int DefaultMaxRowsPerSender = 10_000;
    public const int DefaultMaxRows = 100_000;

    private readonly string _connectionString;
    private readonly int _maxPerSender;
    private readonly int _maxRows;
    private volatile bool _schemaReady;

    public SqlitePeerNonceStore(AssistantDataPaths paths)
        : this(paths, DefaultMaxRowsPerSender, DefaultMaxRows)
    {
    }

    internal SqlitePeerNonceStore(AssistantDataPaths paths, int maxRowsPerSender, int maxRows)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        _maxPerSender = maxRowsPerSender;
        _maxRows = maxRows;
    }

    public async Task<PeerNonceOutcome> TryRecordAsync(string senderFingerprint, string nonce, DateTimeOffset expiresAt, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = SqliteConnectionFactory.Open(_connectionString);
            if (!_schemaReady)
            {
                await using var schema = connection.CreateCommand();
                schema.CommandText = """
                    CREATE TABLE IF NOT EXISTS peer_nonces (
                        sender_fingerprint TEXT NOT NULL,
                        nonce TEXT NOT NULL,
                        expires_at INTEGER NOT NULL,
                        PRIMARY KEY (sender_fingerprint, nonce)
                    ) WITHOUT ROWID;
                    CREATE INDEX IF NOT EXISTS ix_peer_nonces_expires_at ON peer_nonces (expires_at);
                    """;
                await schema.ExecuteNonQueryAsync(cancellationToken);
                _schemaReady = true;
            }

            await using (var purge = connection.CreateCommand())
            {
                // A row is needed while any envelope carrying this nonce could still be fresh (until expires_at + clock skew); the extra
                // maximum lifetime keeps a safety margin against the verifier and the store reading slightly different times.
                purge.CommandText = "DELETE FROM peer_nonces WHERE expires_at < $cutoff;";
                purge.Parameters.AddWithValue("$cutoff", (now - Contracts.PeerEnvelope12Contract.ClockSkew - Contracts.PeerEnvelope12Contract.MaxLifetime).ToUnixTimeMilliseconds());
                await purge.ExecuteNonQueryAsync(cancellationToken);
            }

            int inserted;
            await using (var insert = connection.CreateCommand())
            {
                // One statement: the caps are evaluated and the row inserted under the same write lock, so concurrent
                // callers (or processes) cannot both pass the check and cannot both insert the same nonce.
                insert.CommandText = """
                    INSERT INTO peer_nonces (sender_fingerprint, nonce, expires_at)
                    SELECT $sender, $nonce, $expires
                    WHERE (SELECT COUNT(*) FROM peer_nonces WHERE sender_fingerprint = $sender) < $maxPerSender
                      AND (SELECT COUNT(*) FROM peer_nonces) < $maxRows
                    ON CONFLICT (sender_fingerprint, nonce) DO NOTHING;
                    """;
                insert.Parameters.AddWithValue("$sender", senderFingerprint);
                insert.Parameters.AddWithValue("$nonce", nonce);
                insert.Parameters.AddWithValue("$expires", expiresAt.ToUnixTimeMilliseconds());
                insert.Parameters.AddWithValue("$maxPerSender", _maxPerSender);
                insert.Parameters.AddWithValue("$maxRows", _maxRows);
                inserted = await insert.ExecuteNonQueryAsync(cancellationToken);
            }

            if (inserted > 0)
            {
                return PeerNonceOutcome.Recorded;
            }

            // Nothing inserted: either the nonce is already there (replay) or a cap blocked it.
            await using var exists = connection.CreateCommand();
            exists.CommandText = "SELECT 1 FROM peer_nonces WHERE sender_fingerprint = $sender AND nonce = $nonce;";
            exists.Parameters.AddWithValue("$sender", senderFingerprint);
            exists.Parameters.AddWithValue("$nonce", nonce);
            return await exists.ExecuteScalarAsync(cancellationToken) is null ? PeerNonceOutcome.CacheFull : PeerNonceOutcome.Replayed;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return PeerNonceOutcome.Unavailable;
        }
    }
}
