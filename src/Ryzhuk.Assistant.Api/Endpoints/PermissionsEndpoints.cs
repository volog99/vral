using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Matrice permessi D8 (T-016, requisito 5): GET/PATCH /permissions. Riusa
/// AssistantService.PatchConfig (stato e scope persistiti in ConfigDto.Permissions,
/// gia' governata dal motore come capacita' di Control Plane "config_change" — RFC-008
/// §4.3: sempre allow per owner_command, coerente con "il proprietario puo' spegnere o
/// restringere qualsiasi voce dal pannello").
/// </summary>
public static class PermissionsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/permissions", (AssistantService service) => Results.Ok(ToViews(service.GetConfig().Permissions)));

        group.MapPatch("/permissions", async (HttpRequest request, AssistantService service) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, service.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            Dictionary<string, PermissionEntry>? patch;
            try
            {
                patch = await request.ReadFromJsonAsync<Dictionary<string, PermissionEntry>>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (patch is null || patch.Count == 0)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante o vuoto");
            }

            var correlationId = ApiHelpers.CorrelationId(request);
            var result = service.PatchConfig(new ConfigPatch { Permissions = patch }, origin, correlationId);
            if (result.ValidationError is not null)
            {
                return ApiHelpers.ValidationError(result.ValidationError);
            }

            if (result.Decision!.Decision == PolicyOutcome.RequireApproval)
            {
                return Results.Json(new { decision = result.Decision, approval_id = result.ApprovalId }, statusCode: StatusCodes.Status202Accepted);
            }

            if (result.Decision.Decision != PolicyOutcome.Allow)
            {
                return Results.Json(new { decision = result.Decision }, statusCode: StatusCodes.Status403Forbidden);
            }

            var notEnforced = patch.Keys.Where(name => !PermissionCatalog.IsEnforced(name)).Order(StringComparer.Ordinal).ToArray();
            return Results.Ok(new { decision = result.Decision, result = result.UpdatedConfig!.Permissions, not_enforced = notEnforced });
        });
    }

    /// <summary>PERMREAL1A: stored matrix to read views; a name in <see cref="PermissionCatalog.NotYetEnforced"/> is never "on".</summary>
    private static Dictionary<string, PermissionView> ToViews(IReadOnlyDictionary<string, PermissionEntry> permissions) =>
        permissions.ToDictionary(
            kv => kv.Key,
            kv =>
            {
                var enforced = PermissionCatalog.IsEnforced(kv.Key);
                return new PermissionView
                {
                    State = kv.Value.State,
                    Scope = kv.Value.Scope,
                    OwnerCommandOnly = kv.Value.OwnerCommandOnly,
                    Enforced = enforced,
                    EffectiveState = enforced ? RyzhukJson.EnumLabel(kv.Value.State) : PermissionEffectiveStates.NotEnforced,
                };
            });
}
