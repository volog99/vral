using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// One synthetic sample per entry of <c>Broker/secret-patterns.json</c> (TASK-013a). Every sample is generated at runtime
/// from fragments (so no literal credential or key block sits in the source for secret scanners) and is exactly the text the
/// pattern matches. The patterns are not sampled generically: each one needs a hand-built sample because the regexes are
/// not invertible; <see cref="SecretPatternRegressionTests"/> fails when a pattern has no sample.
/// </summary>
internal static class SecretPatternSamples
{
    public static string PatternsPath => Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json");

    public static IReadOnlyDictionary<string, string> ByName { get; } = new Dictionary<string, string>
    {
        ["openai-secret-key"] = "sk" + "-" + new string('a', 24),
        ["stripe-secret-key"] = "sk" + "_" + "test" + "_" + new string('b', 14),
        ["google-api-key"] = "AI" + "za" + new string('c', 35),
        ["aws-access-key-id"] = "AK" + "IA" + new string('D', 16),
        ["github-personal-token"] = "gh" + "p_" + new string('e', 32),
        ["github-server-token"] = "gh" + "s_" + new string('f', 32),
        ["github-oauth-token"] = "gh" + "o_" + new string('g', 32),
        ["github-user-token"] = "gh" + "u_" + new string('h', 32),
        ["github-refresh-token"] = "gh" + "r_" + new string('i', 32),
        ["github-fine-grained-pat"] = "github" + "_pat_" + new string('j', 24),
        ["slack-token"] = "xo" + "xb-",
        ["jwt"] = "ey" + "J" + new string('k', 8) + "." + new string('l', 8) + "." + new string('m', 8),
        ["private-key-full-block"] = Pem("RSA", "FAKEBODYLINEONE", "FAKEBODYLINETWO"),
        ["private-key-block"] = PemHeader("EC"),
        ["bearer-token"] = "Bea" + "rer " + new string('n', 20),
        ["secret-assignment"] = "pass" + "word=" + new string('o', 16),
    };

    /// <summary>A PEM-shaped block assembled from fragments; the body is fake text.</summary>
    public static string Pem(string kind, params string[] bodyLines) =>
        string.Join('\n', [PemHeader(kind), .. bodyLines, "-----END " + kind + " PRIVATE" + " KEY-----"]);

    public static string PemHeader(string kind) => "-----BEGIN " + kind + " PRIVATE" + " KEY-----";

    /// <summary>The patterns of the shipped file, in file order, with the compiled regex used to validate each sample.</summary>
    public static IReadOnlyList<(string Name, Regex Regex)> LoadPatterns()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(PatternsPath));
        var list = new List<(string, Regex)>();
        foreach (var entry in doc.RootElement.GetProperty("patterns").EnumerateArray())
        {
            var ignoreCase = entry.TryGetProperty("ignore_case", out var ic) && ic.GetBoolean();
            list.Add((entry.GetProperty("name").GetString()!, new Regex(
                entry.GetProperty("regex").GetString()!,
                ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None,
                TimeSpan.FromSeconds(1))));
        }

        return list;
    }

    public static IEnumerable<object[]> PatternNames() => LoadPatterns().Select(static p => new object[] { p.Name });
}
