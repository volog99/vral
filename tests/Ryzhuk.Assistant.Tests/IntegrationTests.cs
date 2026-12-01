using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Test di integrazione end-to-end su un host reale (contratto T-013: "WebApplicationFactory
/// o un host reale su porta effimera"), porta 0 = assegnata dal SO, cartella dati temporanea.
/// </summary>
[Trait("Category", "Slow")]
public sealed class IntegrationTests : IAsyncLifetime
{
    private string _dataRoot = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-it-" + Guid.NewGuid().ToString("n"));
        _app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await _app.StartAsync();

        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        var baseAddress = addresses.First();

        _token = _app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        _client = new HttpClient { BaseAddress = new Uri(baseAddress) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        // Pooled SQLite handles can keep assistant.db open on Windows after the host is disposed (CI windows-latest, 2026-10-22).
        TestDirectories.DeleteRecursive(_dataRoot);
    }

    private HttpRequestMessage Authorized(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return request;
    }

    private HttpRequestMessage OwnerCommand(HttpMethod method, string path)
    {
        var request = Authorized(method, path);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        return request;
    }

    private HttpRequestMessage SelfInitiative(HttpMethod method, string path)
    {
        var request = Authorized(method, path);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "self_initiative");
        return request;
    }

    private async Task<AutonomyMode> PatchModeAsync(AutonomyMode mode)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, "/v1/assistant/config")
        {
            Content = JsonContent.Create(new ConfigPatch { AutonomyMode = mode }, options: RyzhukJson.Options),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("allow", body.GetProperty("decision").GetProperty("decision").GetString());

        var config = await (await _client.SendAsync(Authorized(HttpMethod.Get, "/v1/assistant/config")))
            .Content.ReadFromJsonAsync<ConfigDto>(RyzhukJson.Options);
        return config!.AutonomyMode;
    }

    // -- Criterio #1: GET /status valido, stato iniziale offline ---------------------

    [Fact]
    public async Task Status_senza_token_risponde_401()
    {
        var response = await _client.GetAsync("/v1/assistant/status");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Status_iniziale_e_offline_prima_di_start()
    {
        var response = await _client.SendAsync(Authorized(HttpMethod.Get, "/v1/assistant/status"));
        response.EnsureSuccessStatusCode();
        var status = await response.Content.ReadFromJsonAsync<AssistantStatusDto>(RyzhukJson.Options);
        Assert.Equal(AssistantState.Offline, status!.State);
    }

    // -- Endpoint che modifica stato senza X-Ryzhuk-Origin-Type -> 400 ----------------

    [Fact]
    public async Task Start_senza_intestazione_origine_risponde_400()
    {
        var response = await _client.SendAsync(Authorized(HttpMethod.Post, "/v1/assistant/start"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // -- Flusso end-to-end: start -> status -> stop -----------------------------------

    [Fact]
    public async Task Flusso_start_status_stop()
    {
        var startResponse = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/start"));
        Assert.Equal(HttpStatusCode.OK, startResponse.StatusCode);

        var statusResponse = await _client.SendAsync(Authorized(HttpMethod.Get, "/v1/assistant/status"));
        var status = await statusResponse.Content.ReadFromJsonAsync<AssistantStatusDto>(RyzhukJson.Options);
        Assert.Equal(AssistantState.Online, status!.State);

        var stopResponse = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/stop"));
        Assert.Equal(HttpStatusCode.OK, stopResponse.StatusCode);

        var finalStatus = await (await _client.SendAsync(Authorized(HttpMethod.Get, "/v1/assistant/status")))
            .Content.ReadFromJsonAsync<AssistantStatusDto>(RyzhukJson.Options);
        Assert.Equal(AssistantState.Offline, finalStatus!.State);
    }

    [Fact]
    public async Task Start_due_volte_di_fila_da_409_conflict()
    {
        await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/start"));

        var secondResponse = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/start"));

        Assert.Equal(HttpStatusCode.Conflict, secondResponse.StatusCode);
    }

    // -- RFC-008 §4.3: pausa = stato del runtime, non modalita'; si esce con /resume --

    [Fact]
    public async Task Pause_poi_azione_negata_poi_resume()
    {
        await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/start"));

        var pauseResponse = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/pause"));
        Assert.Equal(HttpStatusCode.OK, pauseResponse.StatusCode);

        var pausedStatus = await (await _client.SendAsync(Authorized(HttpMethod.Get, "/v1/assistant/status")))
            .Content.ReadFromJsonAsync<AssistantStatusDto>(RyzhukJson.Options);
        Assert.Equal(AssistantState.Paused, pausedStatus!.State);
        // La modalita' NON cambia mettendo in pausa (RFC-008 §4.3): resta quella di prima.
        Assert.Equal(AutonomyMode.Supervised, pausedStatus.AutonomyMode);

        // Un'azione che non e' Control Plane (qui via /policy/evaluate) resta negata
        // mentre il runtime e' in pausa...
        var evaluateResponse = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/policy/evaluate")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", _token) },
            Content = JsonContent.Create(
                new PolicyRequest { Capability = "write_files", RiskClass = RiskClass.G1SafeOptimization, Origin = ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli) },
                options: RyzhukJson.Options),
        });
        var evaluateBody = await evaluateResponse.Content.ReadFromJsonAsync<PolicyDecision>(RyzhukJson.Options);
        Assert.Equal(PolicyOutcome.Deny, evaluateBody!.Decision);
        Assert.Contains("pausa", evaluateBody.Reason, StringComparison.OrdinalIgnoreCase);

        // ...ma /stop (Control Plane, RFC-008 §4.3) resta sempre consentito al proprietario.
        var stopWhilePaused = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/stop"));
        Assert.Equal(HttpStatusCode.OK, stopWhilePaused.StatusCode);
        var stopBody = await stopWhilePaused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("allow", stopBody.GetProperty("decision").GetProperty("decision").GetString());

        // Rimessa online per continuare il test: /resume da paused.
        await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/start"));
        await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/pause"));
        var resumeResponse = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/resume"));
        Assert.Equal(HttpStatusCode.OK, resumeResponse.StatusCode);
        var resumeBody = await resumeResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("allow", resumeBody.GetProperty("decision").GetProperty("decision").GetString());

        var resumedStatus = await (await _client.SendAsync(Authorized(HttpMethod.Get, "/v1/assistant/status")))
            .Content.ReadFromJsonAsync<AssistantStatusDto>(RyzhukJson.Options);
        Assert.Equal(AssistantState.Online, resumedStatus!.State);
    }

    [Fact]
    public async Task Start_mentre_paused_risponde_409_e_indica_resume()
    {
        await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/start"));
        await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/pause"));

        var startWhilePaused = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/start"));
        Assert.Equal(HttpStatusCode.Conflict, startWhilePaused.StatusCode);
        var body = await startWhilePaused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("resume", body.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    // -- RFC-008 §4.3: nessuna modalita' restrittiva blocca il proprietario fuori -----

    [Theory]
    [InlineData(AutonomyMode.SafeMode)]
    [InlineData(AutonomyMode.Locked)]
    [InlineData(AutonomyMode.EmergencyStop)]
    public async Task Entra_ed_esce_da_una_modalita_restrittiva_via_config_senza_restare_bloccato(AutonomyMode restrictiveMode)
    {
        var entered = await PatchModeAsync(restrictiveMode);
        Assert.Equal(restrictiveMode, entered);

        var exited = await PatchModeAsync(AutonomyMode.Supervised);
        Assert.Equal(AutonomyMode.Supervised, exited);
    }

    [Fact]
    public async Task EmergencyStop_esce_anche_via_resume_ripristinando_la_modalita_precedente()
    {
        await PatchModeAsync(AutonomyMode.Mission);
        var entered = await PatchModeAsync(AutonomyMode.EmergencyStop);
        Assert.Equal(AutonomyMode.EmergencyStop, entered);

        var resumeResponse = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/resume"));
        Assert.Equal(HttpStatusCode.OK, resumeResponse.StatusCode);
        var resumeBody = await resumeResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("allow", resumeBody.GetProperty("decision").GetProperty("decision").GetString());

        var config = await (await _client.SendAsync(Authorized(HttpMethod.Get, "/v1/assistant/config")))
            .Content.ReadFromJsonAsync<ConfigDto>(RyzhukJson.Options);
        Assert.Equal(AutonomyMode.Mission, config!.AutonomyMode);

        var status = await (await _client.SendAsync(Authorized(HttpMethod.Get, "/v1/assistant/status")))
            .Content.ReadFromJsonAsync<AssistantStatusDto>(RyzhukJson.Options);
        Assert.Equal(AssistantState.Online, status!.State);
    }

    [Fact]
    public async Task EmergencyStop_pause_e_config_restano_sempre_allow_per_il_proprietario()
    {
        // Riproduce esattamente lo scenario del revisore: entrare in emergency_stop non
        // deve piu' bloccare pause/stop/config per il proprietario (RFC-008 §4.3).
        await PatchModeAsync(AutonomyMode.EmergencyStop);

        var startResponse = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/start"));
        Assert.Equal(HttpStatusCode.OK, startResponse.StatusCode);
        var startBody = await startResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("allow", startBody.GetProperty("decision").GetProperty("decision").GetString());

        var pauseResponse = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/pause"));
        Assert.Equal(HttpStatusCode.OK, pauseResponse.StatusCode);
        var pauseBody = await pauseResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("allow", pauseBody.GetProperty("decision").GetProperty("decision").GetString());

        var stopResponse = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/stop"));
        Assert.Equal(HttpStatusCode.OK, stopResponse.StatusCode);
        var stopBody = await stopResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("allow", stopBody.GetProperty("decision").GetProperty("decision").GetString());
    }

    [Fact]
    public async Task EmergencyStop_self_initiative_su_pause_viene_negata()
    {
        await PatchModeAsync(AutonomyMode.EmergencyStop);

        var pauseResponse = await _client.SendAsync(SelfInitiative(HttpMethod.Post, "/v1/assistant/pause"));
        // Il servizio non e' online in questo scenario: 409 (niente da mettere in
        // pausa) o 200 con decision=deny sono entrambi corretti; mai un allow.
        Assert.True(pauseResponse.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.OK);
        if (pauseResponse.StatusCode == HttpStatusCode.OK)
        {
            var body = await pauseResponse.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("deny", body.GetProperty("decision").GetProperty("decision").GetString());
        }
    }

    // -- Persistenza: un riavvio non perde paused ne' emergency_stop (RFC-008 §4.3) ---

    [Fact]
    public async Task Riavvio_mantiene_paused_e_permette_resume_dopo_il_riavvio()
    {
        await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/start"));
        await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/pause"));

        await RestartAppAsync();

        var statusAfterRestart = await (await _client.SendAsync(Authorized(HttpMethod.Get, "/v1/assistant/status")))
            .Content.ReadFromJsonAsync<AssistantStatusDto>(RyzhukJson.Options);
        Assert.Equal(AssistantState.Paused, statusAfterRestart!.State);

        var resumeResponse = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/resume"));
        Assert.Equal(HttpStatusCode.OK, resumeResponse.StatusCode);

        var statusAfterResume = await (await _client.SendAsync(Authorized(HttpMethod.Get, "/v1/assistant/status")))
            .Content.ReadFromJsonAsync<AssistantStatusDto>(RyzhukJson.Options);
        Assert.Equal(AssistantState.Online, statusAfterResume!.State);
    }

    [Fact]
    public async Task Riavvio_mantiene_emergency_stop_e_permette_resume_con_modalita_precedente_dopo_il_riavvio()
    {
        await PatchModeAsync(AutonomyMode.Manual);
        await PatchModeAsync(AutonomyMode.EmergencyStop);

        await RestartAppAsync();

        var configAfterRestart = await (await _client.SendAsync(Authorized(HttpMethod.Get, "/v1/assistant/config")))
            .Content.ReadFromJsonAsync<ConfigDto>(RyzhukJson.Options);
        Assert.Equal(AutonomyMode.EmergencyStop, configAfterRestart!.AutonomyMode);

        var resumeResponse = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/resume"));
        Assert.Equal(HttpStatusCode.OK, resumeResponse.StatusCode);

        var configAfterResume = await (await _client.SendAsync(Authorized(HttpMethod.Get, "/v1/assistant/config")))
            .Content.ReadFromJsonAsync<ConfigDto>(RyzhukJson.Options);
        Assert.Equal(AutonomyMode.Manual, configAfterResume!.AutonomyMode);
    }

    /// <summary>Ferma e ricrea l'host sulla stessa cartella dati (stessa porta effimera nuova), simulando un riavvio del processo.</summary>
    private async Task RestartAppAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();

        _app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await _app.StartAsync();

        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        _client.Dispose();
        _client = new HttpClient { BaseAddress = new Uri(addresses.First()) };
    }

    // -- Criterio #2: origin=untrusted_content non e' mai allow, via /policy/evaluate --

    [Fact]
    public async Task PolicyEvaluate_untrusted_content_non_e_mai_allow()
    {
        var request = new PolicyRequest
        {
            Origin = new ActionOrigin { Type = ActionOriginType.UntrustedContent, SourceRef = "https://esempio.test/pagina" },
            RiskClass = RiskClass.G1SafeOptimization,
            Capability = "write_files",
        };

        var response = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/policy/evaluate")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", _token) },
            Content = JsonContent.Create(request, options: RyzhukJson.Options),
        });

        response.EnsureSuccessStatusCode();
        var decision = await response.Content.ReadFromJsonAsync<PolicyDecision>(RyzhukJson.Options);
        Assert.NotEqual(PolicyOutcome.Allow, decision!.Decision);
    }

    [Fact]
    public async Task PolicyEvaluate_senza_origin_assume_owner_command()
    {
        var request = new PolicyRequest { Capability = "write_files", RiskClass = RiskClass.G1SafeOptimization };

        var response = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/policy/evaluate")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", _token) },
            Content = JsonContent.Create(request, options: RyzhukJson.Options),
        });

        response.EnsureSuccessStatusCode();
        var decision = await response.Content.ReadFromJsonAsync<PolicyDecision>(RyzhukJson.Options);
        // Nessun origin nel corpo: il chiamante e' gia' autenticato su questa API
        // (ownerBearer), quindi si assume owner_command (mai self_initiative/untrusted).
        Assert.Equal(ActionOriginType.OwnerCommand, decision!.Origin);
    }

    // -- Criterio #3: emergency_stop nega tutto salvo il Control Plane del proprietario -

    [Fact]
    public async Task EmergencyStop_nega_capability_generica_ma_non_il_Control_Plane()
    {
        await PatchModeAsync(AutonomyMode.EmergencyStop);

        var evaluateResponse = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/policy/evaluate")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", _token) },
            Content = JsonContent.Create(
                new PolicyRequest { Capability = "write_files", RiskClass = RiskClass.G1SafeOptimization, Origin = ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli) },
                options: RyzhukJson.Options),
        });
        var evaluateBody = await evaluateResponse.Content.ReadFromJsonAsync<PolicyDecision>(RyzhukJson.Options);
        Assert.Equal(PolicyOutcome.Deny, evaluateBody!.Decision);

        var resumeResponse = await _client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/resume"));
        Assert.Equal(HttpStatusCode.OK, resumeResponse.StatusCode);
        var resumeBody = await resumeResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("allow", resumeBody.GetProperty("decision").GetProperty("decision").GetString());
    }
}
