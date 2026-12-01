namespace Ryzhuk.Assistant.Core.Security.Grants;

/// <summary>
/// What one grant allows (SEC1-S3b): one action, optionally one host and one recipient, at most <see cref="MaxAmountEur"/>.
/// <see cref="BindingId"/> ties the grant to the run it was issued for (audit only).
/// </summary>
public sealed record GrantScope(string Action, string? Host, decimal MaxAmountEur, string? Recipient, string BindingId);

/// <summary>What is about to happen, checked against the grant right before the side effect.</summary>
public sealed record GrantUse(string Action, string? Host, decimal AmountEur, string? Recipient);

/// <summary>The answer of <see cref="ActionGrantService.Authorize"/>: allowed, or a stable reason code (never free text).</summary>
public sealed record GrantCheck(bool Allowed, string ReasonCode);

/// <summary>Thrown by the enforcing HTTP decorator when there is no matching grant. Carries a reason code only, never the request.</summary>
public sealed class GrantRequiredException(string reasonCode) : InvalidOperationException("grant required: " + reasonCode)
{
    public string ReasonCode { get; } = reasonCode;
}

/// <summary>
/// The grant of the run that is executing, flowing with the async context. <see cref="Enter"/> restores the previous value on dispose, so a
/// run never sees the grant of another one; a grant is single-use anyway (the service removes it at the first <c>Authorize</c>).
/// </summary>
public static class GrantScopeContext
{
    public static AsyncLocal<string?> CurrentGrantId { get; } = new();

    public static IDisposable Enter(string grantId)
    {
        var previous = CurrentGrantId.Value;
        CurrentGrantId.Value = grantId;
        return new Restore(previous);
    }

    private sealed class Restore(string? previous) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                CurrentGrantId.Value = previous;
            }
        }
    }
}
