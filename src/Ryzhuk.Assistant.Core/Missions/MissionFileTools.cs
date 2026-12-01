using System.Globalization;
using System.Text;
using Ryzhuk.Assistant.Core.Broker;

namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>Risolve un percorso (relativo o assoluto) nel percorso REALE da usare per l'I/O; false = fuori scope o negato (es. <c>.git</c>).</summary>
public delegate bool MissionPathResolver(string path, out string resolvedPath);

/// <summary>
/// Operazioni su file di testo degli strumenti di missione (INCARICO MIS): <c>fs.write</c>,
/// <c>fs.read</c> (anche a intervalli) e <c>fs.edit</c> (sostituzione esatta). Ogni metodo
/// riceve il risolutore di percorso del chiamante e NON ne implementa un secondo:
/// <see cref="MissionRunner"/> passa sempre lo stesso <c>IsInMissionScope</c> (worktree
/// isolato: <see cref="TryResolveInWorktree"/> -> <c>PathScope.IsWithin</c>, che nega
/// qualunque componente <c>.git</c>, i percorsi UNC/ADS e i link che escono), e
/// <see cref="Registries.LocalTools"/> passa il proprio <c>IsInScope</c>, lo stesso di
/// <c>fs.write</c> fuori dalle missioni. Pubblica perche' e' usata anche da altri assembly
/// (<c>InternalsVisibleTo</c> esiste solo per <c>Ryzhuk.Assistant.Tests</c>).
/// </summary>
public static class MissionFileTools
{
    /// <summary>Stesso limite di <c>fs.read</c> (e di <c>LocalTools.Read</c>): un file piu' grande non si legge ne' si modifica.</summary>
    public const int MaxFileBytes = 1_000_000;

    /// <summary>Tetto dell'output di <c>fs.read</c> senza intervallo (compatibile con il comportamento precedente).</summary>
    public const int MaxWholeReadChars = 4000;

    /// <summary>Tetti di <c>fs.read</c> a intervallo, per chiamata.</summary>
    public const int MaxRangeLines = 200;

    public const int MaxRangeChars = 12_000;

    /// <summary>QUALFIX1 S6 (R8): tetto di voci restituite da <c>fs.list</c>; oltre, l'output riporta un marcatore esplicito di troncamento.</summary>
    public const int MaxListEntries = 500;

