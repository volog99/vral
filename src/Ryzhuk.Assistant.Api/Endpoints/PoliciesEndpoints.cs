using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Regole del motore di policy (T-016, requisito 5): GET /policies, PATCH /policies/{id}.
/// TASK-028: ogni cambio effettivo dei tre valori crea una versione (GET /policies/versions,
/// GET /policies/versions/{version}) e POST /policies/versions/{version}/rollback li ripristina
/// passando dallo STESSO percorso di PATCH /config (stessa decisione, stesse approvazioni).
/// RFC-008 §4.3: "le policy espongono authority.confirm_irreversible_external,
/// authority.asr_min_confidence e la modalita'" — sono quindi le stesse tre leve gia'
/// esposte da /config (stessa gating "config_change"), solo indirizzabili una a una.
/// </summary>
public static class PoliciesEndpoints
{
    private const string ConfirmIrreversible = PolicyRuleIds.ConfirmIrreversibleExternal;
    private const string AsrMinConfidence = PolicyRuleIds.AsrMinConfidence;
    private const string AutonomyModeId = PolicyRuleIds.AutonomyMode;
    private const int DefaultVersionsLimit = 50;
    private const int MaxVersionsLimit = 200;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/policies", (AssistantService service) =>
        {
            var config = service.GetConfig();
            IReadOnlyList<PolicyRuleDto> rules =
            [
                new PolicyRuleDto
                {
                    Id = ConfirmIrreversible,
                    Description = "Azioni irreversibili verso l'esterno chiedono conferma anche su owner_command (RFC-008 §4.2).",
                    Value = config.Authority.ConfirmIrreversibleExternal,
                },
                new PolicyRuleDto
                {
                    Id = AsrMinConfidence,
                    Description = "Soglia ASR sotto cui un ordine vocale diventa richiesta di chiarimento (RFC-008 §4.2).",
                    Value = config.Authority.AsrMinConfidence,
                },
                new PolicyRuleDto
                {
                    Id = AutonomyModeId,
                    Description = "Modalita' operativa corrente (D6, RFC-008 §4.1).",
                    Value = config.AutonomyMode.ToString(),
                    ControlPlane = true,
                },
            ];
            return Results.Ok(rules);
        });

        // POLICYSIM1 «Prova un permesso»: read-only dry run of the real gate. No audit, no approval, no state change; bad input is
        // answered with a fixed Italian sentence and never echoed back.
        group.MapGet("/policies/simulate", (HttpRequest request, AssistantService service) =>
        {
            // A repeated parameter is ambiguous (the host would join the values): refuse it instead of picking one.
            if (request.Query["permission"].Count > 1 || request.Query["origin"].Count > 1 || request.Query["risk"].Count > 1)
            {
                return SimulateError("duplicate_parameter", "Ogni parametro va indicato una sola volta: togli le ripetizioni.");
            }

            var permission = request.Query["permission"].ToString();
            if (!PolicySimulation.IsKnownPermission(permission))
            {
                return SimulateError("invalid_permission", "Permesso sconosciuto: scegli uno dei permessi dell'elenco.");
            }

            if (!PolicySimulation.TryParseOrigin(request.Query["origin"].ToString(), out _, out var originType))
            {
                return SimulateError("invalid_origin", "Origine sconosciuta: usa owner_command, self_initiative o untrusted_content.");
            }

            var riskText = request.Query["risk"].ToString();
            if (string.IsNullOrEmpty(riskText))
            {
                riskText = PolicySimulation.DefaultRisk;
            }

            if (!PolicySimulation.TryParseRisk(riskText, out _, out _))
            {
                return SimulateError("invalid_risk", "Rischio sconosciuto: usa low, medium, high o critical.");
            }

            var result = PolicySimulation.Run(service, permission, originType, riskText);
            return Results.Ok(new
            {
                permission = result.Permission,
                origin = result.Origin,
                risk = result.Risk,
                decision = result.Decision.Decision,
                reason_it = result.ReasonIt,
                required_approval = result.Decision.RequiredApproval,
                enforced = result.Enforced,
                mode = result.Mode,
                simulated_path = result.SimulatedPath,
                assumptions = result.Assumptions,
                note_it = result.NoteIt,
            });
        });

        group.MapPatch("/policies/{id}", async (string id, HttpRequest request, AssistantService service) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, service.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            PolicyPatchRequest? patchRequest;
            try
            {
                patchRequest = await request.ReadFromJsonAsync<PolicyPatchRequest>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (patchRequest is null)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante");
            }

            ConfigPatch configPatch;
            try
            {
                configPatch = id switch
                {
                    ConfirmIrreversible => new ConfigPatch { ConfirmIrreversibleExternal = patchRequest.Value.GetBoolean() },
                    AsrMinConfidence => new ConfigPatch { AsrMinConfidence = patchRequest.Value.GetDouble() },
                    AutonomyModeId => new ConfigPatch { AutonomyMode = JsonSerializer.Deserialize<AutonomyMode>(patchRequest.Value.GetRawText(), RyzhukJson.Options) },
                    _ => throw new KeyNotFoundException(),
                };
            }
            catch (KeyNotFoundException)
            {
                return ApiHelpers.NotFound($"regola di policy non trovata: {id}");
            }
            catch (Exception ex) when (ex is InvalidOperationException or JsonException or FormatException)
            {
                return ApiHelpers.ValidationError($"valore non valido per {id}: {ex.Message}");
            }

            var correlationId = ApiHelpers.CorrelationId(request);
            return ToHttpResult(service.PatchConfig(configPatch, origin, correlationId, PolicyVersionSources.PolicyPatch));
        });

        // "versions" is a literal segment: it never collides with PATCH /policies/{id}.
        group.MapGet("/policies/versions", (HttpRequest request, AssistantService service) =>
        {
            var limit = DefaultVersionsLimit;
            if (request.Query.TryGetValue("limit", out var limitText)
                && (!int.TryParse(limitText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out limit) || limit < 1))
            {
                return ApiHelpers.BadRequest("limit deve essere un intero >= 1");
            }

            int? before = null;
            if (request.Query.TryGetValue("before", out var beforeText))
            {
                if (!int.TryParse(beforeText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsedBefore))
                {
                    return ApiHelpers.BadRequest("before deve essere un numero di versione");
                }

                before = parsedBefore;
            }

            return Results.Ok(service.ListPolicyVersions(Math.Min(limit, MaxVersionsLimit), before));
        });

        group.MapGet("/policies/versions/{version:int}", (int version, AssistantService service) =>
            service.GetPolicyVersion(version) is { } found ? Results.Ok(found) : VersionNotFound(version));

        group.MapPost("/policies/versions/{version:int}/rollback", (int version, HttpRequest request, AssistantService service) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, service.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            var outcome = service.RollbackPolicyVersion(version, origin, ApiHelpers.CorrelationId(request));
            return outcome.Status switch
            {
                PolicyRollbackStatus.NotFound => VersionNotFound(version),
                PolicyRollbackStatus.EmergencyRefused => Results.Json(
                    new { error = "policy_rollback_emergency", message = "il rollback non entra ne' esce da emergency_stop: usa emergency stop / resume" },
                    statusCode: StatusCodes.Status409Conflict),
                PolicyRollbackStatus.NoChange => Results.Ok(new { no_change = true }),
                _ => ToHttpResult(outcome.Patch!),
            };
        });
    }

    private static IResult SimulateError(string code, string message) =>
        Results.Json(new { error = code, message }, statusCode: StatusCodes.Status400BadRequest);

    private static IResult VersionNotFound(int version) =>
        Results.Json(new { error = "policy_version_not_found", message = $"versione di policy non trovata: {version}" }, statusCode: StatusCodes.Status404NotFound);

    /// <summary>Same mapping as PATCH /config for a decision: 200 allow, 202 require_approval (+approval_id), 403 otherwise.</summary>
    private static IResult ToHttpResult(ConfigPatchResult result)
    {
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

        return Results.Ok(new { decision = result.Decision, result = result.UpdatedConfig });
    }
}
