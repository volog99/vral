using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Voice;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-024 slice b: the owner's push-to-talk voice session. <c>GET</c>/<c>PUT /capabilities/voice-microphone</c> is the microphone
/// switch (born off), <c>POST /voice/press|release|cancel</c> drive the session, <c>GET /voice/state</c> reads it and
/// <c>GET /voice/events</c> streams its <c>voice.*</c> events. Every route sits behind the owner bearer middleware and refuses every
/// origin but a confident <c>owner_command</c> (a voice command below the ASR threshold is not the owner) before touching the session.
/// A command the session refuses is HTTP 200 with <c>accepted=false</c> and a stable <c>code</c> (e.g. <c>microphone_off</c>,
/// <c>emergency_stop</c>, <c>busy</c>): it is a normal answer for a push-to-talk button, not a fault of the request. Neither the
/// responses nor the event stream ever carry the transcript or the reply.
/// </summary>
public static class VoiceEndpoints
{
    private const int MaxBodyBytes = 1024;
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/capabilities/voice-microphone", (HttpRequest request, AssistantService assistant, VoiceMicrophoneSwitch microphone) =>
            RequireOwner(request, assistant) ?? MicrophoneState(microphone.GetState()));

        group.MapPut("/capabilities/voice-microphone", async (HttpRequest request, AssistantService assistant, VoiceMicrophoneSwitch microphone, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant) is { } rejected)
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

            var change = microphone.Set(enabled);
            return change.Outcome == VoiceMicrophoneOutcome.BlockedByEmergencyStop
                ? Results.Json(
                    new { error = "emergency_stop", message = "arresto di emergenza attivo: il microfono non si può accendere" },
                    statusCode: StatusCodes.Status409Conflict)
                : MicrophoneState(change.State);
        });

        group.MapPost("/voice/press", async (HttpRequest request, AssistantService assistant, VoiceSession session, CancellationToken ct) =>
            RequireOwner(request, assistant) ?? CommandResult(await session.PressAsync(ct)));

        group.MapPost("/voice/release", async (HttpRequest request, AssistantService assistant, VoiceSession session, CancellationToken ct) =>
            RequireOwner(request, assistant) ?? CommandResult(await session.ReleaseAsync(ct)));

        group.MapPost("/voice/cancel", async (HttpRequest request, AssistantService assistant, VoiceSession session) =>
        {
            if (RequireOwner(request, assistant) is { } rejected)
            {
                return rejected;
            }

            await session.CancelAsync();
            return CommandResult(new VoiceCommandResult(true, VoiceCodes.Cancelled, session.State));
        });

        group.MapGet("/voice/state", (HttpRequest request, AssistantService assistant, VoiceSession session) =>
        {
            if (RequireOwner(request, assistant) is { } rejected)
            {
                return rejected;
            }

            var snapshot = session.GetSnapshot();
            return Results.Json(new SnapshotJson(StateName(snapshot.State), snapshot.TurnId, snapshot.LastErrorCode));
        });

        group.MapGet("/voice/events", async Task<IResult> (HttpContext context, AssistantService assistant, VoiceSession session, AssistantEventBus events) =>
        {
            if (RequireOwner(context.Request, assistant) is { } rejected)
            {
                return rejected;
            }

            // Subscribe BEFORE the headers and before the snapshot: a change after this point is either in the snapshot or in the channel.
            var ct = context.RequestAborted;
            using var subscription = events.Subscribe(out var reader);
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers["X-Accel-Buffering"] = "no";
            context.Response.ContentType = "text/event-stream";
            try
            {
                await context.Response.StartAsync(ct);
                await context.Response.WriteAsync(": connected\n\n", ct);
                await context.Response.Body.FlushAsync(ct);

                var current = session.GetSnapshot();
                await WriteEventAsync(context, events.BuildEnvelope(
                    "voice.state_changed", "ryzhuk-assistant/voice", new { from = StateName(current.State), to = StateName(current.State), turn_id = current.TurnId },
                    ActorType.System, "voice", EventVisibility.Owner, EventRisk.Low, current.TurnId ?? "voice"), ct);

                while (!ct.IsCancellationRequested)
                {
                    var envelope = await ReadNextVoiceOrTimeoutAsync(reader, ct);
                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }

                    if (envelope is not null)
                    {
                        await WriteEventAsync(context, envelope, ct);
                        continue;
                    }

                    if (reader.Completion.IsCompleted)
                    {
                        break;
                    }

                    await context.Response.WriteAsync(": heartbeat\n\n", ct);
                    await context.Response.Body.FlushAsync(ct);
                }
            }
            catch (OperationCanceledException)
            {
                // The client went away: normal, not an error.
            }

            return Results.Empty;
        });
    }

    /// <summary>Null for the owner; otherwise the 400/403 result to return. Same rule as the other owner-only routes.</summary>
    private static IResult? RequireOwner(HttpRequest request, AssistantService assistant)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
        {
            return error!;
        }

        // ChatTurnOrigin.IsOwner: an owner command below the ASR confidence threshold is not the owner.
        return ChatTurnOrigin.IsOwner(origin)
            ? null
            : Results.Json(new { error = "forbidden", message = "solo il proprietario può usare la voce (owner_command)" }, statusCode: StatusCodes.Status403Forbidden);
    }

    /// <summary>
    /// The next <c>voice.*</c> event, or null after <see cref="HeartbeatInterval"/> without one (or when the channel is complete). Any
    /// other event on the shared bus is dropped here, so nothing but the voice session's events leaves through this stream.
    /// </summary>
    private static async Task<EventEnvelope?> ReadNextVoiceOrTimeoutAsync(ChannelReader<EventEnvelope> reader, CancellationToken outerCt)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
        timeoutCts.CancelAfter(HeartbeatInterval);
        try
        {
            await foreach (var envelope in reader.ReadAllAsync(timeoutCts.Token))
            {
                if (envelope.RzVisibility != EventVisibility.Restricted && envelope.Type.StartsWith("voice.", StringComparison.Ordinal))
                {
                    return envelope;
                }
            }

            return null;
        }
        catch (OperationCanceledException) when (!outerCt.IsCancellationRequested)
        {
            return null; // only the heartbeat timer fired
        }
    }

    private static async Task WriteEventAsync(HttpContext context, EventEnvelope envelope, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(envelope, RyzhukJson.Options);
        await context.Response.WriteAsync($"event: {envelope.Type}\ndata: {json}\n\n", ct);
        await context.Response.Body.FlushAsync(ct);
    }

    private static string StateName(VoiceState state) => state.ToString().ToLowerInvariant();

    private static IResult CommandResult(VoiceCommandResult result) =>
        Results.Json(new CommandJson(result.Accepted, result.Code, StateName(result.State)));

    private static IResult InvalidBody() =>
        Results.Json(new { error = "invalid_body", message = "corpo della richiesta non valido: atteso {\"enabled\": true|false}" }, statusCode: StatusCodes.Status400BadRequest);

    private static IResult MicrophoneState(VoiceMicrophoneState state) =>
        Results.Json(new MicrophoneJson(state.Enabled, state.EmergencyStop, state.EnabledAt?.ToString("O")));

    private sealed record SwitchBody([property: JsonPropertyName("enabled")] bool? Enabled);

    private sealed record CommandJson(
        [property: JsonPropertyName("accepted")] bool Accepted,
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("state")] string State);

    /// <summary>The host omits null properties globally; an idle session with no turn yet keeps explicit nulls here.</summary>
    private sealed record SnapshotJson(
        [property: JsonPropertyName("state")] string State,
        [property: JsonPropertyName("turn_id"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? TurnId,
        [property: JsonPropertyName("last_error"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? LastError);

    /// <summary>The host omits null properties globally; "never enabled" stays an explicit null here.</summary>
    private sealed record MicrophoneJson(
        [property: JsonPropertyName("enabled")] bool Enabled,
        [property: JsonPropertyName("emergency_stop")] bool EmergencyStop,
        [property: JsonPropertyName("enabled_at"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? EnabledAt);
}
