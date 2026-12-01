using System.Text.Json;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Memory;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>
/// EXEC1b-s1 (B1): model calls that must answer JSON send a JSON schema as the request format with temperature 0, validate the
/// reply, retry once and then let the caller fall back or ask. Scripted clients only: no network, no Ollama.
/// </summary>
public sealed class StructuredOutputTests
{
    private const string Sentinel = "SENTINEL-STRUCTURED-7c19e4";

    private static readonly StructuredOutputSchema AnySchema = new("any", JsonDocument.Parse("""{"type":"object"}""").RootElement.Clone());

    private static IReadOnlyList<ChatMessage> Messages() => [new(ChatRole.System, "sys"), new(ChatRole.User, "user")];

    private static ChatResponseFormatJson SchemaFormat(FakeChatCall call)
    {
        var format = Assert.IsType<ChatResponseFormatJson>(call.Options?.ResponseFormat);
        Assert.NotNull(format.Schema);
        return format;
    }

    [Fact]
    public async Task Classifier_sends_schema_and_temperature_zero()
    {
        using var rig = new ChatRig();

        var result = await rig.SendAsync("che ore sono?");

        Assert.Equal(ChatOutcome.Ok, result.Outcome);
        var call = Assert.Single(rig.Client.CallsOf(FakeChatClient.ClassifierKind));
        var format = SchemaFormat(call);
        Assert.Equal(IntentClassifier.Schema.Name, format.SchemaName);
        var schema = format.Schema!.Value;
        Assert.Equal(JsonValueKind.Object, schema.ValueKind);
        var intentEnum = schema.GetProperty("properties").GetProperty("intent").GetProperty("enum").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal(["domanda", "ordine", "obiettivo"], intentEnum);
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(["intent", "summary"], schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(0f, call.Options!.Temperature);
        // Production defaults: the real model chain, no test-cheap settings.
        Assert.Equal(rig.Settings.Model, call.Options.ModelId);
    }

    [Fact]
    public async Task Invalid_then_valid_retries_once()
    {
        using var rig = new ChatRig();
        rig.Client.EnqueueClassifier("questo non e' JSON");
        rig.Client.ClassifyAs("ordine", "fai una modifica");
        var classifier = new IntentClassifier(new ChatModelInvoker(rig.Client, rig.Settings));

        var classified = await classifier.ClassifyAsync("modifica il file", CancellationToken.None);

        Assert.Equal(2, rig.Client.CallsOf(FakeChatClient.ClassifierKind).Count);
        Assert.Equal(ChatIntent.Ordine, classified.Intent);
        Assert.False(classified.FellBack);
        Assert.Equal(rig.Settings.Model, classified.Model);
        Assert.All(rig.Client.CallsOf(FakeChatClient.ClassifierKind), c => SchemaFormat(c));
    }

    [Fact]
    public async Task Two_invalid_replies_return_null()
    {
        using var rig = new ChatRig();
        rig.Client.EnqueueClassifier("niente json");
        rig.Client.EnqueueClassifier("""{"intent":"altro","summary":"x"}""");
        var classifier = new IntentClassifier(new ChatModelInvoker(rig.Client, rig.Settings));

        var classified = await classifier.ClassifyAsync("ciao", CancellationToken.None);

        Assert.Equal(2, rig.Client.CallsOf(FakeChatClient.ClassifierKind).Count);
        Assert.Equal(ChatIntent.Domanda, classified.Intent);
        Assert.True(classified.FellBack);
        Assert.Equal(rig.Settings.Model, classified.Model);

        // Directly: the caller gets null (and 2 calls) and decides what to do.
        var scripted = new ScriptedClient(["no", "still no", "never reached"]);
        var invoker = new ChatModelInvoker(scripted, new ChatSettings());
        var reply = await invoker.CompleteStructuredAsync(Messages(), AnySchema, _ => false, CancellationToken.None);
        Assert.Null(reply);
        Assert.Equal(2, scripted.Calls.Count);
    }

    [Fact]
    public async Task First_valid_reply_stops_after_one_attempt_and_falls_back_down_the_chain()
    {
        var settings = new ChatSettings();
        var primary = settings.ModelChain()[0];
        var scripted = new ScriptedClient(["{\"ok\":true}"]) { FailModel = primary };
        var invoker = new ChatModelInvoker(scripted, settings);

        var reply = await invoker.CompleteStructuredAsync(Messages(), AnySchema, text => text.Contains("ok", StringComparison.Ordinal), CancellationToken.None);

        Assert.NotNull(reply);
        Assert.NotEqual(primary, reply!.Model);
        Assert.Equal(2, scripted.Calls.Count);
        Assert.Equal(primary, scripted.Calls[0].ModelId);
        Assert.Equal(settings.ModelChain()[1], scripted.Calls[1].ModelId);
        Assert.All(scripted.Calls, c => Assert.Equal(0f, c.Temperature));
    }

    [Fact]
    public async Task Each_attempt_walks_the_model_chain_from_the_primary_again()
    {
        var settings = new ChatSettings();
        var chain = settings.ModelChain();
        var primary = chain[0];
        // Primary is not pulled (404) on every attempt; the first fallback answers invalid, then valid on the retry.
        var scripted = new ScriptedClient(["not json", "{\"ok\":true}"]) { FailModel = primary };
        var invoker = new ChatModelInvoker(scripted, settings);

        var reply = await invoker.CompleteStructuredAsync(Messages(), AnySchema, text => text.Contains("ok", StringComparison.Ordinal), CancellationToken.None);

        Assert.NotNull(reply);
        Assert.Equal("{\"ok\":true}", reply!.Text);
        Assert.Equal(chain[1], reply.Model);
        Assert.Equal(4, scripted.Calls.Count);
        Assert.Equal(primary, scripted.Calls[0].ModelId);
        Assert.Equal(chain[1], scripted.Calls[1].ModelId);
        Assert.Equal(primary, scripted.Calls[2].ModelId);
        Assert.Equal(chain[1], scripted.Calls[3].ModelId);
    }

    [Fact]
    public async Task Unavailable_propagates()
    {
        var scripted = new ScriptedClient([]) { FailAll = new HttpRequestException("connection refused " + Sentinel) };
        var invoker = new ChatModelInvoker(scripted, new ChatSettings());
        var chain = new ChatSettings().ModelChain().Count;

        var ex = await Assert.ThrowsAsync<ChatModelUnavailableException>(() => invoker.CompleteStructuredAsync(Messages(), AnySchema, _ => true, CancellationToken.None));

        // One pass over the chain, no retry loop: an unreachable model is not an invalid reply.
        Assert.Equal(chain, scripted.Calls.Count);
        Assert.DoesNotContain(Sentinel, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Summary_uses_schema_and_two_invalid_store_nothing()
    {
        using var rig = new ChatRig();
        var first = await rig.SendAsync("Ciao, parliamo di backup");
        var conversationId = first.Response!.ConversationId;

        rig.Client.EnqueueSummary("""{"summary":"Abbiamo parlato dei backup.","resume_point":"Scegliere la cartella."}""");
        var ok = await rig.Memory.SummarizeAsync(conversationId, ChatRig.Owner, "corr-s1", CancellationToken.None);

        Assert.Equal(MemoryOutcome.Ok, ok.Outcome);
        var call = Assert.Single(rig.Client.CallsOf(FakeChatClient.SummaryKind));
        var format = SchemaFormat(call);
        Assert.Equal(MemoryService.SummarySchema.Name, format.SchemaName);
        var schema = format.Schema!.Value;
        Assert.Equal(["summary", "resume_point"], schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(0f, call.Options!.Temperature);
        Assert.Single(rig.MemoryStore.List(MemoryKinds.SessionSummary));

        // Two invalid replies: nothing new is stored, invalid_model_output is audited, exactly 2 more calls.
        var before = rig.MemoryStore.List(MemoryKinds.SessionSummary).Single();
        rig.Client.EnqueueSummary("non JSON");
        rig.Client.EnqueueSummary("""{"summary":"manca il punto"}""");
        var failed = await rig.Memory.SummarizeAsync(conversationId, ChatRig.Owner, "corr-s2", CancellationToken.None);

        Assert.Equal(MemoryOutcome.ModelUnavailable, failed.Outcome);
        Assert.Equal(3, rig.Client.CallsOf(FakeChatClient.SummaryKind).Count);
        Assert.Equal(before.Id, rig.MemoryStore.List(MemoryKinds.SessionSummary).Single().Id);
        Assert.Contains(rig.AuditOf("memory.summarized"), r => r.Outcome == "invalid_model_output");
    }

    [Fact]
    public async Task Cancellation_propagates()
    {
        using var cts = new CancellationTokenSource();
        var scripted = new ScriptedClient(["x"]) { OnCall = cts.Cancel };
        var invoker = new ChatModelInvoker(scripted, new ChatSettings());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => invoker.CompleteStructuredAsync(Messages(), AnySchema, _ => false, cts.Token));

        // Cancelled during the first call: no second attempt.
        Assert.Single(scripted.Calls);
    }

    [Fact]
    public async Task Concurrent_classifications_each_use_the_schema_and_two_calls_at_most()
    {
        using var rig = new ChatRig();
        var classifier = new IntentClassifier(new ChatModelInvoker(rig.Client, rig.Settings));

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => classifier.ClassifyAsync("messaggio " + i, CancellationToken.None)));

        Assert.All(results, r => Assert.False(r.FellBack));
        var calls = rig.Client.CallsOf(FakeChatClient.ClassifierKind);
        Assert.Equal(8, calls.Count);
        Assert.All(calls, c => SchemaFormat(c));
    }

    [Theory]
    [InlineData("﻿{\"intent\":\"ordine\",\"summary\":\"ok\"}")]
    [InlineData("{\"intent\":\"ordine\",\r\n\"summary\":\"perche' è così\"}\r\n")]
    [InlineData("{\"intent\":\"domanda\",\"summary\":\"nul \\u0000 dentro\"}")]
    public async Task Odd_but_valid_replies_are_accepted_on_the_first_call(string reply)
    {
        using var rig = new ChatRig();
        rig.Client.EnqueueClassifier(reply);
        var classifier = new IntentClassifier(new ChatModelInvoker(rig.Client, rig.Settings));

        var classified = await classifier.ClassifyAsync("è un test — \U0001F600\r\nriga due", CancellationToken.None);

        Assert.Single(rig.Client.CallsOf(FakeChatClient.ClassifierKind));
        Assert.False(classified.FellBack);
    }

    [Fact]
    public async Task Very_long_invalid_reply_is_rejected_after_two_calls_and_the_summary_stays_short()
    {
        using var rig = new ChatRig();
        var huge = new string('x', 2_000_000);
        rig.Client.EnqueueClassifier(huge);
        rig.Client.EnqueueClassifier(huge);
        var classifier = new IntentClassifier(new ChatModelInvoker(rig.Client, rig.Settings));

        var classified = await classifier.ClassifyAsync(new string('y', 5000), CancellationToken.None);

        Assert.True(classified.FellBack);
        Assert.True(classified.Summary.Length <= 300);
        Assert.Equal(2, rig.Client.CallsOf(FakeChatClient.ClassifierKind).Count);
    }

    [Fact]
    public async Task Failure_paths_do_not_leak_text()
    {
        using var rig = new ChatRig();
        var first = await rig.SendAsync("Ciao, parliamo di " + Sentinel);
        var conversationId = first.Response!.ConversationId;
        rig.Client.EnqueueSummary("risposta con " + Sentinel);
        rig.Client.EnqueueSummary("{\"summary\":\"" + Sentinel + "\"}");

        var failed = await rig.Memory.SummarizeAsync(conversationId, ChatRig.Owner, "corr-leak", CancellationToken.None);

        Assert.Equal(MemoryOutcome.ModelUnavailable, failed.Outcome);
        Assert.DoesNotContain(Sentinel, failed.Message ?? "", StringComparison.Ordinal);
        var audit = string.Join("\n", rig.Audit.ReadAll().Select(r => JsonSerializer.Serialize(r)));
        Assert.DoesNotContain(Sentinel, audit, StringComparison.Ordinal);

        // Classifier fallback: neither the reply nor the owner text is thrown in an exception message.
        rig.Client.EnqueueClassifier(Sentinel);
        rig.Client.EnqueueClassifier(Sentinel);
        rig.Client.FailAll = null;
        var classifier = new IntentClassifier(new ChatModelInvoker(rig.Client, rig.Settings));
        var classified = await classifier.ClassifyAsync("testo " + Sentinel, CancellationToken.None);
        Assert.True(classified.FellBack);

        // The underlying exception carries the sentinel; only its type name may surface through Message/Cause.
        rig.Client.FailAll = new HttpRequestException("down " + Sentinel);
        var ex = await Assert.ThrowsAsync<ChatModelUnavailableException>(() => classifier.ClassifyAsync("testo " + Sentinel, CancellationToken.None));
        Assert.Equal(nameof(HttpRequestException), ex.Cause);
        Assert.DoesNotContain(Sentinel, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, ex.Cause, StringComparison.Ordinal);
    }

    /// <summary>Records each call and answers the scripted texts in order (then repeats the last one).</summary>
    private sealed class ScriptedClient(IReadOnlyList<string> replies) : IChatClient
    {
        private readonly Lock _lock = new();
        private int _next;

        public List<(string? ModelId, float? Temperature, ChatResponseFormat? Format)> Calls { get; } = [];

        public Exception? FailAll { get; set; }

        public string? FailModel { get; set; }

        public Action? OnCall { get; set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            string text;
            lock (_lock)
            {
                Calls.Add((options?.ModelId, options?.Temperature, options?.ResponseFormat));
                OnCall?.Invoke();
                cancellationToken.ThrowIfCancellationRequested();
                if (FailAll is not null)
                {
                    throw FailAll;
                }

                if (options?.ModelId == FailModel)
                {
                    throw new HttpRequestException("model not found", null, System.Net.HttpStatusCode.NotFound);
                }

                text = replies.Count == 0 ? "" : replies[Math.Min(_next++, replies.Count - 1)];
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
