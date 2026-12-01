using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Autonomy;

/// <summary>
/// Deterministic <see cref="CommandRiskFlags"/> for shell text and typed Broker operations (PrivilegedBroker plan T2, spec sec. 3).
/// The lists live in the embedded, grow-only <c>command-risk-patterns.txt</c>. The shell side is a best-effort blocklist
/// (owner 2026-10-27): it can be evaded, there is no allowlist, and the tests measure coverage, not completeness.
/// </summary>
public static class CommandRiskClassifier
{
    /// <summary>Longer shell text is not analysed and fails closed (<see cref="CommandRiskFlags.ReducesSecurity"/>, DEC-036 point 3).</summary>
    internal const int MaxShellTextChars = 64 * 1024;

    private const int MaxDepth = 4;
    private const int MaxPathPasses = 32;
    private const string ResourceName = "Ryzhuk.Assistant.Core.Autonomy.command-risk-patterns.txt";
    private const string EncodedCommandSwitch = "encodedcommand";
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    // The retry after a first timeout: a scheduler stall is not a ReDoS, so it gets a budget no stall reaches before failing closed.
    private static readonly TimeSpan PatientTimeout = TimeSpan.FromSeconds(2);
    private static readonly ConcurrentDictionary<Regex, Regex> PatientTwins = new();

    /// <summary>
    /// What a regex timeout (or any text we could not analyse in time) yields: both flags, never fewer than a clean read would give,
    /// so load on the machine can only make the owner decide more often, never less (CMDRISKLOAD1).
    /// </summary>
    internal const CommandRiskFlags MostRestrictive = CommandRiskFlags.ReducesSecurity | CommandRiskFlags.DeletesPersonalData;

    private const string NoNonBacktracking = "NonBacktracking does not support lookarounds or backreferences; the timeout stays as the ReDoS guard and fails closed";
    private const string DifferentSpan = "NonBacktracking is accepted but matches a longer span than the backtracking engine (lazy loop: it extends to the last /c|/k|/r reachable through slash tokens, so Replace would drop statements); the timeout stays and fails closed";

    // Every fixed regex, in declaration order (the list patterns are added by AllRegexes): the inventory the tests check.
    private static readonly List<(string Name, Regex Regex)> Registry = [];
    private static readonly Dictionary<string, string> Justifications = new(StringComparer.Ordinal);
    private static readonly HashSet<string> SpanDiffers = new(StringComparer.Ordinal);

