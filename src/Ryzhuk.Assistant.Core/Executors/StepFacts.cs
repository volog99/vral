using System.Globalization;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.Executors;

/// <summary>
/// What the caller knows about the trust of one executor step (SEC1 Rule of Two): the declared taint and the trust label of each
/// named argument. Names and labels only, never values. It travels inside the approval payload and is covered by the binding hash,
/// so an approval granted for one set of facts cannot run a step with other facts.
/// </summary>
public sealed record StepFacts(StepTaint Taint = StepTaint.None, IReadOnlyList<LabeledArgument>? Arguments = null)
{
    public const int MaxArguments = 64;
    public const int MaxNameLength = 128;

    private const StepTaint AllTaint = StepTaint.PrivateData | StepTaint.UntrustedInput | StepTaint.ExternalEffect;

    /// <summary>True when the facts add nothing to a step without facts (so a legacy approval hashes as before).</summary>
    public bool IsEmpty => Taint == StepTaint.None && (Arguments is null || Arguments.Count == 0);

    /// <summary>False for undefined taint bits, an undefined label, a missing, blank, over-long or control-character name, or too many arguments.</summary>
    public static bool IsValid(StepFacts? facts)
    {
        if (facts is null)
        {
            return true;
        }

        if ((facts.Taint & ~AllTaint) != 0)
        {
            return false;
        }

        if (facts.Arguments is null)
        {
            return true;
        }

        if (facts.Arguments.Count > MaxArguments)
        {
            return false;
        }

        return facts.Arguments.All(argument => argument is { Name: { Length: > 0 and <= MaxNameLength } name }
            && !string.IsNullOrWhiteSpace(name)
            && !name.Any(char.IsControl)
            && Enum.IsDefined(argument.Label));
    }

    /// <summary>
    /// Canonical text of the facts for a binding hash: taint bits, then each argument as length-prefixed name plus label, so no name can
    /// shift into its neighbour. Empty for empty facts (null and empty hash alike).
    /// </summary>
    public static string Canonical(StepFacts? facts)
    {
        if (facts is null || facts.IsEmpty)
        {
            return "";
        }

        var text = new System.Text.StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"\nfacts:{(int)facts.Taint}");
        foreach (var argument in facts.Arguments ?? [])
        {
            text.Append(CultureInfo.InvariantCulture, $"\n{argument.Name.Length}:{argument.Name}:{(int)argument.Label}");
        }

        return text.ToString();
    }
}
