using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.Security.Quarantine;

/// <summary>Raised when text bound for the planner contains live quarantined text. The message never includes that text.</summary>
public sealed class QuarantineLeakException() : Exception("planner input contains quarantined untrusted text");

/// <summary>Last-line check that no raw quarantined text is about to reach the planner model.</summary>
public static class PlannerLeakGuard
{
    private const int MinTextLength = 6;

    public static bool ContainsRawUntrusted(string plannerText, QuarantinedVault vault)
    {
        ArgumentNullException.ThrowIfNull(plannerText);
        ArgumentNullException.ThrowIfNull(vault);
        // Both sides go through the same comparable form, so a zero-width space, a bidi override, a decomposed accent, or the
        // spotlighting of the outgoing text (private-use characters stripped, delimiter lookalikes defanged) cannot hide a live untrusted text.
        var outgoing = Comparable(plannerText);
        return vault.LiveTexts().Any(t => Comparable(t) is { Length: >= MinTextLength } live && outgoing.Contains(live, StringComparison.OrdinalIgnoreCase));
    }

    // The transformations of UntrustedText.Spotlight (strip invisible, defang delimiters), then the validator's normalisation (NFC, trimmed).
    private static string Comparable(string text) =>
        QuarantineValidator.NormaliseText(UntrustedText.DefangDelimiters(UntrustedText.StripInvisible(text)));

    public static void ThrowIfLeaks(string plannerText, QuarantinedVault vault)
    {
        if (ContainsRawUntrusted(plannerText, vault))
        {
            throw new QuarantineLeakException();
        }
    }
}
