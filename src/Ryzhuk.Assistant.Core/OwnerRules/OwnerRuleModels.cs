using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.OwnerRules;

/// <summary>Lifecycle of an owner rule. Only <see cref="Active"/> is ever applied; <see cref="Revoked"/> is terminal.</summary>
public static class OwnerRuleStatuses
{
    public const string Proposed = "proposed";
    public const string Active = "active";
    public const string Revoked = "revoked";

    public static bool IsKnown(string? status) => status is Proposed or Active or Revoked;
}

/// <summary>What an active rule says about the situations its scope covers.</summary>
public static class OwnerRuleEffects
{
    public const string Allow = "allow";
    public const string Ask = "ask";
    public const string Deny = "deny";

    public static bool IsKnown(string? effect) => effect is Allow or Ask or Deny;
}

/// <summary>Scope grammar: scoring | experiment | request | action:&lt;kind&gt;.</summary>
public static partial class OwnerRuleScopes
{
    public const string Scoring = "scoring";
    public const string Experiment = "experiment";
    public const string Request = "request";
    public const string ActionPrefix = "action:";

    [GeneratedRegex("^(scoring|experiment|request|action:[a-z0-9_]{1,40})\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static bool IsValid(string? scope) => scope is not null && Pattern().IsMatch(scope);

    public static string Action(string kind) => ActionPrefix + kind;
}

/// <summary>Stable machine codes of <see cref="OwnerRuleException.Code"/>.</summary>
public static class OwnerRuleCodes
{
    public const string InvalidText = "invalid_text";
    public const string InvalidScope = "invalid_scope";
    public const string InvalidEffect = "invalid_effect";
    public const string InvalidAmount = "invalid_amount";
    public const string InvalidState = "invalid_state";
    public const string NotFound = "not_found";
    public const string Forbidden = "forbidden";
}

/// <summary>The only two writers of the register: the owner (everything) and the assistant (proposals only).</summary>
public static class OwnerRuleActors
{
    public const string Owner = "owner";
    public const string Assistant = "assistant";
}

/// <summary>The caller-supplied part of a rule. <see cref="MaxAmountEur"/> caps an 'allow' (above it, or with an unknown amount, the answer is ask).</summary>
public sealed record OwnerRuleInput(string Text, string Scope, string Effect, double? MaxAmountEur);

/// <summary>One rule (current state). <see cref="Version"/> counts every stored change, starting at 1.</summary>
public sealed record OwnerRule(
    string Id,
    int Seq,
    string Text,
    string Scope,
    string Effect,
    double? MaxAmountEur,
    string Status,
    int Version,
    string ProposedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? RevokedAt);

/// <summary>One append-only version row; <see cref="Event"/> is proposed, amended, activated or revoked.</summary>
public sealed record OwnerRuleVersion(long Id, string RuleId, int Version, DateTimeOffset At, string Event, string Text, string Scope, string Effect, double? MaxAmountEur, string Status, string Actor);

public sealed class OwnerRuleException(string code, string message) : ArgumentException(message)
{
    public string Code { get; } = code;
}
