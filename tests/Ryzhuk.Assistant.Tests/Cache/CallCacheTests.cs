using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Cache;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Autonomy;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Cache;

/// <summary>OBS1c: a content-addressed cache of idempotent calls: hit/miss, TTL from config, labels kept, side-effect actions never cached, hits visible in traces.</summary>
[Collection("SpanListener")]
public sealed class CallCacheTests : IDisposable
{
    private static readonly StructuredOutputSchema Schema = new("any", JsonDocument.Parse("""{"type":"object"}""").RootElement.Clone());

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-cache-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly MissionLimitsTestSupport.MutableClock _clock = new(new DateTimeOffset(2026, 10, 19, 10, 0, 0, TimeSpan.Zero));

    public CallCacheTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        TestDirectories.DeleteRecursive(_root);
    }

    private CallCache NewCache(int? ttlMinutes = 60) => new(_paths, new CacheOptions(ttlMinutes is { } m ? TimeSpan.FromMinutes(m) : null), _clock);

    [Fact]
    public void Without_a_configured_ttl_the_cache_is_off_and_nothing_is_stored()
    {
        var cache = NewCache(ttlMinutes: null);
        var key = CallCache.KeyFor("k", "a");

        cache.Put(key, "v", TrustLabel.Trusted);

        Assert.False(cache.Enabled);
        Assert.Null(cache.TryGet(key, TrustLabel.Trusted));
        Assert.True(CacheOptions.From(_ => null).Ttl is null);
        Assert.Equal(TimeSpan.FromMinutes(5), CacheOptions.From(n => n == CacheOptions.TtlVariable ? "5" : null).Ttl);
        Assert.Null(CacheOptions.From(n => n == CacheOptions.TtlVariable ? "-3" : null).Ttl);
        Assert.Null(CacheOptions.From(n => n == CacheOptions.TtlVariable ? "abc" : null).Ttl);
    }

    [Fact]
    public void A_stored_value_hits_until_the_ttl_and_then_misses()
    {
        var cache = NewCache(ttlMinutes: 10);
        var key = CallCache.KeyFor("model", "m", "prompt");
        Assert.Null(cache.TryGet(key, TrustLabel.Trusted));

        cache.Put(key, "answer", TrustLabel.Trusted);
        _clock.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal("answer", cache.TryGet(key, TrustLabel.Trusted)!.Value);

        _clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Null(cache.TryGet(key, TrustLabel.Trusted));
        Assert.Equal(1, cache.DeleteExpired());
    }

    [Fact]
    public void The_key_covers_every_part_so_a_different_input_never_hits()
    {
        Assert.NotEqual(CallCache.KeyFor("model", "ab", "c"), CallCache.KeyFor("model", "a", "bc"));
        Assert.NotEqual(CallCache.KeyFor("model", "x"), CallCache.KeyFor("web", "x"));
        Assert.Equal(CallCache.KeyFor("model", "x"), CallCache.KeyFor("model", "x"));
    }

    [Fact]
    public void An_untrusted_entry_keeps_its_label_and_is_never_served_as_trusted()
    {
        var cache = NewCache();
        var key = CallCache.KeyFor("web_get", "http://x.test/");
        cache.Put(key, "page", TrustLabel.Untrusted);

        var asUntrusted = cache.TryGet(key, TrustLabel.Untrusted);
        var asTrusted = cache.TryGet(key, TrustLabel.Trusted);

        Assert.Equal(TrustLabel.Untrusted, asUntrusted!.Label);
        Assert.Null(asTrusted); // never upgraded

        // A later trusted write under the same key cannot launder the entry: the stricter label wins.
        cache.Put(key, "page again", TrustLabel.Trusted);
        Assert.Equal(TrustLabel.Untrusted, cache.TryGet(key, TrustLabel.Untrusted)!.Label);
        Assert.Null(cache.TryGet(key, TrustLabel.Trusted));
    }

    [Fact]
    public async Task A_valid_structured_model_reply_is_served_from_the_cache_the_second_time()
    {
        var client = new CountingClient("""{"ok":true}""");
        var invoker = new ChatModelInvoker(client, new ChatSettings(), NewCache());
        Func<string, bool> valid = text => text.Contains("ok", StringComparison.Ordinal);

        var first = await invoker.CompleteStructuredAsync([new(ChatRole.User, "domanda")], Schema, valid, CancellationToken.None);
        var second = await invoker.CompleteStructuredAsync([new(ChatRole.User, "domanda")], Schema, valid, CancellationToken.None);
        var other = await invoker.CompleteStructuredAsync([new(ChatRole.User, "altra domanda")], Schema, valid, CancellationToken.None);

        Assert.Equal("""{"ok":true}""", first!.Text);
        Assert.Equal(first.Text, second!.Text);
        Assert.Equal(first.Model, second.Model);
        Assert.Equal(2, client.Calls); // the repeat was a hit, the different prompt a miss
        Assert.NotNull(other);
    }

    [Fact]
    public async Task An_invalid_reply_is_not_cached_and_free_text_calls_never_are()
    {
        var client = new CountingClient("not json");
        var invoker = new ChatModelInvoker(client, new ChatSettings(), NewCache());

        var invalid = await invoker.CompleteStructuredAsync([new(ChatRole.User, "q")], Schema, _ => false, CancellationToken.None);
        var before = client.Calls;
        await invoker.CompleteAsync([new(ChatRole.User, "q")], jsonOnly: false, CancellationToken.None);
        await invoker.CompleteAsync([new(ChatRole.User, "q")], jsonOnly: false, CancellationToken.None);

        Assert.Null(invalid);
        Assert.Equal(before + 2, client.Calls); // temperature 0.4: both went to the model
        var again = await invoker.CompleteStructuredAsync([new(ChatRole.User, "q")], Schema, _ => false, CancellationToken.None);
        Assert.Null(again);
        Assert.Equal(before + 2 + ChatModelInvoker.StructuredAttempts, client.Calls);
    }

    [Fact]
    public async Task A_cache_hit_is_visible_in_the_trace()
    {
        var client = new CountingClient("""{"ok":true}""");
        var invoker = new ChatModelInvoker(client, new ChatSettings(), NewCache());
        var spans = new SpanStore(_paths);
        Func<string, bool> valid = _ => true;
        string traceId;
        using (new SpanRecorder(spans))
        {
            using var root = AssistantTelemetry.Start(SpanKinds.ChatTurn, newTrace: true);
            traceId = root!.TraceId.ToString();
            await invoker.CompleteStructuredAsync([new(ChatRole.User, "q")], Schema, valid, CancellationToken.None);
            await invoker.CompleteStructuredAsync([new(ChatRole.User, "q")], Schema, valid, CancellationToken.None);
        }

        var children = spans.GetTree(traceId)!.Children.Select(c => c.Span).ToList();
        Assert.Equal(["miss", "hit"], children.Select(c => c.Attributes[SpanAttributes.CacheStatus]).ToArray());
    }

    [Fact]
    public async Task An_idempotent_executor_package_runs_once_and_a_non_idempotent_one_every_time()
    {
        using var rig = new ExecutorRig(cache: NewCache());
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        var idempotent = ExecutorRig.Package() with { Idempotent = true };

        var first = await rig.RunAsync("anthropic-api", idempotent);
        var second = await rig.RunAsync("anthropic-api", idempotent);
        var plain1 = await rig.RunAsync("anthropic-api", ExecutorRig.Package());
        var plain2 = await rig.RunAsync("anthropic-api", ExecutorRig.Package());

        Assert.Equal(ExecutionStatus.Completed, first.Status);
        Assert.Equal(ExecutionStatus.Completed, second.Status);
        Assert.Equal(rig.Service.ReadArtifact(first.ArtifactId), rig.Service.ReadArtifact(second.ArtifactId));
        Assert.Equal(0m, second.CostEur); // the hit costs nothing
        Assert.Equal(3, rig.Http.Requests.Count); // 1 idempotent + 2 plain
        Assert.Equal(ExecutionStatus.Completed, plain1.Status);
        Assert.Equal(ExecutionStatus.Completed, plain2.Status);
    }

    [Fact]
    public async Task A_step_with_an_external_effect_is_never_cached_even_when_marked_idempotent()
    {
        using var rig = new ExecutorRig(cache: NewCache());
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        var package = ExecutorRig.Package() with { Idempotent = true };
        var facts = new StepFacts(StepTaint.ExternalEffect);

        await rig.Service.RunAsync("anthropic-api", package, ExecutorRig.Owner, "c1", CancellationToken.None, facts);
        await rig.Service.RunAsync("anthropic-api", package, ExecutorRig.Owner, "c2", CancellationToken.None, facts);

        Assert.Equal(2, rig.Http.Requests.Count);
    }

    private sealed class CountingClient(string reply) : IChatClient
    {
        public int Calls { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
