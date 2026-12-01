namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>The level a session holds and when it ends; <see cref="None"/> is L0 with no factors.</summary>
internal sealed record LevelState(TrustLevel Level, FactorSet Factors, DateTimeOffset? ExpiresAt)
{
    public static LevelState None { get; } = new(TrustLevel.L0, FactorSet.None, null);

    /// <summary>This state at <paramref name="now"/>: L0 once the end instant is reached (VO-07).</summary>
    public LevelState At(DateTimeOffset now) => ExpiresAt is { } end && now >= end ? None : this;
}

/// <summary>One session in memory only (a restart means L0 for everyone). <see cref="Shown"/> is what the client is shown: it differs from <see cref="Real"/> only after a duress proof (VO-21).</summary>
internal sealed class SessionEntry(Place place, long order)
{
    public Place Place { get; } = place;

    public long Order { get; } = order;

    public LevelState Real { get; set; } = LevelState.None;

    public LevelState Shown { get; set; } = LevelState.None;
}

/// <summary>An issued challenge and what has been proven on it; mutated only under <see cref="TrustSessionTable.Gate"/>.</summary>
internal sealed class ChallengeEntry(ProofChallenge challenge, string binding, FactorId? enrollment, string textSha256, long epoch, long order)
{
    public ProofChallenge Challenge { get; } = challenge;

    /// <summary>Session (or the ephemeral bearer class) and place the challenge was born with; only the same binding may prove or consume it.</summary>
    public string Binding { get; } = binding;

    public FactorId? Enrollment { get; } = enrollment;

    public string TextSha256 { get; } = textSha256;

    public long Epoch { get; } = epoch;

    public long Order { get; } = order;

    /// <summary>Factors already tried or in flight: each factor is tried at most once per challenge.</summary>
    public HashSet<FactorId> Claimed { get; } = [];

    public FactorSet Verified { get; set; }

    public FactorSet ShownVerified { get; set; }

    public OperationProof? Operation { get; set; }

    public bool Closed { get; set; }

    /// <summary>A duress proof was given on this challenge, or a duress began while it was open: it can never close an alarm nor raise the real level.</summary>
    public bool DuressSeen { get; set; }
}

/// <summary>
/// The in-memory sessions and challenges of the engine behind ONE lock: every read and write goes through <see cref="Gate"/>, so a
/// check and its write are atomic. Both tables are bounded (oldest leaves first).
/// </summary>
internal sealed class TrustSessionTable
{
    public const int MaxChallenges = 256;
    public static readonly TimeSpan OperationLifetime = TimeSpan.FromMinutes(2);

    private readonly Dictionary<string, SessionEntry> _sessions = [];
    private readonly Dictionary<string, ChallengeEntry> _challenges = [];
    private long _order;

    public Lock Gate { get; } = new();

    public long NextOrder() => ++_order;

    /// <summary>The live session of <paramref name="key"/>; an ended one is removed.</summary>
    public SessionEntry? Find(string key, DateTimeOffset now)
    {
        if (!_sessions.TryGetValue(key, out var entry))
        {
            return null;
        }

        entry.Real = entry.Real.At(now);
        entry.Shown = entry.Shown.At(now);
        if (entry.Real.Level == TrustLevel.L0 && entry.Shown.Level == TrustLevel.L0)
        {
            _sessions.Remove(key);
            return null;
        }

        return entry;
    }

    /// <summary>The session of <paramref name="key"/> for <paramref name="place"/>; a session earned at another place starts again from L0.</summary>
    public SessionEntry GetOrAdd(string key, Place place, DateTimeOffset now)
    {
        if (Find(key, now) is { } existing && existing.Place == place)
        {
            return existing;
        }

        var entry = new SessionEntry(place, NextOrder());
        _sessions[key] = entry;
        while (_sessions.Count > TrustDefaults.MaxSessions)
        {
            _sessions.Remove(_sessions.MinBy(p => p.Value.Order).Key);
        }

        return entry;
    }

    public void Remove(string key) => _sessions.Remove(key);

    public IEnumerable<SessionEntry> Sessions => _sessions.Values;

    public void ClearSessions() => _sessions.Clear();

    public ChallengeEntry? FindChallenge(string id) => _challenges.GetValueOrDefault(id);

    public void AddChallenge(ChallengeEntry entry, DateTimeOffset now)
    {
        foreach (var dead in _challenges.Where(p => IsDead(p.Value, now)).Select(p => p.Key).ToList())
        {
            _challenges.Remove(dead);
        }

        _challenges[entry.Challenge.ChallengeId] = entry;
        while (_challenges.Count > MaxChallenges)
        {
            _challenges.Remove(_challenges.MinBy(p => p.Value.Order).Key);
        }
    }

    public void RemoveChallenge(string id) => _challenges.Remove(id);

    public void RemoveChallengesOf(string binding)
    {
        foreach (var id in _challenges.Where(p => p.Value.Binding == binding).Select(p => p.Key).ToList())
        {
            _challenges.Remove(id);
        }
    }

    public void ClearChallenges() => _challenges.Clear();

    /// <summary>Every open challenge is marked: a factor given on it before a duress can never count toward closing that duress.</summary>
    public void MarkDuressOnChallenges()
    {
        foreach (var challenge in _challenges.Values)
        {
            challenge.DuressSeen = true;
        }
    }

    private static bool IsDead(ChallengeEntry c, DateTimeOffset now) =>
        now >= c.Challenge.ExpiresAt && (c.Operation is null || now >= c.Operation.VerifiedAt + OperationLifetime);
}
