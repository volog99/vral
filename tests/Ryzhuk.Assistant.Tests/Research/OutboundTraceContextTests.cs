using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Research;

namespace Ryzhuk.Assistant.Tests.Research;

/// <summary>OBS1 review fix 5 (sec LOW): an ambient span must not put traceparent/tracestate on requests to untrusted hosts.</summary>
[Trait("Category", "Slow")]
public sealed class OutboundTraceContextTests
{
    private static async Task<string> SendInsideSpanAsync(SocketsHttpHandler handler)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var buffer = new byte[8192];
            var read = await stream.ReadAsync(buffer);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
            return Encoding.ASCII.GetString(buffer, 0, read);
        });

        using var source = new ActivitySource("rz.test.outbound");
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "rz.test.outbound",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(activityListener);
        using var span = source.StartActivity("mission");
        Assert.NotNull(Activity.Current);
        using var http = new HttpClient(handler, disposeHandler: true);
        using var response = await http.GetAsync($"http://127.0.0.1:{port}/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await server;
    }

    [Fact]
    public async Task The_web_fetcher_handler_sends_no_trace_context_from_inside_a_span()
    {
        var request = await SendInsideSpanAsync(SafeWebFetcher.NewHandler());

        Assert.DoesNotContain("traceparent", request, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tracestate", request, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_executor_production_handler_sends_no_trace_context_from_inside_a_span()
    {
        var request = await SendInsideSpanAsync(HttpExecutorHttp.CreateProductionHandler());

        Assert.DoesNotContain("traceparent", request, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tracestate", request, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Control_a_default_handler_does_send_traceparent_so_the_test_proves_something()
    {
        // The propagator is set on the handler, not taken from the process-global DistributedContextPropagator.Current: building an
        // assistant host anywhere in the test run sets that global to the no-output propagator (AssistantApiHost.cs:38), which made
        // this control fail depending on test order (full gate 2026-10-22).
        var request = await SendInsideSpanAsync(new SocketsHttpHandler { ActivityHeadersPropagator = DistributedContextPropagator.CreateDefaultPropagator() });

        Assert.Contains("traceparent", request, StringComparison.OrdinalIgnoreCase);
    }
}
