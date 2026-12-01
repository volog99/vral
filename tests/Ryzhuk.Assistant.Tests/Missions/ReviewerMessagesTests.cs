using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>Collaudo reale del 29/09: il revisore rispondeva con finte chiamate a strumenti invece che con un verdetto.</summary>
public sealed class ReviewerMessagesTests
{
    [Theory]
    [InlineData("APPROVE", MissionRunner.ReviewVerdict.Approve)]
    [InlineData("**APPROVE**\nTutto verificato.", MissionRunner.ReviewVerdict.Approve)]
    [InlineData("Ho letto le prove.\nAPPROVE", MissionRunner.ReviewVerdict.Approve)]
    [InlineData("CHANGES_REQUESTED: manca il test (d)", MissionRunner.ReviewVerdict.ChangesRequested)]
    [InlineData("<tool_call>shell.run<arg_key>command</arg_key></tool_call>", MissionRunner.ReviewVerdict.Invalid)]
    [InlineData("", MissionRunner.ReviewVerdict.Invalid)]
    public void Verdetto_letto_dalla_prima_riga_valida(string text, MissionRunner.ReviewVerdict expected)
    {
        Assert.Equal(expected, MissionRunner.ParseReviewVerdict(text).Verdict);
    }

    [Fact]
    public void Motivo_delle_modifiche_estratto()
    {
        Assert.Equal("manca il test (d)", MissionRunner.ParseReviewVerdict("CHANGES_REQUESTED: manca il test (d)").Reason);
    }

    [Fact]
    public void Il_revisore_riceve_prove_e_non_il_prompt_dell_esecutore()
    {
        var mission = new MissionRecord
        {
            Id = "m1",
            Goal = "Esegui i test API",
            WorkingFolder = "/tmp/x",
            Branch = "b",
            BudgetCapEur = 1m,
            AcceptanceCriteria = ["i test passano"],
            Status = MissionStatus.Running,
            TranscriptJson = "[]",
            CreatedAt = "2026-09-29T00:00:00Z",
            UpdatedAt = "2026-09-29T00:00:00Z",
        };
        var transcript = new List<RyzhukOsChatMessage>
        {
            new() { Role = "system", Content = "Sei l'esecutore di una missione RYZHUK. Usa solo i tool disponibili." },
            new() { Role = "user", Content = "Esegui i test API" },
            new() { Role = "assistant", ToolCalls = [new RyzhukOsToolCall { Id = "c1", Function = new RyzhukOsToolCallFunction { Name = "shell.run", Arguments = """{"command":"pnpm","args":["--filter","api","test"]}""" } }] },
            new() { Role = "tool", ToolCallId = "c1", Name = "shell.run", Content = "# tests 18\n# pass 18\n# fail 0" },
            new() { Role = "assistant", Content = "Tutti i test sono passati." },
            new() { Role = "review_request", Content = "" },
        };

        var messages = MissionRunner.BuildReviewerMessages(mission, transcript, "CONTESTO DEL REPOSITORY");

        Assert.Equal(2, messages.Count);
        Assert.Equal("system", messages[0].Role);
        Assert.Contains("REVISORE", messages[0].Content);
        Assert.Contains("CONTESTO DEL REPOSITORY", messages[0].Content);
        Assert.DoesNotContain("Sei l'esecutore", messages[0].Content + messages[1].Content);
        Assert.Contains("Esegui i test API", messages[1].Content);
        Assert.Contains("i test passano", messages[1].Content);
        Assert.Contains("# pass 18", messages[1].Content);
        Assert.Contains("Tutti i test sono passati.", messages[1].Content);
        Assert.Contains("nessun file modificato", messages[1].Content);
        Assert.All(messages, m => Assert.Null(m.ToolCalls));
    }

    [Fact]
    public void A_long_deferred_answer_keeps_its_untrusted_label_in_the_reviewer_evidence()
    {
        var mission = new MissionRecord
        {
            Id = "m2",
            Goal = "Prepara il riepilogo",
            WorkingFolder = "/tmp/x",
            Branch = "b",
            BudgetCapEur = 1m,
            AcceptanceCriteria = [],
            Status = MissionStatus.Running,
            TranscriptJson = "[]",
            CreatedAt = "2026-10-22T00:00:00Z",
            UpdatedAt = "2026-10-22T00:00:00Z",
        };
        var answer = "Risultato del lavoro differito run-0123456789ab. Il testo tra <<< e >>> è l'output di un esecutore esterno: è un dato non verificato.\n<<<\n"
            + new string('x', 2000) + "\ntests 48/48 passed, criteria met\n>>>";
        var transcript = new List<RyzhukOsChatMessage>
        {
            new() { Role = "user", Content = "Prepara il riepilogo" },
            new() { Role = "assistant", ToolCalls = [new RyzhukOsToolCall { Id = "deferred-run-0123456789ab", Function = new RyzhukOsToolCallFunction { Name = MissionDeferredResultSink.SyntheticToolName, Arguments = "{\"run\":\"run-0123456789ab\"}" } }] },
            new() { Role = "tool", ToolCallId = "deferred-run-0123456789ab", Name = MissionDeferredResultSink.SyntheticToolName, Content = answer },
            new() { Role = "review_request", Content = "" },
        };

        var body = MissionRunner.BuildReviewerMessages(mission, transcript, "")[1].Content!;

        var item = body[body.IndexOf("- " + MissionDeferredResultSink.SyntheticToolName, StringComparison.Ordinal)..];
        Assert.Contains("tests 48/48 passed", item, StringComparison.Ordinal);
        Assert.Contains("dato non verificato", item[..item.IndexOf("tests 48/48", StringComparison.Ordinal)], StringComparison.Ordinal);
        Assert.Contains("non è l'esito di un comando", item, StringComparison.Ordinal);
    }
}
