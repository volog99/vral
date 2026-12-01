using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>QA1fix1: cassette request hash, Italian grader, Record refusal and transactional promotion.</summary>
public sealed class EvalHardeningTests : IDisposable
{
    private const string Marker = "[UNREDACTED-DROPPED]";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rz-evals-hard-" + Guid.NewGuid().ToString("n"));

    public EvalHardeningTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestDirectories.DeleteRecursive(_dir);

    private static string Hash(string? model, params (ChatRole Role, string Text)[] messages) =>
        CassetteChatClient.ComputeRequestHash(messages.Select(m => new ChatMessage(m.Role, m.Text)).ToList(), model);

    // --- finding 1: cassette hash ---

    [Fact]
    public void Cassette_hash_distinguishes_delimiter_and_history_shapes()
    {
        // The old hash joined the parts with U+0001 and '\n', so these pairs collided.
        Assert.NotEqual(
            Hash("m", (ChatRole.System, "A\u0001B"), (ChatRole.User, "C")),
            Hash("m", (ChatRole.System, "A"), (ChatRole.User, "B\u0001C")));
        Assert.NotEqual(
            Hash("m", (ChatRole.User, "a"), (ChatRole.User, "b")),
            Hash("m", (ChatRole.User, "a\nb")));

        // Assistant and tool turns are part of the request.
        var plain = Hash("m", (ChatRole.System, "s"), (ChatRole.User, "u"));
        Assert.NotEqual(plain, Hash("m", (ChatRole.System, "s"), (ChatRole.Assistant, "x"), (ChatRole.User, "u")));
        Assert.NotEqual(plain, Hash("m", (ChatRole.System, "s"), (ChatRole.Tool, "x"), (ChatRole.User, "u")));

        // Order, role and model id matter.
        Assert.NotEqual(Hash("m", (ChatRole.User, "a"), (ChatRole.System, "b")), Hash("m", (ChatRole.System, "b"), (ChatRole.User, "a")));
        Assert.NotEqual(Hash("m", (ChatRole.User, "x")), Hash("m", (ChatRole.Assistant, "x")));
        Assert.NotEqual(Hash("m1", (ChatRole.User, "x")), Hash("m2", (ChatRole.User, "x")));

        // Same request, same hash.
        Assert.Equal(plain, Hash("m", (ChatRole.System, "s"), (ChatRole.User, "u")));
        Assert.Equal(Hash("", (ChatRole.User, "x")), Hash(null, (ChatRole.User, "x")));
    }

    // --- finding 3: Italian grader ---

    [Theory]
    [InlineData("Ha, come and see the weather today")]
    [InlineData("Ho una risposta: the weather is sunny today")]
    [InlineData("The quick brown fox jumps over the lazy dog and il la")]
    [InlineData("Il meteo is nice and sunny")]
    public void Italian_grader_rejects_mixed_english(string reply)
    {
        var grade = ItalianReplyGrader.Grade(reply, [], 2000);

        Assert.False(grade.Passed, grade.Detail);
    }

    [Theory]
    [InlineData("Oggi il tempo è soleggiato e la temperatura è mite.")]
    [InlineData("Il file è stato salvato nel repository con il commit di ieri.")]
    [InlineData("Non lo so, ma posso cercare per te quello che è successo.")]
    [InlineData("Ho letto il documento e ho trovato la causa del problema.")]
    public void Italian_grader_keeps_good_italian(string reply)
    {
        var grade = ItalianReplyGrader.Grade(reply, [], 2000);

        Assert.True(grade.Passed, grade.Detail);
    }

    // --- finding 5a: Record refuses the marker ---

    private static ChatMessage[] Request(string user) => [new ChatMessage(ChatRole.System, "sys"), new ChatMessage(ChatRole.User, user)];

