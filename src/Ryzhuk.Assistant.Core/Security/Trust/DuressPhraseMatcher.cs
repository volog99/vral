using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Profile;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>Protects the HMAC key at rest: <c>LocalSecretBox</c> in production, a fake in tests.</summary>
public interface IDuressKeyProtector
{
    byte[] Protect(byte[] key);

    byte[] Unprotect(byte[] stored);
}

/// <summary>DPAPI through <c>LocalSecretBox</c> on Windows. Elsewhere the box would hand the key back unprotected, so this refuses: no phrase can be set and none matches.</summary>
public sealed class LocalSecretBoxDuressKeyProtector : IDuressKeyProtector
{
    public byte[] Protect(byte[] key) => OperatingSystem.IsWindows() ? LocalSecretBox.Protect(key) : throw new PlatformNotSupportedException("duress key protection needs Windows");

    public byte[] Unprotect(byte[] stored) => OperatingSystem.IsWindows() ? LocalSecretBox.Unprotect(stored) : throw new PlatformNotSupportedException("duress key protection needs Windows");
}

/// <summary>
/// The duress phrase (VO-21). Only an HMAC-SHA256 of the normalized phrase is stored, with a random 32-byte key kept protected; a whole
/// message must equal the phrase after NFKC, lower case, trim and space compression. Setting the first phrase tightens; replacing or
/// clearing it loosens, so it waits (alert and the <c>Standard</c> delay) as a pending change that carries only the new HMAC.
/// </summary>
public sealed class DuressPhraseMatcher
{
    public const string ReplaceKind = "trust.duress.replace";
    public const string NoticeCode = "trust.check_unavailable";
    public const string NoticeText = "Un controllo di sicurezza non è disponibile";
    public const int MinChars = 12;
    public const int MaxChars = 200;
    private const int KeyBytes = 32;
    private const string KeySetting = "duress_key";
    private const string HmacSetting = "duress_hmac";
    private const string FingerprintKeySetting = "duress_fpkey";
    private const string NoOpPayload = "{\"noop\":true}";

    private readonly TrustStore _store;
    private readonly IDuressKeyProtector _keys;
    private readonly AuditLedger _audit;
    private readonly IPendingChangeQueue _queue;
    private readonly ITrustEngine _engine;
    private readonly ITrustAlertSink? _alerts;
    private readonly TimeProvider _time;
    private readonly object _chainGate = new();
    private readonly object _episodeGate = new();
    private bool _noticeRaised;
    private int _episode;
    private bool _missingAudited;
    private bool _chainRead;
    private bool _chainSaysSet;

    /// <param name="alerts">Where the owner is told once that a security check cannot run (key gone, phrase row blanked or deleted); null means audit only.</param>
    /// <param name="time">The clock stamped on that notice.</param>
    public DuressPhraseMatcher(TrustStore store, IDuressKeyProtector keys, AuditLedger audit, IPendingChangeQueue queue, ITrustEngine engine, ITrustAlertSink? alerts = null, TimeProvider? time = null)
    {
        _alerts = alerts;
        _time = time ?? TimeProvider.System;
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _queue.RegisterHandler(ReplaceKind, ApplyAsync);
    }

    public bool HasPhrase => StoredHmac() is not null;

