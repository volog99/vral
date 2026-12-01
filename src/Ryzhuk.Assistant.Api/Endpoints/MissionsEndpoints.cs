using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Api.Trust;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// GET/POST /missions, POST /missions/{id}/cancel (T-019b, RFC-008 §7,
/// contracts/assistant-control.openapi.yaml). La creazione passa dal Control Plane Gate
/// come ogni altro endpoint mutante (capability "missions"): allow esegue la missione
/// fino a uno stato terminale del turno nella stessa richiesta, require_approval la
/// mette in coda come le altre azioni (T-016 pattern).
/// </summary>
public static class MissionsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/missions", (HttpRequest request, HttpResponse response, MissionService missions) =>
            ApiHelpers.TryParsePage(request, out var page, out var error)
                ? ApiHelpers.PagedOk(response, missions.ListPage(page).Map(MissionService.ToDto))
                : error!);

        group.MapGet("/missions/{id}", (string id, MissionService missions) =>
        {
            var detail = missions.GetDetail(id);
            return detail is null ? ApiHelpers.NotFound($"missione non trovata: {id}") : Results.Ok(detail);
        });

        group.MapPost("/missions", async (HttpRequest request, AssistantService assistant, ControlPlaneGate gate, MissionService missions) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            MissionCreateRequest? createRequest;
            try
            {
                createRequest = await request.ReadFromJsonAsync<MissionCreateRequest>(RyzhukJson.Options);
            }
            catch (System.Text.Json.JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (createRequest is null)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante");
            }

            var validation = missions.Validate(createRequest);
            if (!validation.Ok)
            {
                return ApiHelpers.ValidationError(validation.Error!);
            }

            GateResult result;
            try
            {
                result = await gate.ExecuteAsync(new GateRequest
                {
                    Origin = origin,
                    Capability = "missions",
                    RiskClass = RiskClass.G2ReversibleExperiment,
                    ActionName = "mission.create",
                    CorrelationId = ApiHelpers.CorrelationId(request),
                    ResourceRef = "mission:new",
                    PendingActionKind = "mission.create",
                    PayloadJson = System.Text.Json.JsonSerializer.Serialize(createRequest, RyzhukJson.Options),
                }, async () => MissionService.ToDto(await missions.CreateAsync(createRequest, validation.ResolvedWorkingFolder!, request.HttpContext.RequestAborted)));
            }
            catch (CapabilityEmergencyStopException)
            {
                // The stop engaged after the gate's decision (a stopped mode is already denied by the gate): nothing was cloned, stored or queued.
                return EmergencyStopActive();
            }

            if (result.Status == GateStatus.Executed)
            {
                return Results.Json(new { decision = result.Decision, result = result.Value }, statusCode: StatusCodes.Status201Created);
            }

            return ApiHelpers.ToHttpResult(result);
        });

        group.MapPost("/missions/{id}/cancel", async (string id, CancellationToken ct, HttpRequest request, AssistantService assistant, MissionService missions) =>
        {
            if (RequireOwnerCommand(request, assistant) is { } refused)
            {
                return refused;
            }

            var cancelled = await missions.CancelAsync(id, ct);
            return cancelled is null ? ApiHelpers.NotFound($"missione non trovata: {id}") : Results.Ok(new { result = MissionService.ToDto(cancelled) });
        });

        group.MapPost("/missions/{id}/resume", async (string id, MissionService missions, HttpRequest request) =>
        {
            try
            {
                var resumed = await missions.ResumeAsync(id, request.HttpContext.RequestAborted);
                return resumed is null ? ApiHelpers.NotFound($"missione non trovata: {id}") : Results.Ok(new { result = MissionService.ToDto(resumed) });
            }
            catch (CapabilityEmergencyStopException)
            {
                return EmergencyStopActive();
            }
        });

        group.MapPost("/missions/{id}/pause", (string id, MissionService missions) =>
        {
            var paused = missions.Pause(id);
            return paused is null ? ApiHelpers.NotFound($"missione non trovata: {id}") : Results.Ok(new { result = MissionService.ToDto(paused) });
        });

        group.MapPost("/missions/{id}/approve", async (string id, HttpRequest request, AssistantService assistant, MissionService missions, IZoneAuthorizer zones, OperationProofStash stash, ITrustRequestContext context, TimeProvider time, CancellationToken ct) =>
        {
            if (RequireOwnerCommand(request, assistant) is { } refused)
            {
                return refused;
            }

            var body = await ApproveRouteGuard.ReadBodyAsync(request, ct);
            if (body.Refusal is { } badBody)
            {
                return badBody;
            }

            var (challengeId, badChallenge) = ApproveRouteGuard.ChallengeIdOf(body.Root);
            if (badChallenge is not null)
            {
                return badChallenge;
            }

            // TRUST10B2: the zone check runs on the stored mission before anything changes; the approve then only applies to that content (compare-and-swap).
            string? authorizedSha256 = null;
            if (missions.Get(id) is { } mission)
            {
                var content = MissionService.ApprovalContentJson(mission);
                var text = TrustTransactionText.Build("approve mission", id, content);
                if (ApproveRouteGuard.Check(zones, stash, context, time, (ZoneIds.Jobs, ZoneOperation.Write), text, challengeId) is { } notProven)
                {
                    return notProven;
                }

                authorizedSha256 = ContentHash.Sha256Hex(content);
            }

            try
            {
                var approved = await missions.ApproveAsync(id, authorizedSha256, ct);
                return approved is null ? ApiHelpers.NotFound($"missione non trovata: {id}") : Results.Ok(new { result = MissionService.ToDto(approved) });
            }
            catch (CapabilityEmergencyStopException)
            {
                return EmergencyStopActive();
            }
            catch (MissionContentChangedException)
            {
                return ApiHelpers.ContentChanged();
            }
        });

        group.MapPost("/missions/{id}/reject", async (string id, HttpRequest request, AssistantService assistant, MissionService missions) =>
        {
            if (RequireOwnerCommand(request, assistant) is { } refused)
            {
                return refused;
            }

            MissionRejectRequest? rejectRequest;
            try
            {
                rejectRequest = await request.ReadFromJsonAsync<MissionRejectRequest>(RyzhukJson.Options);
            }
            catch (System.Text.Json.JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (rejectRequest is null || string.IsNullOrWhiteSpace(rejectRequest.Note))
            {
                return ApiHelpers.ValidationError("note obbligatoria");
            }

            try
            {
                var rejected = await missions.RejectAsync(id, rejectRequest.Note, request.HttpContext.RequestAborted);
                return rejected is null ? ApiHelpers.NotFound($"missione non trovata: {id}") : Results.Ok(new { result = MissionService.ToDto(rejected) });
            }
            catch (CapabilityEmergencyStopException)
            {
                return EmergencyStopActive();
            }
        });
    }

    /// <summary>A-008: approve/reject/cancel are the owner's explicit decisions; same origin rule as /approvals/{id}/approve (owner_command only).</summary>
    internal static IResult? RequireOwnerCommand(HttpRequest request, AssistantService assistant)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
        {
            return err!;
        }

        return origin.Type == ActionOriginType.OwnerCommand
            ? null
            : Results.Json(new { error = "forbidden", message = "solo il proprietario puo' decidere (owner_command)" }, statusCode: StatusCodes.Status403Forbidden);
    }

    /// <summary>SECFIX1: create/resume/approve/reject are refused (not queued) while the emergency stop is engaged; the service already audited the refusal.</summary>
    internal static IResult EmergencyStopActive() =>
        Results.Json(new { error = "emergency_stop_active", message = "emergency stop attivo: lascia lo stop (DELETE /v1/assistant/emergency-stop) prima di creare, riprendere, approvare o rifiutare" }, statusCode: StatusCodes.Status409Conflict);

    private sealed record MissionRejectRequest(string Note);
}
