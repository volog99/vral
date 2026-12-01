using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Observability;

/// <summary>OBS1a: one trace per mission, spans per model/executor/tool call, an attribute allowlist, a SQLite exporter, no cost when off.</summary>
[Collection("SpanListener")]
public sealed class TracingTests : IDisposable
{
    private const string Secret = "sk-ant-PLANTED-SECRET-0123456789abcdef";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-trace-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly SpanStore _store;

    public TracingTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _store = new SpanStore(_paths);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        TestDirectories.DeleteRecursive(_root);
    }

    [Fact]
    public void A_fake_mission_exports_one_trace_with_a_span_tree_and_totals()
    {
        string traceId;
        long dropped;
        using (var recorder = new SpanRecorder(_store))
        {
            using var mission = AssistantTelemetry.Start(SpanKinds.Mission, newTrace: true);
            Assert.NotNull(mission);
            traceId = mission.TraceId.ToString();
            AssistantTelemetry.Set(mission, SpanAttributes.SubjectId, "mis-abc123");

            using (var model = AssistantTelemetry.Start(SpanKinds.ModelCall))
            {
                AssistantTelemetry.Set(model, SpanAttributes.GenAiSystem, "ollama");
                AssistantTelemetry.Set(model, SpanAttributes.RequestModel, "qwen3:8b");
                AssistantTelemetry.Set(model, SpanAttributes.InputTokens, 120L);
                AssistantTelemetry.Set(model, SpanAttributes.OutputTokens, 30L);
                AssistantTelemetry.Set(model, SpanAttributes.CostEur, 0m);
                AssistantTelemetry.Set(model, SpanAttributes.Outcome, "ok");
            }

            using (var executor = AssistantTelemetry.Start(SpanKinds.ExecutorCall))
            {
                AssistantTelemetry.Set(executor, SpanAttributes.ExecutorId, "anthropic-api");
                AssistantTelemetry.Set(executor, SpanAttributes.InputTokens, 1000L);
                AssistantTelemetry.Set(executor, SpanAttributes.OutputTokens, 500L);
                AssistantTelemetry.Set(executor, SpanAttributes.CostEur, 0.25m);
                AssistantTelemetry.Set(executor, SpanAttributes.Outcome, "completed");
            }

            using (var tool = AssistantTelemetry.Start(SpanKinds.ToolCall))
            {
                AssistantTelemetry.Set(tool, SpanAttributes.ToolName, "fs.read");
                AssistantTelemetry.Set(tool, SpanAttributes.Outcome, "ok");
            }

            mission.Stop();
            dropped = recorder.DroppedSpans;
        }

        Assert.Equal(0, dropped);
        var tree = _store.GetTree(traceId);
        Assert.NotNull(tree);
        Assert.Equal(SpanKinds.Mission, tree.Span.Kind);
        Assert.Equal(["model_call", "executor_call", "tool_call"], tree.Children.Select(c => c.Span.Kind).ToArray());
        Assert.Equal("qwen3:8b", tree.Children[0].Span.Attributes[SpanAttributes.RequestModel]);
        Assert.Equal("fs.read", tree.Children[2].Span.Attributes[SpanAttributes.ToolName]);

        var summary = Assert.Single(_store.ListTraces(10), t => t.TraceId == traceId);
        Assert.Equal(SpanKinds.Mission, summary.RootKind);
        Assert.Equal("mis-abc123", summary.SubjectId);
        Assert.Equal(4, summary.SpanCount);
        Assert.Equal(1120, summary.InputTokens);
        Assert.Equal(530, summary.OutputTokens);
        Assert.Equal(0.25m, summary.CostEur);
    }

    [Fact]
    public void A_store_failure_is_counted_as_a_dropped_span()
    {
        // The database path is replaced by a directory: every insert fails to open, tracing must still never throw into the work it observes.
        TestDirectories.ReplaceFileWithDirectory(_paths.DatabasePath);
        long dropped;
        using (var recorder = new SpanRecorder(_store))
        {
            using (var span = AssistantTelemetry.Start(SpanKinds.ToolCall, newTrace: true))
            {
                Assert.NotNull(span);
            }

            dropped = recorder.DroppedSpans;
        }

        Assert.True(dropped >= 1, "dropped spans: " + dropped);
    }

    [Fact]
    public void Only_allowlisted_attributes_are_stored_and_a_planted_secret_never_reaches_the_database()
    {
        string traceId;
        using (new SpanRecorder(_store))
        {
            using var span = AssistantTelemetry.Start(SpanKinds.ModelCall, newTrace: true);
            Assert.NotNull(span);
            traceId = span.TraceId.ToString();
            // Keys outside the allowlist, set behind the helper's back (a bug elsewhere must not leak): prompt, completion, arguments.
            span.SetTag("gen_ai.prompt", "ask " + Secret);
            span.SetTag("gen_ai.completion", Secret);
            span.SetTag("tool.arguments", "{\"token\":\"" + Secret + "\"}");
            span.SetTag("exception.message", "boom " + Secret);
            AssistantTelemetry.Set(span, "http.url", "https://x/?k=" + Secret);
            // Allowlisted keys with a value that is not a plain identifier (spaces, long, secret-like) are replaced, not stored.
            AssistantTelemetry.Set(span, SpanAttributes.RequestModel, "model " + Secret);
            AssistantTelemetry.Set(span, SpanAttributes.ToolName, Secret);
            AssistantTelemetry.Set(span, SpanAttributes.Outcome, new string('x', 500));
            span.AddEvent(new ActivityEvent("leak " + Secret));
            span.SetBaggage("k", Secret);
            span.DisplayName = "prompt " + Secret;
        }

        var tree = _store.GetTree(traceId);
        Assert.NotNull(tree);
        Assert.Equal(SpanKinds.ModelCall, tree.Span.Kind);
        Assert.All(tree.Span.Attributes.Keys, key => Assert.True(SpanAttributes.IsAllowed(key), key));
        Assert.Equal("redacted", tree.Span.Attributes[SpanAttributes.RequestModel]);
        Assert.Equal("redacted", tree.Span.Attributes[SpanAttributes.ToolName]);
        Assert.Equal("redacted", tree.Span.Attributes[SpanAttributes.Outcome]);

        SqliteConnection.ClearAllPools();
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            Assert.DoesNotContain(Secret, reader.ReadToEnd(), StringComparison.Ordinal);
        }
    }

    // FEATS4 fix 2: StartActivity(parentContext: default) still parents to Activity.Current (the ASP.NET request activity built from the caller's
    // traceparent). A root must be a real root, whatever span is ambient; the caller's own current activity is not changed by the call.
    [Fact]
    public async Task Start_NewTrace_IgnoresAmbientParent()
    {
        using var ambientSource = new ActivitySource("Ryzhuk.Tests.Ambient");
        using var ambientListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ambientSource.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(ambientListener);
        using var recorder = new SpanRecorder(_store);
        using var ambient = ambientSource.StartActivity("request");
        Assert.NotNull(ambient);
        Assert.Same(ambient, Activity.Current);

        var (traceId, parentSpanId, currentInside) = await StartRootInAsyncScopeAsync();

        Assert.NotEqual(ambient.TraceId.ToHexString(), traceId);
        Assert.Equal(default, parentSpanId);
        Assert.NotNull(currentInside);
        Assert.Same(ambient, Activity.Current);
        Assert.Equal(ambient.TraceId.ToHexString(), Activity.Current!.TraceId.ToHexString());
    }

    // The same shape as ChatService.HandleMessageAsync: an awaited async method starts the root, so its context change never flows back to the caller.
    private static async Task<(string TraceId, ActivitySpanId ParentSpanId, Activity? CurrentInside)> StartRootInAsyncScopeAsync()
    {
        using var root = AssistantTelemetry.Start(SpanKinds.ChatTurn, newTrace: true);
        Assert.NotNull(root);
        await Task.Yield();
        return (root.TraceId.ToHexString(), root.ParentSpanId, Activity.Current);
    }

    [Fact]
    public async Task With_tracing_off_the_hosted_service_attaches_no_listener_and_nothing_is_stored()
    {
        var off = TracingOptions.From(name => name == TracingOptions.EnabledVariable ? "0" : null);
        Assert.False(off.Enabled);
        Assert.True(TracingOptions.From(_ => null).Enabled);
        Assert.Null(SpanRecorder.StartIfEnabled(off, _store));

        var service = new TracingHostedService(off, _store);
        await service.StartAsync(CancellationToken.None);
        // Other hosts of the same process may have a recorder of their own; this store must stay empty.
        var traceId = RecordOneSpanIgnoringOtherListeners();
        await service.StopAsync(CancellationToken.None);

        Assert.Null(_store.GetTree(traceId));
        Assert.Empty(_store.ListTraces(10));
    }

    [Fact]
    public async Task With_tracing_on_the_hosted_service_records_into_the_store()
    {
        var service = new TracingHostedService(TracingOptions.From(_ => null), _store);
        await service.StartAsync(CancellationToken.None);
        var traceId = RecordOneSpanIgnoringOtherListeners();
        await service.StopAsync(CancellationToken.None);

        Assert.NotNull(_store.GetTree(traceId));
    }

    [Fact]
    public void The_helpers_are_null_safe_no_ops_when_no_span_was_started()
    {
        AssistantTelemetry.Set(null, SpanAttributes.Outcome, "ok");
        AssistantTelemetry.Set(null, "gen_ai.prompt", Secret);
    }

    private static string RecordOneSpanIgnoringOtherListeners()
    {
        using var span = AssistantTelemetry.Start(SpanKinds.ModelCall, newTrace: true);
        return span?.TraceId.ToString() ?? "no-listener";
    }

    [Fact]
    public void Spans_older_than_the_cutoff_are_deleted_and_newer_ones_kept()
    {
        var old = DateTimeOffset.UtcNow.AddDays(-40);
        _store.Insert(new SpanRecord("t-old", "s1", null, SpanKinds.Mission, old, 5, new Dictionary<string, string>()));
        _store.Insert(new SpanRecord("t-new", "s2", null, SpanKinds.Mission, DateTimeOffset.UtcNow, 5, new Dictionary<string, string>()));

        var deleted = _store.DeleteStartedBefore(DateTimeOffset.UtcNow.AddDays(-30));

        Assert.Equal(1, deleted);
        Assert.Null(_store.GetTree("t-old"));
        Assert.NotNull(_store.GetTree("t-new"));
    }

    [Fact]
    public async Task An_executor_run_emits_an_executor_span_with_cost_and_outcome_but_no_text()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        rig.Http.Responder = _ => FakeExecutorHttp.AnthropicOk("answer " + Secret, inputTokens: 40, outputTokens: 7);
        string traceId;
        using (new SpanRecorder(_store))
        {
            using var root = AssistantTelemetry.Start(SpanKinds.Mission, newTrace: true);
            traceId = root!.TraceId.ToString();
            var result = await rig.RunAsync("anthropic-api", ExecutorRig.Package(goal: "do it " + Secret));
            Assert.Equal(Core.Executors.ExecutionStatus.Completed, result.Status);
        }

        var tree = _store.GetTree(traceId)!;
        var span = Assert.Single(tree.Children);
        Assert.Equal(SpanKinds.ExecutorCall, span.Span.Kind);
        Assert.Equal("anthropic-api", span.Span.Attributes[SpanAttributes.ExecutorId]);
        Assert.Equal("completed", span.Span.Attributes[SpanAttributes.Outcome]);
        Assert.True(decimal.Parse(span.Span.Attributes[SpanAttributes.CostEur], System.Globalization.CultureInfo.InvariantCulture) > 0m);
        Assert.DoesNotContain(Secret, string.Join('|', span.Span.Attributes.Values), StringComparison.Ordinal);
    }
}
