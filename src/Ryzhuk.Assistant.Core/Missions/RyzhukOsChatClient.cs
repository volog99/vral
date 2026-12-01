using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.RyzhukOs;

namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>Tetto di spesa superato (402) su POST /models/chat - il chiamante mette la missione in pausa con questo motivo (RFC-008 §7, T-019b requisito 1).</summary>
public sealed class RyzhukOsChatBudgetExceededException(string reason) : Exception(reason);

/// <summary>Kill switch attivo (423) su POST /models/chat - come le altre rotte dell'Adapter (D7).</summary>
public sealed class RyzhukOsChatKillSwitchException(string reason) : Exception(reason);

/// <summary>
/// <see cref="IChatClient"/> (Microsoft.Extensions.AI) proprio dell'Assistant Service
/// verso i modelli (T-019b requisito 1): l'UNICO canale, chiama sempre e solo
/// POST /api/assistant-adapter/v1/models/chat via <see cref="RyzhukOsAdapterClient"/> -
/// mai una chiave API di un provider dentro l'Assistant. Nessuno streaming reale lato
/// Ryzhuk OS al 2026-09-28 (T-019a): <see cref="GetStreamingResponseAsync"/> esegue la
/// chiamata intera e la restituisce come un solo aggiornamento (corretto per un client
/// che implementa l'interfaccia, non un'approssimazione silenziosa - nessun dato perso).
/// </summary>
public sealed class RyzhukOsChatClient : IChatClient
{
    private readonly RyzhukOsAdapterClient _adapter;

    /// <summary>Ruolo di instradamento lato Ryzhuk OS (es. "executor", "reviewer") quando <see cref="ChatOptions.AdditionalProperties"/> non lo sovrascrive con la chiave "role".</summary>
    public string? DefaultRole { get; init; }

    /// <summary>Id della missione per cui questo client sta chiamando, se non sovrascritto da <see cref="ChatOptions.AdditionalProperties"/> ("mission_id").</summary>
    public string? DefaultMissionId { get; init; }

    /// <summary>Tetto di spesa residuo (T-019b requisito 1), se non sovrascritto da <see cref="ChatOptions.AdditionalProperties"/> ("budget_eur"). Passato qui invece che tramite <see cref="ChatOptions"/> a ogni chiamata: <see cref="Missions.MissionRunner"/> ne crea un'istanza per turno (il tetto residuo cambia a ogni turno) e la usa per costruire l'agente Microsoft.Agents.AI, senza dover far combaciare a mano il ChatOptions passato a RunAsync con quello dell'agente.</summary>
    public decimal? DefaultBudgetEur { get; init; }

    public RyzhukOsChatClient(RyzhukOsAdapterClient adapter)
    {
        _adapter = adapter;
    }

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var request = ToWireRequest(messages, options);
        var commandId = "chatclient:" + Guid.NewGuid().ToString("n");
        var result = await _adapter.ChatAsync(request, commandId, cancellationToken).ConfigureAwait(false);

        return result.Outcome switch
        {
            RyzhukOsAdapterOutcome.Ok => ToChatResponse(result.Value!),
            RyzhukOsAdapterOutcome.BudgetExceeded => throw new RyzhukOsChatBudgetExceededException(result.Error ?? "tetto di spesa superato (402)"),
            RyzhukOsAdapterOutcome.Blocked => throw new RyzhukOsChatKillSwitchException("kill switch attivo (423): " + (result.Error ?? "")),
            _ => throw new InvalidOperationException($"chiamata a Ryzhuk OS (/models/chat) fallita ({result.Outcome}): {result.Error}"),
        };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
        // Non possediamo RyzhukOsAdapterClient (singleton DI, vita del processo): niente da liberare qui.
    }

    // --------------------------------------------------------------- mapping

    private RyzhukOsChatRequest ToWireRequest(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var outbound = new List<RyzhukOsChatMessage>();
        foreach (var message in messages)
        {
            var results = message.Contents.OfType<FunctionResultContent>().ToList();
            if (results.Count > 0)
            {
                foreach (var result in results)
                {
                    outbound.Add(new RyzhukOsChatMessage { Role = "tool", ToolCallId = result.CallId, Content = FormatFunctionResult(result.Result) });
                }

                continue;
            }

            var calls = message.Contents.OfType<FunctionCallContent>()
                .Select(c => new RyzhukOsToolCall
                {
                    Id = c.CallId,
                    Function = new RyzhukOsToolCallFunction { Name = c.Name, Arguments = JsonSerializer.Serialize(c.Arguments, RyzhukJson.Options) },
                })
                .ToList();

            outbound.Add(new RyzhukOsChatMessage
            {
                Role = message.Role.Value,
                Content = string.IsNullOrEmpty(message.Text) ? null : message.Text,
                Name = message.AuthorName,
                ToolCalls = calls.Count > 0 ? calls : null,
            });
        }

        var tools = options?.Tools?.OfType<AIFunction>()
            .Select(f => new RyzhukOsToolDescriptorDto { Function = new RyzhukOsToolFunctionDto { Name = f.Name, Description = f.Description, Parameters = f.JsonSchema } })
            .ToList();

        var additional = options?.AdditionalProperties;
        var role = additional?.TryGetValue("role", out var roleValue) == true ? roleValue as string : DefaultRole;
        var missionId = additional?.TryGetValue("mission_id", out var missionValue) == true ? missionValue as string : DefaultMissionId;
        var budget = additional?.TryGetValue("budget_eur", out var budgetValue) == true && budgetValue is decimal d ? d : DefaultBudgetEur;

        return new RyzhukOsChatRequest
        {
            Messages = outbound,
            Tools = tools is { Count: > 0 } ? tools : null,
            Model = options?.ModelId,
            Role = role,
            MissionId = missionId,
            BudgetEur = budget,
        };
    }

    private static ChatResponse ToChatResponse(RyzhukOsChatResponse response)
    {
        var contents = new List<AIContent>();
        if (!string.IsNullOrEmpty(response.Message.Content))
        {
            contents.Add(new TextContent(response.Message.Content));
        }

        if (response.Message.ToolCalls is { Count: > 0 } toolCalls)
        {
            foreach (var call in toolCalls)
            {
                var args = ParseArguments(call.Function.Arguments);
                contents.Add(new FunctionCallContent(call.Id, call.Function.Name, args));
            }
        }

        var role = response.Message.Role switch
        {
            "assistant" => ChatRole.Assistant,
            "system" => ChatRole.System,
            "user" => ChatRole.User,
            "tool" => ChatRole.Tool,
            var other => new ChatRole(other),
        };

        var chatMessage = new ChatMessage(role, contents);
        var usage = response.Usage is { } u
            ? new UsageDetails { InputTokenCount = u.PromptTokens, OutputTokenCount = u.CompletionTokens, TotalTokenCount = u.PromptTokens + u.CompletionTokens }
            : null;

        var chatResponse = new ChatResponse(chatMessage) { ModelId = response.Model, Usage = usage };
        if (response.CostEur is { } cost)
        {
            chatResponse.AdditionalProperties = new AdditionalPropertiesDictionary { ["cost_eur"] = cost };
        }

        return chatResponse;
    }

    private static IDictionary<string, object?> ParseArguments(string argumentsJson)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, object?>>(argumentsJson, RyzhukJson.Options);
            return parsed ?? new Dictionary<string, object?>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, object?> { ["_raw"] = argumentsJson };
        }
    }

    private static string FormatFunctionResult(object? result) => result switch
    {
        null => "",
        string s => s,
        _ => JsonSerializer.Serialize(result, RyzhukJson.Options),
    };
}
