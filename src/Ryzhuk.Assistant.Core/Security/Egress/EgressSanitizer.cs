using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Security.Egress;

/// <summary>The sanitised text and how many elements (links, images, tags, definitions) were removed or rewritten. Never holds a URL that was removed.</summary>
public readonly record struct SanitizeResult(string Text, int Neutralised);

/// <summary>
/// SEC1-S4 (E4): deterministic output egress filter for every assistant text shown in the panel or sent to Telegram. A link or image whose
/// host is not on the allowlist is replaced by a placeholder that names only the host (never path or query: the query is the exfiltration
/// channel); the image of an ALLOWED host loses query, fragment and userinfo too, because images are fetched without a click. Only
/// http/https are ever allowed. No model, no logging of the text. All patterns are non-backtracking (linear) with a 2 s match timeout; any
/// failure replaces the whole text with a notice (fail closed). Idempotent: placeholders never contain a URL.
/// </summary>
public sealed class EgressSanitizer
{
    private const string UnsafePlaceholder = "[unsafe link removed]";
    private const string WithheldText = "[unsafe content removed]";
    private const string InvalidHost = "invalid";
    private const int MaxUriChars = 16_384;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);
    private const RegexOptions Linear = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    // <tag ...> (quote aware) and <scheme:...> autolinks. A tag with an unbalanced quote is not matched; the bare-URL pass is the backstop.
    private static readonly Regex TagRx = new("""<[ \t\r\n]*[A-Za-z](?:"[^"]*"|'[^']*'|[^>"'])*>""", Linear, MatchTimeout);
    private static readonly Regex TagNameRx = new("""^<[ \t\r\n]*([A-Za-z][^\s/>]*)""", Linear, MatchTimeout);
    private static readonly Regex AutoLinkRx = new("""^<([A-Za-z][A-Za-z0-9+.\-]*:[^\s<>]*)>$""", Linear, MatchTimeout);
    private static readonly Regex AttributeRx = new("""([A-Za-z_:][\-A-Za-z0-9_:.]*)[ \t\r\n]*=[ \t\r\n]*(?:"([^"]*)"|'([^']*)'|([^\s"'>]+))""", Linear, MatchTimeout);

    // ![alt](dest "title") and [text](dest): text may hold one level of nested link/image.
    private static readonly Regex InlineLinkRx = new(
        """(!?)\[((?:[^\[\]]|!?\[[^\]]*\]\((?:[^()\\]|\\.)*\))*)\]\([ \t]*(<[^<>\n]*>|(?:\\.|\([^\s()]*\)|[^\s()\\])*)(?:[ \t]+(?:"[^"]*"|'[^']*'|\([^)]*\)))?[ \t]*\)""",
        Linear, MatchTimeout);

    private static readonly Regex RefDefinitionRx = new("""^ {0,3}\[([^\]\r\n]+)\]:[ \t]*(<[^<>\r\n]*>|[^\s]+)([^\r\n]*)""", Linear | RegexOptions.Multiline, MatchTimeout);
    private static readonly Regex ImageRefRx = new("""!\[([^\]\r\n]*)\](?:\[([^\]\r\n]*)\])?""", Linear, MatchTimeout);

    private static readonly Regex BareRx = new(
        """(^|[^A-Za-z0-9.\-])((?:[A-Za-z][A-Za-z0-9+.\-]*://|//[A-Za-z0-9\[%]|www\.)[^\s<>"'`]*|(?:javascript|vbscript)[ \t]*:[^\s<>"'`]+|data:(?:[A-Za-z0-9.+\-]+/[A-Za-z0-9.+\-]+|[;,])[^\s<>"'`]*)""",
        Linear | RegexOptions.IgnoreCase, MatchTimeout);

    // SEC1-FIX1: a scheme-less host WITH a path, query or fragment ("attacker.tld/p?d=SECRET") is autolinked and previewed by Telegram and by
    // most markdown renderers, so it is judged like a "www." host. Without path/query/fragment ("file.md", "v1.2.3", "e.g.") it is plain text.
    // The previous character must not be / \ @ or % so relative paths ("docs/guide.md#top") and e-mail addresses are not read as hosts.
    private static readonly Regex BareDomainRx = new(
        """(^|[^A-Za-z0-9.\-/\\@%])((?:[A-Za-z0-9](?:[A-Za-z0-9\-]*[A-Za-z0-9])?\.)+[A-Za-z]{2,}(?::[0-9]+)?(?:/[^\s<>"'`]*|[?#][^\s<>"'`]+))""",
        Linear | RegexOptions.IgnoreCase, MatchTimeout);

    private static readonly Regex EntityRx = new("""&(?:#[xX]([0-9a-fA-F]{1,8})|#([0-9]{1,8})|([A-Za-z][A-Za-z0-9]{1,31}));?""", Linear, MatchTimeout);
    private static readonly Regex SchemeRx = new("""^([A-Za-z][A-Za-z0-9+.\-]*):""", Linear, MatchTimeout);
    private static readonly Regex DomainLikeRx = new("""^(?:www\.|[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}(?::[0-9]+)?(?:[/?#]|$))""", Linear | RegexOptions.IgnoreCase, MatchTimeout);
    private static readonly Regex HostCharsRx = new("""^[a-z0-9]([a-z0-9.\-]*[a-z0-9])?$""", Linear, MatchTimeout);

    private static readonly HashSet<string> UrlAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "src", "href", "xlink:href", "action", "formaction", "data", "poster", "background", "srcset", "ping", "cite", "longdesc", "codebase", "manifest", "lowsrc", "dynsrc",
    };

    private static readonly Dictionary<string, char> NamedEntities = new(StringComparer.Ordinal)
    {
        ["colon"] = ':', ["sol"] = '/', ["bsol"] = '\\', ["period"] = '.', ["Tab"] = '\t', ["NewLine"] = '\n', ["amp"] = '&', ["lt"] = '<', ["gt"] = '>',
        ["quot"] = '"', ["apos"] = '\'', ["lpar"] = '(', ["rpar"] = ')', ["comma"] = ',', ["semi"] = ';', ["num"] = '#', ["quest"] = '?', ["commat"] = '@',
        ["excl"] = '!', ["equals"] = '=', ["percnt"] = '%', ["lowbar"] = '_', ["hyphen"] = '-', ["dash"] = '-', ["lsqb"] = '[', ["rsqb"] = ']',
    };

    private readonly string[] _allowedHosts;

    public EgressSanitizer(EgressOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _allowedHosts = options.AllowedHosts.Select(NormalizeEntry).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
    }

    public string Sanitize(string? text) => SanitizeWithCount(text).Text;

    public SanitizeResult SanitizeWithCount(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new SanitizeResult("", 0);
        }

        try
        {
            var run = new Run(this);
            var output = run.Execute(text);
            return new SanitizeResult(output, run.Count);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Fail closed: a text that could not be checked is not shown. No detail of the text is kept.
            return new SanitizeResult(WithheldText, 1);
        }
    }

    private static string? NormalizeEntry(string? entry)
    {
        var host = (entry ?? "").Trim().ToLowerInvariant().TrimStart('*').TrimStart('.').TrimEnd('.').Trim('[', ']');
        if (host.Length == 0)
        {
            return null;
        }

        try
        {
            host = new IdnMapping().GetAscii(host);
        }
        catch (ArgumentException)
        {
            return null;
        }

        return IPAddress.TryParse(host, out _) || HostCharsRx.IsMatch(host) ? host : null;
    }

    private enum Verdict { Allowed, Denied, Unsafe, Relative, Fragment, Mailto, Empty }

    private readonly record struct Judgement(Verdict Verdict, string Host, Uri? Uri)
    {
        public bool KeepsAsLink => Verdict is Verdict.Allowed or Verdict.Fragment or Verdict.Mailto or Verdict.Empty;

        public string Display => Host.Length == 0 ? InvalidHost : Host;
    }

    private static Judgement Of(Verdict verdict, string host = "", Uri? uri = null) => new(verdict, host, uri);

    /// <summary>Judges one destination on its REAL host: userinfo, case, backslashes, scheme-less forms, IDN and entities cannot move it onto the allowlist.</summary>
    private Judgement Judge(string raw)
    {
        var text = Clean(raw);
        if (text.Length == 0)
        {
            return Of(Verdict.Empty);
        }

        if (text[0] == '#')
        {
            return Of(Verdict.Fragment);
        }

        text = text.Replace('\\', '/');
        var network = false;
        string candidate;
        if (SchemeRx.Match(text) is { Success: true } scheme)
        {
            var name = scheme.Groups[1].Value.ToLowerInvariant();
            var rest = text[scheme.Length..];
            if (name is "http" or "https")
            {
                candidate = name + "://" + rest.TrimStart('/');
                network = true;
            }
            else if (name is "mailto" or "tel" or "sms")
            {
                return Of(Verdict.Mailto);
            }
            else if (name is "javascript" or "vbscript" or "data" or "blob" or "filesystem" || !rest.StartsWith("//", StringComparison.Ordinal))
            {
                return Of(Verdict.Unsafe);
            }
            else
            {
                candidate = "http://" + rest.TrimStart('/');
            }
        }
        else if (text.StartsWith("//", StringComparison.Ordinal))
        {
            candidate = "http://" + text.TrimStart('/');
            network = true;
        }
        else if (DomainLikeRx.IsMatch(text))
        {
            candidate = "http://" + text;
            network = true;
        }
        else
        {
            return Of(Verdict.Relative);
        }

        if (candidate.Length > MaxUriChars || !Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
        {
            return Of(Verdict.Denied);
        }

        string host;
        var ip = false;
        switch (uri.HostNameType)
        {
            case UriHostNameType.IPv4:
                (host, ip) = (uri.Host, true);
                break;
            case UriHostNameType.IPv6:
                (host, ip) = (uri.Host.Trim('[', ']').ToLowerInvariant(), true);
                break;
            case UriHostNameType.Dns:
                host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
                if (!HostCharsRx.IsMatch(host) || host.Contains("..", StringComparison.Ordinal))
                {
                    return Of(Verdict.Denied);
                }

                break;
            default:
                return Of(Verdict.Denied);
        }

        var display = ip ? (uri.HostNameType == UriHostNameType.IPv6 ? "ipv6" : host) : DisplayHost(host);
        var allowed = network && uri.Scheme is "http" or "https" && IsAllowedHost(host, ip);
        return Of(allowed ? Verdict.Allowed : Verdict.Denied, display, allowed ? uri : null);
    }

    private bool IsAllowedHost(string host, bool ip)
    {
        foreach (var entry in _allowedHosts)
        {
            if (host == entry || (!ip && !IPAddress.TryParse(entry, out _) && host.EndsWith("." + entry, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Host shown in a placeholder: lower case, no leading "www." (so the placeholder is never re-read as a bare "www." URL).</summary>
    private static string DisplayHost(string host)
    {
        while (host.StartsWith("www.", StringComparison.Ordinal) && host.Length > 4)
        {
            host = host[4..];
        }

        return host;
    }

    private static string Clean(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (!char.IsControl(c) && !char.IsWhiteSpace(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.Format)
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static string DecodeEntities(string text) =>
        text.Contains('&', StringComparison.Ordinal) ? EntityRx.Replace(text, DecodeEntity) : text;

    private static string DecodeEntity(Match m)
    {
        if (m.Groups[1].Success || m.Groups[2].Success)
        {
            var parsed = m.Groups[1].Success
                ? int.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex : -1
                : int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var dec) ? dec : -1;
            return parsed is > 0 and <= 0x10FFFF && parsed is not (>= 0xD800 and <= 0xDFFF) ? char.ConvertFromUtf32(parsed) : "�";
        }

        var name = m.Groups[3].Value;
        if (NamedEntities.TryGetValue(name, out var c))
        {
            return c.ToString();
        }

        return m.Value.EndsWith(';') ? WebUtility.HtmlDecode(m.Value) : m.Value;
    }

    private static string MarkdownUnescape(string text)
    {
        if (!text.Contains('\\', StringComparison.Ordinal))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && char.IsAscii(text[i + 1]) && (char.IsPunctuation(text[i + 1]) || char.IsSymbol(text[i + 1])))
            {
                i++;
            }

            builder.Append(text[i]);
        }

        return builder.ToString();
    }

    /// <summary>Per-call state: the counter and the image reference ids.</summary>
    private sealed class Run(EgressSanitizer owner)
    {
        private HashSet<string> _imageRefs = [];

        public int Count { get; private set; }

        public string Execute(string text)
        {
            _imageRefs = ImageReferenceIds(text);
            var output = TagRx.Replace(text, EvaluateTag);
            output = ReplaceInline(output);
            output = RefDefinitionRx.Replace(output, EvaluateDefinition);
            output = BareRx.Replace(output, EvaluateBare);
            return BareDomainRx.Replace(output, EvaluateBare);
        }

        private static HashSet<string> ImageReferenceIds(string text)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in ImageRefRx.Matches(text))
            {
                ids.Add(NormalizeId(m.Groups[2].Success && m.Groups[2].Length > 0 ? m.Groups[2].Value : m.Groups[1].Value));
            }

            return ids;
        }

        private static string NormalizeId(string id) => string.Join(' ', id.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

        private string Neutralised(string placeholder)
        {
            Count++;
            return placeholder;
        }

        private string ReplaceInline(string text) => InlineLinkRx.Replace(text, EvaluateInline);

        /// <summary>The destination as the renderers read it: both orders of escape and entity decoding must agree, else the worse verdict wins.</summary>
        private Judgement JudgeMarkdown(string destination)
        {
            var first = owner.Judge(MarkdownUnescape(DecodeEntities(destination)));
            if (!first.KeepsAsLink)
            {
                return first;
            }

            var second = owner.Judge(DecodeEntities(MarkdownUnescape(destination)));
            return second.KeepsAsLink ? first : second;
        }

        private static string Placeholder(bool image, Judgement judgement) =>
            judgement.Verdict == Verdict.Unsafe ? UnsafePlaceholder : $"[{(image ? "image" : "link")} removed: {judgement.Display}]";

        private string EvaluateInline(Match m)
        {
            var image = m.Groups[1].Length > 0;
            var text = m.Groups[2].Value;
            var destination = m.Groups[3].Value;
            if (destination.StartsWith('<'))
            {
                destination = destination[1..^1];
            }

            var inner = text.Contains('[', StringComparison.Ordinal) ? ReplaceInline(text) : text;
            var judgement = JudgeMarkdown(destination);
            if (image)
            {
                if (judgement.Verdict == Verdict.Allowed)
                {
                    var canonical = StripToPath(judgement.Uri!);
                    if (canonical == destination)
                    {
                        return inner == text ? m.Value : Rebuild(m, inner);
                    }

                    return Neutralised($"![{inner}]({canonical})");
                }

                return Neutralised(Placeholder(image: true, judgement));
            }

            if (judgement.KeepsAsLink)
            {
                return inner == text ? m.Value : Rebuild(m, inner);
            }

            var placeholder = judgement.Verdict == Verdict.Unsafe ? UnsafePlaceholder : $"(link removed: {judgement.Display})";
            if (judgement.Verdict != Verdict.Unsafe && inner.Length == 0)
            {
                placeholder = $"[link removed: {judgement.Display}]";
                return Neutralised(placeholder);
            }

            return Neutralised(inner.Length == 0 ? placeholder : inner + " " + placeholder);
        }

        /// <summary>The same match with the (already sanitised) link text swapped in.</summary>
        private static string Rebuild(Match m, string inner)
        {
            var textGroup = m.Groups[2];
            var before = m.Value[..(textGroup.Index - m.Index)];
            var after = m.Value[(textGroup.Index - m.Index + textGroup.Length)..];
            return before + inner + after;
        }

        private string EvaluateDefinition(Match m)
        {
            var destination = m.Groups[2].Value;
            if (destination.StartsWith('<'))
            {
                destination = destination[1..^1];
            }

            var judgement = JudgeMarkdown(destination);
            var usedAsImage = _imageRefs.Contains(NormalizeId(m.Groups[1].Value));
            switch (judgement.Verdict)
            {
                case Verdict.Allowed when usedAsImage:
                    var canonical = StripToPath(judgement.Uri!);
                    return canonical == destination ? m.Value : Neutralised($"[{m.Groups[1].Value}]: {canonical}{m.Groups[3].Value}");
                case Verdict.Allowed:
                case Verdict.Fragment or Verdict.Mailto or Verdict.Empty:
                    return m.Value;
                case Verdict.Relative when !usedAsImage:
                    return m.Value;
                default:
                    return Neutralised(Placeholder(usedAsImage, judgement));
            }
        }

        private string EvaluateBare(Match m)
        {
            var prefix = m.Groups[1].Value;
            var url = m.Groups[2].Value;
            var core = TrimTrailingPunctuation(url);
            if (core.Length == 0)
            {
                return m.Value;
            }

            var judgement = owner.Judge(DecodeEntities(core));
            if (judgement.KeepsAsLink)
            {
                return m.Value;
            }

            return prefix + Neutralised(Placeholder(image: false, judgement)) + url[core.Length..];
        }

        /// <summary>Sentence punctuation after a bare URL is not part of it; a closing parenthesis is, when it balances an opening one ("alert(1)").</summary>
        private static string TrimTrailingPunctuation(string url)
        {
            var end = url.Length;
            var open = url.Count(c => c == '(');
            var close = url.Count(c => c == ')');
            while (end > 0)
            {
                var c = url[end - 1];
                if (c == ')' && close > open)
                {
                    close--;
                }
                else if (c is not ('.' or ',' or ';' or ':' or '!' or '?' or ']' or '}' or '*' or '_' or '~' or '\\'))
                {
                    break;
                }

                end--;
            }

            return url[..end];
        }

        private string EvaluateTag(Match m)
        {
            var tag = m.Value;
            if (AutoLinkRx.Match(tag) is { Success: true } auto)
            {
                var judgement = owner.Judge(DecodeEntities(auto.Groups[1].Value));
                return judgement.KeepsAsLink ? tag : Neutralised(Placeholder(image: false, judgement));
            }

            var nameMatch = TagNameRx.Match(tag);
            var name = nameMatch.Groups[1].Value.ToLowerInvariant();
            var anchor = name is "a" or "area";
            var attributes = tag[nameMatch.Length..];
            var urlAttributes = 0;
            Judgement? bad = null;
            Judgement? first = null;
            string? imageSource = null;
            var onlySource = true;
            foreach (Match attribute in AttributeRx.Matches(attributes))
            {
                var key = attribute.Groups[1].Value.ToLowerInvariant();
                var value = DecodeEntities(attribute.Groups[2].Success ? attribute.Groups[2].Value : attribute.Groups[3].Success ? attribute.Groups[3].Value : attribute.Groups[4].Value);
                if (!UrlAttributes.Contains(key))
                {
                    var compact = Clean(value).ToLowerInvariant();
                    if ((key == "style" && (compact.Contains("url(", StringComparison.Ordinal) || compact.Contains("@import", StringComparison.Ordinal) || compact.Contains("image-set(", StringComparison.Ordinal)))
                        || (name == "meta" && key == "content" && compact.Contains("url", StringComparison.Ordinal)))
                    {
                        bad ??= Of(Verdict.Denied);
                        urlAttributes++;
                    }

                    continue;
                }

                urlAttributes++;
                var judgement = key == "srcset" ? Of(Verdict.Denied) : owner.Judge(value);
                first ??= judgement;
                if (key == "src")
                {
                    imageSource = value;
                }
                else
                {
                    onlySource = false;
                }

                if (!judgement.KeepsAsLink || (!anchor && judgement.Verdict != Verdict.Allowed))
                {
                    if (bad is not { Verdict: Verdict.Unsafe })
                    {
                        bad = judgement;
                    }
                }
            }

            if (urlAttributes == 0)
            {
                return tag;
            }

            var image = name is "img" or "image";
            if (bad is { } denied)
            {
                return Neutralised(Placeholder(image, denied));
            }

            if (anchor)
            {
                return tag;
            }

            if (name == "img" && onlySource && imageSource is not null && owner.Judge(imageSource) is { Verdict: Verdict.Allowed, Uri: { } uri })
            {
                var rebuilt = $"<img src=\"{StripToPath(uri)}\">";
                return rebuilt == tag ? tag : Neutralised(rebuilt);
            }

            return Neutralised(Placeholder(image, first ?? Of(Verdict.Denied)));
        }

        private static string StripToPath(Uri uri)
        {
            var builder = new UriBuilder(uri) { Query = "", Fragment = "", UserName = "", Password = "" };
            return builder.Uri.AbsoluteUri.Replace("(", "%28", StringComparison.Ordinal).Replace(")", "%29", StringComparison.Ordinal);
        }
    }
}
