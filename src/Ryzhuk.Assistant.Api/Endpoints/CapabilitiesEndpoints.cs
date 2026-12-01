using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api;

public static class CapabilitiesEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/capabilities", (CapabilityRegistry registry, CapabilityScope scope, CapabilityEmergencyStop emergencyStop) =>
            Results.Ok(new
            {
                capabilities = registry.List(),
                allowedPaths = scope.AllowedPaths,
                allowedProcesses = scope.AllowedProcesses,
                emergencyStop = emergencyStop.IsActive
            }));

        group.MapGet("/emergency-stop", (CapabilityEmergencyStop emergencyStop) =>
            Results.Ok(new { active = emergencyStop.IsActive }));

        // SECFIX1 (audit F1): the persisted autonomy mode is the only source of truth; the flag is a mirror driven by AssistantService.
        // POST enters the stop through the normal mode-change path (persisted, audited, processes and missions halted). Whoever holds the
        // owner bearer may stop: origin headers are optional here and a missing or malformed set falls back to the local owner origin,
        // because a stop can only make the system safer and must never be refusable. Idempotent: a second POST keeps the first pre-emergency mode.
        group.MapPost("/emergency-stop", (HttpRequest request, AssistantService service, CapabilityEmergencyStop emergencyStop) =>
        {
            var origin = ActionOriginHeaderParser.TryParse(request.Headers, service.GetConfig().Authority.AsrMinConfidence, out var parsed, out _)
                ? parsed
                : ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli);
            service.EngageEmergencyStop(origin, ApiHelpers.CorrelationId(request));
            return Results.Ok(new { active = emergencyStop.IsActive });
        });

        // DELETE leaves the stop only through the Resume lifecycle: a well-formed origin is required (400 otherwise), the policy engine
        // decides (403 / 202 with an approval for non-owner origins) and the pre-emergency mode (supervised if unknown) is restored.
        // Not stopped = 200 no-op.
        group.MapDelete("/emergency-stop", (HttpRequest request, AssistantService service, CapabilityEmergencyStop emergencyStop) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, service.GetConfig().Authority.AsrMinConfidence, out var origin, out var errorResult))
            {
                return errorResult!;
            }

            var result = service.LeaveEmergencyStop(origin, ApiHelpers.CorrelationId(request));
            if (result.Conflict)
            {
                return ApiHelpers.Conflict(result.ConflictReason ?? "conflict");
            }

            return result.Decision?.Decision switch
            {
                null or PolicyOutcome.Allow => Results.Ok(new { active = emergencyStop.IsActive }),
                PolicyOutcome.RequireApproval when !string.IsNullOrWhiteSpace(result.ApprovalId) =>
                    Results.Json(new { active = emergencyStop.IsActive, approval_id = result.ApprovalId }, statusCode: StatusCodes.Status202Accepted),
                PolicyOutcome.Deny => Results.Json(new { active = emergencyStop.IsActive, decision = result.Decision }, statusCode: StatusCodes.Status403Forbidden),
                _ => Results.Json(new { error = "internal_error", active = emergencyStop.IsActive }, statusCode: StatusCodes.Status500InternalServerError),
            };
        });

        group.MapPost("/capabilities/execute", async (
            CapabilityExecutionDto dto,
            CapabilityGateway gateway,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(dto.CapabilityId))
                return Results.BadRequest(new { error = "capability_id is required" });

            try
            {
                var result = await gateway.ExecuteAsync(
                    new CapabilityRequest(
                        dto.CapabilityId,
                        string.IsNullOrWhiteSpace(dto.RequestedBy) ? "local-api" : dto.RequestedBy,
                        string.IsNullOrWhiteSpace(dto.Reason) ? "local API request" : dto.Reason,
                        dto.Parameters),
                    cancellationToken);

                return Results.Ok(new { capabilityId = dto.CapabilityId, result });
            }
            catch (CapabilityEmergencyStopException)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });
    }

    public sealed record CapabilityExecutionDto(
        string CapabilityId,
        string? RequestedBy,
        string? Reason,
        IReadOnlyDictionary<string, string>? Parameters);
}
