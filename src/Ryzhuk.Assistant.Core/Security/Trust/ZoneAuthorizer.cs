using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Security.Trust;

public enum TrustComponent
{
    Engine,
    Tpm,
    Vault,
}

public interface ITrustComponentProbe
{
    TrustComponent Component { get; }

    bool IsAvailable();
}

public abstract record ZoneAuthorization
{
    private ZoneAuthorization()
    {
    }

    public sealed record Decided(ZoneDecision Decision, TrustSnapshot Session, TrustEnforcement Mode) : ZoneAuthorization;

    public sealed record Unavailable(TrustComponent Component, TrustEnforcement Mode) : ZoneAuthorization;
}

/// <summary>Which trust component, if any, is down for a zone (null when none): the rule the zone check applies before it decides.</summary>
public interface IZoneComponentCheck
{
    TrustComponent? UnavailableComponent(string zone);
}

public interface IZoneAuthorizer
{
    ZoneAuthorization Authorize(string zone, ZoneOperation op, AuthorizationContext ctx);
}

/// <summary>
/// The one entry of the zone check (spec 7.2, VO-10). Place and session come only from <see cref="ITrustRequestContext"/> through the engine;
/// the caller passes the operation text, optionally a proof and an id of a binding or mandate (resolved here against the vault, never trusted).
/// Every <c>Allowed</c> or <c>Delayed</c> that rests on a proof consumes it; a failed consume is <c>NeedsProof</c>. Any exception is <c>Unavailable</c>.
/// </summary>
public sealed class ZoneAuthorizer : IZoneAuthorizer, IZoneComponentCheck
{
    private const int MaxGrants = 256;
    private const int MaxIdChars = 64;
    private static readonly TimeSpan GrantLifetime = TimeSpan.FromMinutes(2);

    private readonly ZoneRuleSetProvider _rules;
    private readonly ITrustEngine _engine;
    private readonly IPendingChangeQueue _pending;
    private readonly ITrustAlertSink _alerts;
    private readonly ITrustComponentProbe[] _probes;
    private readonly IScopeResolver _scopes;
    private readonly ITrustRequestContext _request;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;
    private readonly ZoneAuditThrottle _auditThrottle;
    private readonly Lock _grantGate = new();
    private readonly Dictionary<(string RequestId, string Zone, ZoneOperation Op), Grant> _grants = [];

    private sealed record Grant(string SessionKey, string TextSha256, DateTimeOffset Expires, bool Notify, long Epoch, LockdownKind Lockdown, GrantCoverage Coverage, string Zone, ZoneOperation Op, Place Place, int RulesVersion);

    public ZoneAuthorizer(ZoneRuleSetProvider rules, ITrustEngine engine, IPendingChangeQueue pending, ITrustAlertSink alerts,
        IEnumerable<ITrustComponentProbe> probes, IScopeResolver scopes, ITrustRequestContext request, AuditLedger audit, TimeProvider time)
    {
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _pending = pending ?? throw new ArgumentNullException(nameof(pending));
        _alerts = alerts ?? throw new ArgumentNullException(nameof(alerts));
        _probes = [.. probes ?? throw new ArgumentNullException(nameof(probes))];
        _scopes = scopes ?? throw new ArgumentNullException(nameof(scopes));
        _request = request ?? throw new ArgumentNullException(nameof(request));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _auditThrottle = new ZoneAuditThrottle(_time);
    }

    public ZoneAuthorization Authorize(string zone, ZoneOperation op, AuthorizationContext ctx)
    {
        try
        {
            return AuthorizeCore(zone, op, ctx);
        }
        catch (Exception ex)
        {
            // ArgumentNullException included: a fault is "unavailable", never an exception and never a decision.
            return Fault(zone, op, TrustComponent.Engine, ex.GetType().Name);
        }
    }

    private ZoneAuthorization AuthorizeCore(string zone, ZoneOperation op, AuthorizationContext ctx)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(ctx);
        var now = _time.GetUtcNow();
        var text = ctx.TransactionText ?? string.Empty;
        var textSha = Sha256Hex(text);
        var isChat = string.Equals(zone, ZoneIds.Chat, StringComparison.Ordinal);

        if (!isChat && FirstFault(zone) is { } component)
        {
            return Fault(zone, op, component, "component_unavailable");
        }

        TrustSnapshot session;
        ZoneRuleSet active;
        var engineFault = false;
        var epoch = 0L;
        try
        {
            // The epoch is read before the decision: a bump during it makes the stored grant stale, never fresh.
            epoch = _engine.SecurityEpoch;
            session = _engine.Current();
            active = _rules.Active;
        }
        catch (Exception) when (isChat)
        {
            // Chat is always decided: the starting table at L0, so a write from Sconosciuto still asks the phone.
            engineFault = true;
            active = ZoneRuleSet.Default;
            session = new TrustSnapshot(_request.SessionKey ?? "fault", _request.Place, TrustLevel.L0, FactorSet.None, null, false, LockdownKind.None);
        }

