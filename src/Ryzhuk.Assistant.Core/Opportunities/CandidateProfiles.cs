using System.Text.Json;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Opportunities;

/// <summary>
/// SCORE1: where the risk profile of a category comes from. The owner writes <c>candidate-profiles.json</c> in the data directory:
/// <c>{"profiles":{"service":{"taint":"none","class":"read","destination":"local","reversible":true,"scope":"none","approval_steps":1}}}</c>.
/// A category without an entry has no profile (its data and ops risk are then not computable: the card is never ready); a missing file means no
/// profiles at all. A file that is unreadable, oversized or not the expected shape fails closed: no profile for any category. Values are not
/// checked here: an unrecognised word makes the dependent evaluation not computable (<see cref="CandidateCardEvaluator"/>).
/// </summary>
public class CandidateProfileSource(AssistantDataPaths? paths = null)
{
    public const string FileName = "candidate-profiles.json";
    private const int MaxBytes = 16 * 1024;

    /// <summary>The profile of each category, or null when the file cannot be trusted (read it again later).</summary>
    public virtual IReadOnlyDictionary<string, CandidateRiskProfile>? Resolve()
    {
        var profiles = new Dictionary<string, CandidateRiskProfile>(StringComparer.Ordinal);
        if (paths is null)
        {
            return profiles;
        }

        var path = Path.Combine(paths.RootDirectory, FileName);
        try
        {
            if (!File.Exists(path))
            {
                return profiles;
            }

            if (new FileInfo(path).Length > MaxBytes)
            {
                return null;
            }

            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("profiles", out var list) || list.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var entry in list.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.Object)
                {
                    return null;
                }

                profiles[entry.Name] = new CandidateRiskProfile(
                    Text(entry.Value, "taint"),
                    Text(entry.Value, "class"),
                    Text(entry.Value, "destination"),
                    entry.Value.TryGetProperty("reversible", out var reversible) && reversible.ValueKind == JsonValueKind.True,
                    Text(entry.Value, "scope"),
                    entry.Value.TryGetProperty("approval_steps", out var steps) && steps.ValueKind == JsonValueKind.Number && steps.TryGetInt32(out var count) ? count : -1);
            }

            return profiles;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
}

/// <summary>
/// SCORE1: the reads one request needs, taken once. A list of N candidates reads the config file, the profile file and the outcome history of each
/// category a single time instead of N times. A session lives for one request and is not shared between threads.
/// </summary>
public sealed class CardSession
{
    internal CandidateCardConfigResult? Config { get; set; }

    internal bool ProfilesRead { get; set; }

    internal IReadOnlyDictionary<string, CandidateRiskProfile>? Profiles { get; set; }

    internal Dictionary<string, OutcomeHistory?> Outcomes { get; } = new(StringComparer.Ordinal);
}
