using System.Net;

namespace Ryzhuk.Assistant.Core.Opportunities;

/// <summary>
/// The registrable domain of an evidence link (TASK-045e-fix1): two links count as independent evidence only when they differ here, so
/// <c>a.x.com</c>, <c>b.x.com</c>, <c>x.com</c> and <c>www.x.com</c> are ONE domain. No public-suffix list is bundled: the last two labels
/// are used, or the last three under a small built-in set of well-known two-label suffixes (<c>co.uk</c>, <c>com.au</c> ...). An IP literal
/// keeps its whole host, and an IDN host is compared in its punycode form (<see cref="Uri.IdnHost"/>).
/// </summary>
public static class EvidenceDomains
{
    private static readonly HashSet<string> MultiLabelSuffixes = new(StringComparer.Ordinal)
    {
        "co.uk", "org.uk", "ac.uk", "gov.uk", "me.uk", "ltd.uk", "plc.uk", "net.uk", "sch.uk",
        "com.au", "net.au", "org.au", "edu.au", "gov.au", "id.au",
        "co.jp", "ne.jp", "or.jp", "ac.jp", "go.jp",
        "com.br", "net.br", "org.br", "gov.br",
        "co.nz", "org.nz", "net.nz", "govt.nz",
        "co.in", "net.in", "org.in", "gov.in", "ac.in",
        "com.mx", "org.mx", "gob.mx",
        "co.za", "org.za", "com.cn", "net.cn", "org.cn", "gov.cn",
        "com.tr", "org.tr", "com.ar", "com.co", "co.kr", "or.kr", "com.sg", "com.hk", "com.tw", "co.id", "co.il", "com.ua", "com.pl", "com.es",
    };

    /// <summary>The registrable domain of an absolute link, or null when the link has no usable host.</summary>
    public static string? OfLink(string link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.IdnHost) ? Of(uri.IdnHost) : null;

    /// <summary>The registrable domain of a host name (lower case, no trailing dot, no leading "www.").</summary>
    public static string Of(string host)
    {
        var name = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (name.Length == 0 || name.Contains(':', StringComparison.Ordinal) || IPAddress.TryParse(name.Trim('[', ']'), out _))
        {
            return name;
        }

        if (name.StartsWith("www.", StringComparison.Ordinal) && name.Length > 4)
        {
            name = name[4..];
        }

        var labels = name.Split('.');
        if (labels.Length <= 2)
        {
            return name;
        }

        var keep = MultiLabelSuffixes.Contains(labels[^2] + "." + labels[^1]) ? 3 : 2;
        return string.Join('.', labels[^keep..]);
    }
}
