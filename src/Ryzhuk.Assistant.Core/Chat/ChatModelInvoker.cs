using System.Text.Json;
using Json.Schema;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Core.Cache;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.Chat;

/// <summary>The text a model produced and the model that produced it; <see cref="CostEur"/> is what a paid call was booked at (0 for a local model).</summary>
public sealed record ChatModelReply(string Text, string Model, decimal CostEur = 0m)
{
    /// <summary>True when the model reported a prompt as long as the whole context window: its start was probably dropped.</summary>
    public bool ContextTruncated { get; init; }
}

/// <summary>No model of the chain could be reached or none answered: Ollama is down or the model is not installed.</summary>
public sealed class ChatModelUnavailableException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Type name of the underlying failure, safe for the audit (never the message, which may carry a URL or text).</summary>
    public string Cause => InnerException?.GetType().Name ?? "none";
}

/// <summary>
/// The only place that talks to the model: one <see cref="IChatClient"/> (Ollama today, whatever 042 routes to later),
/// tried with the configured model first and then with each fallback model.
/// </summary>
public sealed class ChatModelInvoker
{
    private readonly IChatClient _client;
    private readonly ChatSettings _settings;
    private readonly CallCache? _cache;
    private readonly Core.Budget.UsageGuard? _usage;
    private readonly ILogger? _logger;

    /// <param name="cache">OBS1c: reuses a valid structured (temperature 0) answer for the same model chain, prompt and schema; null or disabled = every call goes to the model.</param>
    /// <param name="usage">OBS1 follow-up: the tokens of every local call are booked against the day (and the mission in scope) so the owner's token caps see them; null = not booked.</param>
    public ChatModelInvoker(IChatClient client, ChatSettings settings, CallCache? cache = null, Core.Budget.UsageGuard? usage = null, ILogger? logger = null)
    {
        _logger = logger;
        _client = client;
        _settings = settings;
        _cache = cache;
        _usage = usage;
    }

    /// <summary>FEATM1A: true when the Ollama endpoint of this invoker is loopback, so the text sent to it never leaves the PC; an unparsable URL is not local.</summary>
    internal bool IsLocalEndpoint => Uri.TryCreate(_settings.OllamaBaseUrl, UriKind.Absolute, out var uri) && ChatSettings.IsLoopbackHost(uri);

    /// <summary>Attempts of <see cref="CompleteStructuredAsync"/>: the first call and exactly one retry.</summary>
    public const int StructuredAttempts = 2;

    /// <param name="jsonOnly">Asks the server for a JSON-formatted answer (plans).</param>
    public Task<ChatModelReply> CompleteAsync(IReadOnlyList<ChatMessage> messages, bool jsonOnly, CancellationToken ct) =>
        CallChainAsync(messages, jsonOnly ? 0f : 0.4f, jsonOnly ? ChatResponseFormat.Json : null, ct);

    /// <summary>
    /// B1: asks for an answer constrained by <paramref name="schema"/> (sent as the request <c>format</c>) at temperature 0 and
    /// returns the first reply <paramref name="isValid"/> accepts. At most <see cref="StructuredAttempts"/> calls (one retry);
    /// each call walks the model chain. Null when no reply was valid: the caller falls back or asks the owner.
    /// <see cref="ChatModelUnavailableException"/> (no model reachable) propagates and is never retried here.
    /// </summary>
    public Task<ChatModelReply?> CompleteStructuredAsync(IReadOnlyList<ChatMessage> messages, StructuredOutputSchema schema, Func<string, bool> isValid, CancellationToken ct) =>
        CompleteStructuredWithModelAsync(messages, schema, reply => isValid(reply.Text), ct);

    /// <summary>Same, for a caller that also needs to know which model produced a (possibly rejected) reply.</summary>
    internal async Task<ChatModelReply?> CompleteStructuredWithModelAsync(IReadOnlyList<ChatMessage> messages, StructuredOutputSchema schema, Func<ChatModelReply, bool> isValid, CancellationToken ct)
    {
        var format = ChatResponseFormat.ForJsonSchema(schema.Schema, schema.Name);
        // OBS1c: a structured call is temperature 0 and has no side effect, so the same chain + prompt + schema may reuse a valid answer.
        var cacheKey = _cache is { Enabled: true } ? CacheKey(messages, schema) : null;
        if (cacheKey is not null && TryCached(cacheKey, isValid) is { } cached)
        {
            return cached;
        }

        for (var attempt = 0; attempt < StructuredAttempts; attempt++)
        {
            var reply = await CallChainAsync(messages, 0f, format, ct, cacheKey is null ? null : "miss").ConfigureAwait(false);
            // The caller's validator runs on every reply (it may record which model answered); truncation and schema only veto it.
            var callerAccepts = isValid(reply);
            if (callerAccepts && !reply.ContextTruncated && ConformsToSchema(reply.Text, schema))
            {
                if (cacheKey is not null)
                {
                    _cache!.Put(cacheKey, System.Text.Json.JsonSerializer.Serialize(new CachedReply(reply.Text, reply.Model)), TrustLabel.Trusted);
                }

                return reply;
            }
        }

        return null;
    }

    /// <summary>Validates the reply against the exact schema sent to the model (JsonSchema.Net); unparsable text or an unusable schema is invalid.</summary>
    private static bool ConformsToSchema(string text, StructuredOutputSchema schema)
    {
        try
        {
            // Same tolerance as the callers' own parsing (reasoning, code fence, BOM around the object).
            using var instance = ModelJson.TryParseObject(text);
            return instance is not null && JsonSchema.FromText(schema.Schema.GetRawText()).Evaluate(instance.RootElement).IsValid;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return false;
        }
    }

