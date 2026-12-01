using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Tool-calls (T-016, requisito 4): /tool-calls/preview (dry-run, nessun effetto),
/// /tool-calls/approve (esegue una previsualizzazione), /tool-calls (invocazione reale
/// diretta, aggiunta all'OpenAPI da questo incarico). Tutte e tre passano dal motore di
/// regole (capability read_files/write_files/execute_commands per i tool locali,
/// tool_manage per gli MCP, rischio dalla matrice del tool).
/// </summary>
public static class ToolCallsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/tool-calls/preview", async (HttpRequest request, ToolRegistry tools, ToolCallPreviewStore previews) =>
        {
            var call = await ReadToolCall(request);
            if (call.Error is not null)
            {
                return call.Error;
            }

            var plan = tools.PlanToolCall(call.Value!.ToolId, call.Value.Input);
            if (plan is null)
            {
                return ApiHelpers.NotFound($"tool non trovato: {call.Value.ToolId}");
            }

            var tool = tools.Get(call.Value.ToolId)!;
            var (validated, validationError) = ToolRegistry.ValidateInput(tool, call.Value.Input);
            var (previewId, expiresAt) = previews.Add(call.Value);

            var decision = new PolicyDecision
            {
                Decision = PolicyOutcome.Allow, // solo indicativo: la decisione vera si calcola su /tool-calls e /tool-calls/approve con l'origine reale.
                Reason = "anteprima: nessun effetto",
                Origin = ActionOriginType.OwnerCommand,
                SnapshotRequired = plan.Destructive,
            };

            var preview = new ToolCallPreview
            {
                PreviewId = previewId,
                ToolId = call.Value.ToolId,
                ValidatedAgainstSchema = validated,
                ValidationError = validationError,
                Risk = tool.Risk,
                SnapshotRequired = plan.Destructive,
                WouldTouch = plan.ResourceHint,
                ExpiresAt = expiresAt.ToString("O"),
            };
            return Results.Ok(new { preview, decision });
        });

        group.MapPost("/tool-calls/approve", async (HttpRequest request, AssistantService assistant, ControlPlaneGate gate, ToolRegistry tools, ToolCallPreviewStore previews) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            ToolCallApproveRequest? approveRequest;
            try
            {
                approveRequest = await request.ReadFromJsonAsync<ToolCallApproveRequest>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (approveRequest is null)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante");
            }

            var call = previews.Consume(approveRequest.PreviewId);
            if (call is null)
            {
                return ApiHelpers.NotFound("anteprima non trovata o scaduta: " + approveRequest.PreviewId);
            }

            return await ExecuteToolCallAsync(call, origin, request, gate, tools);
        });

        // Invocazione reale diretta (T-016 requisito 4, aggiunto all'OpenAPI da questo incarico).
        group.MapPost("/tool-calls", async (HttpRequest request, AssistantService assistant, ControlPlaneGate gate, ToolRegistry tools) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            var call = await ReadToolCall(request);
            if (call.Error is not null)
            {
                return call.Error;
            }

            return await ExecuteToolCallAsync(call.Value!, origin, request, gate, tools);
        });
    }

    private static async Task<(ToolCallRequest? Value, IResult? Error)> ReadToolCall(HttpRequest request)
    {
        ToolCallRequest? call;
        try
        {
            call = await request.ReadFromJsonAsync<ToolCallRequest>(RyzhukJson.Options);
        }
        catch (JsonException ex)
        {
            return (null, ApiHelpers.ValidationError(ex.Message));
        }

        return call is null ? (null, ApiHelpers.ValidationError("corpo JSON mancante")) : (call, null);
    }

    private static async Task<IResult> ExecuteToolCallAsync(ToolCallRequest call, ActionOrigin origin, HttpRequest request, ControlPlaneGate gate, ToolRegistry tools)
    {
        var plan = tools.PlanToolCall(call.ToolId, call.Input);
        if (plan is null)
        {
            return ApiHelpers.NotFound($"tool non trovato: {call.ToolId}");
        }

        var tool = tools.Get(call.ToolId)!;
        var (validated, validationError) = ToolRegistry.ValidateInput(tool, call.Input);
        if (!validated)
        {
            return ApiHelpers.ValidationError(validationError ?? "input non valido");
        }

        var result = await gate.ExecuteAsync(new GateRequest
        {
            Origin = origin,
            Capability = plan.Capability,
            RiskClass = plan.Risk,
            Destructive = plan.Destructive,
            // T-016 revisione requisito 3: confirmation_required sul tool e' EFFETTIVO,
            // qualunque sia l'origine (anche owner_command in perimetro, che altrimenti
            // sarebbe allow diretto).
            ForceRequireApproval = tool.ConfirmationRequired,
            ActionName = "tool_call.execute",
            CorrelationId = ApiHelpers.CorrelationId(request),
            ResourceRef = $"tool:{call.ToolId}",
            PendingActionKind = "tool_call.execute",
            PayloadJson = JsonSerializer.Serialize(call, RyzhukJson.Options),
        }, async () => await tools.ExecuteAsync(call.ToolId, call.Input, request.HttpContext.RequestAborted));

        return ApiHelpers.ToHttpResult(result);
    }
}
