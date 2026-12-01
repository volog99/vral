using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>
/// Redazione dei segreti nell'output dei comandi (T-061 requisito 2: "output con i
/// segreti redatti, stesse regole di secret-patterns.json"). Carica la copia locale
/// del file del sito (<c>Broker/secret-patterns.json</c>, copiata nell'output di
/// build): DICHIARATA copia della fonte <c>docs/contracts/data/secret-patterns.json</c>
/// di www.ryzhukai.net (RFC-010 §4.2) — <see cref="SecretPatternsParityTests"/>
/// verifica l'uguaglianza byte per byte quando quella fonte e' raggiungibile.
/// </summary>
public sealed record RedactionResult(string Text, bool Complete);

public sealed class SecretRedactor
{
    /// <summary>Dimensione di ogni blocco redatto separatamente (T-061 IMPORTANTE I2): un timeout regex (1s per pattern, vedi LoadPatterns) su un blocco isola il danno — solo QUEL blocco e' scartato dal chiamante (<see cref="RedactChunked"/> ritorna <c>Complete=false</c>), non l'intero output.</summary>
    private const int ChunkSize = 65_536;

    /// <summary>A merged run of overlapping matches longer than this (4 MiB) is not chunked: <see cref="RedactChunked"/> fails closed instead of building an unbounded chunk.</summary>
    private const int MaxProtectedSpan = 4 * 1024 * 1024;

    /// <summary>Upper bound on matches tracked while choosing chunk boundaries; beyond it <see cref="RedactChunked"/> fails closed.</summary>
    private const int MaxTrackedMatches = 1_000_000;

    private readonly IReadOnlyList<(string Name, Regex Regex)> _patterns;

    private SecretRedactor(IReadOnlyList<(string, Regex)> patterns)
    {
        _patterns = patterns;
    }

    public static SecretRedactor FromFile(string patternsJsonPath) => new(LoadPatterns(File.ReadAllText(patternsJsonPath)));

    public static SecretRedactor FromJson(string json) => new(LoadPatterns(json));

    public string Redact(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var result = text;
        foreach (var (name, regex) in _patterns)
        {
            result = regex.Replace(result, $"[REDACTED:{name}]");
        }

        return result;
    }

    /// <summary>
    /// Come <see cref="Redact"/>, ma a blocchi (T-061 IMPORTANTE I2, "redazione a
    /// blocchi, RegexMatchTimeoutException catturata"): se un blocco supera il timeout
    /// di un pattern, quel blocco NON e' incluso nel testo risultante (potrebbe
    /// contenere un segreto non redatto — mai restituirlo cosi' com'e') e
    /// <see cref="RedactionResult.Complete"/> torna <c>false</c>, cosi' il chiamante sa
    /// di dover scartare l'intero output invece di fidarsi di un risultato parziale.
    /// Il confine tra due blocchi non taglia mai una corrispondenza (TASK-013a): ogni
    /// pattern e' enumerato UNA volta sull'intero testo, le corrispondenze sovrapposte
    /// sono fuse in intervalli e ogni blocco finisce alla prima posizione >= 64 KiB fuori
    /// da tutti gli intervalli (costo lineare, nessun overlap, nessun testo duplicato).
    /// Fail closed: un timeout durante l'enumerazione, un intervallo protetto oltre
    /// <see cref="MaxProtectedSpan"/> o troppe corrispondenze danno <c>Complete=false</c>
    /// e testo vuoto (nessuna regione non provata pulita viene restituita).
    /// </summary>
    public RedactionResult RedactChunked(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new RedactionResult(text, true);
        }

        List<(int Start, int End)> protectedSpans = [];
        if (text.Length > ChunkSize && !TryCollectProtectedSpans(text, out protectedSpans))
        {
            return new RedactionResult(string.Empty, false);
        }

