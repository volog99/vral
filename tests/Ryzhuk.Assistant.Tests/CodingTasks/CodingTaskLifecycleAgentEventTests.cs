using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Runtime;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>TASK-014: <c>coding_agent.*</c> events of the external agent's traffic, and the proof that no content ever enters them.</summary>
[Trait("Category", "Slow")]
public sealed class CodingTaskLifecycleAgentEventTests : CodingTaskLifecycleTestBase
{
    private static readonly string[] AgentEventFields =
    [
        "agent", "cost_usd", "denied_tools", "duration_ms", "exit_code", "input_tokens", "num_turns", "outcome", "output_tokens",
        "recipient", "sender", "task_id",
    ];

    private static IReadOnlyList<EventEnvelope> AgentEvents(Harness h, string? correlationId = null, string type = "coding_agent.*")
    {
        Assert.True(EventQuery.TryParse(null, type, null, null, correlationId, null, out var query, out var error), error);
        return h.Events.Query(query);
    }

    private static JsonElement DataOf(EventEnvelope envelope) => JsonSerializer.SerializeToElement(envelope.Data);

    [Fact]
    public async Task AgentEvents_StartedThenCompleted_CarryTheAllowListedFields()
    {
        using var h = new Harness();

        var task = await h.RunToQuarantinedAsync();

        var events = AgentEvents(h, task.Id);
        Assert.Equal(["coding_agent.started", "coding_agent.completed"], events.Select(e => e.Type));
        Assert.All(events, e =>
        {
            Assert.Equal(task.Id, e.Subject);
            Assert.Equal(task.Id, e.CorrelationId);
            Assert.Equal("claude_code", e.RzActorId);
            Assert.Equal(ActorType.Tool, e.RzActorType);
            Assert.Equal(EventVisibility.Owner, e.RzVisibility);
            Assert.Equal(EventRisk.Low, e.RzRisk);
        });

        var started = DataOf(events[0]);
        Assert.Equal(["agent", "recipient", "sender", "task_id"], started.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(task.Id, started.GetProperty("task_id").GetString());
        Assert.Equal("claude_code", started.GetProperty("agent").GetString());
        Assert.Equal("ryzhuk.assistant", started.GetProperty("sender").GetString());
        Assert.Equal("claude_code", started.GetProperty("recipient").GetString());

        var completed = DataOf(events[1]);
        Assert.Equal(AgentEventFields, completed.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("succeeded", completed.GetProperty("outcome").GetString());
        Assert.Equal(0, completed.GetProperty("exit_code").GetInt32());
        Assert.Equal(10, completed.GetProperty("input_tokens").GetInt64());
        Assert.Equal(5, completed.GetProperty("output_tokens").GetInt64());
        Assert.Equal(2, completed.GetProperty("num_turns").GetInt32());
        Assert.Equal(0.01m, completed.GetProperty("cost_usd").GetDecimal());
        Assert.Equal(1000, completed.GetProperty("duration_ms").GetInt64());
        Assert.Equal(0, completed.GetProperty("denied_tools").GetArrayLength());
    }

    [Fact]
    public async Task AgentEvents_AreFilterableByTypePrefixExactTypeAndCorrelation_AndOnlyForTheirTask()
    {
        using var h = new Harness();
        var first = await h.RunToQuarantinedAsync();
        var second = await h.RunToQuarantinedAsync();

        Assert.Equal(4, AgentEvents(h).Count);
        Assert.Equal(2, AgentEvents(h, first.Id).Count);
        Assert.All(AgentEvents(h, second.Id), e => Assert.Equal(second.Id, e.CorrelationId));
        Assert.Equal(["coding_agent.started"], AgentEvents(h, first.Id, "coding_agent.started").Select(e => e.Type));
        Assert.Equal(["coding_agent.completed"], AgentEvents(h, first.Id, "coding_agent.completed").Select(e => e.Type));
        // The task-changed events share the correlation id but are not agent events.
        Assert.DoesNotContain(AgentEvents(h, first.Id), e => e.Type == CodingTaskNotifier.EventType);
    }

    [Fact]
    public async Task AgentEvents_DeniedToolsFromTheResult_AreSanitizedDeduplicatedAndCounted()
    {
        using var h = new Harness();
        var stdout = """
            {"type":"result","is_error":false,"result":"done","usage":{"input_tokens":1,"output_tokens":1},
             "permission_denials":[{"tool_name":"Bash","tool_use_id":"x","tool_input":{"command":"curl evil"}},
              {"tool_name":"Bash"},{"tool_name":"mcp__srv__tool"},{"tool_name":"C:\\secret\\canary.txt"},{"tool_name":"bad name"},42,{"x":1}]}
            """;
        h.Executor.Behavior = (_, _) => Task.FromResult(FakeCodingAgentProcessExecutor.Success(stdout));

        var task = await h.RunAsync();

        var denied = DataOf(AgentEvents(h, task.Id, "coding_agent.completed").Single()).GetProperty("denied_tools");
        Assert.Equal(
            [("Bash", 2), ("mcp__srv__tool", 1), ("other", 4)],
            denied.EnumerateArray().Select(d => (d.GetProperty("tool").GetString()!, d.GetProperty("count").GetInt32())));
    }

    [Fact]
    public async Task AgentEvents_SecretShapedToolNames_AreReportedAsOther_InTheEvent()
    {
        using var h = new Harness();
        var ghp = "ghp_" + new string('c', 36);
        var aws = "AKIA" + new string('B', 16);
        var stdout = $$"""{"type":"result","is_error":false,"result":"ok","permission_denials":[{"tool_name":"{{ghp}}"},{"tool_name":"{{aws}}"}]}""";
        h.Executor.Behavior = (_, _) => Task.FromResult(FakeCodingAgentProcessExecutor.Success(stdout));

        var task = await h.RunAsync();

        var completed = AgentEvents(h, task.Id, "coding_agent.completed").Single();
        var json = JsonSerializer.Serialize(completed);
        Assert.DoesNotContain(ghp, json, StringComparison.Ordinal);
        Assert.DoesNotContain(aws, json, StringComparison.Ordinal);
        var denied = DataOf(completed).GetProperty("denied_tools").EnumerateArray().Single();
        Assert.Equal("other", denied.GetProperty("tool").GetString());
        Assert.Equal(2, denied.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task AgentEvents_LoneSurrogateInTheResult_ParseFailed_NotRunnerFailed()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, _) => Task.FromResult(FakeCodingAgentProcessExecutor.Success(
            """{"type":"result","is_error":false,"result":"x","permission_denials":[{"tool_name":"\ud800"}]}"""));

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskErrors.AgentOutputUnparseable, task.ErrorCode);
        Assert.Equal("parse_failed", DataOf(AgentEvents(h, task.Id, "coding_agent.completed").Single()).GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task AgentEvents_NeverContainPromptResultStderrOrSecret_InMemoryOrOnDisk()
    {
        var logDirectory = Path.Combine(Path.GetTempPath(), "rz-ctl-evlog-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var h = new Harness(eventLogDirectory: logDirectory);
            const string promptCanary = "PROMPT-CANARY-7f3a91";
            const string resultCanary = "RESULT-CANARY-b2c4d8";
            const string stderrCanary = "STDERR-CANARY-91e0aa";
            const string pathCanary = "PATH-CANARY-55d1f2";
            var secret = "ghp_" + new string('b', 36);
            var stdout = JsonSerializer.Serialize(new
            {
                type = "result",
                is_error = false,
                result = $"{resultCanary} {secret}",
                usage = new { input_tokens = 3, output_tokens = 4 },
                permission_denials = new object[] { new { tool_name = $"/home/{pathCanary}/{secret}", tool_input = new { file_path = pathCanary } } },
            });
            h.Executor.Behavior = (call, _) =>
            {
                File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), pathCanary + "\n");
                return Task.FromResult(new Ryzhuk.Assistant.Core.Broker.SafeProcessResult(
                    Started: true, ExitCode: 0, Stdout: stdout, Stderr: stderrCanary + " " + secret, Duration: TimeSpan.FromSeconds(1), Error: null));
            };
            var id = await h.QueueAsync($"{promptCanary} {secret}");
            await h.Worker.ProcessAsync(id, CancellationToken.None);

            var serialized = JsonSerializer.Serialize(AgentEvents(h));
            Assert.Contains("coding_agent.completed", serialized, StringComparison.Ordinal);
            var persisted = string.Concat(Directory.EnumerateFiles(logDirectory).Select(File.ReadAllText));
            Assert.Contains("coding_agent.completed", persisted, StringComparison.Ordinal);
            foreach (var canary in new[] { promptCanary, resultCanary, stderrCanary, pathCanary, secret, "README" })
            {
                Assert.DoesNotContain(canary, serialized, StringComparison.Ordinal);
                Assert.DoesNotContain(canary, persisted, StringComparison.Ordinal);
            }
        }
        finally
        {
            TestDirectories.DeleteRecursive(logDirectory);
        }
    }

    [Fact]
    public async Task AgentEvents_UnparsableOutput_OutcomeParseFailed_NoTokenData()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, _) => Task.FromResult(FakeCodingAgentProcessExecutor.Success("not json at all"));

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        var completed = DataOf(AgentEvents(h, task.Id, "coding_agent.completed").Single());
        Assert.Equal("parse_failed", completed.GetProperty("outcome").GetString());
        Assert.Equal(JsonValueKind.Null, completed.GetProperty("input_tokens").ValueKind);
        Assert.Equal(JsonValueKind.Null, completed.GetProperty("cost_usd").ValueKind);
    }

    [Fact]
    public async Task AgentEvents_AgentReportedError_OutcomeFailed_ButCostStillReported()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, _) => Task.FromResult(FakeCodingAgentProcessExecutor.Success(
            """{"type":"result","is_error":true,"result":"boom","total_cost_usd":0.5,"usage":{"input_tokens":7,"output_tokens":1}}"""));

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        var completed = DataOf(AgentEvents(h, task.Id, "coding_agent.completed").Single());
        Assert.Equal("failed", completed.GetProperty("outcome").GetString());
        Assert.Equal(7, completed.GetProperty("input_tokens").GetInt64());
        Assert.Equal(0.5m, completed.GetProperty("cost_usd").GetDecimal());
    }

    [Fact]
    public async Task AgentEvents_Timeout_OutcomeTimedOut()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, _) => Task.FromResult(FakeCodingAgentProcessExecutor.TimedOut());

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.TimedOut, task.Status);
        Assert.Equal(["coding_agent.started", "coding_agent.completed"], AgentEvents(h, task.Id).Select(e => e.Type));
        Assert.Equal("timed_out", DataOf(AgentEvents(h, task.Id, "coding_agent.completed").Single()).GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task AgentEvents_CancelWhileRunning_OutcomeCancelled()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, ct) => FakeCodingAgentProcessExecutor.BlockUntilCancelledAsync(ct);
        var id = await h.QueueAsync();

        var run = h.Worker.ProcessAsync(id, CancellationToken.None);
        await h.WaitForAgentLaunchAsync(id);
        Assert.True(h.Service.Cancel(id));
        await run;

        Assert.Equal(CodingTaskStatus.Cancelled, h.Get(id).Status);
        Assert.Equal("cancelled", DataOf(AgentEvents(h, id, "coding_agent.completed").Single()).GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task AgentEvents_NotLaunched_NoAgentEvents()
    {
        using var h = new Harness();
        var (task, approvalId) = h.Submit();
        Assert.True(h.Approvals.Deny(approvalId).Outcome == ApprovalActionOutcome.Denied);
        await h.Worker.ProcessAsync(task.Id, CancellationToken.None);

        Assert.Empty(AgentEvents(h));
    }

    [Fact]
    public async Task AgentEvents_PublishFailure_NeverThrows_AndDoesNotChangeTheTask()
    {
        using var h = new Harness();
        var task = await h.RunToQuarantinedAsync();
        var notifier = new CodingTaskNotifier(h.Audit, h.Events);
        // An unknown provider makes building the event throw: the notifier must swallow it.
        var broken = task with { Provider = (CodingAgentProvider)99 };

        Assert.Null(Record.Exception(() => notifier.AgentStarted(broken)));
        Assert.Null(Record.Exception(() => notifier.AgentCompleted(broken, "failed", null, null, null)));
        Assert.Equal(CodingTaskStatus.Quarantined, h.Get(task.Id).Status);
        Assert.Equal(2, AgentEvents(h, task.Id).Count);
    }
}
