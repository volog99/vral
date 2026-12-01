namespace Ryzhuk.Assistant.Core.Security.Quarantine;

/// <summary>
/// The planner path's gate: every text about to be sent to a planner/answer model is checked against the live quarantined
/// texts, so raw untrusted text can only reach a model through <see cref="QuarantinedExtractor"/>, never a planner prompt.
/// </summary>
public static class UntrustedTextGate
{
    /// <summary>Throws <see cref="QuarantineLeakException"/> (no text in its message) when any of <paramref name="outgoingTexts"/> holds live quarantined text.</summary>
    public static void ThrowIfLeaks(IEnumerable<string> outgoingTexts, QuarantinedVault vault)
    {
        ArgumentNullException.ThrowIfNull(outgoingTexts);
        ArgumentNullException.ThrowIfNull(vault);
        foreach (var text in outgoingTexts)
        {
            // A null entry is a caller bug; PlannerLeakGuard throws ArgumentNullException on it rather than letting it pass unchecked.
            PlannerLeakGuard.ThrowIfLeaks(text, vault);
        }
    }
}
