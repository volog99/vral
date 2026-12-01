namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>
/// Bounded limiter for the <c>trust.zone.*</c> ledger entries of <see cref="ZoneAuthorizer"/> (TRUST11B2FIX2): an identical decision
/// (same kind, zone, operation, place, text hash, mode and scope) is written at most once a minute and a <c>Read</c> at most
/// <see cref="ReadsPerWindow"/> times a minute per kind and zone, so a poll loop or a bearer cannot flood the ledger. Other kinds and non-Read
/// operations are never dropped by the cap. Skipped entries are counted; the next entry written for the same kind and zone says how many.
/// The state changes only after the write succeeded: a failing ledger never turns a repeat into a silent pass.
/// </summary>
internal sealed class ZoneAuditThrottle(TimeProvider time)
{
    internal const int ReadsPerWindow = 30;
    private const int MaxKeys = 512;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _lastByIdentity = [];
    private readonly Dictionary<(string Kind, string Zone), (DateTimeOffset Start, int Count)> _reads = [];
    private readonly Dictionary<(string Kind, string Zone), int> _suppressed = [];

    /// <summary>Calls <paramref name="write"/> with the detail suffix (empty or <c>;suppressed=N</c>) when the entry is admitted; a skipped entry is only counted.</summary>
    public void Write(string kind, string zone, ZoneOperation op, string identity, Action<string> write)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            var bucket = (kind, zone);
            var key = kind + "|" + zone + "|" + identity;
            var recentRead = _reads.TryGetValue(bucket, out var window) && now - window.Start < Window;
            if ((_lastByIdentity.TryGetValue(key, out var last) && now - last < Window)
                || (op == ZoneOperation.Read && recentRead && window.Count >= ReadsPerWindow))
            {
                var counted = _suppressed.GetValueOrDefault(bucket);
                _suppressed[bucket] = counted < int.MaxValue ? counted + 1 : counted;
                return;
            }

            var skipped = _suppressed.GetValueOrDefault(bucket);
            write(skipped > 0 ? $";suppressed={skipped}" : string.Empty);

            Remember(key, now);
            if (op == ZoneOperation.Read)
            {
                _reads[bucket] = recentRead ? (window.Start, window.Count + 1) : (now, 1);
            }

            _suppressed.Remove(bucket);
        }
    }

    private void Remember(string key, DateTimeOffset now)
    {
        if (_lastByIdentity.Count >= MaxKeys)
        {
            foreach (var expired in _lastByIdentity.Where(e => now - e.Value >= Window).Select(e => e.Key).ToArray())
            {
                _lastByIdentity.Remove(expired);
            }

            // Still full: forget the oldest, so a repeat may be written again (the safe side), never lost.
            while (_lastByIdentity.Count >= MaxKeys)
            {
                _lastByIdentity.Remove(_lastByIdentity.MinBy(e => e.Value).Key);
            }
        }

        _lastByIdentity[key] = now;
    }
}
