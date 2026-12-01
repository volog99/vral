using System.Globalization;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.OwnerRules;

/// <summary>
/// Owner rules service (TASK-047a1). Threat model: the register is the owner's authority, so a rule must never come into force by any
/// path the assistant (or injected content) controls. Therefore (1) every rule starts <c>proposed</c> and is ignored by
/// <see cref="OwnerRuleEvaluator"/> until the owner activates it; (2) activate, amend and revoke refuse every actor but the owner
/// (<see cref="OwnerRuleCodes.Forbidden"/>), whatever the API layer did; the assistant can only <see cref="Propose"/>; (3) an amendment
/// sends an active rule back to <c>proposed</c>, so a widened rule is never in force without a new confirmation; (4) revoked is terminal.
/// The audit record (ids, scope, effect, status; never the text) is written inside the store transaction: a failing audit rolls the change back.
/// </summary>
public sealed class OwnerRuleService
{
    public const int MaxTextLength = 500;
    public const double MaxAmountLimit = 1_000_000_000;

    private readonly OwnerRuleStore _store;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;

    public OwnerRuleService(OwnerRuleStore store, AuditLedger audit, TimeProvider time)
    {
        _store = store;
        _audit = audit;
        _time = time;
    }

    /// <summary>Stores a new rule as <c>proposed</c>, whoever proposes it (owner or assistant only).</summary>
    public OwnerRule Propose(OwnerRuleInput input, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (actor is not (OwnerRuleActors.Owner or OwnerRuleActors.Assistant))
        {
            throw new OwnerRuleException(OwnerRuleCodes.Forbidden, "Only the owner or the assistant can propose a rule.");
        }

        Validate(input);
        return _store.Insert(input, actor, _time.GetUtcNow(), saved => Audit("owner_rule.proposed", saved, actor, ct));
    }

    /// <summary>Replaces text, scope, effect and cap; the rule goes back to <c>proposed</c> (not in force until confirmed again). Refused on a revoked rule.</summary>
    public OwnerRule Amend(string id, OwnerRuleInput input, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        Validate(input);
        var now = _time.GetUtcNow();
        return Mutate(id, "amended", "owner_rule.amended", actor, ct, current =>
        {
            RequireNotRevoked(current);
            return current with { Text = input.Text, Scope = input.Scope, Effect = input.Effect, MaxAmountEur = input.MaxAmountEur, Status = OwnerRuleStatuses.Proposed, UpdatedAt = now, ActivatedAt = null };
        });
    }

    /// <summary>The owner's confirmation: proposed -> active. Any other starting state is refused.</summary>
    public OwnerRule Activate(string id, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        var now = _time.GetUtcNow();
        return Mutate(id, "activated", "owner_rule.activated", actor, ct, current =>
            current.Status == OwnerRuleStatuses.Proposed
                ? current with { Status = OwnerRuleStatuses.Active, UpdatedAt = now, ActivatedAt = now }
                : throw new OwnerRuleException(OwnerRuleCodes.InvalidState, "Only a proposed rule can be activated."));
    }

    /// <summary>Stops the rule for good (proposed or active -> revoked); a second revoke is refused.</summary>
    public OwnerRule Revoke(string id, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        var now = _time.GetUtcNow();
        return Mutate(id, "revoked", "owner_rule.revoked", actor, ct, current =>
        {
            RequireNotRevoked(current);
            return current with { Status = OwnerRuleStatuses.Revoked, UpdatedAt = now, RevokedAt = now };
        });
    }

    public OwnerRule? Get(string id) => _store.Get(id);

    public IReadOnlyList<OwnerRule> List(string? status, int limit)
    {
        if (status is not null && !OwnerRuleStatuses.IsKnown(status))
        {
            throw new OwnerRuleException(OwnerRuleCodes.InvalidState, "Unknown status.");
        }

        return _store.List(status, limit);
    }

    public IReadOnlyList<OwnerRuleVersion> History(string id) => _store.History(id);

    private OwnerRule Mutate(string id, string eventName, string auditAction, string actor, CancellationToken ct, Func<OwnerRule, OwnerRule> change) =>
        _store.Mutate(id, eventName, actor, change, saved => Audit(auditAction, saved, actor, ct))
        ?? throw new OwnerRuleException(OwnerRuleCodes.NotFound, "Unknown rule.");

    private void Audit(string action, OwnerRule row, string actor, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _audit.Write(actor: actor, action: action, outcome: "ok", detail: $"id={row.Id} version={row.Version.ToString(CultureInfo.InvariantCulture)} scope={row.Scope} effect={row.Effect} status={row.Status}");
    }

    private static void RequireOwner(string actor)
    {
        if (actor != OwnerRuleActors.Owner)
        {
            throw new OwnerRuleException(OwnerRuleCodes.Forbidden, "Only the owner can change the rule register.");
        }
    }

    private static void RequireNotRevoked(OwnerRule rule)
    {
        if (rule.Status == OwnerRuleStatuses.Revoked)
        {
            throw new OwnerRuleException(OwnerRuleCodes.InvalidState, "A revoked rule cannot be changed.");
        }
    }

    private static void Validate(OwnerRuleInput input)
    {
        if (input.Text is null || string.IsNullOrWhiteSpace(input.Text) || input.Text.Length > MaxTextLength || input.Text.Any(IsForbiddenControl))
        {
            throw new OwnerRuleException(OwnerRuleCodes.InvalidText, $"The text is 1..{MaxTextLength} characters of plain text.");
        }

        if (!OwnerRuleScopes.IsValid(input.Scope))
        {
            throw new OwnerRuleException(OwnerRuleCodes.InvalidScope, "Unknown scope.");
        }

        if (!OwnerRuleEffects.IsKnown(input.Effect))
        {
            throw new OwnerRuleException(OwnerRuleCodes.InvalidEffect, "Unknown effect.");
        }

        if (input.MaxAmountEur is { } max && (!double.IsFinite(max) || max < 0 || max > MaxAmountLimit || input.Effect != OwnerRuleEffects.Allow))
        {
            throw new OwnerRuleException(OwnerRuleCodes.InvalidAmount, "The cap is a finite amount >= 0 and only applies to an 'allow' rule.");
        }
    }

    private static bool IsForbiddenControl(char c) => char.IsControl(c) && c is not ('\r' or '\n' or '\t');
}
