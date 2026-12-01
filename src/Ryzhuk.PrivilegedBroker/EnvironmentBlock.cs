using System.Globalization;
using System.Text;

namespace Ryzhuk.PrivilegedBroker;

/// <summary>
/// The environment of the Core the Broker starts (DEC-036): a closed list, never a filtered copy. Only the pinned data
/// root and port plus <see cref="SystemVariables"/> taken from the Broker's own environment; every other name (runtime
/// knobs such as <c>DOTNET_STARTUP_HOOKS</c>, <c>COMPlus_*</c>, <c>CORECLR_*</c>, <c>COREHOST_*</c>, PATH) is absent.
/// </summary>
public static class EnvironmentBlock
{
    public const string DataRootVariable = "RYZHUK_ASSISTANT_DATA";
    public const string PortVariable = "RYZHUK_ASSISTANT_PORT";

    /// <summary>Machine-wide values only; nothing a runtime host or loader reads as a code path.</summary>
    public static readonly IReadOnlyList<string> SystemVariables =
        ["SystemRoot", "windir", "SystemDrive", "ProgramData", "ProgramFiles", "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE", "OS"];

    /// <summary>
    /// The child's variables, sorted by name. A system name repeated in <paramref name="source"/> (case-insensitive) or
    /// with an empty or control-character value is left out; null when a pinned value carries a control character
    /// (a NUL would end the entry and start a new variable in the native block).
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>>? Build(PinnedClientConfig config, IEnumerable<KeyValuePair<string, string>> source)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(source);
        if (!IsCleanValue(config.DataRoot) || config.Port is < 1 or > 65535)
        {
            return null;
        }

        var entries = source.ToList();
        var block = new List<KeyValuePair<string, string>>
        {
            new(DataRootVariable, config.DataRoot),
            new(PortVariable, config.Port.ToString(CultureInfo.InvariantCulture)),
        };
        foreach (var name in SystemVariables)
        {
            var matches = entries.Where(entry => string.Equals(entry.Key, name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 1 && IsCleanValue(matches[0].Value))
            {
                block.Add(new(name, matches[0].Value));
            }
        }

        block.Sort((left, right) => string.Compare(left.Key, right.Key, StringComparison.OrdinalIgnoreCase));
        return block;
    }

    /// <summary>The Unicode block for <c>CreateProcessAsUser</c>: <c>name=value\0</c> per entry, then a final <c>\0</c>.</summary>
    public static string ToNative(IReadOnlyList<KeyValuePair<string, string>> block)
    {
        ArgumentNullException.ThrowIfNull(block);
        var text = new StringBuilder();
        foreach (var entry in block)
        {
            text.Append(entry.Key).Append('=').Append(entry.Value).Append('\0');
        }

        return text.Append('\0').ToString();
    }

    private static bool IsCleanValue(string? value) => !string.IsNullOrEmpty(value) && !value.Any(char.IsControl);
}
