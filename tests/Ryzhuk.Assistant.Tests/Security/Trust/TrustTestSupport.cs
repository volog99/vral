using System.Reflection;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>Manual clock for the trust engine tests: the instant is read and written under a lock (stream timers read it from other threads).</summary>
internal sealed class MutableClock : TimeProvider
{
    private readonly object _gate = new();
    private DateTimeOffset _now;

    public MutableClock(DateTimeOffset? start = null) => _now = start ?? new DateTimeOffset(2026, 11, 22, 8, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _now;
        }
    }

    public void Advance(TimeSpan by)
    {
        lock (_gate)
        {
            _now += by;
        }
    }

    public void Set(DateTimeOffset instant)
    {
        lock (_gate)
        {
            _now = instant;
        }
    }
}

/// <summary>Deterministic <see cref="IFactorVerifier"/>: returns the configured outcome and records the calls.</summary>
internal sealed class FakeFactorVerifier(FactorId factor, FactorOutcome outcome = FactorOutcome.Verified) : IFactorVerifier
{
    private int _calls;

    public FactorId Factor { get; } = factor;

    public FactorOutcome Outcome { get; set; } = outcome;

    public bool Duress { get; set; }

    public string? DeviceId { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    public int Calls => Volatile.Read(ref _calls);

    public ValueTask<FactorVerification> VerifyAsync(ProofChallenge challenge, FactorProof proof, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        return ValueTask.FromResult(new FactorVerification(Factor, Outcome, Duress, DeviceId, LockedUntil));
    }
}

/// <summary>Settable request context (session key, place, ephemeral flag).</summary>
internal sealed class FakeTrustRequestContext : ITrustRequestContext
{
    public string SessionKey { get; set; } = "session-test";

    public Place Place { get; set; } = Place.Casa;

    public bool IsEphemeral { get; set; }

    public string? RequestId { get; set; }
}

internal sealed class FakeTrustSettings : ITrustSettingsSource
{
    public TrustDurations Durations { get; set; } = TrustDurations.Default;

    public FactorSet EnabledFactors { get; set; } = FactorSet.Of(FactorId.A, FactorId.B, FactorId.C);
}

internal sealed class RecordingAlertSink : ITrustAlertSink
{
    private readonly List<TrustAlert> _alerts = [];

    public IReadOnlyList<TrustAlert> Alerts
    {
        get
        {
            lock (_alerts)
            {
                return [.. _alerts];
            }
        }
    }

    public void Raise(TrustAlert alert)
    {
        lock (_alerts)
        {
            _alerts.Add(alert);
        }
    }
}

/// <summary>A verifier that waits for the test to release it, to prove what the engine does while a verification is in flight.</summary>
internal sealed class GatedFactorVerifier(FactorId factor) : IFactorVerifier
{
    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _calls;

    public FactorId Factor { get; } = factor;

    public int Calls => Volatile.Read(ref _calls);

    public Task Entered => _entered.Task;

    public void Release() => _release.TrySetResult();

    public async ValueTask<FactorVerification> VerifyAsync(ProofChallenge challenge, FactorProof proof, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        _entered.TrySetResult();
        await _release.Task.WaitAsync(ct);
        return new FactorVerification(Factor, FactorOutcome.Verified);
    }
}

internal sealed class RecordingSilentSender : ISilentAlarmSender
{
    private readonly List<SilentAlarm> _alarms = [];

    public IReadOnlyList<SilentAlarm> Alarms
    {
        get
        {
            lock (_alarms)
            {
                return [.. _alarms];
            }
        }
    }

    public ValueTask SendAsync(SilentAlarm alarm, CancellationToken ct)
    {
        lock (_alarms)
        {
            _alarms.Add(alarm);
        }

        return ValueTask.CompletedTask;
    }
}

/// <summary>A full engine on a temp root with fake verifiers A, B, C and the production default durations.</summary>
internal sealed class TrustEngineRig : IDisposable
{
    public const string Text = "Pay 42.90 EUR to ACME";

    public TrustEngineRig(Func<TrustEngineRig, IEnumerable<IFactorVerifier>>? verifiers = null)
    {
        Root = TrustTestPaths.NewRoot();
        Paths = new AssistantDataPaths(Root);
        Store = new TrustStore(Paths, Clock);
        Audit = new AuditLedger(Paths);
        Engine = new TrustEngine(new FactorRegistry(verifiers?.Invoke(this) ?? [A, B, C]), Store, Settings, Context, Alerts, Audit, Clock, Silent);
        Alarms = new TrustAlarms(Store, Engine);
    }

    public string Root { get; }

    public MutableClock Clock { get; } = new();

    public AssistantDataPaths Paths { get; }

    public TrustStore Store { get; }

    public AuditLedger Audit { get; }

    public FakeFactorVerifier A { get; } = new(FactorId.A);

    public FakeFactorVerifier B { get; } = new(FactorId.B);

    public FakeFactorVerifier C { get; } = new(FactorId.C);

    public FakeTrustRequestContext Context { get; } = new();

    public FakeTrustSettings Settings { get; } = new();

    public RecordingAlertSink Alerts { get; } = new();

    public RecordingSilentSender Silent { get; } = new();

    public TrustEngine Engine { get; }

    public TrustAlarms Alarms { get; }

