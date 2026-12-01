using System.Diagnostics;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Observability;

/// <summary>
/// OBS1 fix: the span listener is process-wide, so a host that is stopping can still have an <c>ActivityStopped</c> insert running on
/// another thread (spans of other hosts). Dispose must wait for it, otherwise the data root cannot be deleted (assistant.db in use).
/// </summary>
[Collection("SpanListener")]
public sealed class SpanRecorderDisposeTests
{
    [Fact]
    public async Task Dispose_waits_for_in_flight_inserts_so_the_data_root_can_be_deleted_right_after()
    {
        for (var round = 0; round < 40; round++)
        {
            var root = Path.Combine(Path.GetTempPath(), "rz-span-dispose-" + Guid.NewGuid().ToString("n"));
            Directory.CreateDirectory(root);
            var recorder = new SpanRecorder(new SpanStore(new AssistantDataPaths(root)));
            using var stop = new CancellationTokenSource();
            var emitters = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    using var span = AssistantTelemetry.Start(SpanKinds.ToolCall, newTrace: true);
                }
            })).ToArray();

            await Task.Delay(15);
            recorder.Dispose();
            // No ClearAllPools and no retry: the stores open with Pooling=false, so once Dispose returned nothing may hold the file.
            TestDirectories.DeleteRecursive(root);

            await stop.CancelAsync();
            await Task.WhenAll(emitters);
        }
    }

    [Fact]
    public void Dispose_is_idempotent_and_a_span_stopped_afterwards_is_not_recorded()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-span-dispose-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        try
        {
            var store = new SpanStore(new AssistantDataPaths(root));
            var recorder = new SpanRecorder(store);
            recorder.Dispose();
            recorder.Dispose();

            using (AssistantTelemetry.Start(SpanKinds.ToolCall, newTrace: true))
            {
            }

            Assert.Empty(store.ListTraces(10));
        }
        finally
        {
            TestDirectories.DeleteRecursive(root);
        }
    }
}
