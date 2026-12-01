namespace Ryzhuk.Assistant.Api.Trust;

/// <summary>
/// Endpoint metadata the <c>/v1/assistant</c> group adds next to <see cref="OwnerRouteTrustFilter"/> (TRUST11B3): a test reads it from every mapped
/// endpoint, so a route that escaped the group (and its filter) shows up by its metadata, not by the prefix of its URL.
/// </summary>
internal sealed class OwnerRouteTrustFilterMarker
{
    public static OwnerRouteTrustFilterMarker Instance { get; } = new();

    private OwnerRouteTrustFilterMarker()
    {
    }
}
