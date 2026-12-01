namespace Ryzhuk.Assistant.Core.Opportunities;

/// <summary>Allowed values of <see cref="Opportunity.Status"/>.</summary>
public static class OpportunityStatuses
{
    public const string Candidate = "candidate";
    public const string Shortlisted = "shortlisted";
    public const string Rejected = "rejected";
    public const string Experimenting = "experimenting";

    public static bool IsKnown(string status) => status is Candidate or Shortlisted or Rejected or Experimenting;
}

/// <summary>Stable machine codes of <see cref="OpportunityValidationException.Code"/> (extra rule checks may add their own).</summary>
public static class OpportunityCodes
{
    public const string InvalidTitle = "invalid_title";
    public const string InvalidCategory = "invalid_category";
    public const string InsufficientEvidence = "insufficient_evidence";
    public const string InvalidNumber = "invalid_number";
    public const string InvalidStatus = "invalid_status";
    public const string InvalidReason = "invalid_reason";
    public const string NotFound = "not_found";
    public const string LegalityFloor = "legality_floor";
}

/// <summary>The caller-supplied part of an opportunity; the score is never an input (it is computed).</summary>
public sealed record OpportunityInput(
    string Category,
    string Title,
    IReadOnlyList<string> Evidence,
    double CostEur,
    double ExpectedRevenue90dEur,
    double Probability,
    double OwnerHours,
    int TimeToFirstEuroDays,
    double Risk,
    double Fit)
{
    /// <summary>Value equality (the evidence list is compared element by element).</summary>
    public bool Equals(OpportunityInput? other) =>
        other is not null && Category == other.Category && Title == other.Title && Evidence.SequenceEqual(other.Evidence) && CostEur == other.CostEur
        && ExpectedRevenue90dEur == other.ExpectedRevenue90dEur && Probability == other.Probability && OwnerHours == other.OwnerHours
        && TimeToFirstEuroDays == other.TimeToFirstEuroDays && Risk == other.Risk && Fit == other.Fit;

    public override int GetHashCode() => HashCode.Combine(Category, Title, Evidence.Count, CostEur, ExpectedRevenue90dEur, Probability, TimeToFirstEuroDays);
}

/// <summary>One row of the register (current state).</summary>
public sealed record Opportunity(
    string Id,
    string Category,
    string Title,
    IReadOnlyList<string> Evidence,
    double CostEur,
    double ExpectedRevenue90dEur,
    double Probability,
    double OwnerHours,
    int TimeToFirstEuroDays,
    double Risk,
    double Fit,
    string Status,
    double Score,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? RejectedReason)
{
    /// <summary>Value equality (the evidence list is compared element by element).</summary>
    public bool Equals(Opportunity? other) =>
        other is not null && Id == other.Id && Status == other.Status && Score == other.Score && CreatedAt == other.CreatedAt && UpdatedAt == other.UpdatedAt
        && RejectedReason == other.RejectedReason && ToInput().Equals(other.ToInput());

    public override int GetHashCode() => HashCode.Combine(Id, Status, Score, UpdatedAt);

    public OpportunityInput ToInput() => new(Category, Title, Evidence, CostEur, ExpectedRevenue90dEur, Probability, OwnerHours, TimeToFirstEuroDays, Risk, Fit);
}

/// <summary>One append-only history row; <see cref="Event"/> is created, rescored or status_changed.</summary>
public sealed record OpportunityHistoryEntry(long Id, string OpportunityId, DateTimeOffset At, string Event, double Score, string Status, string InputsJson, string Actor);

/// <summary>A validation or rule refusal with a stable <see cref="Code"/> (see <see cref="OpportunityCodes"/>).</summary>
public sealed class OpportunityValidationException(string code, string message) : ArgumentException(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// A pluggable refusal rule run by <see cref="OpportunityService"/> on every create and update. The default is the legality floor;
/// owner rules (047a) are added by registering more implementations.
/// </summary>
public interface IOpportunityRuleCheck
{
    /// <summary>Null to allow; otherwise a stable refusal code (never text derived from the input).</summary>
    string? Refuse(OpportunityInput input);
}
