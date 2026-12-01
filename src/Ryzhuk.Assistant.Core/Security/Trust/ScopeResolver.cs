namespace Ryzhuk.Assistant.Core.Security.Trust;

public enum ScopeKind
{
    Binding,
    Mandate,
}

/// <summary>
/// The vault side of a scope exemption (sub-plan 4): an active, unexpired binding or mandate whose amount and merchant fit the
/// transaction text. The caller passes an id only; unknown, expired, revoked or mismatching means false.
/// </summary>
public interface IScopeResolver
{
    bool IsInsideActiveScope(ScopeKind kind, string scopeId, string transactionText, DateTimeOffset now);
}

/// <summary>The default until the vault exists: nothing is inside a scope, so no exemption applies.</summary>
public sealed class NoScopeResolver : IScopeResolver
{
    public bool IsInsideActiveScope(ScopeKind kind, string scopeId, string transactionText, DateTimeOffset now) => false;
}
