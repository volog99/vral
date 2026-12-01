using System.Security.Cryptography;
using System.Text;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>The zone rules (spec section 7.2): a table of cells plus the pure <see cref="Authorize"/> decision.</summary>
public sealed partial record ZoneRuleSet(int Version, TrustEnforcement Enforcement, TrustDurations Durations, FactorSet EnabledFactors, IReadOnlyList<ZoneCell> Cells)
{
    private const int MaxScopeDepth = 4;

    /// <summary>Section 7.2, <see cref="TrustEnforcement.Shadow"/>, no factor enabled.</summary>
    public static ZoneRuleSet Default { get; } = new(1, TrustEnforcement.Shadow, TrustDurations.Default, FactorSet.None, ZoneDefaults.Cells);

    /// <summary>The rule of any operation with no cell, and for a lockdown: Casa A+B, Fuori A+C with notice, Sconosciuto the phone with notice. An undefined place counts as Sconosciuto.</summary>
    public static ZoneRequirement Strongest(Place place) => ZoneDefaults.Strongest(Enum.IsDefined(place) ? place : Place.Sconosciuto);

    /// <summary>The cell of the table; an unknown zone, operation or place gets <see cref="Strongest"/> (VO-09).</summary>
    public ZoneRequirement RequirementFor(string zone, Place place, ZoneOperation op)
    {
        if (!Enum.IsDefined(place) || !Enum.IsDefined(op))
        {
            return Strongest(place);
        }

        foreach (var cell in Cells)
        {
            if (cell.Place == place && cell.Op == op && string.Equals(cell.Zone, zone, StringComparison.Ordinal))
            {
                return cell.Requirement;
            }
        }

        return Strongest(place);
    }

    /// <summary>
    /// The decision, with no side effect: it never consumes the proof (<c>ZoneAuthorizer</c> and <c>RuleChangeService</c> do, before they
    /// return Allowed or Delayed). <paramref name="insideResolvedScope"/> is computed by <c>ZoneAuthorizer</c> from the vault, never by a caller.
    /// </summary>
    internal ZoneDecision Authorize(string zone, Place place, ZoneOperation op, TrustSnapshot session, AuthorizationContext ctx, bool insideResolvedScope)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(ctx);
        place = Enum.IsDefined(place) ? place : Place.Sconosciuto;
        var text = ctx.TransactionText ?? string.Empty;

        var req = RequirementFor(zone, place, op);
        for (var depth = 0; req.Exemption != ScopeExemption.None; depth++)
        {
            req = insideResolvedScope && depth == 0 ? req with { Exemption = ScopeExemption.None, OutsideScope = null }
                : depth < MaxScopeDepth && req.OutsideScope is { } outside ? outside : Strongest(place);
        }

        var lockdown = session.Lockdown != LockdownKind.None && !string.Equals(zone, ZoneIds.Chat, StringComparison.Ordinal);
        if (lockdown)
        {
            req = RequirementOrder.Max(req, Strongest(place));
        }

        var proof = ValidProof(ctx.Proof, session, place, text, ctx.Now);
        var sessionOk = session.Place == place && Enum.IsDefined(session.Level) && (session.ExpiresAt is null || ctx.Now < session.ExpiresAt);
        var sessionFactors = sessionOk ? session.Factors : FactorSet.None;
        var sessionLevel = sessionOk ? Min(session.Level, TrustLevelCalculator.LevelFor(sessionFactors, place)) : TrustLevel.L0;
        var proofFactors = proof?.Factors ?? FactorSet.None;
        var proofLevel = TrustLevelCalculator.LevelFor(proofFactors, place);

        switch (req.Kind)
        {
            case RequirementKind.None:
                return Satisfied(req, place, sessionLevel, ctx.Now);

            case RequirementKind.Proof:
                var fresh = req.OperationSignature || session.FreshProofRequired || lockdown || proof?.SessionKey == EphemeralBinding;
                var factors = fresh ? proofFactors : sessionFactors;
                var level = fresh ? proofLevel : sessionLevel;
                var ok = level >= req.MinLevel && req.AnyOf.Any(set => set.Mask != 0 && factors.Contains(set));
                return ok ? Satisfied(req, place, level, ctx.Now) : new ZoneDecision.NeedsProof(req.AnyOf, req.MinLevel, text, fresh, req.Notify);

            default:
                // PhoneApproval, and any undefined kind: the phone must approve this exact text.
                return proof is not null && proof.Factors.Has(FactorId.A) ? Satisfied(req, place, proofLevel, ctx.Now) : new ZoneDecision.PhoneApproval(text, req.Notify);
        }
    }

    // The engine's own binding of an ephemeral request (TrustEngine.Binding); a test ties the two together.
    private const string EphemeralBinding = "ephemeral:bearer";

    private static ZoneDecision Satisfied(ZoneRequirement req, Place place, TrustLevel level, DateTimeOffset now)
    {
        var wait = DelayPolicy.For(req.Delay, place, level);
        return wait > TimeSpan.Zero ? new ZoneDecision.Delayed(wait, now + wait, req.Notify, null) : new ZoneDecision.Allowed(req.Notify);
    }

    /// <summary>The proof counts only for the same operation text, place and session (or an ephemeral request) and inside its lifetime.</summary>
    private static OperationProof? ValidProof(OperationProof? proof, TrustSnapshot session, Place place, string text, DateTimeOffset now)
    {
        if (proof is null || proof.Place != place || now >= proof.VerifiedAt + TrustSessionTable.OperationLifetime)
        {
            return null;
        }

        var sameSession = proof.SessionKey == EphemeralBinding || string.Equals(proof.SessionKey, "session:" + session.SessionKey, StringComparison.Ordinal);
        var sameText = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(proof.TransactionTextSha256), Encoding.ASCII.GetBytes(Sha256Hex(text)));
        return sameSession && sameText ? proof : null;
    }

    private static string Sha256Hex(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private static TrustLevel Min(TrustLevel a, TrustLevel b) => a < b ? a : b;
}
