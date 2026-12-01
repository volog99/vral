using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Cache;

/// <summary>
/// OBS1c: how long an idempotent answer may be reused. There is no built-in value: with no (or an invalid) setting the cache is off.
/// Read from <c>RYZHUK_ASSISTANT_CACHE_TTL_MINUTES</c> (1 to 10080).
/// </summary>
public sealed record CacheOptions(TimeSpan? Ttl)
{
    public const string TtlVariable = "RYZHUK_ASSISTANT_CACHE_TTL_MINUTES";
    public const int MaxMinutes = 7 * 24 * 60;

    public static CacheOptions FromEnvironment() => From(Environment.GetEnvironmentVariable);

    public static CacheOptions From(Func<string, string?> read) =>
        new(int.TryParse(read(TtlVariable), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) && minutes is >= 1 and <= MaxMinutes
            ? TimeSpan.FromMinutes(minutes)
            : null);
}

/// <summary>A cached value and the trust label it keeps (SEC1): an untrusted result is never served as trusted.</summary>
public sealed record CacheHit(string Value, TrustLabel Label);

/// <summary>
/// OBS1c: a content-addressed cache of IDEMPOTENT calls in the shared <c>assistant.db</c>: the key is the SHA-256 of the call's kind and
/// every input that decides the answer (model, prompt, schema, temperature 0, or the normalised URL). Only callers that know their call is
/// idempotent use it; side-effect actions (idempotency-key actions, anything with an external effect) never do. The trust label is part of
/// the contract: an entry stored as untrusted is not served to a trusted request, and a later trusted write cannot lower its label.
/// Cache hits cost nothing and are visible in the trace (<c>ryzhuk.cache=hit</c>). Disabled (no TTL) every call is a miss and nothing is
/// written. Failures of the cache never fail the call: they count as a miss.
/// </summary>
public sealed class CallCache
{
    private readonly string _connectionString;
    private readonly CacheOptions _options;
    private readonly TimeProvider _time;

    public CallCache(AssistantDataPaths paths, CacheOptions options, TimeProvider time)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        _options = options;
        _time = time;
        if (Enabled)
        {
            EnsureSchema();
        }
    }

    public bool Enabled => _options.Ttl is not null;

    /// <summary>SHA-256 over the kind and every part, each length-prefixed so no part can shift into its neighbour.</summary>
    public static string KeyFor(string kind, params string[] parts)
    {
        var text = new StringBuilder();
        text.Append(kind.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(kind);
        foreach (var part in parts)
        {
            text.Append('\n').Append(part.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(part);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>The live entry for <paramref name="key"/>, or null (disabled, unknown, expired, stricter label than requested, unreadable).</summary>
    public CacheHit? TryGet(string key, TrustLabel requested)
    {
        if (!Enabled)
        {
            return null;
        }

        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT value, label FROM call_cache WHERE cache_key = $key AND expires_at > $now";
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$now", Stamp(_time.GetUtcNow()));
            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            var label = reader.GetInt32(1) == 1 ? TrustLabel.Untrusted : TrustLabel.Trusted;
            return label == TrustLabel.Untrusted && requested == TrustLabel.Trusted ? null : new CacheHit(reader.GetString(0), label);
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            return null;
        }
    }

    public void Put(string key, string value, TrustLabel label)
    {
        if (_options.Ttl is not { } ttl)
        {
            return;
        }

        try
        {
            var now = _time.GetUtcNow();
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO call_cache (cache_key, value, label, created_at, expires_at) VALUES ($key, $value, $label, $created, $expires)
                ON CONFLICT(cache_key) DO UPDATE SET value = $value, created_at = $created, expires_at = $expires,
                    label = MAX(label, $label)
                """;
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$value", value);
            command.Parameters.AddWithValue("$label", label == TrustLabel.Untrusted ? 1 : 0);
            command.Parameters.AddWithValue("$created", Stamp(now));
            command.Parameters.AddWithValue("$expires", Stamp(now + ttl));
            command.ExecuteNonQuery();
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            // A cache that cannot write is a cache that always misses.
        }
    }

    /// <summary>Drops one entry (an answer the caller found wrong must not be served again); a cache that cannot delete leaves the entry to expire.</summary>
    public void Remove(string key)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM call_cache WHERE cache_key = $key";
            command.Parameters.AddWithValue("$key", key);
            command.ExecuteNonQuery();
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            // Same as a failed write: the entry stays until its TTL ends.
        }
    }

    /// <summary>Deletes the expired entries (the retention run); returns how many.</summary>
    public int DeleteExpired()
    {
        if (!Enabled)
        {
            return 0;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM call_cache WHERE expires_at <= $now";
        command.Parameters.AddWithValue("$now", Stamp(_time.GetUtcNow()));
        return command.ExecuteNonQuery();
    }

    private static string Stamp(DateTimeOffset at) => at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS call_cache (
                cache_key TEXT PRIMARY KEY,
                value TEXT NOT NULL,
                label INTEGER NOT NULL,
                created_at TEXT NOT NULL,
                expires_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_call_cache_expires ON call_cache (expires_at);
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