    private sealed record CachedReply(string Text, string Model);

    private string CacheKey(IReadOnlyList<ChatMessage> messages, StructuredOutputSchema schema) =>
        CallCache.KeyFor(
            "model_structured_v2", // v2: entries stored before num_ctx/truncation/schema checks are never served.
            string.Join('|', _settings.ModelChain()),
            string.Join('\u001e', messages.Select(m => m.Role.Value + "\u001f" + m.Text)),
            schema.Name,
            schema.Schema.GetRawText(),
            "t0");

    /// <summary>A cached reply the caller's own validator still accepts; the hit is a <c>model_call</c> span with <c>ryzhuk.cache=hit</c>.</summary>
    private ChatModelReply? TryCached(string key, Func<ChatModelReply, bool> isValid)
    {
        var hit = _cache!.TryGet(key, TrustLabel.Trusted);
        CachedReply? stored = null;
        try
        {
            stored = hit is null ? null : System.Text.Json.JsonSerializer.Deserialize<CachedReply>(hit.Value);
        }
        catch (System.Text.Json.JsonException)
        {
            // An unreadable entry is a miss.
        }

        if (stored is null)
        {
            return null;
        }

        var reply = new ChatModelReply(stored.Text, stored.Model);
        if (!isValid(reply))
        {
            return null;
        }

        using var span = AssistantTelemetry.Start(SpanKinds.ModelCall);
        AssistantTelemetry.Set(span, SpanAttributes.RequestModel, stored.Model);
        AssistantTelemetry.Set(span, SpanAttributes.CacheStatus, "hit");
        AssistantTelemetry.Set(span, SpanAttributes.CostEur, 0m);
        AssistantTelemetry.Set(span, SpanAttributes.Outcome, "ok");
        return reply;
    }

    /// <summary>Best effort: a failing booking never loses an answer that already exists.</summary>
    private void BookTokens(string model, UsageDetails? usage)
    {
        if (_usage is null || usage is null)
        {
            return;
        }

        try
        {
            _usage.RecordTokens("local:" + model, usage.InputTokenCount ?? 0L, usage.OutputTokenCount ?? 0L);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The owner's caps then miss this call; the next Enforce fails closed on an unreadable usage store.
        }
    }

    private async Task<ChatModelReply> CallChainAsync(IReadOnlyList<ChatMessage> messages, float temperature, ChatResponseFormat? format, CancellationToken ct, string? cacheStatus = null)
    {
        Exception? last = null;
        foreach (var model in _settings.ModelChain())
        {
            ct.ThrowIfCancellationRequested();
            using var span = AssistantTelemetry.Start(SpanKinds.ModelCall);
            AssistantTelemetry.Set(span, SpanAttributes.GenAiSystem, "ollama");
            AssistantTelemetry.Set(span, SpanAttributes.RequestModel, model);
            if (cacheStatus is not null)
            {
                AssistantTelemetry.Set(span, SpanAttributes.CacheStatus, cacheStatus);
            }

            try
            {
                var options = new ChatOptions
                {
                    ModelId = model,
                    Temperature = temperature,
                    ResponseFormat = format,
                    // OllamaSharp maps this key to the request option "num_ctx" (OllamaOption.NumCtx).
                    AdditionalProperties = new AdditionalPropertiesDictionary { ["num_ctx"] = _settings.NumCtx },
                };
                var response = await _client.GetResponseAsync(messages, options, ct).ConfigureAwait(false);
                AssistantTelemetry.Set(span, SpanAttributes.InputTokens, response.Usage?.InputTokenCount ?? 0L);
                AssistantTelemetry.Set(span, SpanAttributes.OutputTokens, response.Usage?.OutputTokenCount ?? 0L);
                AssistantTelemetry.Set(span, SpanAttributes.CostEur, 0m);
                AssistantTelemetry.Set(span, SpanAttributes.Outcome, "ok");
                BookTokens(model, response.Usage);
                var truncated = response.Usage?.InputTokenCount is { } promptTokens && promptTokens >= _settings.NumCtx;
                if (truncated)
                {
                    // Counts only: never the prompt or the reply.
                    _logger?.LogWarning("chat.context_truncated model={Model} input_tokens={InputTokens} num_ctx={NumCtx}", model, response.Usage!.InputTokenCount, _settings.NumCtx);
                }

                return new ChatModelReply(response.Text ?? "", model) { ContextTruncated = truncated };
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                AssistantTelemetry.Set(span, SpanAttributes.Outcome, "cancelled");
                throw;
            }
            catch (Exception ex)
            {
                AssistantTelemetry.Set(span, SpanAttributes.Outcome, "error");
                // Connection refused, timeout, model not pulled (404), server error: try the next model of the chain.
                last = ex;
            }
        }

        throw new ChatModelUnavailableException("nessun modello locale ha risposto", last);
    }
}

/// <summary>A JSON schema for <see cref="ChatModelInvoker.CompleteStructuredAsync(IReadOnlyList{ChatMessage}, StructuredOutputSchema, Func{string, bool}, CancellationToken)"/>: its name and the schema object sent as the request format.</summary>
public sealed record StructuredOutputSchema(string Name, JsonElement Schema)
{
    /// <summary>Builds a schema from JSON text (a constant of the caller, never model or owner text).</summary>
    public static StructuredOutputSchema FromJson(string name, string json)
    {
        using var document = JsonDocument.Parse(json);
        return new StructuredOutputSchema(name, document.RootElement.Clone());
    }
}
