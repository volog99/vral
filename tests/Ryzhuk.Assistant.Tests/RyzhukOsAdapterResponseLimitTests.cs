using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-021: an adapter answer is read through a length-limited stream, never buffered unbounded.</summary>
[Collection("RyzhukOsAdapterEnv")]
public sealed class RyzhukOsAdapterResponseLimitTests : IDisposable
{
    private const string BaseUrl = "http://127.0.0.1:8801/api/assistant-adapter/v1";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-limit-" + Guid.NewGuid().ToString("n"));
    private readonly RyzhukOsAdapterClient _client;
    private Func<HttpResponseMessage> _respond = () => throw new InvalidOperationException("no scripted answer");

    public RyzhukOsAdapterResponseLimitTests()
    {
        Directory.CreateDirectory(_dataRoot);
        TestPeerToken.Write(Path.Combine(_dataRoot, "ryzhuk_os_peer.token"), "test-peer-token-021-limit");
        _client = new RyzhukOsAdapterClient(
            new RyzhukOsPeerTokenStore(new AssistantDataPaths(_dataRoot)),
            new RyzhukOsReachabilityTracker(new AssistantEventBus()),
            new HttpClient(new ScriptedHandler(() => _respond())) { Timeout = Timeout.InfiniteTimeSpan },
            timeProvider: null,
            baseUrl: BaseUrl);
    }

    public void Dispose()
    {
        _client.Dispose();
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task A_body_that_stays_under_the_limit_is_read()
    {
        _respond = () => Reply(new FakeContent(null, stream => Write(stream, "{\"profiles\":[]}")));

        var result = await _client.GetLocalModelProfilesRawAsync(CancellationToken.None);

        Assert.True(result.IsOk);
    }

    [Fact]
    public async Task A_declared_length_above_the_limit_is_refused_without_reading_the_body()
    {
        _respond = () => Reply(new FakeContent(
            RyzhukOsAdapterClient.MaxProfilesResponseBytes + 1,
            _ => throw new InvalidOperationException("The oversized body must not be read.")));

        var result = await _client.GetLocalModelProfilesRawAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsAdapterOutcome.ClientError, result.Outcome);
    }

    [Fact]
    public async Task An_undeclared_length_is_cut_off_at_the_limit()
    {
        _respond = () => Reply(new FakeContent(null, async stream =>
        {
            await Write(stream, "{\"profiles\":[],\"pad\":\"").ConfigureAwait(false);
            var chunk = new byte[1024 * 1024];
            Array.Fill(chunk, (byte)'a');
            for (var written = 0L; written <= RyzhukOsAdapterClient.MaxProfilesResponseBytes; written += chunk.Length)
            {
                await stream.WriteAsync(chunk).ConfigureAwait(false);
            }

            await Write(stream, "\"}").ConfigureAwait(false);
        }));

        var result = await _client.GetLocalModelProfilesRawAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsAdapterOutcome.ClientError, result.Outcome);
    }

    private static HttpResponseMessage Reply(HttpContent content)
    {
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static Task Write(Stream stream, string text) => stream.WriteAsync(Encoding.UTF8.GetBytes(text)).AsTask();

    private sealed class FakeContent(long? declaredLength, Func<Stream, Task> write) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => write(stream);

        protected override bool TryComputeLength(out long length)
        {
            length = declaredLength ?? 0;
            return declaredLength is not null;
        }
    }

    private sealed class ScriptedHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond());
    }
}