        var mode = DecidedMode(zone);
        var place = Enum.IsDefined(session.Place) ? session.Place : Place.Sconosciuto;
        if (!engineFault && _request.RequestId is { } requestId
            && TryReuse(requestId, zone, op, session, place, active, ctx.BindingId is not null || ctx.MandateId is not null, textSha, now, epoch) is { } reused)
        {
            WriteAudit("reused", zone, op, session.Place, textSha, mode);
            return new ZoneAuthorization.Decided(new ZoneDecision.Allowed(reused.Notify), session, mode);
        }

        // A proof of another operation text is neither used nor burned here.
        var proof = !engineFault && ctx.Proof is { } p && string.Equals(p.TransactionTextSha256, textSha, StringComparison.Ordinal) ? p : null;
        var (inside, scopeNote) = ResolveScope(active, zone, place, op, ctx, text, now);
        var decision = active.Authorize(zone, place, op, session, ctx with { TransactionText = text, Now = now, Proof = proof }, inside);

        // In scope the decision may rest on the vault alone; then the proof stays unburned for its own operation. When the decision
        // without the proof is not already Allowed or Delayed (lockdown, a cell that asks a proof inside the scope), it rests on the proof.
        if (decision is ZoneDecision.Allowed or ZoneDecision.Delayed && proof is not null
            && (!inside || active.Authorize(zone, place, op, session, ctx with { TransactionText = text, Now = now, Proof = null }, inside) is not (ZoneDecision.Allowed or ZoneDecision.Delayed))
            && !_engine.TryConsumeOperationProof(proof))
        {
            decision = Demand(active, zone, place, op, text);
        }

        switch (decision)
        {
            case ZoneDecision.Allowed allowed:
                WriteAudit("allowed", zone, op, place, textSha, mode, scopeNote);
                Notify(allowed.Notify, zone, op, now);
                // An in-scope Allowed rests on the id the call named: it is never reused for another id.
                // Never one decided by the engine in fault: it ran under the starting table, not the rules the next call is compared under.
                if (!inside && !engineFault)
                {
                    StoreGrant(zone, op, session, place, textSha, now, allowed.Notify, epoch, ctx.Coverage, active.Version);
                }

                break;
            case ZoneDecision.Delayed delayed:
                WriteAudit("delayed", zone, op, place, textSha, mode, scopeNote);
                Notify(delayed.Notify, zone, op, now);
                if (ctx.Pending is { } pending)
                {
                    // The wait is the one the rules computed from the server's own place and level, never a value of the request.
                    var change = _pending.Enqueue(pending, delayed.Wait);
                    decision = delayed with { PendingId = change.Id, Until = change.ActivatesAt };
                }

                break;
            default:
                WriteAudit(decision is ZoneDecision.PhoneApproval ? "phoneapproval" : "needsproof", zone, op, place, textSha, mode, scopeNote);
                decision = NormalRequirementUnderDuress(active, zone, place, op, session, ctx with { TransactionText = text, Now = now, Proof = null }, decision);
                break;
        }

