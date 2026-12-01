namespace Ryzhuk.Assistant.Api.Trust;

/// <summary>
/// At most one audit entry per key and minute for the route filter (TRUST11B2): a busy owner route must not fill the ledger with the same line.
/// The key set is bounded: past <see cref="MaxKeys"/> the oldest entry is dropped, so a flood of distinct keys never grows memory.
/// </summary>
public sealed class TrustAuditThrottle
{
    public const int MaxKeys = 1024;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _last = new(StringComparer.Ordinal);

    /// <summary>True when the caller should write the entry for <paramref name="key"/> now (and records that it did).</summary>
    public bool ShouldWrite(string key, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_last.TryGetValue(key, out var previous) && now >= previous && now - previous < Window)
            {
                return false;
            }

            if (!_last.ContainsKey(key) && _last.Count >= MaxKeys)
            {
                foreach (var expired in _last.Where(e => now - e.Value >= Window).Select(e => e.Key).ToArray())
                {
                    _last.Remove(expired);
                }

                if (_last.Count >= MaxKeys)
                {
                    _last.Remove(_last.MinBy(e => e.Value).Key);
                }
            }

            _last[key] = now;
            return true;
        }
    }
}