        var complete = true;
        var builder = new System.Text.StringBuilder(text.Length);
        var offset = 0;
        var spanIndex = 0;
        while (offset < text.Length)
        {
            var cut = NextCut(text.Length, offset, protectedSpans, ref spanIndex);
            var chunk = text.Substring(offset, cut - offset);
            try
            {
                foreach (var (name, regex) in _patterns)
                {
                    chunk = regex.Replace(chunk, $"[REDACTED:{name}]");
                }

                builder.Append(chunk);
            }
            catch (RegexMatchTimeoutException)
            {
                // Boundaries never cut a match, so dropping this chunk leaks nothing from the others.
                complete = false;
            }

            offset = cut;
        }

        return new RedactionResult(builder.ToString(), complete);
    }

    /// <summary>
    /// End (exclusive) of the chunk starting at <paramref name="offset"/>: the first position at or after
    /// <c>offset + ChunkSize</c> that lies outside every protected span. <paramref name="spanIndex"/> only moves forward.
    /// </summary>
    private static int NextCut(int length, int offset, List<(int Start, int End)> spans, ref int spanIndex)
    {
        var target = offset + ChunkSize;
        if (target >= length)
        {
            return length;
        }

        while (spanIndex < spans.Count && spans[spanIndex].End <= target)
        {
            spanIndex++;
        }

        return spanIndex < spans.Count && spans[spanIndex].Start < target ? spans[spanIndex].End : target;
    }

    /// <summary>
    /// Every pattern enumerated once over the whole text; the matches (any pattern) merged into disjoint, sorted spans.
    /// False when a pattern timed out, there are too many matches or a merged span exceeds <see cref="MaxProtectedSpan"/>.
    /// </summary>
    private bool TryCollectProtectedSpans(string text, out List<(int Start, int End)> merged)
    {
        merged = [];
        var spans = new List<(int Start, int End)>();
        try
        {
            foreach (var (_, regex) in _patterns)
            {
                foreach (var match in regex.EnumerateMatches(text))
                {
                    if (match.Length == 0) continue;
                    if (spans.Count >= MaxTrackedMatches) return false;
                    spans.Add((match.Index, match.Index + match.Length));
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }

        spans.Sort(static (x, y) => x.Start != y.Start ? x.Start.CompareTo(y.Start) : x.End.CompareTo(y.End));
        foreach (var span in spans)
        {
            if (merged.Count > 0 && span.Start < merged[^1].End)
            {
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, span.End));
            }
            else
            {
                merged.Add(span);
            }

            if (merged[^1].End - merged[^1].Start > MaxProtectedSpan) return false;
        }

        return true;
    }

    /// <summary>
    /// AUDITFIX2 (A-S05): rules the shared <c>secret-patterns.json</c> (a declared copy of the site file) lacks, tried BEFORE the file's
    /// patterns so that a longer match wins over the bare prefix rule. A Slack token (<c>xox[abposr]-</c>, <c>xapp-</c>) is removed with its
    /// whole body, not only its prefix. The class has no nested quantifier, so matching is linear.
    /// </summary>
    private static readonly (string Name, string Regex)[] LocalPatterns =
    [
        ("slack-token", "xox[abposr]-[A-Za-z0-9-]*"),
        ("slack-token", "xapp-[A-Za-z0-9-]+"),
    ];

    private static IReadOnlyList<(string, Regex)> LoadPatterns(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<(string, Regex)>();
        foreach (var (localName, localRegex) in LocalPatterns)
        {
            list.Add((localName, new Regex(localRegex, RegexOptions.Compiled, TimeSpan.FromSeconds(1))));
        }

        foreach (var entry in doc.RootElement.GetProperty("patterns").EnumerateArray())
        {
            var name = entry.GetProperty("name").GetString() ?? "secret";
            var regexText = entry.GetProperty("regex").GetString() ?? throw new InvalidOperationException("pattern senza regex");
            var ignoreCase = entry.TryGetProperty("ignore_case", out var ic) && ic.GetBoolean();
            var options = RegexOptions.Compiled | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
            list.Add((name, new Regex(regexText, options, TimeSpan.FromSeconds(1))));
        }

        return list;
    }
}
