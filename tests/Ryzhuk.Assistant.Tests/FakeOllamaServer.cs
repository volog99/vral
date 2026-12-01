using System.Net;
using System.Text;
using System.Text.Json;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Server HTTP finto per Ollama (T-016, requisito 10: "server di test" per la scoperta
/// e il test dei modelli), su una porta effimera reale (HttpListener), non un mock in
/// memoria: ModelProviderClient parla davvero via rete con /api/tags e /api/chat.
/// </summary>
public sealed class FakeOllamaServer : IDisposable
{
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;

    private FakeOllamaServer(HttpListener listener)
    {
        _listener = listener;
        _loop = Task.Run(AcceptLoopAsync);
    }

    public string BaseUrl { get; private init; } = "";

    public static FakeOllamaServer Start()
    {
        // Porta effimera reale: si prova un piccolo intervallo fino a trovarne una libera
        // (HttpListener non supporta "porta 0" come Kestrel).
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var port = System.Security.Cryptography.RandomNumberGenerator.GetInt32(20000, 40000);
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try
            {
                listener.Start();
                return new FakeOllamaServer(listener) { BaseUrl = $"http://127.0.0.1:{port}" };
            }
            catch (HttpListenerException)
            {
                // porta gia' in uso: riprova.
            }
        }

        throw new InvalidOperationException("nessuna porta libera trovata per FakeOllamaServer");
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception) when (_cts.IsCancellationRequested || !_listener.IsListening)
            {
                return;
            }

            _ = HandleAsync(ctx);
        }
    }

    private static async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            object body;
            if (ctx.Request.Url!.AbsolutePath == "/api/tags" && ctx.Request.HttpMethod == "GET")
            {
                body = new { models = new[] { new { name = "llama3:8b" }, new { name = "phi3:mini" } } };
            }
            else if (ctx.Request.Url.AbsolutePath == "/api/chat" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                await reader.ReadToEndAsync().ConfigureAwait(false);
                body = new { message = new { role = "assistant", content = "pong from fake ollama" }, done = true };
            }
            else
            {
                ctx.Response.StatusCode = 404;
                ctx.Response.Close();
                return;
            }

            var json = JsonSerializer.Serialize(body);
            var bytes = Encoding.UTF8.GetBytes(json);
            ctx.Response.ContentType = "application/json";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
            ctx.Response.Close();
        }
        catch (Exception)
        {
            // client disconnesso o listener chiuso durante la risposta: ignorato, e'
            // solo un server di test.
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Close();
        try
        {
            _loop.Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // best-effort.
        }

        _cts.Dispose();
    }
}
