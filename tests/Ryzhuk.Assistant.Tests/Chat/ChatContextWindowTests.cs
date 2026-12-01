using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Core.Cache;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>
/// CERVELLO1: every model request carries an explicit <c>num_ctx</c>, a reply whose prompt filled the whole window is treated as
/// truncated (fail-closed for structured calls) and a structured reply is validated against the schema that was sent.
/// Scripted clients only: no network, no Ollama.
/// </summary>
public sealed class ChatContextWindowTests
{
    private const string SchemaJson = """
        {"type":"object","properties":{"intent":{"type":"string"},"n":{"type":"integer"}},"required":["intent"],"additionalProperties":false}
        """;

    private static readonly StructuredOutputSchema Schema = StructuredOutputSchema.FromJson("ctx", SchemaJson);

    private static IReadOnlyList<ChatMessage> Messages() => [new(ChatRole.System, "sys"), new(ChatRole.User, "user")];

    private static ChatSettings Settings(int numCtx = 4096) => new() { NumCtx = numCtx, FallbackModels = [] };

    [Fact]
    public async Task Every_request_carries_num_ctx()
    {
        var client = new Scripted(("{\"intent\":\"a\"}", 10));
        var invoker = new ChatModelInvoker(client, Settings(4096));

        await invoker.CompleteAsync(Messages(), jsonOnly: false, CancellationToken.None);
        await invoker.CompleteStructuredAsync(Messages(), Schema, _ => true, CancellationToken.None);

        Assert.Equal(2, client.Options.Count);
        Assert.All(client.Options, o => Assert.Equal(4096, Convert.ToInt32(o.AdditionalProperties?["num_ctx"])));
    }

    [Fact]
    public async Task Structured_reply_with_input_tokens_at_num_ctx_is_invalid_and_consumes_attempts()
    {
        var client = new Scripted(("{\"intent\":\"a\"}", 4096));
        var invoker = new ChatModelInvoker(client, Settings(4096));

        var result = await invoker.CompleteStructuredAsync(Messages(), Schema, _ => true, CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(ChatModelInvoker.StructuredAttempts, client.Options.Count);
    }

    [Fact]
    public async Task Structured_reply_just_below_num_ctx_is_accepted()
    {
        var client = new Scripted(("{\"intent\":\"a\"}", 4095));
        var invoker = new ChatModelInvoker(client, Settings(4096));

        var result = await invoker.CompleteStructuredAsync(Messages(), Schema, _ => true, CancellationToken.None);

        Assert.NotNull(result);
    }

    [Fact]
    public async Task Free_text_truncated_returns_text_and_logs_one_warning_without_content()
    {
        var client = new Scripted(("SECRET-REPLY-TEXT", 5000));
        var log = new CapturingLogger();
        var invoker = new ChatModelInvoker(client, Settings(4096), logger: log);

        var reply = await invoker.CompleteAsync([new ChatMessage(ChatRole.User, "SECRET-PROMPT-TEXT")], jsonOnly: false, CancellationToken.None);

        Assert.Equal("SECRET-REPLY-TEXT", reply.Text);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("chat.context_truncated", entry.Message);
        Assert.Contains("5000", entry.Message);
        Assert.Contains("4096", entry.Message);
        Assert.DoesNotContain("SECRET", entry.Message);
    }

    [Fact]
    public async Task Missing_usage_is_not_truncation()
    {
        var client = new Scripted(("{\"intent\":\"a\"}", null));
        var log = new CapturingLogger();
        var invoker = new ChatModelInvoker(client, Settings(2048), logger: log);

        var structured = await invoker.CompleteStructuredAsync(Messages(), Schema, _ => true, CancellationToken.None);
        await invoker.CompleteAsync(Messages(), jsonOnly: false, CancellationToken.None);

        Assert.NotNull(structured);
        Assert.Empty(log.Entries);
    }

    [Theory]
    [InlineData("{\"n\":1}")]
    [InlineData("{\"intent\":5}")]
    [InlineData("{\"intent\":\"a\",\"extra\":true}")]
    [InlineData("[1,2]")]
    public async Task Reply_violating_the_schema_is_invalid_and_retried_once(string bad)
    {
        var good = "{\"intent\":\"ok\"}";

        var twoBad = new Scripted((bad, 10));
        Assert.Null(await new ChatModelInvoker(twoBad, Settings()).CompleteStructuredAsync(Messages(), Schema, _ => true, CancellationToken.None));
        Assert.Equal(ChatModelInvoker.StructuredAttempts, twoBad.Options.Count);

        var badThenGood = new Scripted((bad, 10), (good, 10));
        var reply = await new ChatModelInvoker(badThenGood, Settings()).CompleteStructuredAsync(Messages(), Schema, _ => true, CancellationToken.None);
        Assert.Equal(good, reply?.Text);
        Assert.Equal(2, badThenGood.Options.Count);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2047, false)]
    [InlineData(131073, false)]
    [InlineData(2048, true)]
    [InlineData(131072, true)]
    public void Validate_checks_the_num_ctx_range(int value, bool accepted)
    {
        var settings = new ChatSettings { NumCtx = value };

        if (accepted)
        {
            settings.Validate();
            return;
        }

        var ex = Assert.Throws<InvalidOperationException>(settings.Validate);
        Assert.Contains("Chat:NumCtx", ex.Message);
    }

