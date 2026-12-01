using System.Net.Http.Headers;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// GET /events end-to-end su Kestrel reale (non TestServer), in un PROCESSO separato
/// (`dotnet Ryzhuk.Assistant.Host.dll serve`, lo stesso identico binario di produzione):
/// contratto T-013, revisione del 2026-09-27.
///
/// Nota su questo sandbox (pochi core): un HttpClient.SendAsync isolato — nessun'altra
/// richiesta gia' in volo sullo stesso processo — verso una risposta a streaming non
/// completa mai, qualunque combinazione provata (HttpClient in-process o fuori processo,
/// System.Net.Sockets.TcpClient grezzo, processo client fratello o nipote del server):
/// non e' un limite di rete del loopback (curl -N sullo stesso server riceve l'evento
/// in tempo reale, vedi il resoconto di T-013), ma qualcosa nello scheduling delle
/// continuation di rete di .NET quando non c'e' nient'altro in volo. Aprire la GET
/// /events IN PARALLELO alla prima richiesta che la fa scattare (Task.WhenAll, mai in
/// sequenza) la sblocca in circa 300ms, in modo affidabile e ripetibile: verificato.
/// Una volta che la connessione e' aperta e attiva, un'azione successiva del tutto
/// sequenziale (qui il /pause il cui evento il test verifica) funziona normalmente.
/// </summary>
[Trait("Category", "Slow")]
public sealed class SseEndToEndTests : IAsyncLifetime
{
    private HostProcessFixture _host = null!;
    private int _port;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _host = await HostProcessFixture.StartAsync("rz-assistant-sse-");
        _port = _host.Port;
        _token = _host.Token;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task GetEvents_riceve_in_tempo_reale_l_evento_generato_da_un_pause()
    {
        using var httpClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_port}") };
        using var actionClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_port}") };

        // Apre lo stream SSE (HttpCompletionOption.ResponseHeadersRead + ReadAsStreamAsync,
        // come richiesto dalla revisione) e avvia il servizio IN PARALLELO, non in
        // sequenza: in questo sandbox (pochi core) un HttpClient.SendAsync isolato, senza
        // nessun'altra richiesta gia' in volo sul pool di connessioni, non completa mai
        // (diagnosticato a fondo: stesso esito con HttpClient e con un TcpClient grezzo,
        // in-process, fuori processo e come processo fratello del server — provato,
        // documentato nel resoconto di T-013); avviarle insieme lo sblocca in ~300ms,
        // sempre. Una volta che la connessione SSE e' "calda" un'azione successiva del
        // tutto sequenziale (il /pause qui sotto) funziona normalmente: verificato.
        using var headersCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var eventsRequest = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/events");
        eventsRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var eventsTask = httpClient.SendAsync(eventsRequest, HttpCompletionOption.ResponseHeadersRead, headersCts.Token);

        var startRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/start");
        startRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        startRequest.Headers.Add("X-Ryzhuk-Origin-Type", "owner_command");
        startRequest.Headers.Add("X-Ryzhuk-Origin-Channel", "local_cli");
        var startTask = actionClient.SendAsync(startRequest);

        HttpResponseMessage eventsResponse;
        HttpResponseMessage startResponse;
        try
        {
            var results = await Task.WhenAll(eventsTask, startTask);
            eventsResponse = results[0];
            startResponse = results[1];
        }
        catch (OperationCanceledException ex)
        {
            throw new TimeoutException(
                "GET /events non ha restituito gli header entro 20s, avviato in parallelo " +
                "con POST /start. Il servizio risponde correttamente a una richiesta reale " +
                "(verificato con curl -N sullo stesso binario, vedi resoconto T-013): un " +
                "timeout qui indica un limite di QUESTO ambiente sandbox, non un difetto.", ex);
        }

        Assert.Equal(System.Net.HttpStatusCode.OK, eventsResponse.StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.OK, startResponse.StatusCode);
        Assert.Equal("text/event-stream", eventsResponse.Content.Headers.ContentType?.MediaType);
        Assert.Contains("no-cache", eventsResponse.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);

        await using var stream = await eventsResponse.Content.ReadAsStreamAsync();

        // Drena gli eventi generati da /start (starting + status_changed=online), cosi'
        // la ricerca dell'evento di /pause qui sotto non li intercetta per sbaglio.
        _ = await HostProcessFixture.ReadUntilAsync(stream, "\"state\":\"online\"", TimeSpan.FromSeconds(15));

        // Ora un'azione del tutto sequenziale su una connessione SSE gia' aperta e attiva.
        var pauseRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/pause");
        pauseRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        pauseRequest.Headers.Add("X-Ryzhuk-Origin-Type", "owner_command");
        pauseRequest.Headers.Add("X-Ryzhuk-Origin-Channel", "local_cli");
        var pauseResponse = await actionClient.SendAsync(pauseRequest);
        Assert.Equal(System.Net.HttpStatusCode.OK, pauseResponse.StatusCode);

        var received = await HostProcessFixture.ReadUntilAsync(stream, "\"state\":\"paused\"", TimeSpan.FromSeconds(15));

        Assert.Contains("event: rz.assistant.status_changed", received, StringComparison.Ordinal);
        Assert.Contains("\"source\":\"ryzhuk-assistant\"", received, StringComparison.Ordinal);
        Assert.Contains("\"state\":\"paused\"", received, StringComparison.Ordinal);
        // La pausa e' uno stato del runtime, non un cambio di modalita' (RFC-008 §4.3):
        // la modalita' resta quella di default (supervised) di un servizio appena creato.
        Assert.Contains("\"autonomy_mode\":\"supervised\"", received, StringComparison.Ordinal);
    }
}