    // A comma may stand for the space: "-ArgumentList '-enc','<b64>'" passes the payload as an array.
    private static readonly Regex EncodedCommand = Fixed("EncodedCommand", @"(?:^|[\s,])(?:--?|/)(e[a-z]*)[\s:,]+([A-Za-z0-9+/=]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex CmdWrapper = Fixed("CmdWrapper", @"\bcmd(\.exe)?(\s+/[a-z]\S*)*?\s*/[ckr]\b", RegexOptions.CultureInvariant, DifferentSpan, spanDiffers: true);
    private static readonly Regex Separators = Fixed("Separators", @"&&|\|\||[;&\r\n]", RegexOptions.CultureInvariant);
    private static readonly Regex Continuation = Fixed("Continuation", @"[`^](\r\n?|\n)", RegexOptions.CultureInvariant);

    // A quoted payload may hold spaces (Convert ignores them); the switch itself may be quoted too.
    private static readonly Regex EncodedQuoted = Fixed("EncodedQuoted", @"(?:^|[\s,])[""']?(?:--?|/)(e[a-z]*)[""']?[\s:,]+[""']([A-Za-z0-9+/=\s]+)[""']", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Comment = Fixed("Comment", @"<#.*?(#>|$)|(^|\s)#.*$", RegexOptions.CultureInvariant);
    private static readonly Regex SplatDefinition = Fixed("SplatDefinition", @"\$(\w+)\s*=\s*@\{([^}]*)\}", RegexOptions.CultureInvariant);
    private static readonly Regex SplatPair = Fixed("SplatPair", @"(?:^|[;\r\n])\s*(\w+)\s*=", RegexOptions.CultureInvariant);
    private static readonly Regex SplatUse = Fixed("SplatUse", @"(?<![\w$])@(\w+)\b", RegexOptions.CultureInvariant, NoNonBacktracking);
    private static readonly Regex RepeatedSeparator = Fixed("RepeatedSeparator", @"([\\/])[\\/]+", RegexOptions.CultureInvariant);

    // Typed-operation argument keys, normalized (lower case, no '_'): the Broker protocol shape, not data.
    private static readonly string[] ServiceKeys = ["name", "service", "servicename"];
    private static readonly string[] StartKeys = ["start", "starttype", "startuptype", "startmode"];
    private static readonly string[] DirectionKeys = ["direction", "dir"];
    private static readonly string[] StateKeys = ["state", "enabled", "enable"];
    private static readonly string[] UserKeys = ["user", "username", "runas", "userid", "principal", "account"];
    private static readonly string[] UpdateKeys = ["action", "mode", "state"];

    private static readonly Lazy<RiskLists> Lists = new(Load);

    /// <summary>Grow-only keys of the embedded list ("kind:id" for regex entries, "kind:value" for the others).</summary>
    internal static IReadOnlySet<string> EntryKeys => Lists.Value.Keys;

    /// <summary>Regex text per "kind:id" key, so the grow-only test also catches a regex narrowed under an unchanged key.</summary>
    internal static IReadOnlyDictionary<string, string> PatternTexts => Lists.Value.PatternTexts;

    /// <summary>Every regex of the classifier by name (fixed ones and the list patterns), for the NonBacktracking inventory test.</summary>
    internal static IReadOnlyList<(string Name, Regex Regex)> AllRegexes => [.. Registry, .. Lists.Value.Patterns.Select(p => (p.Name, p.Regex))];

    /// <summary>Names of the justified regexes that NonBacktracking accepts but matches differently (the second kind of justification).</summary>
    internal static IReadOnlySet<string> SpanDiffersPatterns => SpanDiffers;

    /// <summary>Name and reason of each regex that stays on the backtracking engine with a timeout: unsupported by NonBacktracking, or supported with a different match span.</summary>
    internal static IReadOnlyDictionary<string, string> BacktrackingJustifications =>
        Justifications.Concat(Lists.Value.Patterns.Where(p => p.Reason is not null).Select(p => KeyValuePair.Create(p.Name, p.Reason!))).ToDictionary();

    /// <summary>
    /// Flags for free shell text. Decodes <c>-EncodedCommand</c> (UTF-16LE base64), lower-cases, splits on <c>; &amp;&amp; || | &amp;</c>
    /// and nested <c>cmd /c</c>, resolves aliases and parameter abbreviations, then matches every segment.
    /// Null, empty text and undecodable payloads give <see cref="CommandRiskFlags.None"/>; oversize text, a NUL character,
    /// an encoded switch past the decoding depth fail closed (<see cref="CommandRiskFlags.ReducesSecurity"/>); a regex timeout fails closed
    /// to <see cref="MostRestrictive"/>.
    /// </summary>
    public static CommandRiskFlags Classify(string shellText) => Classify(shellText, null);

    // matchProbe runs before each text is matched; it is the test seam that forces a timeout without sleeping or waiting for load.
    internal static CommandRiskFlags Classify(string shellText, Action? matchProbe)
    {
        if (string.IsNullOrWhiteSpace(shellText))
        {
            return CommandRiskFlags.None;
        }

        // Text we cannot read whole is treated as risky: the owner decides.
        if (shellText.Length > MaxShellTextChars)
        {
            return CommandRiskFlags.ReducesSecurity;
        }

        try
        {
            return ClassifyText(shellText, Lists.Value, 0, matchProbe, patient: false);
        }
        catch (RegexMatchTimeoutException)
        {
            // Once more with a much larger budget: a stall on a loaded machine must not decide the result, a ReDoS still times out.
        }

        try
        {
            return ClassifyText(shellText, Lists.Value, 0, matchProbe, patient: true);
        }
        catch (RegexMatchTimeoutException)
        {
            // Text we could not analyse in time is treated as the riskiest: the owner decides, and load never lowers the flags.
            return MostRestrictive;
        }
    }

    /// <summary>Flags for a typed Broker operation from its named targets (spec sec. 3); names and values compare case-insensitively.</summary>
    public static CommandRiskFlags ClassifyTyped(string operation, IReadOnlyDictionary<string, string> args)
    {
        if (string.IsNullOrWhiteSpace(operation) || args is null)
        {
            return CommandRiskFlags.None;
        }

        var t = Lists.Value.Targets;
        var op = operation.Trim().ToLowerInvariant();
        var reduces = op switch
        {
            "service.stop" => AnyArg(args, ServiceKeys, t["service"]),
            "service.set_start" => AnyArg(args, ServiceKeys, t["service"]) && AnyArg(args, StartKeys, t["service-start-off"]),
            // A missing direction or action counts as the Windows default (inbound, allow): only an explicit outbound or block rule is safe.
            "firewall.add_rule" => (AnyArg(args, DirectionKeys, t["firewall-inbound"]) || !AnyArg(args, DirectionKeys, t["firewall-outbound"]))
                && (AnyArg(args, ["action"], t["firewall-allow"]) || !AnyArg(args, ["action"], t["firewall-block"])),
            "task.create" => AnyArg(args, UserKeys, t["task-user"], stripDomain: true) || AnyArg(args, ["runlevel"], t["task-runlevel"]),
            _ when op.StartsWith("firewall.", StringComparison.Ordinal) =>
                op.Contains("disable", StringComparison.Ordinal) || AnyArg(args, StateKeys, t["firewall-off"]),
            _ when op.StartsWith("windows_update.", StringComparison.Ordinal) =>
                t["update-suspend"].Any(w => op.Contains(w, StringComparison.Ordinal)) || AnyArg(args, UpdateKeys, t["update-suspend"]),
            _ => false,
        };
        return reduces ? CommandRiskFlags.ReducesSecurity : CommandRiskFlags.None;
    }

    private static CommandRiskFlags ClassifyText(string text, RiskLists lists, int depth, Action? matchProbe, bool patient)
    {
        matchProbe?.Invoke();
        // A NUL hides token boundaries (also inside a decoded payload): fail closed.
        if (text.Contains('\0', StringComparison.Ordinal))
        {
            return CommandRiskFlags.ReducesSecurity;
        }

        var flags = CommandRiskFlags.None;
        var escaped = Prepare(text);
        var quoted = DropEscapes(escaped);
        text = StripQuotes(quoted);
        // Base64 is case-sensitive: decode before lower-casing. Also read with grouping blanked ("@('-enc','<b64>')", "-enc ('<b64>')").
        var payloads = EncodedCommand.Matches(text).Concat(EncodedQuoted.Matches(quoted))
            .Concat(EncodedCommand.Matches(Ungroup(text, dollar: false))).Concat(EncodedQuoted.Matches(Ungroup(quoted, dollar: false)))
            .Concat(EncodedCommand.Matches(Ungroup(text, dollar: true))).Concat(EncodedQuoted.Matches(Ungroup(quoted, dollar: true)))
            .Where(m => IsEncodedSwitch(m.Groups[1].Value.ToLowerInvariant()))
            .Select(m => string.Concat(m.Groups[2].Value.Where(c => !char.IsWhiteSpace(c))))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var payload in payloads)
        {
            // An encoded switch past the decoding depth fails closed, like a regex timeout.
            flags |= depth >= MaxDepth ? CommandRiskFlags.ReducesSecurity
                : TryDecode(payload, out var decoded) ? ClassifyText(decoded, lists, depth + 1, matchProbe, patient) : CommandRiskFlags.None;
        }

        // Statements split on every separator, and split only outside quotes ("R&D" is one path): once without escapes, once honouring
        // the backtick (an escaped quote closes nothing), plain and with spaced arguments (quoted or escaped) blanked. The whole text,
        // unsplit, is one more candidate: a split inside a here-string or a "$()" quote cannot cut a target off. Each also without its comment.
        var statements = Separators.Split(Lower(text, patient)).Append(Separators.Replace(Lower(text, patient), " ")).Concat(SplitOutsideQuotes(Lower(quoted, patient), mask: false))
            .Concat(SplitOutsideQuotes(Lower(escaped, patient), mask: false)).Concat(SplitOutsideQuotes(Lower(escaped, patient), mask: true))
            .Concat(SplitOutsideQuotes(Lower(escaped, patient), mask: true).Select(MaskEscapedWhitespace))
            .Select(DropEscapes).Select(StripQuotes);
        var candidates = statements.SelectMany(PipelineCandidates).SelectMany(s => NormalizeSegment(s, lists))
            .SelectMany(s => new[] { s, Comment.Replace(s, " ").Trim() }).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal);
        foreach (var normalized in candidates)
        {
            flags |= lists.Patterns.Where(p => (flags & p.Flag) == 0 && Budget(p.Regex, patient).IsMatch(normalized)).Aggregate(CommandRiskFlags.None, (acc, p) => acc | p.Flag);
        }

        return flags;
    }

