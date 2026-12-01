using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-045b (<c>rz.api.research</c> 1.0): the owner's web research. Start a run (<c>POST /research</c>), read its state and sources,
/// its report (JSON or markdown), follow it over SSE and cancel it. Every route sits behind the owner bearer middleware and refuses
/// every origin but <c>owner_command</c> (403) before any work, because a run reads pages from the open web.
/// Nothing here echoes the question or a URL in an error, and no source URL is returned with its query string or fragment.
/// </summary>
public static class ResearchEndpoints
{
    private const int MaxBodyBytes = 64 * 1024;
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/research", async (HttpRequest request, AssistantService assistant, ResearchRunner runner, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant, out var origin) is { } rejected)
            {
                return rejected;
            }

            ResearchBody? body;
            try
            {
                if (request.ContentLength > MaxBodyBytes || !request.HasJsonContentType())
                {
                    return Error(StatusCodes.Status400BadRequest, "invalid_body", "corpo della richiesta non valido");
                }

                // A chunked body has no length to check up front: Kestrel stops reading it at the same cap.
                if (OwnerRouteKit.ApplyBodyCap(request, MaxBodyBytes))
                {
                    return Error(StatusCodes.Status400BadRequest, "invalid_body", "corpo della richiesta non valido");
                }

                body = await request.ReadFromJsonAsync<ResearchBody>(RyzhukJson.Options, ct);
            }
            // InvalidOperationException: a Content-Type charset the framework does not know ("charset=bogus", utf-7) is a bad body, not a server fault.
            catch (Exception ex) when (ex is JsonException or BadHttpRequestException or InvalidOperationException)
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_body", "corpo della richiesta non valido");
            }

            if (body is null)
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_body", "corpo della richiesta mancante");
            }

            try
            {
                var run = runner.Start(new ResearchRequest(body.Question ?? string.Empty, body.Urls ?? []), AssistantService.ActorLabelFor(origin));
                return Results.Accepted($"/v1/assistant/research/{run.Id}", new StartedJson(run.Id, run.Kind, run.Status, run.Phase));
            }
            catch (ResearchRequestException ex)
            {
                // The runner's messages never repeat the question or a URL.
                return Error(StatusFor(ex.Code), ex.Code, ex.Message);
            }
        });

        group.MapGet("/research/{id}", (string id, HttpRequest request, AssistantService assistant, ResearchRunner runner) =>
        {
            if (RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            if (runner.Get(id) is not { } run)
            {
                return NotFound();
            }

            var sources = runner.ListSources(id);
            return Results.Json(new RunJson(
                run.Id,
                run.Kind,
                run.Status,
                run.Phase,
                run.Provider,
                run.Error,
                run.CreatedAt,
                run.UpdatedAt,
                run.CompletedAt,
                ResearchCounts.Of(sources),
                sources.Select(ToSourceJson).ToArray()));
        });

        group.MapGet("/research/{id}/report", (string id, string? format, HttpRequest request, AssistantService assistant, ResearchRunner runner) =>
        {
            if (RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            var asMarkdown = string.Equals(format, "md", StringComparison.Ordinal);
            if (!string.IsNullOrEmpty(format) && !asMarkdown && !string.Equals(format, "json", StringComparison.Ordinal))
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_format", "formato non supportato (json o md)");
            }

            if (runner.Get(id) is not { } run)
            {
                return NotFound();
            }

            if (!ResearchStatus.IsTerminal(run.Status))
            {
                return Error(StatusCodes.Status409Conflict, "not_ready", "la ricerca non è ancora terminata");
            }

            if (runner.GetReport(id) is not { } report)
            {
                // Failed and cancelled runs finish without a report.
                return Error(StatusCodes.Status404NotFound, "no_report", "la ricerca non ha prodotto un rapporto");
            }

            return asMarkdown
                ? Results.Text(report.RenderMarkdown(), "text/markdown", Encoding.UTF8)
                : Results.Json(report, RyzhukJson.Options);
        });

        group.MapPost("/research/{id}/cancel", (string id, HttpRequest request, AssistantService assistant, ResearchRunner runner) =>
        {
            if (RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            if (runner.Get(id) is not { } run)
            {
                return NotFound();
            }

            // False for a finished run and for one whose cancel is already under way.
            if (ResearchStatus.IsTerminal(run.Status) || !runner.RequestCancel(id))
            {
                return Error(StatusCodes.Status409Conflict, "not_cancellable", "la ricerca è già terminata o in annullamento");
            }

            return Results.Json(new CancelJson(id, runner.Get(id)?.Status ?? ResearchStatus.Cancelled), statusCode: StatusCodes.Status202Accepted);
        });

        group.MapGet("/research/{id}/events", async Task<IResult> (string id, HttpContext context, AssistantService assistant, ResearchRunner runner, AssistantEventBus events) =>
        {
            if (RequireOwner(context.Request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            if (runner.Get(id) is null)
            {
                return NotFound();
            }

            // Subscribe BEFORE the headers and before the snapshot: a state change after this point is either in the snapshot or in the channel.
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

                var current = runner.Get(id);
                if (current is null)
                {
                    return Results.Empty;
                }

                // The run keeps going while the snapshot is read, so the channel may still hold the phases the snapshot already
                // passed (or equals). The guard drops them: a stream never goes back, whatever the interleaving.
                var phases = new ResearchPhaseGuard();
                phases.Admit(current.Phase);
                await WriteEventAsync(context, events.BuildEnvelope(
                    "research.phase_changed", id, new PhaseJson(id, current.Phase, current.Status),
                    ActorType.Ai, $"assistant:research:{id}", EventVisibility.Owner, EventRisk.Low, id), ct);
                if (ResearchStatus.IsTerminal(current.Status))
                {
                    await WriteCompletedSnapshotAsync(context, events, runner, current, ct);
                    return Results.Empty;
                }

                while (!ct.IsCancellationRequested)
                {
                    var envelope = await ReadNextForRunOrTimeoutAsync(reader, id, phases, ct);
                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }

                    if (envelope is not null)
                    {
                        await WriteEventAsync(context, envelope, ct);
                        if (envelope.Type == "research.completed")
                        {
                            break;
                        }

                        continue;
                    }

                    if (reader.Completion.IsCompleted)
                    {
                        break;
                    }

                    await context.Response.WriteAsync(": heartbeat\n\n", ct);
                    await context.Response.Body.FlushAsync(ct);

                    // Safety net: if the run ended without its completion event reaching this stream, say so and stop.
                    if (runner.Get(id) is { } latest && ResearchStatus.IsTerminal(latest.Status))
                    {
                        await WriteCompletedSnapshotAsync(context, events, runner, latest, ct);
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // The client went away: normal, not an error.
            }

            return Results.Empty;
        });
    }

    /// <summary>Null for the owner; otherwise the 400/403 result to return. Shared with <see cref="ResearchWebSwitchEndpoints"/>.</summary>
    internal static IResult? RequireOwner(HttpRequest request, AssistantService assistant, out ActionOrigin origin)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out origin, out var error))
        {
            return error!;
        }

        // ChatTurnOrigin.IsOwner: an owner command below the ASR confidence threshold is not the owner.
        return Core.Chat.ChatTurnOrigin.IsOwner(origin)
            ? null
            : Error(StatusCodes.Status403Forbidden, "forbidden", "solo il proprietario può usare la ricerca (owner_command)");
    }

    private static int StatusFor(string code) => code switch
    {
        ResearchRequestErrors.CapabilityDisabled or ResearchRequestErrors.SearchProviderNotConfigured => StatusCodes.Status409Conflict,
        ResearchRequestErrors.QueueFull => StatusCodes.Status429TooManyRequests,
        _ => StatusCodes.Status400BadRequest,
    };

    private static IResult Error(int status, string code, string message) => Results.Json(new { error = code, message }, statusCode: status);

    private static IResult NotFound() => Results.Json(new { error = "not_found" }, statusCode: StatusCodes.Status404NotFound);

    private static async Task WriteCompletedSnapshotAsync(HttpContext context, AssistantEventBus events, ResearchRunner runner, ResearchRun run, CancellationToken ct) =>
        await WriteEventAsync(context, events.BuildEnvelope(
            "research.completed", run.Id, new CompletedJson(run.Id, run.Status, ResearchCounts.Of(runner.ListSources(run.Id))),
            ActorType.Ai, $"assistant:research:{run.Id}", EventVisibility.Owner, EventRisk.Low, run.Id), ct);

    private static async Task WriteEventAsync(HttpContext context, EventEnvelope envelope, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(envelope, RyzhukJson.Options);
        await context.Response.WriteAsync($"event: {envelope.Type}\ndata: {json}\n\n", ct);
        await context.Response.Body.FlushAsync(ct);
    }

    /// <summary>
    /// The next <c>research.*</c> event of <paramref name="runId"/>, or null after <see cref="HeartbeatInterval"/> without one (or when the
    /// channel is complete). Any other event on the shared bus is dropped here, so nothing about another run or another subject leaks.
    /// </summary>
    private static async Task<EventEnvelope?> ReadNextForRunOrTimeoutAsync(ChannelReader<EventEnvelope> reader, string runId, ResearchPhaseGuard phases, CancellationToken outerCt)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
        timeoutCts.CancelAfter(HeartbeatInterval);
        try
        {
            await foreach (var envelope in reader.ReadAllAsync(timeoutCts.Token))
            {
                if (envelope.RzVisibility != EventVisibility.Restricted
                    && string.Equals(envelope.Subject, runId, StringComparison.Ordinal)
                    && envelope.Type.StartsWith("research.", StringComparison.Ordinal)
                    && phases.Admit(envelope))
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

    private static SourceJson ToSourceJson(ResearchSource source) => new(
        source.Id,
        WithoutQuery(source.Url),
        source.FinalUrl is null ? null : WithoutQuery(source.FinalUrl),
        source.Domain,
        source.Status,
        source.RejectReason,
        source.Sha256,
        source.Title,
        source.TextChars);

    /// <summary>Scheme, host and path only: a query or fragment may carry a token and is not returned.</summary>
    private static string WithoutQuery(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Path) : string.Empty;

    private sealed record ResearchBody(
        [property: JsonPropertyName("question")] string? Question,
        [property: JsonPropertyName("urls")] string[]? Urls);

    private sealed record StartedJson(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("phase")] string Phase);

    private sealed record CancelJson(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("status")] string Status);

    /// <summary>The host omits null properties globally; an absent error or completion time stays an explicit null here.</summary>
    private sealed record RunJson(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("phase")] string Phase,
        [property: JsonPropertyName("provider")] string Provider,
        [property: JsonPropertyName("error"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Error,
        [property: JsonPropertyName("created_at")] string CreatedAt,
        [property: JsonPropertyName("updated_at")] string UpdatedAt,
        [property: JsonPropertyName("completed_at"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? CompletedAt,
        [property: JsonPropertyName("counts")] ResearchCounts Counts,
        [property: JsonPropertyName("sources")] SourceJson[] Sources);

    /// <summary>One page of a run: no page text and no excerpt.</summary>
    private sealed record SourceJson(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("url")] string Url,
        [property: JsonPropertyName("final_url"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? FinalUrl,
        [property: JsonPropertyName("domain")] string Domain,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("reject_reason"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? RejectReason,
        [property: JsonPropertyName("sha256"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Sha256,
        [property: JsonPropertyName("title"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Title,
        [property: JsonPropertyName("text_chars")] int TextChars);

    private sealed record PhaseJson(
        [property: JsonPropertyName("run_id")] string RunId,
        [property: JsonPropertyName("phase")] string Phase,
        [property: JsonPropertyName("status")] string Status);

    private sealed record CompletedJson(
        [property: JsonPropertyName("run_id")] string RunId,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("counts")] ResearchCounts Counts);
}

/// <summary>
/// Keeps one SSE stream's <c>research.phase_changed</c> events moving forward. The snapshot is read after the subscription, so
/// a phase announced meanwhile can already be in the snapshot (or behind it): it is dropped instead of replayed. Phases only
/// ever advance (<c>ResearchRunner.EnterPhase</c>), so "not after the last one sent" is exactly "already covered".
/// Not thread-safe: one instance per stream, used by that stream's loop only.
/// </summary>
internal sealed class ResearchPhaseGuard
{
    private static readonly string[] Order =
        [ResearchPhase.Plan, ResearchPhase.Fetch, ResearchPhase.Extract, ResearchPhase.Report, ResearchPhase.Done];

    private int _last = -1;

    /// <summary>True when the event must be sent: anything but a phase change, or a phase after the last one sent.</summary>
    public bool Admit(EventEnvelope envelope)
    {
        if (envelope.Type != "research.phase_changed")
        {
            return true;
        }

        var phase = JsonSerializer.SerializeToElement(envelope.Data, RyzhukJson.Options) is { ValueKind: JsonValueKind.Object } data
            && data.TryGetProperty("phase", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        return Admit(phase);
    }

    /// <summary>True (and remembered) for a phase after the last one sent; an unknown phase is let through untouched.</summary>
    public bool Admit(string? phase)
    {
        var rank = Array.IndexOf(Order, phase);
        if (rank < 0)
        {
            return true;
        }

        if (rank <= _last)
        {
            return false;
        }

        _last = rank;
        return true;
    }
}
