using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Api.Trust;

/// <summary>What the owner route trust filter does for one route (TRUST11).</summary>
public abstract record TrustRouteRule
{
    /// <summary>The filter asks <see cref="IZoneAuthorizer"/> for this zone and operation.</summary>
    public sealed record Zone(string ZoneId, ZoneOperation Op) : TrustRouteRule;

    /// <summary>The route decides by itself with <see cref="IZoneAuthorizer"/> or <c>RuleChangeService</c> (TRUST10).</summary>
    public sealed record SelfAuthorized(string Reason) : TrustRouteRule;

    /// <summary>Only the closed list: stopping, proof issue and verification, and two GETs that carry no data.</summary>
    public sealed record Exempt(string Reason) : TrustRouteRule;
}

/// <summary>
/// Route to trust rule, keyed by the full route pattern (<c>/v1/assistant/config</c>) and the upper-case method; the filter reads both from the endpoint,
/// never from the raw URL. Fail closed: <see cref="For"/> never returns null and an unmapped route of any method needs the strongest cell of the place.
/// </summary>
public static class TrustRouteMap
{
    private static readonly TrustRouteRule Strongest = new TrustRouteRule.Zone(ZoneIds.Control, ZoneOperation.Write);

    public static IReadOnlyDictionary<(string Method, string Pattern), TrustRouteRule> Routes { get; } = BuildRoutes();

    /// <summary>Endpoints mapped on the app, not on the group, of every method: the panel pages, the login hand-over and the logout.</summary>
    public static IReadOnlySet<(string Method, string Pattern)> OutsideGroup { get; } = Keys(TrustRouteTable.OutsideGroup, prefixed: false);

    /// <summary>The event streams of the group; each also has an entry in <see cref="Routes"/>.</summary>
    public static IReadOnlySet<(string Method, string Pattern)> Streams { get; } = Keys(TrustRouteTable.Streams, prefixed: true);

    /// <summary>Routes whose gate text comes only from the request (see <see cref="TrustRouteTable.GateCovered"/>); the filter asks them a request-wide proof.</summary>
    public static IReadOnlySet<(string Method, string Pattern)> GateCovered { get; } = Keys([.. TrustRouteTable.GateCovered.Select(g => g.Route)], prefixed: true);

    /// <summary>HEAD follows the GET entry; OPTIONS is only a CORS preflight (refused today) and an unknown route or method gets the strongest rule.</summary>
    public static TrustRouteRule For(string method, string pattern)
    {
        var verb = (method ?? string.Empty).ToUpperInvariant();
        if (verb == "HEAD")
        {
            verb = "GET";
        }

        return Routes.TryGetValue((verb, pattern ?? string.Empty), out var rule) ? rule : Strongest;
    }

    private static Dictionary<(string Method, string Pattern), TrustRouteRule> BuildRoutes()
    {
        var map = new Dictionary<(string Method, string Pattern), TrustRouteRule>();
        void Add(string route, TrustRouteRule rule)
        {
            var key = Split(route, prefixed: true);
            if (!map.TryAdd(key, rule))
            {
                throw new InvalidOperationException("TrustRouteMap: duplicate entry " + route);
            }
        }

        foreach (var (route, reason) in TrustRouteTable.Exempt)
        {
            Add(route, new TrustRouteRule.Exempt(reason));
        }

        foreach (var (route, reason) in TrustRouteTable.SelfAuthorized)
        {
            Add(route, new TrustRouteRule.SelfAuthorized(reason));
        }

        void AddAll(string[] routes, string zone, ZoneOperation op)
        {
            foreach (var route in routes)
            {
                Add(route, new TrustRouteRule.Zone(zone, op));
            }
        }

        AddAll(TrustRouteTable.ChatRead, ZoneIds.Chat, ZoneOperation.Read);
        AddAll(TrustRouteTable.ChatWrite, ZoneIds.Chat, ZoneOperation.Write);
        AddAll(TrustRouteTable.ControlWrite, ZoneIds.Control, ZoneOperation.Write);
        AddAll(TrustRouteTable.MemoryRead, ZoneIds.Memory, ZoneOperation.Read);
        AddAll(TrustRouteTable.MemoryWrite, ZoneIds.Memory, ZoneOperation.Write);
        AddAll(TrustRouteTable.JobsRead, ZoneIds.Jobs, ZoneOperation.Read);
        AddAll(TrustRouteTable.JobsWrite, ZoneIds.Jobs, ZoneOperation.Write);
        return map;
    }

    private static HashSet<(string Method, string Pattern)> Keys(string[] routes, bool prefixed) => [.. routes.Select(r => Split(r, prefixed))];

    private static (string Method, string Pattern) Split(string route, bool prefixed)
    {
        var space = route.IndexOf(' ', StringComparison.Ordinal);
        var path = route[(space + 1)..];
        return (route[..space], prefixed ? TrustRouteTable.Prefix + path : path);
    }
}