    // Line continuations joined, curly quotes read as plain quotes, dash look-alikes as '-' (PowerShell accepts them); escapes kept.
    private static string Prepare(string text) => string.Concat(Continuation.Replace(text, " ")
        .Select(c => c switch
        {
            '–' or '—' or '―' => '-',
            >= '‘' and <= '‛' => '\'',
            >= '“' and <= '„' => '"',
            _ => c,
        }));

    private static string StripQuotes(string text) => string.Concat(text.Where(c => c is not ('"' or '\'')));

    private static string DropEscapes(string text) => string.Concat(text.Where(c => c is not ('^' or '`')));

    private static string Lower(string text, bool patient) => Budget(CmdWrapper, patient).Replace(ExpandSplats(text.ToLowerInvariant(), patient), "\n");

    // "$p=@{A=1; B=2}; Cmd @p" reads as "Cmd -A 1 -B 2"; every definition of a name counts (no last-wins).
    private static string ExpandSplats(string text, bool patient)
    {
        var tables = SplatDefinition.Matches(text).GroupBy(m => m.Groups[1].Value, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => string.Join(' ', g.Select(m => SplatPair.Replace(m.Groups[2].Value, " -$1 "))), StringComparer.Ordinal);
        return tables.Count == 0 ? text : Budget(SplatUse, patient).Replace(text, m => tables.TryGetValue(m.Groups[1].Value, out var p) ? p : m.Value);
    }

