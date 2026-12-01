using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Fabric;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// <c>GET /v1/assistant/peer/identity</c> (TASK-019a): the public <c>ryzhuk.peer.identity</c> 1.0 document of this assistant.
/// Owner only: the bearer (OwnerBearerAuthMiddleware, 401 otherwise) and an <c>owner_command</c> action origin (403 otherwise, 400 when the origin headers are missing). It carries the public key and its fingerprint, never anything
/// derived from the private key. When the identity cannot be loaded or created the answer is 503 with a fixed code and no detail.
/// </summary>
public static class PeerIdentityEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/peer/identity", (HttpRequest request, AssistantService assistant, PeerIdentityStore store, ILoggerFactory loggers) =>
        {
            if (RequireOwner(request, assistant) is { } rejected)
            {
                return rejected;
            }

            try
            {
                return Results.Json(PeerIdentityDocument.From(store.GetPublicIdentity()));
            }
            catch (PeerIdentityUnavailableException)
            {
                loggers.CreateLogger("Ryzhuk.Assistant.Api.PeerIdentity").LogWarning("Peer identity requested but unavailable ({Code})", PeerIdentityUnavailableException.Code);
                return Results.Json(
                    new PeerIdentityError(PeerIdentityUnavailableException.Code),
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });
    }

    private static IResult? RequireOwner(HttpRequest request, AssistantService assistant)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
        {
            return error!;
        }

        return origin.Type == ActionOriginType.OwnerCommand
            ? null
            : Results.Json(
                new { error = "forbidden", message = "solo il proprietario puo' leggere l'identita' peer (owner_command)" },
                statusCode: StatusCodes.Status403Forbidden);
    }

    private sealed record PeerIdentityError([property: JsonPropertyName("error")] string Error);

    private sealed record PeerIdentityDocument(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("schema_version")] string SchemaVersion,
        [property: JsonPropertyName("key_type")] string KeyType,
        [property: JsonPropertyName("public_key")] string PublicKey,
        [property: JsonPropertyName("key_fingerprint")] string KeyFingerprint,
        [property: JsonPropertyName("device_type")] string DeviceType,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt)
    {
        public static PeerIdentityDocument From(PeerPublicIdentity identity) => new(
            ContractVersion.PeerIdentityType,
            ContractVersion.ProtocolVersion,
            "ed25519",
            identity.PublicKey,
            identity.KeyFingerprint,
            "pc",
            "active",
            identity.CreatedAt);
    }
}
