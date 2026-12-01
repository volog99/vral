using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Api.Trust;

/// <summary>A request that cannot get a canonical trust text; <see cref="Code"/> is the error code the filter answers with.</summary>
public sealed class TrustRequestTextException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

/// <summary>
/// The text the route filter binds a proof to (TRUST11): <c>TrustTransactionText.Build(method + " " + pattern, resource, body)</c> with
/// <c>resource = route pairs + "?" + query pairs</c>. It binds everything the gate binds (route, query, body), so a proof approved for one
/// <c>q</c> is never accepted for another. Route pairs are sorted by key (ordinal); query pairs are sorted by key folded to ASCII lower case
/// (an <see cref="IQueryCollection"/> merges keys with <c>OrdinalIgnoreCase</c>), repeated values stay separate pairs in arrival order.
/// <c>%</c>, <c>&amp;</c>, <c>=</c> and <c>?</c> are escaped in every key and value, so no separator can be forged. Query values come from the
/// collection already decoded once and are never decoded again. A query key beyond U+007F is refused: no invariant case folding matches the
/// collection comparison for U+212A or U+017F.
/// </summary>
public static class TrustRequestText
{
    public const string QueryKeyNotAsciiCode = "trust_query_key_not_ascii";

    public static string Build(string method, string pattern, RouteValueDictionary routeValues, IQueryCollection query, string? body)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(routeValues);
        ArgumentNullException.ThrowIfNull(query);

        var routePairs = routeValues
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => Escape(pair.Key) + "=" + Escape(Convert.ToString(pair.Value, CultureInfo.InvariantCulture) ?? string.Empty));

        var byKey = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (key, values) in query)
        {
            var folded = FoldAscii(key);
            if (!byKey.TryGetValue(folded, out var list))
            {
                byKey[folded] = list = [];
            }

            list.AddRange(values.Select(value => value ?? string.Empty));
        }

        var queryPairs = byKey
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .SelectMany(entry => entry.Value.Select(value => Escape(entry.Key) + "=" + Escape(value)));

        var resource = string.Join('&', routePairs) + "?" + string.Join('&', queryPairs);
        return TrustTransactionText.Build(method.ToUpperInvariant() + " " + pattern, resource, body);
    }

    private static string Escape(string value) =>
        value.Replace("%", "%25", StringComparison.Ordinal).Replace("&", "%26", StringComparison.Ordinal)
            .Replace("=", "%3D", StringComparison.Ordinal).Replace("?", "%3F", StringComparison.Ordinal);

    private static string FoldAscii(string key)
    {
        var folded = new char[key.Length];
        for (var i = 0; i < key.Length; i++)
        {
            var c = key[i];
            if (c > '\u007F')
            {
                throw new TrustRequestTextException(QueryKeyNotAsciiCode);
            }

            folded[i] = c is >= 'A' and <= 'Z' ? (char)(c + 32) : c;
        }

        return new string(folded);
    }
}
