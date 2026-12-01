using System.Net.Http.Headers;
using Ryzhuk.Assistant.Contracts;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// GET /graph/events end-to-end su Kestrel reale (T-015, requisito B.6: "SSE reale del
/// grafo"), in un PROCESSO separato — stesso schema di <see cref="SseEndToEndTests"/> per
/// GET /events, non un host in-process: verificato che in-process questo test e' flaky
/// sotto il carico dell'intera suite (decine di altri host Kestrel in-process della
/// stessa suite competono per lo stesso pool di thread in questo sandbox a pochi core;
/// isolato, il test passa sempre in ~2s). Lo stesso identico binario di produzione
/// (`dotnet Ryzhuk.Assistant.Host.dll serve`) in un processo a se' non soffre di questa
/// contesa: e' esattamente il motivo per cui SseEndToEndTests usa gia' questo schema.
/// </summary>
[Trait("Category", "Slow")]
public sealed class GraphSseTests : IAsyncLifetime
{
    private HostProcessFixture _host = null!;
    private int _port;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _host = await HostProcessFixture.StartAsync("rz-assistant-graph-sse-");
        _port = _host.Port;
        _token = _host.Token;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task GraphEvents_riceve_in_tempo_reale_un_cambio_di_modalita_reale()
    {
        using var eventsClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_port}") };
        using var actionClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_port}") };

        // Stesso schema di SseEndToEndTests: aprire lo stream SSE e scatenare l'azione
        // IN PARALLELO (Task.WhenAll), non in sequenza (vedi il commento li' per il
        // perche', diagnosticato a fondo in T-013).
        using var headersCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var eventsRequest = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/graph/events");
        eventsRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var eventsTask = eventsClient.SendAsync(eventsRequest, HttpCompletionOption.ResponseHeadersRead, headersCts.Token);

        // PATCH /config (cambio di modalita' reale): AssistantService.PatchConfig
        // pubblica rz.assistant.config_changed sullo stesso bus da cui GraphEndpoints
        // filtra gli eventi rilevanti per il grafo.
        var patchRequest = new HttpRequestMessage(HttpMethod.Patch, "/v1/assistant/config")
        {
            Content = System.Net.Http.Json.JsonContent.Create(new ConfigPatch { AutonomyMode = AutonomyMode.Mission }, options: RyzhukJson.Options),
        };
        patchRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        patchRequest.Headers.Add("X-Ryzhuk-Origin-Type", "owner_command");
        patchRequest.Headers.Add("X-Ryzhuk-Origin-Channel", "local_cli");
        var patchTask = actionClient.SendAsync(patchRequest);

        HttpResponseMessage eventsResponse;
        HttpResponseMessage patchResponse;
        try
        {
            var results = await Task.WhenAll(eventsTask, patchTask);
            eventsResponse = results[0];
            patchResponse = results[1];
        }
        catch (OperationCanceledException ex)
        {
            throw new TimeoutException(
                "GET /graph/events non ha restituito gli header entro 20s, avviato in " +
                "parallelo con PATCH /config (stesso limite del sandbox gia' documentato " +
                "in SseEndToEndTests per GET /events).", ex);
        }

        Assert.Equal(System.Net.HttpStatusCode.OK, eventsResponse.StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.OK, patchResponse.StatusCode);
        Assert.Equal("text/event-stream", eventsResponse.Content.Headers.ContentType?.MediaType);

        await using var stream = await eventsResponse.Content.ReadAsStreamAsync();
        var received = await HostProcessFixture.ReadUntilAsync(stream, "\"autonomy_mode\":\"mission\"", TimeSpan.FromSeconds(15));

        Assert.Contains("event: rz.assistant.config_changed", received, StringComparison.Ordinal);
        Assert.Contains("\"autonomy_mode\":\"mission\"", received, StringComparison.Ordinal);
    }
}