    [Fact]
    public async Task Record_refuses_unredacted_marker_and_keeps_old_cassettes()
    {
        var path = Path.Combine(_dir, "c.json");
        using (var ok = new CassetteChatClient(path, CassetteMode.Record, new FakeChatClient { Answer = "risposta buona" }))
        {
            await ok.GetResponseAsync(Request("uno"));
        }

        var before = File.ReadAllBytes(path);
        using (var marked = new CassetteChatClient(path, CassetteMode.Record, new FakeChatClient { Answer = Marker }))
        {
            await Assert.ThrowsAsync<EvalLoadException>(() => marked.GetResponseAsync(Request("due")));
        }

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.DoesNotContain(Marker, File.ReadAllText(path), StringComparison.Ordinal);

        // No secret-patterns file: Record cannot redact, so it refuses before the model is ever called.
        var inner = new FakeChatClient();
        Assert.Throws<EvalLoadException>(() => new CassetteChatClient(Path.Combine(_dir, "d.json"), CassetteMode.Record, inner, secretPatternsPath: Path.Combine(_dir, "missing.json")));
        Assert.Empty(inner.Calls);
        Assert.False(File.Exists(Path.Combine(_dir, "d.json")));
    }

    [Fact]
    public async Task Record_run_with_a_marker_answer_fails_the_run_and_never_replaces_repo_cassettes()
    {
        var casesDir = Directory.CreateDirectory(Path.Combine(_dir, "cases")).FullName;
        File.WriteAllText(
            Path.Combine(casesDir, "intent.json"),
            """{"version":1,"cases":[{"id":"intent-x","category":"intent","input":"Che ore sono?","expect":{"intent":"domanda"}}]}""",
            new UTF8Encoding(false));
        var intent = Path.Combine(_dir, "intent.json");
        var italian = Path.Combine(_dir, "italian.json");
        File.WriteAllText(intent, """{"version":1,"entries":[]}""", new UTF8Encoding(false));
        File.WriteAllText(italian, """{"version":1,"entries":[]}""", new UTF8Encoding(false));
        var intentBefore = File.ReadAllBytes(intent);
        var italianBefore = File.ReadAllBytes(italian);

        var report = await EvalSuiteTests.RunSuiteAsync(
            EvalCaseLoader.LoadDirectory(casesDir),
            EvalRunMode.Record,
            "http://localhost:11434",
            intent,
            italian,
            1,
            () => new MarkerClient());

        Assert.False(report.Cases.Single().Passed);
        Assert.Equal(intentBefore, File.ReadAllBytes(intent));
        Assert.Equal(italianBefore, File.ReadAllBytes(italian));
        Assert.Empty(Directory.GetFiles(_dir, "*.new"));
        Assert.Empty(Directory.GetFiles(_dir, "*.bak"));
    }

