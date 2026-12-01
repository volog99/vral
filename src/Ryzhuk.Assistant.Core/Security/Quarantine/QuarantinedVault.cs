using System.Security.Cryptography;

namespace Ryzhuk.Assistant.Core.Security.Quarantine;

/// <summary>
/// In-memory holder of untrusted free text behind opaque handles (<c>q_</c> + 16 hex chars). Entries expire after
/// the TTL; when full the vault refuses new entries (fail closed) and never evicts a live one.
/// </summary>
public sealed class QuarantinedVault(TimeProvider time, int maxEntries = 256, TimeSpan? ttl = null)
{
    private const int HandleHexLength = 16;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly TimeSpan _ttl = ttl ?? TimeSpan.FromMinutes(15);

    private readonly record struct Entry(string Text, string Source, DateTimeOffset ExpiresAt);

    /// <summary>True when <paramref name="value"/> is exactly a handle (<c>q_</c> + 16 lowercase hex chars).</summary>
    public static bool IsHandle(string? value)
    {
        if (value is null || value.Length != 2 + HandleHexLength || value[0] != 'q' || value[1] != '_')
        {
            return false;
        }

        for (var i = 2; i < value.Length; i++)
        {
            var c = value[i];
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Stores <paramref name="text"/> and returns its handle; throws <see cref="InvalidOperationException"/> when the vault is full of live entries.</summary>
    public string Put(string field, string text, string source)
    {
        ArgumentException.ThrowIfNullOrEmpty(field);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(source);
        lock (_gate)
        {
            var now = time.GetUtcNow();
            EvictExpired(now);
            if (_entries.Count >= maxEntries)
            {
                throw new InvalidOperationException("quarantine vault is full");
            }

            string handle;
            do
            {
                handle = "q_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(HandleHexLength / 2));
            }
            while (_entries.ContainsKey(handle));

            _entries[handle] = new Entry(text, source, now + _ttl);
            return handle;
        }
    }

    /// <summary>True when the handle is live. Reveals nothing.</summary>
    public bool Contains(string handle)
    {
        lock (_gate)
        {
            return handle is not null && _entries.TryGetValue(handle, out var entry) && entry.ExpiresAt > time.GetUtcNow();
        }
    }

    /// <summary>Returns the untrusted text behind a live handle. Only the tool layer (<see cref="ToolArgumentResolver"/>) and tests may call it.</summary>
    internal bool TryReveal(string handle, out string text, out string source)
    {
        lock (_gate)
        {
            if (handle is not null && _entries.TryGetValue(handle, out var entry) && entry.ExpiresAt > time.GetUtcNow())
            {
                text = entry.Text;
                source = entry.Source;
                return true;
            }
        }

        text = string.Empty;
        source = string.Empty;
        return false;
    }

    /// <summary>Texts of the live entries, for <see cref="PlannerLeakGuard"/> only.</summary>
    internal IReadOnlyCollection<string> LiveTexts()
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            return _entries.Values.Where(e => e.ExpiresAt > now).Select(e => e.Text).ToArray();
        }
    }

    private void EvictExpired(DateTimeOffset now)
    {
        foreach (var key in _entries.Where(e => e.Value.ExpiresAt <= now).Select(e => e.Key).ToArray())
        {
            _entries.Remove(key);
        }
    }
}
