using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-045c slice 1: the owner's switch of the <c>research.web</c> capability (<c>GET</c>/<c>PUT /capabilities/research-web</c>).
/// Both routes sit behind the owner bearer middleware and refuse every origin but <c>owner_command</c> before reading the body or the
/// store, so a non-owner request changes nothing. The capability is born off; the audit holds ids and counts only.
/// </summary>
public static class ResearchWebSwitchEndpoints
{
    private const int MaxBodyBytes = 1024;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/capabilities/research-web", (HttpRequest request, AssistantService assistant, ResearchWebSwitch switcher) =>
            ResearchEndpoints.RequireOwner(request, assistant, out _) ?? State(switcher.GetState()));

        group.MapPut("/capabilities/research-web", async (HttpRequest request, AssistantService assistant, ResearchWebSwitch switcher, CancellationToken ct) =>
        {
            if (ResearchEndpoints.RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            SwitchBody? body;
            try
            {
                if (request.ContentLength > MaxBodyBytes || !request.HasJsonContentType())
                {
                    return InvalidBody();
                }

                // A chunked body has no length to check up front: Kestrel stops reading it at the same cap.
                if (OwnerRouteKit.ApplyBodyCap(request, MaxBodyBytes))
                {
                    return InvalidBody();
                }

                body = await request.ReadFromJsonAsync<SwitchBody>(RyzhukJson.Options, ct);
            }
            // InvalidOperationException: a Content-Type charset the framework does not know is a bad body, not a server fault.
            catch (Exception ex) when (ex is JsonException or BadHttpRequestException or InvalidOperationException)
            {
                return InvalidBody();
            }

            if (body?.Enabled is not { } enabled)
            {
                return InvalidBody();
            }

            var change = switcher.Set(enabled);
            return change.Outcome == ResearchWebOutcome.BlockedByEmergencyStop
                ? Results.Json(
                    new { error = "emergency_stop", message = "arresto di emergenza attivo: la ricerca web non si può accendere" },
                    statusCode: StatusCodes.Status409Conflict)
                : State(change.State);
        });
    }

    private static IResult InvalidBody() =>
        Results.Json(new { error = "invalid_body", message = "corpo della richiesta non valido: atteso {\"enabled\": true|false}" }, statusCode: StatusCodes.Status400BadRequest);

    private static IResult State(ResearchWebState state) =>
        Results.Json(new StateJson(state.Enabled, state.EmergencyStop, state.EnabledAt?.ToString("O")));

    private sealed record SwitchBody([property: JsonPropertyName("enabled")] bool? Enabled);

    /// <summary>The host omits null properties globally; "never enabled" stays an explicit null here.</summary>
    private sealed record StateJson(
        [property: JsonPropertyName("enabled")] bool Enabled,
        [property: JsonPropertyName("emergency_stop")] bool EmergencyStop,
        [property: JsonPropertyName("enabled_at"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? EnabledAt);
}
