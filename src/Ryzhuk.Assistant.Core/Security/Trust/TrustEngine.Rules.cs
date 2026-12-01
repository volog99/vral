namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>The two engine hooks of <see cref="RuleChangeService"/> (TRUST8): an enrollment proof is consumed here (it never yields an operation proof), a revoked factor leaves every session.</summary>
public sealed partial class TrustEngine
{
    /// <summary>
    /// True once, and only when the enrollment challenge of <paramref name="factor"/> was verified for that factor by this request's own session and
    /// place, is still current, saw no duress and no lockdown is on. The challenge is closed before the caller does anything with the answer.
    /// </summary>
    internal bool TryConsumeEnrollment(string challengeId, FactorId factor)
    {
        if (string.IsNullOrEmpty(challengeId) || !Enum.IsDefined(factor))
        {
            return false;
        }

        var ctx = ReadContext();
        var now = _time.GetUtcNow();
        var lockdown = _store.GetAlarm().Kind;
        if (RevocationOf(factor) != Revocation.Active)
        {
            return false;
        }

        lock (_table.Gate)
        {
            var entry = _table.FindChallenge(challengeId);
            if (entry is null || entry.Closed || entry.Enrollment != factor || !entry.Verified.Has(factor) || entry.DuressSeen || lockdown != LockdownKind.None
                || entry.Epoch != SecurityEpoch || now >= entry.Challenge.ExpiresAt || entry.Binding != Binding(ctx) || entry.Challenge.Place != ctx.Place)
            {
                return false;
            }

            entry.Closed = true;
            return true;
        }
    }

    private enum Revocation
    {
        Active,
        Revoked,
        Unknown,
    }

    /// <summary>Read from the store, not from the rules: a factor revoked while the new rule version could not be saved stays revoked.</summary>
    private Revocation RevocationOf(FactorId factor)
    {
        try
        {
            return _store.GetFactorState(factor).RevokedAt is null ? Revocation.Active : Revocation.Revoked;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Revocation.Unknown;
        }
    }

    /// <summary>Every session whose real or shown level was earned with <paramref name="factor"/> goes to L0 (a revoked factor proves nothing any more).</summary>
    internal void DropSessionsWith(FactorId factor)
    {
        lock (_table.Gate)
        {
            foreach (var session in _table.Sessions)
            {
                if (session.Real.Factors.Has(factor) || session.Shown.Factors.Has(factor))
                {
                    session.Real = LevelState.None;
                    session.Shown = LevelState.None;
                }
            }
        }

        Audit("trust.factor.sessions_dropped", "ok", $"factor={factor}");
    }
}
