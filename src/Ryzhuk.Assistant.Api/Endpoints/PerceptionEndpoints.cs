using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Perception;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-025: the owner's process/window perception. <c>GET</c>/<c>PUT /perception/capabilities[/{processes|windows}]</c> is the pair of
/// switches (both born off), <c>GET /perception/processes|windows</c> lists what the providers see. Every route sits behind the owner
/// bearer middleware and refuses every origin but a confident <c>owner_command</c>. A listing the service refuses is HTTP 200 with
/// <c>ok=false</c> and a stable <c>code</c> (the same convention as the voice routes). What is listed is untrusted data, redacted and
/// bounded; the response says so with <c>untrusted=true</c> and no consumer may treat a title or name as an instruction.
/// </summary>
public static class PerceptionEndpoints
{
    private const int MaxBodyBytes = 1024;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/perception/capabilities", (HttpRequest request, AssistantService assistant, PerceptionSwitch perceptionSwitch) =>
            RequireOwner(request, assistant) ?? Results.Json(new
            {
                processes = SwitchJson(perceptionSwitch.GetState(PerceptionKind.Processes)),
                windows = SwitchJson(perceptionSwitch.GetState(PerceptionKind.Windows)),
            }));

        group.MapPut("/perception/capabilities/{kind}", async (string kind, HttpRequest request, AssistantService assistant, PerceptionSwitch perceptionSwitch, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant) is { } rejected)
            {
                return rejected;
            }

            if (!PerceptionKinds.TryParse(kind, out var parsed))
            {
                return Results.Json(new { error = "not_found", message = "capacità sconosciuta: processes o windows" }, statusCode: StatusCodes.Status404NotFound);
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
            catch (Exception ex) when (ex is JsonException or BadHttpRequestException or InvalidOperationException)
            {
                return InvalidBody();
            }

            if (body?.Enabled is not { } enabled)
            {
                return InvalidBody();
            }

            var change = perceptionSwitch.Set(parsed, enabled);
            return change.Outcome == PerceptionSwitchOutcome.BlockedByEmergencyStop
                ? Results.Json(
                    new { error = "emergency_stop", message = "arresto di emergenza attivo: la percezione non si può accendere" },
                    statusCode: StatusCodes.Status409Conflict)
                : Results.Json(SwitchJson(change.State));
        });

        group.MapGet("/perception/processes", async (HttpRequest request, AssistantService assistant, PerceptionService perception, CancellationToken ct) =>
            RequireOwner(request, assistant) ?? Listing(await perception.ListProcessesAsync(ct)));

        group.MapGet("/perception/windows", async (HttpRequest request, AssistantService assistant, PerceptionService perception, CancellationToken ct) =>
            RequireOwner(request, assistant) ?? Listing(await perception.ListWindowsAsync(ct)));
    }

    /// <summary>Null for the owner; otherwise the 400/403 result to return. Same rule as the other owner-only routes.</summary>
    private static IResult? RequireOwner(HttpRequest request, AssistantService assistant)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
        {
            return error!;
        }

        return ChatTurnOrigin.IsOwner(origin)
            ? null
            : Results.Json(new { error = "forbidden", message = "solo il proprietario può usare la percezione (owner_command)" }, statusCode: StatusCodes.Status403Forbidden);
    }

    private static IResult Listing(PerceptionResult result) => Results.Json(new ListingJson(
        result.Ok,
        result.Code,
        true,
        result.Truncated,
        result.Processes.Select(p => new ProcessJson(p.Pid, p.Name)).ToArray(),
        result.Windows.Select(w => new WindowJson(w.Pid, w.Title, w.Focused)).ToArray()));

    private static object SwitchJson(PerceptionSwitchState state) => new { enabled = state.Enabled, emergency_stop = state.EmergencyStop };

    private static IResult InvalidBody() =>
        Results.Json(new { error = "invalid_body", message = "corpo della richiesta non valido: atteso {\"enabled\": true|false}" }, statusCode: StatusCodes.Status400BadRequest);

    private sealed record SwitchBody([property: JsonPropertyName("enabled")] bool? Enabled);

    private sealed record ProcessJson([property: JsonPropertyName("pid")] int Pid, [property: JsonPropertyName("name")] string Name);

    private sealed record WindowJson(
        [property: JsonPropertyName("pid")] int Pid,
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("focused")] bool Focused);

    private sealed record ListingJson(
        [property: JsonPropertyName("ok")] bool Ok,
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("untrusted")] bool Untrusted,
        [property: JsonPropertyName("truncated")] bool Truncated,
        [property: JsonPropertyName("processes")] ProcessJson[] Processes,
        [property: JsonPropertyName("windows")] WindowJson[] Windows);
}
