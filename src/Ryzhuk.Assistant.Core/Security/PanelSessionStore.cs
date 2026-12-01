using System.Security.Cryptography;
using System.Text;

namespace Ryzhuk.Assistant.Core.Security;

/// <summary>
/// USE1b: in-memory one-time login codes and browser sessions of the owner panel, so the owner opens the panel without typing
/// the token. The owner bearer token stays the root credential: only a request authenticated with it can issue a code, a code
/// is exchanged once for a session and a session is the value of the <c>ryzhuk_panel</c> cookie. Nothing is persisted (a host
/// restart drops every session) and the secrets are never stored: only their SHA-256 is kept, compared in constant time, so
/// neither a memory dump of this store nor the comparison time reveals a valid code or session id.
/// SECFIX-USE1: a session is bound to the owner token it was created under (SHA-256 fingerprint, constant-time compared, never
/// logged): when the token rotates every session and pending code dies on the next use, once, with one audit report; a session
/// also ends after <see cref="SessionIdleTimeout"/> without use (sliding, never past <see cref="SessionLifetime"/>), and
/// <see cref="RevokeAll"/> ends all of them (emergency stop).
/// Bounded: at most <see cref="MaxCodes"/> pending codes and <see cref="MaxSessions"/> sessions, the oldest is evicted first.
/// </summary>
public sealed class PanelSessionStore : IDisposable
{
    public const string CookieName = "ryzhuk_panel";
    public const int MaxCodes = 16;
    public const int MaxSessions = 32;

    /// <summary>A login code must be redeemed within this time (a code is useless after it, even unused).</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromSeconds(60);

    /// <summary>A browser session ends this long after the login, whatever its use (also the cookie Max-Age).</summary>
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(12);

    /// <summary>A session not used for this long ends (each valid request refreshes it, but never past <see cref="SessionLifetime"/>).</summary>
    public static readonly TimeSpan SessionIdleTimeout = TimeSpan.FromMinutes(30);

    private const int SecretBytes = 32;
    private const int ExpectedSecretLength = 43; // 32 bytes in base64url without padding
    /// <summary>How often the background sweep ends sessions that expired, went idle or lost their owner token (open streams end within this time).</summary>
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RejectionAuditWindow = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _clock;
    private readonly Lock _lock = new();
    private readonly List<Entry> _codes = [];
    private readonly List<Entry> _sessions = [];
    private readonly Dictionary<string, RejectionSlot> _rejectionSlots = [];
    private readonly Func<byte[]>? _ownerTokenFingerprint;
    private readonly Action<string, int>? _onRevokedAll;
    private ITimer? _sweepTimer;
    private bool _disposed;

    /// <param name="clock">Time source (tests).</param>
    /// <param name="ownerTokenFingerprint">
    /// SHA-256 of the current owner token (<see cref="OwnerTokenStore.Fingerprint"/>); null binds nothing (unit tests). A read that
    /// throws fails closed: the session is refused, not revoked.
    /// </param>
    /// <param name="onRevokedAll">Called outside the lock with (reason, number of sessions) when sessions were revoked in bulk; never throws into the caller.</param>
    public PanelSessionStore(TimeProvider? clock = null, Func<byte[]>? ownerTokenFingerprint = null, Action<string, int>? onRevokedAll = null)
    {
        _clock = clock ?? TimeProvider.System;
        _ownerTokenFingerprint = ownerTokenFingerprint;
        _onRevokedAll = onRevokedAll;
    }

    /// <summary>
    /// Ends every session and pending login code. Returns how many sessions were ended and, only when there was at least one,
    /// reports (<paramref name="reason"/>, count) to the sink given at construction. A later login still works.
    /// </summary>
    public int RevokeAll(string reason)
    {
        int count;
        lock (_lock)
        {
            count = _sessions.Count;
            ClearAll();
        }

        Report(reason, count);
        return count;
    }

