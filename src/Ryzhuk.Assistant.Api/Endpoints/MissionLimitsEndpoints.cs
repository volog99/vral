using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-044b2: the owner's level 4 limits. <c>GET /autonomy/limits</c> shows the global caps (or that they are not set, which means
/// level 4 is denied), <c>PUT /autonomy/limits</c> sets them, <c>PUT /missions/{id}/limits</c> changes the limits of one mission. Every
/// route sits behind the owner bearer middleware and refuses every origin but <c>owner_command</c> (403, audited as
/// <c>autonomy.denied</c>, via <see cref="AutonomyEndpoints.RequireOwner"/>) BEFORE the body is looked at. The body must be JSON, at
/// most <see cref="MaxBodyBytes"/> (413 otherwise, chunked bodies included) and well formed (400 <c>invalid_body</c>). The work is done
/// by <see cref="MissionLimitsAdmin"/>, the only writer: validation, storage and the audit line are one change, and a change that
/// cannot be audited is undone (503 <c>audit_unavailable</c>). Answers carry closed codes and fixed texts only: never the input, a
/// path or an exception message. Raising a limit does not resume the mission.
/// </summary>
public static class MissionLimitsEndpoints
{
    /// <summary>The bodies are a handful of numbers; anything bigger is garbage and is never read in full.</summary>
    private const int MaxBodyBytes = 8 * 1024;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/autonomy/limits", (HttpRequest request, AssistantService assistant, AuditLedger audit, MissionLimitsStore store) =>
            AutonomyEndpoints.RequireOwner(request, assistant, audit, "GET /autonomy/limits") ?? CapsView(store));

        group.MapPut("/autonomy/limits", async (HttpRequest request, AssistantService assistant, AuditLedger audit, MissionLimitsStore store, MissionLimitsAdmin admin, CancellationToken ct) =>
        {
            var read = await ReadBodyAsync<CapsBody>(request, assistant, audit, "PUT /autonomy/limits", ct);
            if (read.Rejected is not null)
            {
                return read.Rejected;
            }

            var body = read.Body!;
            // A missing or null field is "not a positive number": the owner states all four caps, nothing is defaulted.
            if (body.MaxBudgetEur is not { } budget || body.MaxDurationHours is not { } hours || body.MaxSteps is not { } steps || body.MaxReviewCycles is not { } cycles)
            {
                return Fail(StatusCodes.Status400BadRequest, MissionLimitCodes.CapsInvalid, "Servono tutti e quattro i limiti globali, come numeri positivi.");
            }

            return admin.SetCaps(new GlobalMissionCaps(budget, hours, steps, cycles)) switch
            {
                LimitsChangeStatus.Applied => CapsView(store),
                LimitsChangeStatus.OutOfRange => Fail(StatusCodes.Status400BadRequest, MissionLimitCodes.CapsOutOfRange, "Un limite globale supera il massimo consentito."),
                LimitsChangeStatus.Invalid => Fail(StatusCodes.Status400BadRequest, MissionLimitCodes.CapsInvalid, "Servono tutti e quattro i limiti globali, come numeri positivi."),
                var failed => Unavailable(failed),
            };
        });

        group.MapPut("/missions/{id}/limits", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, MissionLimitsAdmin admin, CancellationToken ct) =>
        {
            var read = await ReadBodyAsync<MissionLimitsBody>(request, assistant, audit, "PUT /missions/{id}/limits", ct);
            if (read.Rejected is not null)
            {
                return read.Rejected;
            }

            var body = read.Body!;
            var update = new MissionLimitUpdate(body.BudgetCapEur, body.DeadlineUtc, body.MaxSteps, body.MaxReviewCycles);
            return admin.UpdateMission(id, update) switch
            {
                // The id is echoed only here: UpdateMission accepted it as a mission id and found the mission.
                LimitsChangeStatus.Applied => Results.Json(new { updated = true, mission_id = id }, RyzhukJson.Options),
                LimitsChangeStatus.ExceedsCap => Fail(StatusCodes.Status400BadRequest, MissionLimitCodes.MissionLimitExceedsCap, "Il limite supera il tetto globale del proprietario."),
                LimitsChangeStatus.Invalid => Fail(StatusCodes.Status400BadRequest, MissionLimitCodes.MissionLimitInvalid, "Valore non utilizzabile: servono numeri positivi e una scadenza futura, almeno un campo."),
                LimitsChangeStatus.Unavailable => Fail(StatusCodes.Status422UnprocessableEntity, MissionLimitCodes.Level4LimitsUnavailable, "Limiti globali non impostati: il livello 4 e' negato."),
                LimitsChangeStatus.NotFound => Fail(StatusCodes.Status404NotFound, "not_found", "Missione non trovata."),
                LimitsChangeStatus.Terminal => Fail(StatusCodes.Status409Conflict, "mission_terminal", "La missione e' gia' terminata: i suoi limiti non cambiano."),
                var failed => Unavailable(failed),
            };
        });
    }

    // The shared options omit nulls; "caps": null must stay visible so the panel can tell "not set" from a missing field.
    private static readonly JsonSerializerOptions WithNulls = new(RyzhukJson.Options) { DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    /// <summary>The four numbers only (no path, no flag): <c>{available, caps}</c>, caps null while level 4 is denied.</summary>
    private static IResult CapsView(MissionLimitsStore store) => Results.Json(
        store.TryRead(out var caps)
            ? new { available = true, caps = (object?)new { caps.MaxBudgetEur, caps.MaxDurationHours, caps.MaxSteps, caps.MaxReviewCycles } }
            : new { available = false, caps = (object?)null },
        WithNulls);

    /// <summary>The 503 of a change that could not be stored or audited (nothing changed).</summary>
    private static IResult Unavailable(LimitsChangeStatus status) =>
        status == LimitsChangeStatus.AuditFailed
            ? Fail(StatusCodes.Status503ServiceUnavailable, "audit_unavailable", "Registro di audit non scrivibile: modifica annullata.")
            : Fail(StatusCodes.Status503ServiceUnavailable, "store_unavailable", "Archivio non scrivibile: modifica annullata.");

    private static IResult Fail(int status, string code, string message) =>
        Results.Json(new { error = code, message }, statusCode: status);

    private sealed record BodyRead<T>(T? Body, IResult? Rejected)
        where T : class;

    /// <summary>
    /// Owner check, then the bounded JSON body. The owner check runs first, so a refused caller costs nothing; the body is capped (a
    /// chunked body has no Content-Length, so the server limit is set too) and a malformed one is a 400, never a 500.
    /// </summary>
    private static async Task<BodyRead<T>> ReadBodyAsync<T>(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, CancellationToken ct)
        where T : class
    {
        if (AutonomyEndpoints.RequireOwner(request, assistant, audit, route) is { } rejected)
        {
            return new BodyRead<T>(null, rejected);
        }

        if (request.ContentLength > MaxBodyBytes)
        {
            return new BodyRead<T>(null, TooLarge());
        }

        // Fixed text, never the Content-Type: a text/plain body or an unknown charset is a bad request, not a server fault.
        if (!request.HasJsonContentType())
        {
            return new BodyRead<T>(null, InvalidBody());
        }

        if (OwnerRouteKit.ApplyBodyCap(request, MaxBodyBytes))
        {
            return new BodyRead<T>(null, TooLarge());
        }

        try
        {
            var body = await request.ReadFromJsonAsync<T>(RyzhukJson.Options, ct);
            return body is null ? new BodyRead<T>(null, InvalidBody()) : new BodyRead<T>(body, null);
        }
        catch (BadHttpRequestException)
        {
            return new BodyRead<T>(null, TooLarge());
        }
        // InvalidOperationException: a Content-Type charset the framework does not know ("charset=bogus") is a bad body.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new BodyRead<T>(null, InvalidBody());
        }
    }

    private static IResult InvalidBody() =>
        Fail(StatusCodes.Status400BadRequest, "invalid_body", "Corpo JSON non valido (Content-Type application/json, numeri come numeri, date AAAA-MM-GGThh:mm:ssZ).");

    private static IResult TooLarge() =>
        Fail(StatusCodes.Status413PayloadTooLarge, "payload_too_large", "Richiesta troppo lunga.");

    private sealed record CapsBody(decimal? MaxBudgetEur, int? MaxDurationHours, int? MaxSteps, int? MaxReviewCycles);

    private sealed record MissionLimitsBody(decimal? BudgetCapEur, DateTimeOffset? DeadlineUtc, int? MaxSteps, int? MaxReviewCycles);
}