    /// <summary>A new engine and alarms over the same database and audit file, as after a restart (sessions are gone).</summary>
    public (TrustEngine Engine, TrustAlarms Alarms) Restart()
    {
        var engine = new TrustEngine(new FactorRegistry([A, B, C]), Store, Settings, Context, Alerts, Audit, Clock, Silent);
        return (engine, new TrustAlarms(Store, engine));
    }

    /// <summary>Proves C with a wrong payload on a fresh challenge, <paramref name="count"/> times.</summary>
    public async Task FailAsync(int count)
    {
        C.Outcome = FactorOutcome.Rejected;
        for (var i = 0; i < count; i++)
        {
            await ProveAsync(FactorId.C, Issue());
        }
    }

    public void Dispose() => TestDirectories.DeleteRecursive(Root);

    public ProofChallenge Issue(string text = Text) => Engine.IssueChallenge(text);

    public async Task<ProofResult> ProveAsync(FactorId factor, ProofChallenge challenge) =>
        await Engine.SubmitProofAsync(new FactorProof(factor, challenge.ChallengeId, new byte[] { 1 }), CancellationToken.None);

    /// <summary>Issues a challenge and proves <paramref name="factors"/> on it; returns the last result.</summary>
    public async Task<ProofResult> ProveAllAsync(params FactorId[] factors)
    {
        var challenge = Issue();
        ProofResult? last = null;
        foreach (var factor in factors)
        {
            last = await ProveAsync(factor, challenge);
        }

        return last ?? throw new ArgumentException("no factor", nameof(factors));
    }

    // Seam without production code: the private session table is reached by reflection to simulate a ClearChallenges() that did not happen.
    private static TrustSessionTable TableOf(TrustEngine engine) =>
        (TrustSessionTable)typeof(TrustEngine).GetField("_table", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(engine)!;

    public static ChallengeEntry ChallengeEntryOf(TrustEngine engine, ProofChallenge challenge)
    {
        var table = TableOf(engine);
        lock (table.Gate)
        {
            return table.FindChallenge(challenge.ChallengeId) ?? throw new InvalidOperationException("challenge not in the table");
        }
    }

    public static void PutBack(TrustEngine engine, ChallengeEntry entry)
    {
        var table = TableOf(engine);
        lock (table.Gate)
        {
            table.AddChallenge(entry, entry.Challenge.IssuedAt);
        }
    }

    public IReadOnlyList<AuditRecord> TrustAudit() => [.. Audit.ReadRecent(500).Where(r => r.Action.StartsWith("trust.", StringComparison.Ordinal))];
}

internal static class TrustTestPaths
{
    /// <summary>A new, empty temp root; delete it with <see cref="TestDirectories.DeleteRecursive(string)"/>.</summary>
    public static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "ryzhuk-trust-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}

/// <summary>A rule-set signer with no real key: the signature is a hash of a secret, the key id and the digest. <see cref="FailVerifyFromSignCount"/> makes every digest signed from that many signatures on fail verification.</summary>
internal sealed class FakeRuleSetSigner(SignerAssurance assurance, string keyId = "fake-key", string secret = "s1") : IRuleSetSigner
{
    private readonly List<string> _signed = [];

    public int? FailVerifyFromSignCount { get; set; }

    public string KeyId => keyId;

    public SignerAssurance Assurance => assurance;

    public ValueTask<byte[]> SignAsync(ReadOnlyMemory<byte> digest, CancellationToken ct)
    {
        lock (_signed)
        {
            _signed.Add(Convert.ToHexString(digest.Span));
        }

        return ValueTask.FromResult(Mac(digest.Span));
    }

    public bool Verify(ReadOnlySpan<byte> digest, ReadOnlySpan<byte> signature)
    {
        lock (_signed)
        {
            if (FailVerifyFromSignCount is { } from && _signed.IndexOf(Convert.ToHexString(digest)) is var index && index >= from)
            {
                return false;
            }
        }

        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(Mac(digest), signature);
    }

    private byte[] Mac(ReadOnlySpan<byte> digest) =>
        System.Security.Cryptography.SHA256.HashData([.. System.Text.Encoding.UTF8.GetBytes(secret + keyId), .. digest]);
}

/// <summary>An in-memory monotonic anchor; <see cref="FailNextAdvance"/> makes the next advance throw.</summary>
internal sealed class FakeRuleVersionAnchor : IRuleVersionAnchor
{
    public bool IsAvailable { get; set; } = true;

    public RuleAnchor? Current { get; set; }

    public bool FailNextAdvance { get; set; }

    /// <summary>Runs at the start of every advance (to observe what exists at that moment).</summary>
    public Action? OnAdvance { get; set; }

    public RuleAnchor? Read() => Current;

    public ValueTask AdvanceAsync(RuleAnchor anchor, CancellationToken ct)
    {
        OnAdvance?.Invoke();
        if (FailNextAdvance)
        {
            FailNextAdvance = false;
            throw new InvalidOperationException("anchor write failed");
        }

        if (Current is not null && anchor.Seq <= Current.Seq)
        {
            throw new TrustException("anchor_not_monotonic");
        }

        Current = anchor;
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakeRedAlarm : IRedAlarm
{
    public List<(RedAlarmReason Reason, string Detail)> Raised { get; } = [];

    public LockdownKind Current => LockdownKind.None;

    public void Raise(RedAlarmReason reason, string detailCode) => Raised.Add((reason, detailCode));
}