    [Fact]
    public void Default_num_ctx_is_8192()
    {
        Assert.Equal(8192, new ChatSettings().NumCtx);
    }

    [Theory]
    [InlineData("{\"n\":1}", 10)]
    [InlineData("{\"intent\":\"stale\"}", 4096)]
    public async Task Rejected_reply_is_never_written_to_the_cache(string rejected, long inputTokens)
    {
        var root = Path.Combine(Path.GetTempPath(), "ryzhuk-ctx-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new CallCache(new AssistantDataPaths(root), new CacheOptions(TimeSpan.FromMinutes(10)), TimeProvider.System);
            var first = new Scripted((rejected, inputTokens));
            Assert.Null(await new ChatModelInvoker(first, Settings(4096), cache).CompleteStructuredAsync(Messages(), Schema, _ => true, CancellationToken.None));

            // A permissive caller validator would serve a cached rejected reply without calling the model at all.
            var second = new Scripted(("{\"intent\":\"ok\"}", 10));
            var reply = await new ChatModelInvoker(second, Settings(4096), cache).CompleteStructuredAsync(Messages(), Schema, _ => true, CancellationToken.None);

            Assert.Equal("{\"intent\":\"ok\"}", reply?.Text);
            Assert.Single(second.Options);
        }
        finally
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    [Fact]
    public async Task Reply_rejected_by_the_caller_validator_is_never_written_to_the_cache()
    {
        var root = Path.Combine(Path.GetTempPath(), "ryzhuk-ctx-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new CallCache(new AssistantDataPaths(root), new CacheOptions(TimeSpan.FromMinutes(10)), TimeProvider.System);
            var first = new Scripted(("{\"intent\":\"schema-valid\"}", 10));
            Assert.Null(await new ChatModelInvoker(first, Settings(4096), cache).CompleteStructuredAsync(Messages(), Schema, _ => false, CancellationToken.None));

            var second = new Scripted(("{\"intent\":\"fresh\"}", 10));
            var reply = await new ChatModelInvoker(second, Settings(4096), cache).CompleteStructuredAsync(Messages(), Schema, _ => true, CancellationToken.None);

            Assert.Equal("{\"intent\":\"fresh\"}", reply?.Text);
            Assert.Single(second.Options);
        }
        finally
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    [Fact]
    public async Task Invoker_logger_resolves_from_the_real_container()
    {
        var log = new CapturingProvider();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(log));
        services.AddSingleton<IChatClient>(new Scripted(("hello", 9999)));
        services.AddRyzhukChat(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        await provider.GetRequiredService<ChatModelInvoker>().CompleteAsync(Messages(), jsonOnly: false, CancellationToken.None);

        Assert.Contains(log.Logger.Entries, e => e.Message.Contains("chat.context_truncated", StringComparison.Ordinal));
    }

    private sealed class CapturingProvider : ILoggerProvider
    {
        public CapturingLogger Logger { get; } = new();

        public ILogger CreateLogger(string categoryName) => Logger;

        public void Dispose()
        {
        }
    }

    private sealed class Scripted(params (string Text, long? InputTokens)[] replies) : IChatClient
    {
        private int _next;

        public List<ChatOptions> Options { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Options.Add(options ?? new ChatOptions());
            var (text, input) = replies[Math.Min(_next++, replies.Length - 1)];
            var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
            {
                Usage = input is null ? null : new UsageDetails { InputTokenCount = input, OutputTokenCount = 1 },
            };
            return Task.FromResult(response);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