    /// <summary>
    /// The regex to run with the given budget: a backtracking regex has a short timeout (ReDoS guard); the retry after a first timeout uses
    /// a twin with a much larger one, so a scheduler stall on a loaded machine almost never decides the result. NonBacktracking regexes have no timeout.
    /// </summary>
    internal static Regex Budget(Regex regex, bool patient) =>
        patient && regex.MatchTimeout != Regex.InfiniteMatchTimeout ? PatientTwins.GetOrAdd(regex, r => new Regex(r.ToString(), r.Options, PatientTimeout)) : regex;

    // A backtick outside single quotes escapes the next character. mask blanks a quoted value holding whitespace: it is one
    // argument, so parameter-like text inside it ("rdp -Direction Outbound") cannot satisfy a negative lookahead.
    private static IEnumerable<string> SplitOutsideQuotes(string text, bool mask)
    {
        var statement = new StringBuilder();
        var value = new StringBuilder();
        var quote = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '`' && quote != '\'' && i + 1 < text.Length)
            {
                (quote == '\0' ? statement : value).Append(c).Append(text[++i]);
            }
            else if (quote != '\0' && c != quote)
            {
                value.Append(c);
            }
            else if (quote != '\0')
            {
                statement.Append(Masked(value, mask)).Append(c);
                value.Clear();
                quote = '\0';
            }
            else if (c is ';' or '&' or '\r' or '\n' || (c == '|' && i + 1 < text.Length && text[i + 1] == '|'))
            {
                yield return statement.ToString();
                statement.Clear();
                i += c == '|' ? 1 : 0;
            }
            else
            {
                quote = c is '"' or '\'' ? c : '\0';
                statement.Append(c);
            }
        }

        yield return statement.Append(Masked(value, mask)).ToString();
    }

    private static string Masked(StringBuilder value, bool mask) =>
        mask && value.ToString().Any(char.IsWhiteSpace) ? "_" : value.ToString();

    // Array and grouping punctuation read as spaces, so a switch or its value inside "@(...)" or "(...)" stays visible (no base64 char is lost).
    // With dollar, "$('<b64>')" opens too; without it, "$" keeps a "$(...)" value from being read as the switch before it.
    private static string Ungroup(string text, bool dollar) =>
        string.Concat(text.Select(c => c is '(' or ')' or '@' or ',' || (dollar && c == '$') ? ' ' : c));

    // A backtick before whitespace ("rdp` -Direction` Outbound") keeps one argument together: the whole token is blanked like a spaced
    // quoted value, so parameter-like text inside it cannot satisfy a negative lookahead. Escapes are still present here.
    // Grouping, block, pipe and comma punctuation also ends a token, so a command glued to it ("b)+(New-...") is never blanked.
    private static string MaskEscapedWhitespace(string statement)
    {
        var result = new StringBuilder();
        var token = new StringBuilder();
        var spaced = false;
        for (var i = 0; i <= statement.Length; i++)
        {
            var c = i < statement.Length ? statement[i] : ' ';
            if (c == '`' && i + 1 < statement.Length)
            {
                spaced |= char.IsWhiteSpace(statement[i + 1]);
                token.Append(c).Append(statement[++i]);
            }
            else if (c is '(' or ')' or '{' or '}' or '|' or ',')
            {
                result.Append(spaced ? "_" : token.ToString()).Append(c);
                token.Clear();
                spaced = false;
            }
            else if (!char.IsWhiteSpace(c))
            {
                token.Append(c);
            }
            else
            {
                result.Append(spaced ? "_" : token.ToString()).Append(c);
                token.Clear();
                spaced = false;
            }
        }

        return result.ToString(0, result.Length - 1);
    }

    // Repeated separators collapsed, "." and ".." resolved; a path that does not settle in bounded passes fails closed.
    private static string NormalizePath(string text)
    {
        for (var pass = 0; pass < MaxPathPasses; pass++)
        {
            var next = ResolveDotSegments(RepeatedSeparator.Replace(text, "$1"));
            if (next == text)
            {
                return text;
            }

            text = next;
        }

        throw new RegexMatchTimeoutException("Path did not settle: " + MaxPathPasses + " passes");
    }

    // "\." segments, "<segment>\.." pairs (a drive "c:" is never popped) and "c:\.." (the root has no parent), in one left-to-right pass.
    // A segment holding ',' '$' or '~' (a list, a variable of unknown depth, a home) is never popped: its ".." stays visible.
    // Plain code instead of a regex (it ran on every candidate, with a timeout): the same results, no clock; the tests compare it with the old pattern.
    internal static string ResolveDotSegments(string text)
    {
        var result = new StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            var end = DotSegmentEnd(text, i);
            if (end > i)
            {
                i = end;
            }
            else
            {
                result.Append(text[i++]);
            }
        }

        return result.ToString();
    }

    private static bool IsSeparator(char c) => c is '\\' or '/';

    // End of a path segment: a separator, whitespace or the end of the text.
    private static bool EndsSegment(string text, int index) => index >= text.Length || IsSeparator(text[index]) || char.IsWhiteSpace(text[index]);

    // \w plus the zero-width joiners the regex word boundary treats as word characters.
    private static bool IsBoundaryWordChar(char c) =>
        char.GetUnicodeCategory(c) is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
            or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.NonSpacingMark or UnicodeCategory.DecimalDigitNumber
            or UnicodeCategory.ConnectorPunctuation || c is '\u200D' or '\u200C';

    // Length-checked end index of the dot-segment match that starts at index, or index when none does.
    private static int DotSegmentEnd(string text, int index)
    {
        var c = text[index];
        if (IsSeparator(c))
        {
            if (index + 1 < text.Length && text[index + 1] == '.' && EndsSegment(text, index + 2))
            {
                return index + 2;
            }

            var afterDrive = index >= 2 && text[index - 1] == ':' && text[index - 2] is >= 'a' and <= 'z' && (index == 2 || !IsBoundaryWordChar(text[index - 3]));
            return afterDrive && index + 2 < text.Length && text[index + 1] == '.' && text[index + 2] == '.' && EndsSegment(text, index + 3) ? index + 3 : index;
        }

        // "<segment>/..": the segment starts the text or follows a separator or whitespace, and is neither "." nor "..".
        if (index > 0 && !IsSeparator(text[index - 1]) && !char.IsWhiteSpace(text[index - 1]))
        {
            return index;
        }

        var end = index;
        while (end < text.Length && !IsSeparator(text[end]) && !char.IsWhiteSpace(text[end]) && text[end] is not (',' or '$' or '~'))
        {
            end++;
        }

        var isDots = end - index is 1 or 2 && text.AsSpan(index, end - index).IndexOfAnyExcept('.') < 0;
        var closes = end > index && end + 2 < text.Length && IsSeparator(text[end]) && text[end + 1] == '.' && text[end + 2] == '.' && EndsSegment(text, end + 3);
        return closes && !isDots && text[end - 1] != ':' ? end + 3 : index;
    }

    private static bool IsEncodedSwitch(string name) => name == "ec" || EncodedCommandSwitch.StartsWith(name, StringComparison.Ordinal);

    // Each stage, the stages reversed ("Get-ChildItem <path> | Remove-Item" is one deletion) and the whole statement (quoted "a|b").
    private static IEnumerable<string> PipelineCandidates(string statement)
    {
        var stages = statement.Split('|');
        return stages.Length == 1 ? stages : stages.Append(string.Join(' ', stages.Reverse())).Append(statement);
    }

    // Matched as written and with paths normalized: normalization can only add a match, never hide a token.
    private static string[] NormalizeSegment(string segment, RiskLists lists)
    {
        var tokens = segment.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i].Trim('(', ')', '@', '&');
            token = token.Contains("${", StringComparison.Ordinal) ? token : token.Trim('{', '}');
            token = token.EndsWith(".exe", StringComparison.Ordinal) ? token[..^4] : token;

            if (lists.Aliases.TryGetValue(token, out var canonical))
            {
                token = canonical;
            }
            else if (token.Length > 1 && token[0] == '-')
            {
                var colon = token.IndexOf(':');
                var name = colon < 0 ? token[1..] : token[1..colon];
                var expanded = lists.Aliases.TryGetValue("-" + name, out var alias) ? alias[1..] : ExpandParameter(name, lists.Parameters);
                token = colon < 0 ? "-" + expanded : "-" + expanded + " " + token[(colon + 1)..];
            }

            tokens[i] = token;
        }

        var joined = string.Join(' ', tokens.Where(t => t.Length > 0));
        return [joined, NormalizePath(joined)];
    }

    private static string ExpandParameter(string prefix, IReadOnlyList<string> parameters)
    {
        // An exact name wins; an ambiguous prefix stays as written, as in PowerShell.
        var matches = parameters.Where(p => p.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        return matches.Count == 1 && !matches.Contains(prefix) ? matches[0] : prefix;
    }

    private static bool TryDecode(string base64, out string decoded)
    {
        var buffer = new byte[(base64.Length * 3 / 4) + 3];
        var ok = Convert.TryFromBase64String(base64, buffer, out var length) && length >= 2;
        decoded = ok ? Encoding.Unicode.GetString(buffer, 0, length - (length % 2)) : "";
        return ok;
    }

    // Every matching key counts (no first-wins), so a duplicate key with different case cannot hide a target.
    private static bool AnyArg(IReadOnlyDictionary<string, string> args, string[] keys, IReadOnlySet<string> values, bool stripDomain = false) =>
        args.Where(kv => kv.Key is not null && kv.Value is not null && keys.Contains(kv.Key.Replace("_", "", StringComparison.Ordinal).Trim().ToLowerInvariant()))
            .Select(kv => kv.Value.Trim().ToLowerInvariant())
            .Any(v => values.Contains(v) || (stripDomain && values.Contains(v[(v.LastIndexOf('\\') + 1)..])));

    private sealed class RiskLists
    {
        public HashSet<string> Keys { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Aliases { get; } = new(StringComparer.Ordinal);
        public List<string> Parameters { get; } = [];
        public List<(string Name, CommandRiskFlags Flag, Regex Regex, string? Reason)> Patterns { get; } = [];
        public Dictionary<string, string> PatternTexts { get; } = new(StringComparer.Ordinal);

        // Named targets of the typed operations, one set per kind of the list file.
        public Dictionary<string, HashSet<string>> Targets { get; } =
            new[] { "service", "service-start-off", "firewall-inbound", "firewall-outbound", "firewall-allow", "firewall-block", "firewall-off", "task-user", "task-runlevel", "update-suspend" }.ToDictionary(k => k, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    // NonBacktracking runs in linear time and ignores the clock, so load cannot change its outcome; a pattern it cannot express
    // (lookaround, backreference) keeps the timeout, and the timeout fails closed in Classify. NotSupported is the only expected failure.
    private static Regex Fixed(string name, string pattern, RegexOptions options, string? reason = null, bool spanDiffers = false)
    {
        var regex = reason is null
            ? new Regex(pattern, options | RegexOptions.NonBacktracking, Regex.InfiniteMatchTimeout)
            : new Regex(pattern, options, RegexTimeout);
        Registry.Add((name, regex));
        if (reason is not null)
        {
            Justifications[name] = reason;
            if (spanDiffers)
            {
                SpanDiffers.Add(name);
            }
        }

        return regex;
    }

    private static (string Name, CommandRiskFlags Flag, Regex Regex, string? Reason) ListPattern(string name, CommandRiskFlags flag, string pattern)
    {
        try
        {
            return (name, flag, new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, Regex.InfiniteMatchTimeout), null);
        }
        catch (NotSupportedException)
        {
            return (name, flag, new Regex(pattern, RegexOptions.CultureInvariant, RegexTimeout), NoNonBacktracking);
        }
    }

    // Fails closed: a missing resource, an unknown kind, a malformed line or a bad regex throws, never yields an empty list.
    private static RiskLists Load()
    {
        using var stream = typeof(CommandRiskClassifier).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("Embedded resource missing: " + ResourceName);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var lists = new RiskLists();
        while (reader.ReadLine() is { } raw)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            var kind = parts[0];
            if (parts.Length < 2 || line.Contains('\0', StringComparison.Ordinal))
            {
                throw new InvalidDataException("Malformed command-risk entry: " + kind);
            }

            var values = line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1..].Select(v => v.ToLowerInvariant()).ToArray();
            var keyed = values;
            switch (kind)
            {
                case "alias" when parts.Length == 3:
                    lists.Aliases[values[0]] = parts[2].Trim().ToLowerInvariant();
                    keyed = values[..1];
                    break;
                case "security" or "delete" when parts.Length == 3:
                    var flag = kind == "security" ? CommandRiskFlags.ReducesSecurity : CommandRiskFlags.DeletesPersonalData;
                    lists.Patterns.Add(ListPattern(kind + ":" + values[0], flag, parts[2].Trim()));
                    lists.PatternTexts[kind + ":" + values[0]] = parts[2].Trim();
                    keyed = values[..1];
                    break;
                case "param":
                    lists.Parameters.AddRange(values);
                    break;
                case var _ when lists.Targets.TryGetValue(kind, out var targets):
                    targets.UnionWith(values);
                    break;
                default:
                    throw new InvalidDataException("Unknown or malformed command-risk entry: " + kind);
            }

            // Regex and alias entries are keyed by their id, list entries by each value.
            lists.Keys.UnionWith(keyed.Select(v => kind + ":" + v));
        }

        if (lists.Patterns.Count == 0 || lists.Aliases.Count == 0 || lists.Parameters.Count == 0 || lists.Targets.Values.Any(t => t.Count == 0))
        {
            throw new InvalidDataException("Command-risk list incomplete: " + ResourceName);
        }

        return lists;
    }
}