        return new ZoneAuthorization.Decided(decision, session, mode);
    }

    /// <summary>
    /// DEC-046: under duress the refusal shows the requirement the same request has without lockdown, so two refusals do not tell a coercer
    /// about the duress. The real decision (a proof that must satisfy the raised rule) is unchanged; only what the client is shown. The red alarm keeps the raised one.
    /// </summary>
    private static ZoneDecision NormalRequirementUnderDuress(ZoneRuleSet active, string zone, Place place, ZoneOperation op, TrustSnapshot session, AuthorizationContext ctx, ZoneDecision decided)
    {
        if (session.Lockdown != LockdownKind.Duress)
        {
            return decided;
        }

        var neutral = new TrustSnapshot(session.SessionKey, session.Place, TrustLevel.L0, FactorSet.None, null, session.FreshProofRequired, LockdownKind.None);
        // Never inside the scope: a cell that is open there shows its normal out-of-scope requirement, not the raised one a red alarm shows.
        var shown = active.Authorize(zone, place, op, neutral, ctx, insideResolvedScope: false);
        return shown is ZoneDecision.NeedsProof or ZoneDecision.PhoneApproval ? shown : decided;
    }

    /// <summary>The same component rule the zone check applies, for a route that decides through another service (rule changes); a fault while asking counts as the engine being down.</summary>
    public TrustComponent? UnavailableComponent(string zone)
    {
        try
        {
            return FirstFault(zone);
        }
        catch (Exception)
        {
            return TrustComponent.Engine;
        }
    }

    private TrustComponent? FirstFault(string zone)
    {
        if (_rules.Status == RuleLoadStatus.StoreUnavailable || !Up(TrustComponent.Engine))
        {
            return TrustComponent.Engine;
        }

        if (!Up(TrustComponent.Tpm))
        {
            return TrustComponent.Tpm;
        }

        var vault = string.Equals(zone, ZoneIds.Accounts, StringComparison.Ordinal) || string.Equals(zone, ZoneIds.Cards, StringComparison.Ordinal);
        return vault && !Up(TrustComponent.Vault) ? TrustComponent.Vault : null;
    }

    /// <summary>A probe that is absent, false or throwing counts as not available.</summary>
    private bool Up(TrustComponent component)
    {
        var matching = _probes.Where(p => p.Component == component).ToArray();
        if (matching.Length == 0)
        {
            return false;
        }

        try
        {
            return matching.All(p => p.IsAvailable());
        }
        catch (Exception)
        {
            return false;
        }
    }

    // Accounts, cards and rules are never Shadow (spec 3.5): Shadow never opens the vault or the rules.
    private TrustEnforcement DecidedMode(string zone) =>
        zone is ZoneIds.Memory or ZoneIds.Jobs or ZoneIds.Chat or ZoneIds.Control ? _rules.Active.Enforcement : TrustEnforcement.Enforce;

    private TrustEnforcement UnavailableMode(string? zone)
    {
        try
        {
            return zone is not null && zone is ZoneIds.Memory or ZoneIds.Jobs or ZoneIds.Chat or ZoneIds.Control
                && _rules.Status != RuleLoadStatus.StoreUnavailable && !_rules.EnforcedMarkerExists ? _rules.Active.Enforcement : TrustEnforcement.Enforce;
        }
        catch (Exception)
        {
            return TrustEnforcement.Enforce;
        }
    }

    private ZoneAuthorization.Unavailable Fault(string? zone, ZoneOperation op, TrustComponent component, string cause)
    {
        TryAudit("trust.zone.unavailable", "denied", $"zone={ZoneLabel(zone)};op={op};component={component};cause={cause}");
        return new ZoneAuthorization.Unavailable(component, UnavailableMode(zone));
    }

    private (bool Inside, string? Note) ResolveScope(ZoneRuleSet active, string zone, Place place, ZoneOperation op, AuthorizationContext ctx, string text, DateTimeOffset now)
    {
        // The id type must match the cell's own exemption: a binding never exempts a mandate cell and the reverse.
        var exemption = active.RequirementFor(zone, place, op).Exemption;
        (ScopeKind Kind, string Id)? scope = exemption switch
        {
            ScopeExemption.InsideBinding when zone == ZoneIds.Accounts && op == ZoneOperation.Use && ctx.BindingId is { } b => (ScopeKind.Binding, b),
            ScopeExemption.InsideMandate when zone == ZoneIds.Cards && op == ZoneOperation.Pay && ctx.MandateId is { } m => (ScopeKind.Mandate, m),
            _ => null,
        };
        if (scope is not { } s)
        {
            return (false, null);
        }

        var inside = false;
        try
        {
            inside = _scopes.IsInsideActiveScope(s.Kind, s.Id, text, now);
        }
        catch (Exception)
        {
            // Unknown lookup result: outside the scope.
        }

        return (inside, $"scope={s.Kind.ToString().ToLowerInvariant()}:{Clean(s.Id)}:{(inside ? "inside" : "outside")}");
    }

    /// <summary>What the owner must still do after a proof that could not be consumed: the strongest outside-scope demand of the cell.</summary>
    private static ZoneDecision Demand(ZoneRuleSet active, string zone, Place place, ZoneOperation op, string text)
    {
        var req = active.RequirementFor(zone, place, op);
        for (var depth = 0; req.Exemption != ScopeExemption.None && depth < 4; depth++)
        {
            req = req.OutsideScope ?? ZoneRuleSet.Strongest(place);
        }

        if (req.Exemption != ScopeExemption.None || req.Kind == RequirementKind.None || (req.Kind == RequirementKind.Proof && req.AnyOf.Count == 0))
        {
            req = ZoneRuleSet.Strongest(place);
        }

        return req.Kind == RequirementKind.Proof
            ? new ZoneDecision.NeedsProof(req.AnyOf, req.MinLevel, text, true, req.Notify)
            : new ZoneDecision.PhoneApproval(text, req.Notify);
    }

    private void Notify(bool notify, string zone, ZoneOperation op, DateTimeOffset now)
    {
        if (notify)
        {
            _alerts.Raise(new TrustAlert(TrustAlertKind.SensitiveAccess, "trust.sensitive_access", $"Sensitive access: {ZoneLabel(zone)} {op}", now));
        }
    }

    /// <summary>
    /// The exact grant of the same request, cell and text (never a covering grant for an in-scope call), or a request-covering grant (TRUST11B1) for any text and a cell
    /// that is at least as strong, under the active rules and the same place. Reuse never consumes a proof.
    /// </summary>
    private Grant? TryReuse(string requestId, string zone, ZoneOperation op, TrustSnapshot session, Place place, ZoneRuleSet active, bool scoped, string textSha, DateTimeOffset now, long epoch)
    {
        bool Live(Grant g) => g.Expires > now && g.SessionKey == session.SessionKey && g.Epoch == epoch && g.Lockdown == session.Lockdown && g.RulesVersion == active.Version;

        lock (_grantGate)
        {
            if (_grants.TryGetValue((requestId, zone, op), out var exact) && Live(exact) && exact.TextSha256 == textSha && !(scoped && exact.Coverage == GrantCoverage.Request))
            {
                return exact;
            }

            if (scoped)
            {
                return null;
            }

            foreach (var (key, g) in _grants)
            {
                if (key.RequestId == requestId && g.Coverage == GrantCoverage.Request && Live(g) && g.Place == place && Covers(g, zone, op, session, place, active))
                {
                    return g;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Whether a request-covering grant serves another cell. A lockdown raises every non-chat cell (not the chat one) beyond what the raw
    /// cells show, so under it only the very same cell is served; a chat grant never serves a non-chat cell (its strength is the unraised one).
    /// </summary>
    private static bool Covers(Grant g, string zone, ZoneOperation op, TrustSnapshot session, Place place, ZoneRuleSet active)
    {
        if (session.Lockdown != LockdownKind.None)
        {
            return string.Equals(g.Zone, zone, StringComparison.Ordinal) && g.Op == op;
        }

        if (string.Equals(g.Zone, ZoneIds.Chat, StringComparison.Ordinal) && !string.Equals(zone, ZoneIds.Chat, StringComparison.Ordinal))
        {
            return false;
        }

        return RequirementOrder.IsAtLeastAsStrong(active.RequirementFor(g.Zone, place, g.Op), active.RequirementFor(zone, place, op), place);
    }

    private void StoreGrant(string zone, ZoneOperation op, TrustSnapshot session, Place place, string textSha, DateTimeOffset now, bool notify, long epoch, GrantCoverage coverage, int rulesVersion)
    {
        if (_request.RequestId is not { } requestId)
        {
            return;
        }

        lock (_grantGate)
        {
            foreach (var expired in _grants.Where(e => e.Value.Expires <= now).Select(e => e.Key).ToArray())
            {
                _grants.Remove(expired);
            }

            while (_grants.Count >= MaxGrants)
            {
                _grants.Remove(_grants.MinBy(e => e.Value.Expires).Key);
            }

            _grants[(requestId, zone, op)] = new Grant(session.SessionKey, textSha, now + GrantLifetime, notify, epoch, session.Lockdown, coverage, zone, op, place, rulesVersion);
        }
    }

    private void WriteAudit(string kind, string zone, ZoneOperation op, Place place, string textSha, TrustEnforcement mode, string? scope = null)
    {
        var label = ZoneLabel(zone);
        var detail = $"zone={label};op={op};place={place};sha256={textSha};mode={mode}{(scope is null ? string.Empty : ";" + scope)}";
        _auditThrottle.Write(kind, label, op, detail, suffix =>
            _audit.Write("trust", $"trust.zone.{kind}", kind is "allowed" or "reused" or "delayed" ? "ok" : "denied", detail: detail + suffix));
    }

    private void TryAudit(string action, string outcome, string detail)
    {
        try
        {
            _audit.Write("trust", action, outcome, detail: detail);
        }
        catch (Exception)
        {
            // Best effort: the caller already gets Unavailable.
        }
    }

    private static string ZoneLabel(string? zone) => zone is not null && ZoneIds.All.Contains(zone) ? zone : "other";

    private static string Clean(string id)
    {
        var sb = new StringBuilder();
        foreach (var rune in id.EnumerateRunes())
        {
            if (sb.Length >= MaxIdChars)
            {
                break;
            }

            sb.Append(rune.Value < 128 && (char.IsAsciiLetterOrDigit((char)rune.Value) || rune.Value is '-' or '_' or '.') ? (char)rune.Value : '?');
        }

        return sb.ToString();
    }

    private static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
