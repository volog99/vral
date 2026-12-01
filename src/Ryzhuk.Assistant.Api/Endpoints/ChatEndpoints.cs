using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-040a: the owner's single Italian chat. <c>POST /chat</c> classifies a message and answers it, executes it as an order
/// or proposes a plan; <c>GET /chat/{id}</c> returns the conversation; <c>POST /chat/proposals/{id}/confirm</c> turns a proposed
/// plan into a mission. All three sit behind the owner bearer middleware and need the <c>owner_command</c> origin; the
/// policy checks for orders and confirmations live in <see cref="ChatService"/> and refuse in safe mode and emergency stop.
/// </summary>
public static class ChatEndpoints
{
    private const int MaxBodyBytes = 64 * 1024;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/chat", async (HttpRequest request, AssistantService assistant, ChatService chat, Ryzhuk.Assistant.Core.Security.Trust.DuressPhraseMatcher duressPhrase, Ryzhuk.Assistant.Core.Security.Trust.IDuressSignal duress, Ryzhuk.Assistant.Core.Audit.AuditLedger audit, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            // RequireOwner validated the headers already; the origin is read again for the service call.
            ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out _);

            if (request.ContentLength > MaxBodyBytes)
            {
                return Results.Json(new { error = "payload_too_large", message = "Messaggio troppo lungo." }, statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            ChatRequest? body;
            try
            {
                body = await request.ReadFromJsonAsync<ChatRequest>(RyzhukJson.Options, ct);
            }
            catch (System.Text.Json.JsonException)
            {
                return ApiHelpers.ValidationError("corpo JSON non valido");
            }

            if (body is null)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante");
            }

            // VO-21: before the message is stored or sent to a model; the chat then goes on identically.
            Ryzhuk.Assistant.Core.Security.Trust.DuressChatHook.Check(duressPhrase, duress, audit, body.Text);
            return ToHttp(await chat.HandleMessageAsync(body.ConversationId, body.Text, origin, ApiHelpers.CorrelationId(request), ct));
        });

        group.MapGet("/chat/{conversationId}", (string conversationId, HttpRequest request, AssistantService assistant, ChatService chat) =>
        {
            if (RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            return chat.GetConversation(conversationId) is { } view
                ? Results.Ok(new
                {
                    conversation_id = view.ConversationId,
                    turns = view.Turns,
                    proposals = view.Proposals.Select(p => new { id = p.Id, summary = p.Summary, steps = p.Steps, status = p.Status, mission_id = p.MissionId, repository = p.RepositoryId }),
                })
                : ApiHelpers.NotFound("conversazione non trovata");
        });

        group.MapPost("/chat/proposals/{proposalId}/confirm", async (string proposalId, HttpRequest request, AssistantService assistant, ChatService chat, CancellationToken ct) =>
        {
            // Not RequireOwner: a non-owner origin is answered (and audited) by the service itself.
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            return ToHttp(await chat.ConfirmProposalAsync(proposalId, origin, ApiHelpers.CorrelationId(request), ct));
        });
    }

    private static IResult ToHttp(ChatResult result)
    {
        if (result.Outcome == ChatOutcome.Ok)
        {
            return Results.Ok(result.Response);
        }

        var (status, code) = result.Outcome switch
        {
            ChatOutcome.Denied => (StatusCodes.Status403Forbidden, "forbidden"),
            ChatOutcome.Rejected => (StatusCodes.Status409Conflict, "conflict"),
            ChatOutcome.NotFound => (StatusCodes.Status404NotFound, "not_found"),
            ChatOutcome.Invalid => (StatusCodes.Status422UnprocessableEntity, "validation_error"),
            _ => (StatusCodes.Status503ServiceUnavailable, "model_unavailable"),
        };
        return Results.Json(new { error = code, message = result.Message, detail = result.Response }, statusCode: status);
    }

    private static IResult? RequireOwner(HttpRequest request, AssistantService assistant, out ActionOrigin origin)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out origin, out var error))
        {
            return error!;
        }

        return origin.Type == ActionOriginType.OwnerCommand
            ? null
            : Results.Json(new { error = "forbidden", message = "solo il proprietario può usare la chat (owner_command)" }, statusCode: StatusCodes.Status403Forbidden);
    }

    private sealed record ChatRequest(string? ConversationId, string? Text);
}