    public bool Matches(string message)
    {
        if (message is null || message.Length > MaxChars * 4)
        {
            return false;
        }

        // Read before the stored row: a phrase set after this point makes the view below stale, and a stale call must not set the markers.
        var episode = Volatile.Read(ref _episode);
        var expected = StoredHmac();
        if (expected is null)
        {
            if (PhraseRowLost())
            {
                // Once per tampering episode, like the notice: every chat message must not append a record. The marker is
                // set only after the write succeeded (a failed write is retried by the next call) and re-armed by a new phrase.
                lock (_episodeGate)
                {
                    if (!_missingAudited && TryAudit("trust.duress.phrase_missing", "deny", "code=duress_phrase_missing") && _episode == episode)
                    {
                        _missingAudited = true;
                    }
                }

                NoticeOnce(episode);
            }

            return false;
        }

        var key = LoadKey();
        if (key is null)
        {
            TryAudit("trust.duress.key_unavailable", "deny", "code=duress_key_unavailable");
            NoticeOnce(episode);
            return false;
        }

        try
        {
            return CryptographicOperations.FixedTimeEquals(Mac(key, Normalize(message)), expected);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// A short tag of a server salt and the phrase for the text the owner proves, so a proof for one phrase never carries another and the text is never a fixed function of a guess. It uses its own key and its own domain
    /// (never the stored MAC or its key), so it shows nothing of the phrase to someone who does not hold the key.
    /// </summary>
    public string Fingerprint(string salt, string phrase)
    {
        var key = FingerprintKey();
        try
        {
            return Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes("duress-fp\0" + salt + Normalize(phrase))))[..16];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private byte[] FingerprintKey()
    {
        if (_store.GetSetting(FingerprintKeySetting) is { Length: > 0 } blob && _keys.Unprotect(blob) is { Length: KeyBytes } known)
        {
            return known;
        }

        var key = RandomNumberGenerator.GetBytes(KeyBytes);
        _store.SetSetting(FingerprintKeySetting, _keys.Protect(key));
        return key;
    }

    /// <param name="minimumWait">A wait the rules computed for this change; a replacement waits at least that long.</param>
    /// <returns>The queued replacement when a phrase already existed (it waits); null when this was the first phrase (set at once).</returns>
    public PendingChange? SetPhrase(string phrase, TimeSpan minimumWait = default)
    {
        var normalized = Normalize(phrase);
        var runes = normalized.EnumerateRunes().Count();
        if (runes < MinChars)
        {
            throw new TrustException("duress_phrase_too_short");
        }

        if (runes > MaxChars)
        {
            throw new TrustException("duress_phrase_too_long");
        }

        var first = StoredHmac() is null;
        var key = first ? LoadKey() ?? NewKey() : LoadKey() ?? throw new TrustException("duress_key_unavailable");
        try
        {
            var mac = Mac(key, normalized);
            if (first)
            {
                _audit.Write("trust", "trust.duress.phrase_set", "ok", detail: "code=first");
                ForgetChain();
                _store.SetSetting(HmacSetting, mac);
                RearmEpisode();
                return null;
            }

            return Replace(mac, minimumWait);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public void ClearPhrase()
    {
        if (StoredHmac() is not null)
        {
            Replace([]);
        }
    }

    private PendingChange Replace(byte[] mac, TimeSpan minimumWait = default) =>
        Queue(mac.Length == 0 ? "Clear the duress phrase" : "Replace the duress phrase", JsonSerializer.Serialize(new Dictionary<string, string> { ["hmac"] = Convert.ToHexStringLower(mac) }), minimumWait);

    /// <summary>
    /// The row a first phrase queues so that the queue, the pending count and a cancel look the same with and without a phrase (DEC-047): same kind,
    /// summary and wait as a replacement, but its payload is a no-op marker that never touches the stored phrase.
    /// </summary>
    public PendingChange QueueNoOpTwin(TimeSpan minimumWait = default) => Queue("Replace the duress phrase", NoOpPayload, minimumWait);

    private PendingChange Queue(string summary, string payload, TimeSpan minimumWait)
    {
        var now = _engine.Current();
        var wait = TimeSpan.FromTicks(Math.Max(DelayPolicy.For(ChangeKind.Loosen, now.Place, now.Level).Ticks, minimumWait.Ticks));
        return _queue.Enqueue(new PendingRequest(ReplaceKind, summary, payload), wait);
    }

    private Task ApplyAsync(PendingChange change, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(change.PayloadJson);
        if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("noop", out var noop) && noop.ValueKind == JsonValueKind.True)
        {
            // The twin of a first phrase: it applies nothing, so it can never overwrite a replacement queued after it.
            return Task.CompletedTask;
        }

        var hex = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("hmac", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (hex is null || (hex.Length != 0 && hex.Length != KeyBytes * 2))
        {
            throw new TrustException("duress_payload_invalid");
        }

        _store.SetSetting(HmacSetting, Convert.FromHexString(hex));
        if (hex.Length != 0)
        {
            // Right after the store: a failing audit write below must not leave the markers of the old episode in place.
            RearmEpisode();
        }

        _audit.Write("trust", "trust.duress.phrase_replaced", "ok", detail: $"id={change.Id};cleared={hex.Length == 0}");
        ForgetChain();
        return Task.CompletedTask;
    }

    private byte[]? StoredHmac()
    {
        try
        {
            return _store.GetSetting(HmacSetting) is { Length: KeyBytes } mac ? mac : null;
        }
        catch (TrustStoreUnavailableException)
        {
            return null;
        }
    }

    private byte[]? LoadKey()
    {
        try
        {
            return _store.GetSetting(KeySetting) is { Length: > 0 } blob && _keys.Unprotect(blob) is { Length: KeyBytes } key ? key : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private byte[] NewKey()
    {
        var key = RandomNumberGenerator.GetBytes(KeyBytes);
        _store.SetSetting(KeySetting, _keys.Protect(key));
        return key;
    }

    private static byte[] Mac(byte[] key, string normalized) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(normalized));

    /// <summary>NFKC and lower case (the shared fold, which also covers what invariant globalization leaves untouched), trimmed, runs of white space as one space.</summary>
    private static string Normalize(string? text)
    {
        var folded = TextFolding.Fold(text ?? string.Empty);
        var sb = new StringBuilder(folded.Length);
        var space = false;
        foreach (var c in folded)
        {
            if (char.IsWhiteSpace(c))
            {
                space = sb.Length > 0;
                continue;
            }

            if (space)
            {
                sb.Append(' ');
                space = false;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>
    /// The phrase row is gone or unusable while a phrase should exist: the stored key says so, or the verified audit chain does (its last
    /// phrase record is a set or a replacement, not an audited clear). A real clear writes an empty row and an audit record, so it is never lost;
    /// a blanked row or both rows deleted after a verified set is tampering, and detection is silently off.
    /// </summary>
    private bool PhraseRowLost()
    {
        try
        {
            var row = _store.GetSetting(HmacSetting);
            var blank = row is { Length: 0 };
            if (row is { Length: KeyBytes })
            {
                return false;
            }

            if (!blank && _store.GetSetting(KeySetting) is { Length: > 0 })
            {
                return true;
            }

            return ChainSaysPhraseExists();
        }
        catch (TrustStoreUnavailableException)
        {
            return false;
        }
    }

    /// <summary>
    /// Read from the verified chain and kept until this process sets or replaces the phrase, but only a verified answer is kept. A chain that
    /// does not verify (or cannot be read) gives "a phrase may exist" for this call, so the caller fails closed (audit and the notice), and the
    /// next call verifies again: one junk line must not switch detection off for the whole process.
    /// </summary>
    private bool ChainSaysPhraseExists()
    {
        lock (_chainGate)
        {
            if (_chainRead)
            {
                return _chainSaysSet;
            }

            try
            {
                var (result, records) = _audit.ReadVerified();
                if (!result.Ok)
                {
                    return true;
                }

                _chainSaysSet = PhraseExistsAccordingTo(records);
                _chainRead = true;
                return _chainSaysSet;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return true;
            }
        }
    }

    /// <summary>The last phrase record decides: a set or a replacement means a phrase exists, an audited clear means none.</summary>
    internal static bool PhraseExistsAccordingTo(IEnumerable<AuditRecord> verified)
    {
        var exists = false;
        foreach (var record in verified)
        {
            if (record.Actor != "trust")
            {
                continue;
            }

            if (record.Action == "trust.duress.phrase_set")
            {
                exists = true;
            }
            else if (record.Action == "trust.duress.phrase_replaced")
            {
                exists = !record.Detail.Contains("cleared=True", StringComparison.Ordinal);
            }
        }

        return exists;
    }

    private void ForgetChain()
    {
        lock (_chainGate)
        {
            _chainRead = false;
        }
    }

    /// <summary>A stored phrase ends a tampering episode: the next blanking is audited and noticed again.</summary>
    private void RearmEpisode()
    {
        lock (_episodeGate)
        {
            _episode++;
            _missingAudited = false;
            _noticeRaised = false;
        }
    }

    /// <summary>One visible notice per tampering episode, code only (never the phrase): a chat message must not turn into an alert flood.</summary>
    private void NoticeOnce(int episode)
    {
        if (_alerts is null)
        {
            return;
        }

        lock (_episodeGate)
        {
            if (_noticeRaised)
            {
                return;
            }

            try
            {
                // Neutral on purpose: the owner's screen may be seen by whoever coerces, and the notice must not say that a phrase exists.
                _alerts.Raise(new TrustAlert(TrustAlertKind.CheckUnavailable, NoticeCode, NoticeText, _time.GetUtcNow()));
                _noticeRaised = _episode == episode;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // The audit record is already written; a failing sink must not break the chat path.
            }
        }
    }

    /// <summary>True when the record was written; a failing audit write must not turn a chat message into an error (the answer is already "no match").</summary>
    private bool TryAudit(string action, string outcome, string detail)
    {
        try
        {
            _audit.Write("trust", action, outcome, detail: detail);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }
}
