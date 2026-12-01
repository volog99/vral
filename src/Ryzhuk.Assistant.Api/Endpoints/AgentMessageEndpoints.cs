using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-046a: <c>GET /agent-messages</c>, the owner's read-only view of the unified agent-message registry (who sent what to whom,
/// for which project and activity, with what certainty and visibility). Behind the owner bearer middleware, and every origin but
/// <c>owner_command</c> gets 403 before anything is read. The rows hold ids, codes and lengths only (the store never keeps an answer
/// text or a secret); there is no write route: only the execution service appends.
/// </summary>
public static class AgentMessageEndpoints
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/agent-messages", (string? project, string? activity, string? agent, string? correlation, string? limit, HttpRequest request, AssistantService assistant, AgentMessageStore store) =>
        {
            if (ResearchEndpoints.RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            var take = AgentMessageStore.DefaultLimit;
            if (limit is not null
                && (!int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out take) || take < 1 || take > AgentMessageStore.MaxLimit))
            {
                return Results.Json(new { error = "invalid_limit", message = $"limit deve essere tra 1 e {AgentMessageStore.MaxLimit}" }, statusCode: StatusCodes.Status400BadRequest);
            }

            var items = store.Query(new AgentMessageFilter(Blank(project), Blank(activity), Blank(agent), Blank(correlation), take));
            return Results.Json(new AgentMessagesResponse([.. items.Select(ToDto)]));
        });

    private static string? Blank(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static AgentMessageDto ToDto(AgentMessage m) => new(
        m.Id, m.CreatedAt, m.Sender, m.Recipient, m.Kind, m.ProjectId, m.ActivityId, m.CorrelationId, m.RunId, m.Certainty, m.Summary, m.Visibility);

    private sealed record AgentMessagesResponse(AgentMessageDto[] Items);

    private sealed record AgentMessageDto(
        string Id,
        DateTimeOffset CreatedAt,
        string Sender,
        string Recipient,
        string Kind,
        string? ProjectId,
        string? ActivityId,
        string CorrelationId,
        string RunId,
        string? Certainty,
        string Summary,
        string Visibility);
}
