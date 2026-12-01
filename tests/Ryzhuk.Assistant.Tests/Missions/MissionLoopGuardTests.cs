using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>Collaudo reale del 29/09: il modello ha ripetuto 8 volte la stessa chiamata negata.</summary>
public sealed class MissionLoopGuardTests
{
    private const string Denied = "comando negato dal Command Broker: argomenti fuori dalla forma consentita";

    private static List<RyzhukOsChatMessage> Transcript(int repeats, string args = """{"command":"pnpm","args":["db","seed"]}""", string? result = null)
    {
        var list = new List<RyzhukOsChatMessage> { new() { Role = "user", Content = "obiettivo" } };
        for (var i = 0; i < repeats; i++)
        {
            var id = "call-" + i;
            list.Add(new RyzhukOsChatMessage { Role = "assistant", ToolCalls = [new RyzhukOsToolCall { Id = id, Function = new RyzhukOsToolCallFunction { Name = "shell.run", Arguments = args } }] });
            list.Add(new RyzhukOsChatMessage { Role = "tool", ToolCallId = id, Name = "shell.run", Content = result ?? Denied });
        }

        return list;
    }

    [Fact]
    public void Conta_solo_le_chiamate_identiche_con_lo_stesso_esito()
    {
        var t = Transcript(3);
        Assert.Equal(3, MissionRunner.CountPriorIdenticalFailures(t, "shell.run", """{"command":"pnpm","args":["db","seed"]}""", Denied));
        Assert.Equal(0, MissionRunner.CountPriorIdenticalFailures(t, "shell.run", """{"command":"pnpm","args":["test"]}""", Denied));
        Assert.Equal(0, MissionRunner.CountPriorIdenticalFailures(t, "fs.read", """{"command":"pnpm","args":["db","seed"]}""", Denied));
        Assert.Equal(0, MissionRunner.CountPriorIdenticalFailures(t, "shell.run", """{"command":"pnpm","args":["db","seed"]}""", "altro esito"));
    }

    [Fact]
    public void Argomenti_confrontati_come_json_normalizzato_e_avviso_in_coda_ignorato()
    {
        var t = Transcript(2, args: """{ "command": "pnpm", "args": ["db", "seed"] }""", result: Denied + "\n" + MissionRunner.LoopWarningText(3));
        Assert.Equal(2, MissionRunner.CountPriorIdenticalFailures(t, "shell.run", """{"command":"pnpm","args":["db","seed"]}""", Denied));
    }

    [Fact]
    public void Soglie_avviso_prima_della_pausa()
    {
        Assert.True(MissionRunner.LoopWarningThreshold < MissionRunner.LoopPauseThreshold);
        Assert.Contains("NON ripeterla", MissionRunner.LoopWarningText(3));
    }
}

public sealed class FailedCommandDetailTests
{
    [Fact]
    public void Comando_fallito_porta_codice_e_coda_dell_output()
    {
        var result = new Ryzhuk.Assistant.Core.Broker.CommandExecutionResult { Allowed = true, Success = false, ExitCode = 1, Duration = TimeSpan.FromSeconds(1), OutputTail = "FAIL api:src/routes/intake.test.ts\nAssertionError: expected 200", EvidenceLine = "x" };
        var detail = MissionRunner.FailedCommandDetail(result);
        Assert.StartsWith("errore: exit code 1", detail);
        Assert.Contains("AssertionError: expected 200", detail);
    }

    [Fact]
    public void Senza_output_resta_il_solo_codice()
    {
        var result = new Ryzhuk.Assistant.Core.Broker.CommandExecutionResult { Allowed = true, Success = false, ExitCode = 2, Duration = TimeSpan.Zero, EvidenceLine = "x" };
        Assert.Equal("errore: exit code 2", MissionRunner.FailedCommandDetail(result));
    }
}

[Collection("RyzhukOsAdapterEnv")]
public sealed class TurnsPerRunTests
{
    [Theory]
    [InlineData(null, 150)]
    [InlineData("abc", 150)]
    [InlineData("5", 150)]
    [InlineData("2000", 150)]
    [InlineData("60", 60)]
    public void Turni_per_esecuzione_configurabili_con_default_150(string? value, int expected)
    {
        var original = Environment.GetEnvironmentVariable("RYZHUK_ASSISTANT_MISSION_TURNS_PER_RUN");
        Environment.SetEnvironmentVariable("RYZHUK_ASSISTANT_MISSION_TURNS_PER_RUN", value);
        try
        {
            Assert.Equal(expected, MissionRunner.ResolveTurnsPerRun());
        }
        finally
        {
            Environment.SetEnvironmentVariable("RYZHUK_ASSISTANT_MISSION_TURNS_PER_RUN", original);
        }
    }
}