    /// <summary>
    /// Ends sessions that expired, went idle or were made under another owner token, and cancels their stream tokens. Called by an
    /// internal timer while sessions exist (so an open stream ends without waiting for another request, also after a rotation done by
    /// another process); public for tests.
    /// </summary>
    public void Sweep()
    {
        var revoked = 0;
        lock (_lock)
        {
            var now = _clock.GetUtcNow();
            PruneSessions(_sessions, now);
            Prune(_codes, now);
            if (_sessions.Count == 0 && _codes.Count == 0)
            {
                StopSweeper();
                return;
            }

            if (TryCurrentFingerprint(out var fingerprint))
            {
                revoked = SyncWithOwnerToken(fingerprint, now);
            }
        }

        ReportRotation(revoked);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            StopSweeper();
        }
    }

    // Caller holds the lock.
    private void EnsureSweeper()
    {
        if (_sweepTimer is null && !_disposed)
        {
            _sweepTimer = _clock.CreateTimer(_ => RunSweep(), null, SweepInterval, SweepInterval);
        }
    }

    // Caller holds the lock.
    private void StopSweeper()
    {
        _sweepTimer?.Dispose();
        _sweepTimer = null;
    }

    private void RunSweep()
    {
        try
        {
            Sweep();
        }
        catch (Exception)
        {
            // A timer callback must never crash the host; the next tick retries and every request re-checks the session anyway.
        }
    }

    // Caller holds the lock. Cancels the stream token of every session before dropping it (callbacks run on the thread pool).
    private void ClearAll()
    {
        foreach (var entry in _sessions)
        {
            Cancel(entry);
        }

        _sessions.Clear();
        _codes.Clear();
    }

    private static void Cancel(Entry entry)
    {
        if (entry.Ended is { } ended)
        {
            _ = ended.CancelAsync();
        }
    }

    /// <summary>A fresh 256-bit single-use code, valid for <see cref="CodeLifetime"/>.</summary>
    public string IssueLoginCode()
    {
        var code = NewSecret();
        int revoked;
        lock (_lock)
        {
            var now = _clock.GetUtcNow();
            // Not guarded: the caller just authenticated against the same token, so a failing read is a 500, never a code without a binding.
            var fingerprint = CurrentFingerprint();
            revoked = SyncWithOwnerToken(fingerprint, now);
            Add(_codes, new Entry(Hash(code), now + CodeLifetime, now, fingerprint, null), MaxCodes, now);
            EnsureSweeper();
        }

        ReportRotation(revoked);
        return code;
    }

    /// <summary>
    /// Atomically consumes <paramref name="code"/> (it can never be redeemed twice, also under concurrency) and returns the id of
    /// a new session, or null when the code is unknown, expired, already used or malformed.
    /// </summary>
    public string? TryRedeemCode(string? code)
    {
        if (!LooksLikeSecret(code))
        {
            return null;
        }

        var hash = Hash(code!);
        string? session = null;
        var revoked = 0;
        lock (_lock)
        {
            var now = _clock.GetUtcNow();
            if (TryCurrentFingerprint(out var fingerprint))
            {
                revoked = SyncWithOwnerToken(fingerprint, now);
                Prune(_codes, now);
                var index = IndexOf(_codes, hash);
                if (index >= 0)
                {
                    _codes.RemoveAt(index);
                    session = NewSecret();
                    PruneSessions(_sessions, now);
                    Add(_sessions, new Entry(Hash(session), now + SessionLifetime, now, fingerprint, new CancellationTokenSource()), MaxSessions, now);
                    EnsureSweeper();
                }
            }
        }

        ReportRotation(revoked);
        return session;
    }

    /// <summary>True when the session is live; each true answer refreshes the idle window (never the 12 h cap).</summary>
    public bool IsSessionValid(string? sessionId) => TryAuthorize(sessionId, out _);

    /// <summary>
    /// Like <see cref="IsSessionValid"/> but does NOT refresh the idle window: for hints on routes that are not owner API calls
    /// (the dashboard page), so a page load from another local port cannot keep a session alive.
    /// </summary>
    public bool PeekSessionValid(string? sessionId) => Validate(sessionId, refresh: false, out _);

    /// <summary>
    /// <see cref="IsSessionValid"/> plus a token that is cancelled when this session ends for any reason (logout, bulk revoke, owner
    /// token rotation, idle timeout, 12 h cap). The middleware links it to the request, so a cookie-authorized long-lived stream ends
    /// with its session. Cancelled tokens are only ever signalled, never disposed, so a late read is safe.
    /// </summary>
    public bool TryAuthorize(string? sessionId, out CancellationToken sessionEnded) => Validate(sessionId, refresh: true, out sessionEnded);

    private bool Validate(string? sessionId, bool refresh, out CancellationToken sessionEnded)
    {
        sessionEnded = CancellationToken.None;
        if (!LooksLikeSecret(sessionId))
        {
            return false;
        }

        var hash = Hash(sessionId!);
        var revoked = 0;
        bool valid;
        lock (_lock)
        {
            var now = _clock.GetUtcNow();
            if (!TryCurrentFingerprint(out var fingerprint))
            {
                return false;
            }

            revoked = SyncWithOwnerToken(fingerprint, now);
            PruneSessions(_sessions, now);
            var index = IndexOf(_sessions, hash);
            valid = index >= 0;
            if (valid)
            {
                sessionEnded = _sessions[index].Ended!.Token;
                if (refresh)
                {
                    // Sliding idle window; the absolute expiry in the entry is never moved, so a refresh cannot outlive the 12 h cap.
                    _sessions[index] = _sessions[index] with { LastUsed = now };
                }
            }
        }

        ReportRotation(revoked);
        return valid;
    }

    /// <summary>Ends the session; false when it was unknown, expired or already revoked.</summary>
    public bool Revoke(string? sessionId)
    {
        if (!LooksLikeSecret(sessionId))
        {
            return false;
        }

        var hash = Hash(sessionId!);
        lock (_lock)
        {
            PruneSessions(_sessions, _clock.GetUtcNow());
            var index = IndexOf(_sessions, hash);
            if (index < 0)
            {
                return false;
            }

            Cancel(_sessions[index]);
            _sessions.RemoveAt(index);
            return true;
        }
    }

    /// <summary>
    /// True at most once per 10 seconds for each <paramref name="reason"/>: the callers audit a rejection only when this allows
    /// it, so a local flood of bad cookies or codes cannot grow the audit log without bound. Each reason has its own slot, so a
    /// flood of one reason never hides another. <paramref name="suppressed"/> is how many rejections of that reason were skipped
    /// since the last allowed one (to be written with the next audit line).
    /// </summary>
    public bool ShouldAuditRejection(string reason, out int suppressed)
    {
        lock (_lock)
        {
            var now = _clock.GetUtcNow();
            if (_rejectionSlots.TryGetValue(reason, out var slot) && now - slot.LastAudit < RejectionAuditWindow)
            {
                _rejectionSlots[reason] = slot with { Suppressed = slot.Suppressed + 1 };
                suppressed = 0;
                return false;
            }

            suppressed = slot.Suppressed;
            _rejectionSlots[reason] = new RejectionSlot(now, 0);
            return true;
        }
    }

    /// <summary>8 hex characters of the SHA-256 of a secret: enough to correlate audit lines, useless to an attacker.</summary>
    public static string ShortId(string secret) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)))[..8];

    private static string NewSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(SecretBytes))
        .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private static bool LooksLikeSecret(string? value)
    {
        if (value is null || value.Length != ExpectedSecretLength)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static byte[] Hash(string secret) => SHA256.HashData(Encoding.ASCII.GetBytes(secret));

    private byte[] CurrentFingerprint() => _ownerTokenFingerprint?.Invoke() ?? [];

    // False (fail closed) when the owner token cannot be read.
    private bool TryCurrentFingerprint(out byte[] fingerprint)
    {
        try
        {
            fingerprint = CurrentFingerprint();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or FormatException)
        {
            fingerprint = [];
            return false;
        }
    }

    // Caller holds the lock. If any session or pending code was made under another owner token, everything goes (the token rotated).
    // Returns the number of live sessions ended (0 when nothing changed), so the caller reports once, outside the lock.
    private int SyncWithOwnerToken(byte[] current, DateTimeOffset now)
    {
        if (_ownerTokenFingerprint is null)
        {
            return 0;
        }

        PruneSessions(_sessions, now);
        Prune(_codes, now);
        var stale = false;
        foreach (var entry in _sessions)
        {
            stale |= !CryptographicOperations.FixedTimeEquals(entry.Fingerprint, current);
        }

        foreach (var entry in _codes)
        {
            stale |= !CryptographicOperations.FixedTimeEquals(entry.Fingerprint, current);
        }

        if (!stale)
        {
            return 0;
        }

        var ended = _sessions.Count;
        ClearAll();
        return ended;
    }

    private void ReportRotation(int ended) => Report("token_rotated", ended);

    private void Report(string reason, int count)
    {
        if (count <= 0 || _onRevokedAll is null)
        {
            return;
        }

        try
        {
            _onRevokedAll(reason, count);
        }
        catch (Exception)
        {
            // The revocation has already taken effect; a failing audit sink must never turn into an error on the caller
            // (the emergency stop path in particular).
        }
    }

    // Compares against every entry (no early exit) so the time does not depend on which entry matched.
    private static int IndexOf(List<Entry> entries, byte[] hash)
    {
        var found = -1;
        for (var i = 0; i < entries.Count; i++)
        {
            if (CryptographicOperations.FixedTimeEquals(entries[i].Hash, hash))
            {
                found = i;
            }
        }

        return found;
    }

    // Codes never refresh LastUsed, and the idle rule applies to sessions only (codes have their own 60 s lifetime).
    private static void Prune(List<Entry> entries, DateTimeOffset now) =>
        entries.RemoveAll(e =>
        {
            var dead = e.ExpiresAt <= now;
            if (dead)
            {
                Cancel(e);
            }

            return dead;
        });

    private static void PruneSessions(List<Entry> entries, DateTimeOffset now) =>
        entries.RemoveAll(e =>
        {
            var dead = e.ExpiresAt <= now || e.LastUsed + SessionIdleTimeout <= now;
            if (dead)
            {
                Cancel(e);
            }

            return dead;
        });

    private static void Add(List<Entry> entries, Entry entry, int cap, DateTimeOffset now)
    {
        Prune(entries, now);
        entries.Add(entry);
        if (entries.Count > cap)
        {
            for (var i = 0; i < entries.Count - cap; i++)
            {
                Cancel(entries[i]);
            }

            entries.RemoveRange(0, entries.Count - cap);
        }
    }

    private readonly record struct Entry(byte[] Hash, DateTimeOffset ExpiresAt, DateTimeOffset LastUsed, byte[] Fingerprint, CancellationTokenSource? Ended);

    private readonly record struct RejectionSlot(DateTimeOffset LastAudit, int Suppressed);
}
