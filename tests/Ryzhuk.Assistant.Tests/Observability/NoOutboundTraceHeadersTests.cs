using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Ryzhuk.Assistant.Tests.Missions;

namespace Ryzhuk.Assistant.Tests.Observability;

/// <summary>OBS1 follow-up (12): the host process sends no traceparent/tracestate/baggage on ANY outbound HTTP call, measured on the wire with a raw loopback listener.</summary>
[Collection("RyzhukOsAdapterEnv")]
public sealed class NoOutboundTraceHeadersTests
{
    private static async Task<string> SendAndCaptureAsync(HttpMessageHandler? handler = null)
    {
        using var listener = new ActivityListener { ShouldListenTo = _ => true, Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData };
        ActivitySource.AddActivityListener(listener);
        using var source = new ActivitySource("test-outbound-trace");
        using var activity = source.StartActivity("outbound");
        Assert.NotNull(activity);

        var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        try
        {
            var port = ((IPEndPoint)tcp.LocalEndpoint).Port;
            var received = Task.Run(async () =>
            {
                using var client = await tcp.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var text = new StringBuilder();
                var buffer = new byte[4096];
                while (!text.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    var read = await stream.ReadAsync(buffer);
                    if (read == 0)
                    {
                        break;
                    }

                    text.Append(Encoding.ASCII.GetString(buffer, 0, read));
                }

                await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
                return text.ToString();
            });

            // A new client after the host is built: the handler takes the process-wide propagator when it is created.
            using var http = handler is null ? new HttpClient() : new HttpClient(handler);
            using var response = await http.GetAsync($"http://127.0.0.1:{port}/", new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token);
            Assert.True(response.IsSuccessStatusCode);
            return await received.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            tcp.Stop();
        }
    }

    [Fact]
    public async Task The_default_propagator_does_put_traceparent_on_the_wire_so_this_measurement_can_fail()
    {
        // An explicit handler, so no process-wide state is touched by this control.
        var request = await SendAndCaptureAsync(new SocketsHttpHandler { ActivityHeadersPropagator = DistributedContextPropagator.CreateDefaultPropagator() });

        Assert.Contains("traceparent:", request, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_host_built_like_production_sends_no_trace_headers_on_any_outbound_call()
    {
        DistributedContextPropagator.Current = DistributedContextPropagator.CreateDefaultPropagator();
        await using var host = RunnerHost.Create(null);

        var request = await SendAndCaptureAsync();

        Assert.DoesNotContain("traceparent", request, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tracestate", request, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("baggage", request, StringComparison.OrdinalIgnoreCase);
    }
}
