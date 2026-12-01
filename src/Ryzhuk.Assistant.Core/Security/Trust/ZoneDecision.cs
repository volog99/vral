namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>The zones of the owner's assistant (spec section 7.2). <see cref="Control"/> has no default cell, so it always takes the strongest rule of the place.</summary>
public static class ZoneIds
{
    public const string Chat = "chat";
    public const string Memory = "memory";
    public const string Jobs = "jobs";
    public const string Accounts = "accounts";
    public const string Cards = "cards";
    public const string Rules = "rules";
    public const string Control = "control";

    public static IReadOnlyList<string> All { get; } = [Chat, Memory, Jobs, Accounts, Cards, Rules, Control];
}

/// <summary>What a proof was taken for: <c>Operation</c> = the one text of the call; <c>Request</c> = the text binds the whole HTTP request, set only by the owner route filter.</summary>
public enum GrantCoverage
{
    Operation,
    Request,
}

public enum ZoneOperation
{
    Read,
    Write,
    Use,
    CreateBinding,
    Reveal,
    Pay,
    CreateOrWidenMandate,
    Tighten,
    Loosen,
}

/// <summary>The zero value is the safe one: an unset or undefined enforcement is never the weaker <see cref="Shadow"/>.</summary>
public enum TrustEnforcement
{
    Enforce = 0,
    Shadow = 1,
}

/// <summary>The zero value is the strictest: an unset requirement asks the phone, it never opens.</summary>
public enum RequirementKind
{
    PhoneApproval = 0,
    Proof = 1,
    None = 2,
}

/// <summary>
/// The zero value is the longest wait. <see cref="Standard"/> is the "loosen" row of section 10. Never order two rules by their
/// position in this enum: compare effective durations (<see cref="DelayPolicy"/>).
/// </summary>
public enum DelayRule
{
    TwentyFourHours = 0,
    Standard = 1,
    OneHour = 2,
    None = 3,
}

public enum ScopeExemption
{
    None = 0,
    InsideBinding,
    InsideMandate,
}

/// <summary>
/// What a zone cell asks. <paramref name="Exemption"/> other than None: inside the binding or mandate this cell applies, outside it
/// <paramref name="OutsideScope"/> (required) applies.
/// </summary>
public sealed record ZoneRequirement(
    RequirementKind Kind,
    TrustLevel MinLevel,
    IReadOnlyList<FactorSet> AnyOf,
    bool OperationSignature,
    bool Notify,
    DelayRule Delay,
    ScopeExemption Exemption = ScopeExemption.None,
    ZoneRequirement? OutsideScope = null);

public sealed record ZoneCell(string Zone, Place Place, ZoneOperation Op, ZoneRequirement Requirement);

public sealed record PendingRequest(string Kind, string Summary, string PayloadJson);

/// <summary>
/// What a caller knows about the operation. There is no boolean scope flag: <c>BindingId</c> (accounts Use only) and <c>MandateId</c>
/// (cards Pay only) are resolved by <c>ZoneAuthorizer</c> with the vault (TRUST9). The proof is compared by hash and never trusted for its place or session.
/// <c>Coverage</c> is <c>Request</c> only for the owner route filter, whose text binds method, route schema, route values, query and body of the whole request: its grant then also serves
/// the other texts and equal or weaker cells the same request meets later (the gate), never an in-scope call.
/// </summary>
public sealed record AuthorizationContext(string TransactionText, DateTimeOffset Now, string? BindingId = null, string? MandateId = null, OperationProof? Proof = null, PendingRequest? Pending = null, GrantCoverage Coverage = GrantCoverage.Operation);

/// <summary>The outcome of a zone check. There is deliberately no "closed" case (V7).</summary>
public abstract record ZoneDecision
{
    private ZoneDecision()
    {
    }

    public sealed record Allowed(bool Notify) : ZoneDecision;

    public sealed record NeedsProof(IReadOnlyList<FactorSet> AnyOf, TrustLevel MinLevel, string TransactionText, bool OperationSignature, bool Notify) : ZoneDecision;

    public sealed record PhoneApproval(string TransactionText, bool Notify) : ZoneDecision;

    public sealed record Delayed(TimeSpan Wait, DateTimeOffset Until, bool Notify, string? PendingId) : ZoneDecision;
}