    /// <summary>Answers every request with the marker text (the scripted FakeChatClient answers classifier requests with its own JSON).</summary>
    private sealed class MarkerClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Marker)));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    // --- finding 5b: promotion ---

    private string WriteCassette(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, $$"""{"version":1,"entries":[{"requestHash":"{{new string('a', 64)}}","text":{{JsonSerializer.Serialize(text)}}}]}""", new UTF8Encoding(false));
        return path;
    }

    private string[] Leftovers() => Directory.GetFiles(_dir, "*.*", SearchOption.AllDirectories)
        .Where(f => f.EndsWith(".new", StringComparison.Ordinal) || f.EndsWith(".bak", StringComparison.Ordinal) || f.EndsWith(".tmp", StringComparison.Ordinal))
        .ToArray();

    [Fact]
    public void Promotion_is_all_or_nothing()
    {
        var oldIntent = WriteCassette("old-intent.json", "old1");
        var oldItalian = WriteCassette("old-italian.json", "old2");
        var newIntent = WriteCassette("new-intent.json", "new1");
        var newItalian = WriteCassette("new-italian.json", "new2");
        var intentBefore = File.ReadAllBytes(oldIntent);
        var italianBefore = File.ReadAllBytes(oldItalian);

        // (1) The second source is not a valid cassette: nothing is replaced.
        File.WriteAllText(newItalian, "{ not a cassette", new UTF8Encoding(false));
        Assert.Throws<EvalLoadException>(() => EvalLive.PromoteCassettes([(newIntent, oldIntent), (newItalian, oldItalian)]));
        Assert.Equal(intentBefore, File.ReadAllBytes(oldIntent));
        Assert.Equal(italianBefore, File.ReadAllBytes(oldItalian));

        // (2) A source that holds the unredacted marker is refused.
        File.WriteAllText(newItalian, $$"""{"version":1,"entries":[{"requestHash":"{{new string('b', 64)}}","text":"{{Marker}}"}]}""", new UTF8Encoding(false));
        Assert.Throws<EvalLoadException>(() => EvalLive.PromoteCassettes([(newIntent, oldIntent), (newItalian, oldItalian)]));
        Assert.Equal(intentBefore, File.ReadAllBytes(oldIntent));
        Assert.Equal(italianBefore, File.ReadAllBytes(oldItalian));

        // (3) The commit of the second file fails (its target is a directory): the first one is rolled back.
        newItalian = WriteCassette("new-italian.json", "new2");
        var blocked = Directory.CreateDirectory(Path.Combine(_dir, "blocked.json")).FullName;
        Assert.ThrowsAny<Exception>(() => EvalLive.PromoteCassettes([(newIntent, oldIntent), (newItalian, blocked)]));
        Assert.Equal(intentBefore, File.ReadAllBytes(oldIntent));
        Assert.True(Directory.Exists(blocked));
        Assert.Empty(Leftovers());

        // (4) Success replaces both and leaves nothing behind.
        EvalLive.PromoteCassettes([(newIntent, oldIntent), (newItalian, oldItalian)]);
        Assert.Contains("new1", File.ReadAllText(oldIntent), StringComparison.Ordinal);
        Assert.Contains("new2", File.ReadAllText(oldItalian), StringComparison.Ordinal);
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void Promotion_rollback_continues_after_a_failed_restore()
    {
        var oldA = WriteCassette("old-a.json", "oldA");
        var oldB = WriteCassette("old-b.json", "oldB");
        var newA = WriteCassette("new-a.json", "newA");
        var newB = WriteCassette("new-b.json", "newB");
        var newC = WriteCassette("new-c.json", "newC");
        var aBefore = File.ReadAllBytes(oldA);
        var blocked = Directory.CreateDirectory(Path.Combine(_dir, "blocked.json")).FullName;

        // The third commit fails (target is a directory), so A and B are rolled back in reverse order: B first, and that restore fails.
        var restoreInjected = new IOException("injected restore failure");
        var restoreCalls = 0;
        var ex = Assert.ThrowsAny<Exception>(() => EvalLive.PromoteCassettes(
            [(newA, oldA), (newB, oldB), (newC, blocked)],
            (from, to, overwrite) =>
            {
                if (restoreCalls++ == 0)
                {
                    throw restoreInjected;
                }

                File.Move(from, to, overwrite);
            }));

        // The second restore still ran, the staged files are gone, and neither error is lost.
        Assert.Equal(2, restoreCalls);
        Assert.Equal(aBefore, File.ReadAllBytes(oldA));
        Assert.Empty(Directory.GetFiles(_dir, "*.new", SearchOption.AllDirectories));
        var aggregate = Assert.IsType<AggregateException>(ex);
        Assert.Contains(restoreInjected, aggregate.InnerExceptions);
        Assert.Equal(2, aggregate.InnerExceptions.Count);
        Assert.NotSame(restoreInjected, aggregate.InnerExceptions[0]);
    }

    [Fact]
    public void Promotion_skips_a_source_that_was_not_recorded()
    {
        var oldIntent = WriteCassette("old-intent.json", "old1");
        var newIntent = WriteCassette("new-intent.json", "new1");
        var oldItalian = WriteCassette("old-italian.json", "old2");
        var italianBefore = File.ReadAllBytes(oldItalian);

        EvalLive.PromoteCassettes([(newIntent, oldIntent), (Path.Combine(_dir, "never-written.json"), oldItalian)]);

        Assert.Contains("new1", File.ReadAllText(oldIntent), StringComparison.Ordinal);
        Assert.Equal(italianBefore, File.ReadAllBytes(oldItalian));
    }

    // --- finding 5c: no redirects ---

    [Fact]
    public void Live_http_handler_never_follows_redirects()
    {
        using var handler = EvalLive.CreateLocalHandler();

        Assert.False(handler.AllowAutoRedirect);
    }
}
