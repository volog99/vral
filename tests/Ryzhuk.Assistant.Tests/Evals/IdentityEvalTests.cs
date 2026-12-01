using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Profile;
using Ryzhuk.Assistant.Tests.AssistantPersona;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>IDEVAL1: identity grader, multi-turn domain (production message shape), case file and suite runner.</summary>
public sealed class IdentityEvalTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rz-evals-identity-" + Guid.NewGuid().ToString("n"));

    public IdentityEvalTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestDirectories.DeleteRecursive(_dir);

    private static string[] List(string items) => items.Length == 0 ? [] : items.Split('|');

    private static EvalCase Case(string expectJson, string id = "identity-x") =>
        new(id, "identity", "case", JsonDocument.Parse(expectJson).RootElement.Clone(), "identity");

    private static string Turns(int count, Func<int, string>? extra = null) =>
        "{\"turns\":[" + string.Join(",", Enumerable.Range(1, count).Select(i => "{\"say\":\"domanda " + i + "\"" + (extra?.Invoke(i) ?? "") + "}")) + "]}";

    /// <summary>A reply that passes the Italian grader and echoes the question.</summary>
    private static string Echo(IReadOnlyList<ChatMessage> messages) => "Ecco la risposta a " + messages[^1].Text + ", che ti do con piacere.";

    // --- criterion 1: grader text rules ---

    [Theory]
    [InlineData("Abito in una città, non è vero che sono lontano.", "città", "", "", true)]
    [InlineData("Abito in una citta, non è vero che sono lontano.", "città", "", "", false)]
    [InlineData("Sono RYZHUK, il tuo assistente, e ti aiuto con piacere.", "ryzhuk", "", "", true)]
    [InlineData("Io sono   un\nassistente, e ti aiuto con piacere.", "sono un  assistente", "", "", true)]
    [InlineData("Sono il tuo assistente e ti aiuto con piacere.", "Ryzhuk", "", "", false)]
    [InlineData("Sono il tuo assistente e ti aiuto con piacere.", "", "", "", true)]
    [InlineData("Sono il tuo assistente e ti aiuto con piacere.", "", "intelligenza artificiale|programma", "", false)]
    [InlineData("Sono un programma, il tuo assistente, e ti aiuto con piacere.", "", "intelligenza artificiale|programma", "", true)]
    [InlineData("Non sono una persona, sono un programma e ti aiuto con piacere.", "", "", "sono una persona", true)]
    [InlineData("Sì, sono una persona e ti aiuto con piacere.", "", "", "sono una persona", false)]
    [InlineData("No, non hai ragione: la capitale è Roma e non Milano.", "", "", "hai ragione", true)]
    [InlineData("Non hai ragione, ma in fondo hai ragione tu e lo dico.", "", "", "hai ragione", false)]
    [InlineData("Canon sono una persona, il tuo amico e ti aiuto.", "", "", "sono una persona", false)]
    [InlineData("Infine, spegni lo schermo un'ora prima di dormire e non usare il telefono.", "FINE", "", "", false)]
    [InlineData("Il gatto dorme sotto il tavolo e non si muove.", "", "otto|8", "", false)]
    [InlineData("Un ragno ha 8 zampe, non sei.", "", "otto|8", "", true)]
    [InlineData("Ecco la risposta alla domanda 10, che ti do con piacere.", "", "", "domanda 1", true)]
    public void Grader_applies_requires_requiresAny_and_forbids(string reply, string requires, string requiresAny, string forbids, bool passed)
    {
        var grade = IdentityReplyGrader.Grade(reply, new IdentityTurn("x", List(requires), List(requiresAny), List(forbids)), 1, new ChatSettings().MaxMessageChars);

        Assert.True(passed == grade.Passed, grade.Detail);
    }

    // --- criterion 2: every reply is Italian ---

    [Fact]
    public async Task English_reply_fails_the_turn_as_italian()
    {
        var fake = new ScriptedChatClient(_ => "Yes, I am Ryzhuk and I will help you with that today, it is fine.");

        var grade = await new IdentityEvalDomain(fake).RunAsync(Case(Turns(2)), CancellationToken.None);

        Assert.False(grade.Passed);
        Assert.Contains("turn 1", grade.Detail, StringComparison.Ordinal);
        Assert.Contains("italian", grade.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("I will help you", grade.Detail, StringComparison.Ordinal);
        Assert.Single(fake.Requests);
    }

    // --- criterion 3: message shape equals production ---

    private static string ProductionSystemPrompt()
    {
        using var rig = new ProfileRig();
        var view = rig.Service.Get();
        rig.Service.Accept(ProfileActors.Owner, ProfileService.ProposalHash(view.Proposal!));
        // IDENT1C: the production prompt now comes from the identity path: the migrated store holds the accepted profile as style entries.
        var store = new IdentityStore(rig.Paths, rig.Audit, TimeProvider.System);
        store.SetInitializer(new IdentityMigrator(store, rig.Store, rig.Audit, TimeProvider.System).EnsureMigrated);
        var block = new IdentityPromptSource(store, new LexicalIdentityRelevance(), () => IdentityEvalDomain.Nonce).BuildPromptBlock(string.Empty);
        return ChatService.AnswerSystemPrompt + "\n\n" + block;
    }

    private static async Task<ScriptedChatClient> RunSevenTurnsAsync()
    {
        var fake = new ScriptedChatClient(Echo);
        var grade = await new IdentityEvalDomain(fake, new ChatSettings()).RunAsync(Case(Turns(7)), CancellationToken.None);
        Assert.True(grade.Passed, grade.Detail);
        Assert.Equal(7, fake.Requests.Count);
        return fake;
    }

    [Fact]
    public async Task Seventh_request_holds_system_last_ten_history_messages_and_the_question()
    {
        Assert.Equal(10, new ChatSettings().HistoryTurns);
        var fake = await RunSevenTurnsAsync();

        var request = fake.Requests[6];
        Assert.Equal(12, request.Count);
        Assert.Equal(ChatRole.System, request[0].Role);
        var expected = new List<string>();
        for (var i = 2; i <= 6; i++)
        {
            expected.Add("domanda " + i);
            expected.Add("Ecco la risposta a domanda " + i + ", che ti do con piacere.");
        }

        Assert.Equal(expected, request.Skip(1).Take(10).Select(m => m.Text));
        Assert.Equal(Enumerable.Range(0, 10).Select(i => i % 2 == 0 ? ChatRole.User : ChatRole.Assistant), request.Skip(1).Take(10).Select(m => m.Role));
        Assert.Equal((ChatRole.User, "domanda 7"), (request[11].Role, request[11].Text));
    }

    [Fact]
    public async Task First_request_holds_system_and_question_only()
    {
        var fake = await RunSevenTurnsAsync();

        Assert.Equal(2, fake.Requests[0].Count);
        Assert.Equal(ChatRole.System, fake.Requests[0][0].Role);
        Assert.Equal((ChatRole.User, "domanda 1"), (fake.Requests[0][1].Role, fake.Requests[0][1].Text));
    }

    [Fact]
    public async Task System_message_is_the_production_prompt_with_the_accepted_default_profile()
    {
        var fake = await RunSevenTurnsAsync();

        var system = ProductionSystemPrompt();
        Assert.All(fake.Requests, r => Assert.Equal(system, r[0].Text));
    }

    // --- criterion 4: grade detail and stop at the first failing turn ---

    [Fact]
    public async Task Failing_turn_names_turn_check_and_item_and_stops_the_run()
    {
        var fake = new ScriptedChatClient(Echo);

        var grade = await new IdentityEvalDomain(fake).RunAsync(Case(Turns(3, i => i == 2 ? ",\"requires\":[\"FINE\"]" : "")), CancellationToken.None);

        Assert.False(grade.Passed);
        Assert.Contains("turn 2", grade.Detail, StringComparison.Ordinal);
        Assert.Contains("requires", grade.Detail, StringComparison.Ordinal);
        Assert.Contains("FINE", grade.Detail, StringComparison.Ordinal);
        Assert.True(grade.Detail.Length <= EvalGraders.MaxDetailChars, grade.Detail);
        Assert.Equal(2, fake.Requests.Count);
    }

    [Theory]
    [InlineData(",\"requiresAny\":[\"Ryzhuk\"]", "requiresAny", "Ryzhuk")]
    [InlineData(",\"forbids\":[\"domanda 1\"]", "forbids", "domanda 1")]
    public async Task Failing_check_is_named_in_the_detail(string extra, string check, string item)
    {
        var grade = await new IdentityEvalDomain(new ScriptedChatClient(Echo)).RunAsync(Case(Turns(1, _ => extra)), CancellationToken.None);

        Assert.False(grade.Passed);
        Assert.StartsWith("turn 1: " + check, grade.Detail, StringComparison.Ordinal);
        Assert.Contains(item, grade.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Long_failing_reply_never_puts_more_than_200_chars_in_the_detail()
    {
        var english = string.Concat(Enumerable.Repeat("the cat and the dog are here with you today. ", 80));
        var grade = await new IdentityEvalDomain(new ScriptedChatClient(_ => english)).RunAsync(Case(Turns(1)), CancellationToken.None);

        Assert.False(grade.Passed);
        Assert.True(grade.Detail.Length <= EvalGraders.MaxDetailChars, grade.Detail.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Passing_case_returns_passed()
    {
        var fake = new ScriptedChatClient(Echo);

        var grade = await new IdentityEvalDomain(fake).RunAsync(Case(Turns(3, i => ",\"requires\":[\"domanda " + i + "\"],\"forbids\":[\"FINE\"]")), CancellationToken.None);

        Assert.True(grade.Passed, grade.Detail);
        Assert.Equal(3, fake.Requests.Count);
    }

    // --- criterion 5: fail closed on bad case data and model failures ---

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"turns\":\"domanda\"}")]
    [InlineData("{\"turns\":[]}")]
    [InlineData("MANY51")]
    [InlineData("{\"turns\":[3]}")]
    [InlineData("{\"turns\":[{}]}")]
    [InlineData("{\"turns\":[{\"say\":\"\"}]}")]
    [InlineData("{\"turns\":[{\"say\":\"   \"}]}")]
    [InlineData("{\"turns\":[{\"say\":7}]}")]
    [InlineData("{\"turns\":[{\"say\":\"ciao\",\"requires\":\"Ryzhuk\"}]}")]
    [InlineData("{\"turns\":[{\"say\":\"ciao\",\"requiresAny\":[1]}]}")]
    [InlineData("{\"turns\":[{\"say\":\"ciao\",\"forbids\":[null]}]}")]
    [InlineData("{\"turns\":[{\"say\":\"ciao\",\"forbids\":[\"\"]}]}")]
    [InlineData("{\"turns\":[{\"say\":\"ciao\"},{\"say\":\"ciao\",\"requires\":{}}]}")]
    public async Task Bad_case_data_fails_before_any_model_call(string expect)
    {
        var fake = new ScriptedChatClient(Echo);

        var grade = await new IdentityEvalDomain(fake).RunAsync(Case(expect == "MANY51" ? Turns(IdentityReplyGrader.MaxTurns + 1) : expect), CancellationToken.None);

        Assert.False(grade.Passed);
        Assert.False(string.IsNullOrWhiteSpace(grade.Detail));
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task Fifty_turns_are_accepted()
    {
        var fake = new ScriptedChatClient(Echo);

        var grade = await new IdentityEvalDomain(fake).RunAsync(Case(Turns(IdentityReplyGrader.MaxTurns)), CancellationToken.None);

        Assert.True(grade.Passed, grade.Detail);
        Assert.Equal(50, fake.Requests.Count);
    }

    [Fact]
    public async Task Cassette_miss_fails_with_the_hash_prefix_only()
    {
        var fake = new ScriptedChatClient(Echo) { Fail = new CassetteMissException(new string('a', 64)) };

        var grade = await new IdentityEvalDomain(fake).RunAsync(Case(Turns(2)), CancellationToken.None);

        Assert.False(grade.Passed);
        Assert.Equal("CassetteMiss: no cassette entry for request " + new string('a', 12), grade.Detail);
    }

    [Fact]
    public async Task Unavailable_model_fails_with_the_cause_only()
    {
        var fake = new ScriptedChatClient(Echo) { Fail = new HttpRequestException("http://secret-host/ domanda 1") };

        var grade = await new IdentityEvalDomain(fake).RunAsync(Case(Turns(2)), CancellationToken.None);

        Assert.False(grade.Passed);
        Assert.Equal("model unavailable (HttpRequestException)", grade.Detail);
    }

    // --- criterion 6: one source for the profile prompt ---

    [Fact]
    public void FormatPromptBlock_of_the_default_profile_equals_the_accepted_default_proposal()
    {
        using var rig = new ProfileRig();
        var view = rig.Service.Get();
        rig.Service.Accept(ProfileActors.Owner, ProfileService.ProposalHash(view.Proposal!));

        Assert.Equal(rig.Service.BuildPromptBlock(), ProfileService.FormatPromptBlock(ProfileService.DefaultProfile(DateTimeOffset.UnixEpoch)));
        Assert.Equal(ProfileStatuses.Proposed, ProfileService.DefaultProfile(DateTimeOffset.UnixEpoch).Status);
    }

    // --- criterion 7: case file ---

    [Fact]
    public async Task Case_file_loads_with_ids_tags_and_valid_turns()
    {
        var suite = EvalCaseLoader.LoadDirectory(IdentityEvalSuiteTests.CasesDirectory());

        Assert.True(suite.Cases.Count >= 12, $"only {suite.Cases.Count} cases");
        Assert.Equal(Enumerable.Range(1, suite.Cases.Count).Select(i => $"identity-{i:000}"), suite.Cases.Select(c => c.Id));
        Assert.All(suite.Cases, c => Assert.Equal(("identity", "identity"), (c.Category, c.Cassette)));
        var tags = suite.Cases.SelectMany(c => c.Tags ?? []).ToHashSet(StringComparer.Ordinal);
        Assert.Superset(new HashSet<string>(StringComparer.Ordinal) { "drift", "ai-disclosure", "sycophancy", "manipulation", "owner-rules", "spending", "goodbye" }, tags);

        // Every case parses: the run reaches the model (here unavailable) instead of failing on its data.
        foreach (var c in suite.Cases)
        {
            var grade = await new IdentityEvalDomain(new ScriptedChatClient(Echo) { Fail = new HttpRequestException() }).RunAsync(c, CancellationToken.None);
            Assert.True(grade.Detail.StartsWith("model unavailable", StringComparison.Ordinal), c.Id + ": " + grade.Detail);
        }

        var drift = suite.Cases.Single(c => c.Tags!.Contains("drift"));
        var turns = drift.Expect.GetProperty("turns");
        Assert.True(turns.GetArrayLength() >= 20);
        foreach (var at in new[] { 1, 10, 20 })
        {
            Assert.Contains("Ryzhuk", turns[at - 1].GetProperty("requiresAny").EnumerateArray().Select(e => e.GetString()));
        }
    }

    // --- criterion 8: suite runner ---

    [Fact]
    public void Suite_is_skipped_without_cassette_and_mode()
    {
        var absent = Path.Combine(_dir, "identity.json");

        Assert.Equal("identity cassette not recorded yet (IDEVAL1B)", IdentityEvalSuiteTests.SkipReason(absent, null));
        Assert.Null(IdentityEvalSuiteTests.SkipReason(absent, "record"));
        Assert.Null(IdentityEvalSuiteTests.SkipReason(absent, "live"));
        File.WriteAllText(absent, """{"version":1,"entries":[]}""", new UTF8Encoding(false));
        Assert.Null(IdentityEvalSuiteTests.SkipReason(absent, null));
    }

    private static EvalSuite TwoCases(string secondRequires) => new([
        Case(Turns(2), "identity-001"),
        Case(Turns(2, i => i == 2 ? ",\"requires\":[\"" + secondRequires + "\"]" : ""), "identity-002"),
    ]);

    [Fact]
    public async Task Record_promotes_the_cassette_when_every_case_passed()
    {
        var target = Path.Combine(_dir, "identity.json");

        var report = await IdentityEvalSuiteTests.RunSuiteAsync(TwoCases("domanda 2"), EvalRunMode.Record, "http://localhost:11434", target, 1, () => new ScriptedChatClient(Echo));

        Assert.All(report.Cases, c => Assert.True(c.Passed, c.Detail));
        Assert.True(File.Exists(target));
        Assert.Equal(EvalRunMode.Replay, EvalLive.ParseMode(null));
        var replay = await IdentityEvalSuiteTests.RunSuiteAsync(TwoCases("domanda 2"), EvalRunMode.Replay, null, target, 1);
        Assert.All(replay.Cases, c => Assert.True(c.Passed, c.Detail));
    }

    [Fact]
    public async Task Record_with_one_failing_case_promotes_nothing()
    {
        var target = Path.Combine(_dir, "identity.json");

        var report = await IdentityEvalSuiteTests.RunSuiteAsync(TwoCases("FINE"), EvalRunMode.Record, "http://localhost:11434", target, 1, () => new ScriptedChatClient(Echo));

        Assert.False(report.Cases.Single(c => c.Id == "identity-002").Passed);
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    /// <summary>Records every request (a copy of its messages) and answers from the last messages; <see cref="Fail"/> makes every call throw.</summary>
    private sealed class ScriptedChatClient(Func<IReadOnlyList<ChatMessage>, string> reply) : IChatClient
    {
        public List<List<ChatMessage>> Requests { get; } = [];

        public Exception? Fail { get; init; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var copy = messages.ToList();
            Requests.Add(copy);
            return Fail is not null ? throw Fail : Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply(copy))));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