    /// <summary>Elenco di una directory GIA' risolta nello scope (ordinato in modo deterministico), al piu' <see cref="MaxListEntries"/> voci piu' un marcatore "troncato" con il totale.</summary>
    public static string ListDirectory(string resolvedDirectory)
    {
        var names = Directory.EnumerateFileSystemEntries(resolvedDirectory).Select(p => Path.GetFileName(p)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        if (names.Count <= MaxListEntries)
        {
            return string.Join('\n', names);
        }

        return string.Join('\n', names.Take(MaxListEntries)) + "\n" + string.Create(CultureInfo.InvariantCulture, $"... elenco troncato: mostrate {MaxListEntries} voci su {names.Count}");
    }

    private const int BinaryProbeBytes = 8000;
    private const int MaxReportedRanges = 20;

    /// <summary>Scope di un worktree di missione: la stessa verifica di <c>fs.write</c>/<c>fs.read</c> (<c>PathScope.IsWithin</c> con radice e base = worktree).</summary>
    public static bool TryResolveInWorktree(string worktree, string path, out string resolvedPath) =>
        PathScope.IsWithin(worktree, worktree, path, out resolvedPath);

    public static async Task<(bool Ok, string Detail)> WriteAsync(MissionPathResolver resolve, string path, string content, CancellationToken ct)
    {
        if (!resolve(path, out var resolved))
        {
            return (false, OutOfScope(path));
        }

        var directory = Path.GetDirectoryName(resolved);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllTextAsync(resolved, content, ct).ConfigureAwait(false);
        return (true, $"scritti {content.Length} caratteri in {path}");
    }

    /// <summary>
    /// <c>fs.read</c>. Senza <paramref name="startLine"/>/<paramref name="endLine"/>: contenuto
    /// intero come prima (troncato a <see cref="MaxWholeReadChars"/>), con in piu' una nota
    /// quando e' troncato. Con almeno uno dei due: righe numerate (1-based, inclusive),
    /// righe totali del file e indicazione di troncamento, entro <see cref="MaxRangeLines"/>
    /// righe e <see cref="MaxRangeChars"/> caratteri per chiamata.
    /// <paramref name="redact"/>, se presente, maschera i segreti del contenuto letto PRIMA del troncamento (SECFIX1 F7).
    /// </summary>
    public static async Task<(bool Ok, string Detail)> ReadAsync(MissionPathResolver resolve, string path, int? startLine, int? endLine, CancellationToken ct, Func<string, string>? redact = null)
    {
        if (!resolve(path, out var resolved))
        {
            return (false, OutOfScope(path));
        }

        if (!File.Exists(resolved))
        {
            return (false, "file non trovato: " + path);
        }

        var info = new FileInfo(resolved);
        if (info.Length > MaxFileBytes)
        {
            return (false, $"file troppo grande ({info.Length} byte, limite {MaxFileBytes})");
        }

        if (startLine is null && endLine is null)
        {
            var text = await File.ReadAllTextAsync(resolved, ct).ConfigureAwait(false);
            // SECFIX1 F7: redact the WHOLE text before the cut, so a token straddling the truncation point is never kept as a fragment.
            if (redact is not null)
            {
                text = redact(text);
            }

            if (text.Length <= MaxWholeReadChars)
            {
                return (true, text);
            }

            var totalLines = SplitLines(text).Count;
            return (true, text[..MaxWholeReadChars] + "…\n[troncato: mostrati " + MaxWholeReadChars + " caratteri su " + text.Length + ", il file ha " + totalLines + " righe; usa start_line/end_line per leggerlo a intervalli]");
        }

        var bytes = await File.ReadAllBytesAsync(resolved, ct).ConfigureAwait(false);
        if (IsBinary(bytes))
        {
            return (false, "file binario, non leggibile a righe: " + path);
        }

        var lines = SplitLines(Decode(bytes, out _));
        var total = lines.Count;
        var start = startLine ?? 1;
        if (start < 1)
        {
            return (false, "start_line deve essere >= 1");
        }

        if (total == 0)
        {
            return (true, $"{path}: file vuoto (0 righe)");
        }

        if (start > total)
        {
            return (false, $"start_line {start} oltre la fine del file ({total} righe)");
        }

        var requestedEnd = endLine ?? total;
        if (requestedEnd < start)
        {
            return (false, $"end_line ({requestedEnd}) minore di start_line ({start})");
        }

        var end = Math.Min(requestedEnd, total);
        var body = new StringBuilder();
        var lastShown = start - 1;
        var width = end.ToString(CultureInfo.InvariantCulture).Length;
        for (var n = start; n <= end; n++)
        {
            var line = n.ToString(CultureInfo.InvariantCulture).PadLeft(width) + "| " + lines[n - 1] + "\n";
            if (n - start >= MaxRangeLines || body.Length + line.Length > MaxRangeChars)
            {
                if (n > start)
                {
                    break;
                }

                // A single line longer than the whole budget (minified JS/JSON): show its head, never an empty answer to retry.
                line = line[..MaxRangeChars] + $"…[riga troncata a {MaxRangeChars} caratteri]\n";
            }

            body.Append(line);
            lastShown = n;
        }

        var truncated = lastShown < end;
        var header = new StringBuilder();
        header.Append(path).Append(": righe ").Append(start).Append('-').Append(lastShown).Append(" di ").Append(total);
        header.Append(truncated ? " (troncato)" : "").Append('\n');
        if (truncated)
        {
            body.Append("[troncato: limite di ").Append(MaxRangeLines).Append(" righe / ").Append(MaxRangeChars)
                .Append(" caratteri per chiamata; continua con start_line=").Append(lastShown + 1).Append("]\n");
        }

        return (true, header.Append(body).ToString().TrimEnd('\n'));
    }

    /// <summary>
    /// <c>fs.edit</c>: sostituzione esatta (ordinale) di <paramref name="oldStr"/> con
    /// <paramref name="newStr"/>. Senza <paramref name="replaceAll"/> <paramref name="oldStr"/>
    /// deve comparire UNA sola volta, altrimenti errore con il numero di occorrenze e
    /// nessuna scrittura. File inesistente, binario o sopra <see cref="MaxFileBytes"/> =
    /// errore. Il fine riga del file resta quello originale (i <c>\n</c> dei due testi si
    /// adattano a un file CRLF) e il BOM UTF-8, se presente, e' conservato.
    /// </summary>
    public static async Task<(bool Ok, string Detail)> EditAsync(MissionPathResolver resolve, string path, string oldStr, string newStr, bool replaceAll, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(oldStr))
        {
            return (false, "old_str obbligatorio e non vuoto (per creare un file usa fs.write)");
        }

        if (!resolve(path, out var resolved))
        {
            return (false, OutOfScope(path));
        }

        if (!File.Exists(resolved))
        {
            return (false, "file non trovato: " + path + " (per creare un file usa fs.write)");
        }

        var info = new FileInfo(resolved);
        if (info.Length > MaxFileBytes)
        {
            return (false, $"file troppo grande ({info.Length} byte, limite {MaxFileBytes})");
        }

        var bytes = await File.ReadAllBytesAsync(resolved, ct).ConfigureAwait(false);
        if (IsBinary(bytes))
        {
            return (false, "file binario, fs.edit lavora solo su file di testo: " + path);
        }

        // The file is rewritten whole: bytes that are not valid UTF-8 (Windows-1252/Latin-1) would become U+FFFD on disk, so refuse.
        try
        {
            _ = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (ArgumentException)
        {
            return (false, "file non UTF-8 (codifica legacy): fs.edit rifiutato per non corromperne i byte: " + path);
        }

        var text = Decode(bytes, out var hasBom);
        var crlf = text.Contains("\r\n", StringComparison.Ordinal);
        var needle = AdaptLineEndings(oldStr, crlf);
        var replacement = AdaptLineEndings(newStr, crlf);

        var positions = new List<int>();
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
        {
            positions.Add(i);
        }

        if (positions.Count == 0)
        {
            return (false, $"old_str non trovato in {path} (0 occorrenze): rileggi il file con fs.read e copia il testo esatto, spazi e rientri compresi");
        }

        if (positions.Count > 1 && !replaceAll)
        {
            return (false, $"old_str compare {positions.Count} volte in {path}: nessuna modifica. Aggiungi righe di contesto per renderlo unico oppure usa replace_all=true");
        }

        var result = new StringBuilder(text.Length + ((replacement.Length - needle.Length) * positions.Count));
        var ranges = new List<(int From, int To)>();
        var cursor = 0;
        var line = 1;
        foreach (var pos in positions)
        {
            var before = text.AsSpan(cursor, pos - cursor);
            result.Append(before);
            line += before.Count('\n');
            var replacementLines = replacement.AsSpan().Count('\n');
            var endsWithNewline = replacement.EndsWith('\n');
            ranges.Add((line, line + Math.Max(0, replacementLines - (endsWithNewline && replacementLines > 0 ? 1 : 0))));
            result.Append(replacement);
            line += replacementLines;
            cursor = pos + needle.Length;
        }

        result.Append(text.AsSpan(cursor));
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: hasBom);
        var output = encoding.GetPreamble().Concat(encoding.GetBytes(result.ToString())).ToArray();
        await File.WriteAllBytesAsync(resolved, output, ct).ConfigureAwait(false);

        var shown = ranges.Take(MaxReportedRanges).Select(r => r.From == r.To ? r.From.ToString(CultureInfo.InvariantCulture) : $"{r.From}-{r.To}");
        var more = ranges.Count > MaxReportedRanges ? $" (+{ranges.Count - MaxReportedRanges})" : "";
        return (true, $"{path}: sostituite {positions.Count} occorrenze; righe interessate: {string.Join(", ", shown)}{more}");
    }

    private static string OutOfScope(string path) => $"percorso fuori dallo scope della cartella di lavoro della missione: {path}";

    /// <summary>File binario = contiene un byte NUL nei primi <see cref="BinaryProbeBytes"/> byte (stesso criterio di git).</summary>
    public static bool IsBinary(ReadOnlySpan<byte> bytes) => bytes[..Math.Min(bytes.Length, BinaryProbeBytes)].Contains((byte)0);

    private static string Decode(byte[] bytes, out bool hasBom)
    {
        hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        return new UTF8Encoding(false).GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));
    }

    private static string AdaptLineEndings(string value, bool crlf)
    {
        var lf = value.Replace("\r\n", "\n", StringComparison.Ordinal);
        return crlf ? lf.Replace("\n", "\r\n", StringComparison.Ordinal) : lf;
    }

    /// <summary>Righe senza terminatore (<c>\n</c> o <c>\r\n</c>); un terminatore finale non crea una riga vuota in piu'.</summary>
    private static List<string> SplitLines(string text)
    {
        var lines = text.Split('\n').Select(l => l.EndsWith('\r') ? l[..^1] : l).ToList();
        if (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines;
    }
}
