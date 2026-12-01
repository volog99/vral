using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.Security.Quarantine;

/// <summary>Raised when a tool argument carries a handle that cannot be resolved safely. Never carries argument or vault text.</summary>
public sealed class QuarantineResolutionException(string message) : Exception(message);

/// <summary>Result of resolving handles at the tool layer: the values to execute with and their trust labels for the PolicyEngine.</summary>
public sealed record ResolvedArguments(IReadOnlyDictionary<string, string> Values, IReadOnlyList<LabeledArgument> Labels)
{
    /// <summary>Count only: argument values may hold quarantined text.</summary>
    public override string ToString() => $"ResolvedArguments(Count={Values.Count})";
}

/// <summary>
/// The only place free quarantined text leaves the vault: an argument that is exactly a handle (bare or
/// <c>&lt;untrusted:HANDLE&gt;</c>) becomes the vault text labelled Untrusted. A handle hidden inside other text,
/// or an unknown/expired one, fails closed.
/// </summary>
public sealed partial class ToolArgumentResolver
{
    private const string Prefix = "<untrusted:";

    [GeneratedRegex("q_[0-9a-f]{16}")]
    private static partial Regex HandleToken();

    public ResolvedArguments Resolve(IReadOnlyDictionary<string, string> args, QuarantinedVault vault)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(vault);
        var values = new Dictionary<string, string>(args.Count, StringComparer.Ordinal);
        var labels = new List<LabeledArgument>(args.Count);
        foreach (var (name, value) in args)
        {
            var handle = WholeValueHandle(value);
            if (handle is not null)
            {
                if (!vault.TryReveal(handle, out var text, out _))
                {
                    throw new QuarantineResolutionException("tool argument references an unknown or expired quarantined handle");
                }

                values[name] = text;
                labels.Add(new LabeledArgument(name, TrustLabel.Untrusted));
                continue;
            }

            if (value.Contains(Prefix, StringComparison.OrdinalIgnoreCase) || HandleToken().IsMatch(value))
            {
                throw new QuarantineResolutionException("tool argument embeds a quarantined handle inside other text");
            }

            values[name] = value;
            labels.Add(new LabeledArgument(name, TrustLabel.Trusted));
        }

        return new ResolvedArguments(values, labels);
    }

    private static string? WholeValueHandle(string value)
    {
        if (QuarantinedVault.IsHandle(value))
        {
            return value;
        }

        if (value.Length > Prefix.Length + 1 && value.StartsWith(Prefix, StringComparison.Ordinal) && value[^1] == '>')
        {
            var inner = value[Prefix.Length..^1];
            return QuarantinedVault.IsHandle(inner) ? inner : null;
        }

        return null;
    }
}
