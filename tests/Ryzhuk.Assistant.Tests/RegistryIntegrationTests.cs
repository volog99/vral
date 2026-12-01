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
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Test di integrazione su un host reale per tutto cio' che T-016 aggiunge:
/// registri modelli/tool/MCP, permessi/policy, approvazioni, snapshot/rollback, nodi.
/// Stesso schema di IntegrationTests.cs (porta effimera vera, cartella dati temporanea).
/// </summary>
[Trait("Category", "Slow")]
public sealed class RegistryIntegrationTests : IAsyncLifetime
{
    private string _dataRoot = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-reg-" + Guid.NewGuid().ToString("n"));
        _app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await _app.StartAsync();

        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        _token = _app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        _client = new HttpClient { BaseAddress = new Uri(addresses.First()) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    private HttpRequestMessage OwnerJson(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, "/v1/assistant" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: RyzhukJson.Options);
        }

        return request;
    }

    private HttpRequestMessage Get(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return request;
    }

    // ============================= MODELS (requisito 3) ============================

    [Fact]
    public async Task Models_create_get_list_patch_delete()
    {
        var create = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/models", new ModelCreateRequest
        {
            Id = "m1",
            Provider = ModelProvider.Ollama,
            Role = ModelRole.Coder,
            BaseUrl = "http://127.0.0.1:1",
        }));
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("allow", created.GetProperty("decision").GetProperty("decision").GetString());
        Assert.Equal("m1", created.GetProperty("result").GetProperty("id").GetString());
        Assert.False(created.GetProperty("result").GetProperty("has_key").GetBoolean());

        var getResponse = await _client.SendAsync(Get("/models/m1"));
        getResponse.EnsureSuccessStatusCode();
        var model = await getResponse.Content.ReadFromJsonAsync<ModelConfig>(RyzhukJson.Options);
        Assert.Equal(ModelRole.Coder, model!.Role);
        Assert.Equal(ModelStatus.Experimental, model.Status);

        var listResponse = await _client.SendAsync(Get("/models"));
        var list = await listResponse.Content.ReadFromJsonAsync<List<ModelConfig>>(RyzhukJson.Options);
        Assert.Contains(list!, m => m.Id == "m1");

        var patch = await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/models/m1", new ModelPatchRequest { Temperature = 0.5 }));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var patched = await patch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("allow", patched.GetProperty("decision").GetProperty("decision").GetString());

        var delete = await _client.SendAsync(OwnerJson(HttpMethod.Delete, "/models/m1"));
        // Azione distruttiva (g2): allow immediato per il proprietario, snapshot automatico prima.
        Assert.Equal(HttpStatusCode.OK, delete.StatusCode);

        var afterDelete = await _client.SendAsync(Get("/models/m1"));
        Assert.Equal(HttpStatusCode.NotFound, afterDelete.StatusCode);
    }

    [Fact]
    public async Task Primario_api_per_ruolo_decisore_rifiutato_prima_del_gate_senza_approvazione()
    {
        // APIROLE1 (DEC-040 p.5): an API model never becomes primary of a decision role, on either PATCH route.
        var create = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/models", new ModelCreateRequest
        {
            Id = "m-api-planner",
            Provider = ModelProvider.OpenRouter,
            Role = ModelRole.Planner,
        }));
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);

        var viaModels = await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/models/m-api-planner", new ModelPatchRequest { IsPrimaryForRole = true }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, viaModels.StatusCode);
        var viaNodes = await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/nodes/model:m-api-planner/config", new ModelPatchRequest { IsPrimaryForRole = true }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, viaNodes.StatusCode);

        var model = await (await _client.SendAsync(Get("/models/m-api-planner"))).Content.ReadFromJsonAsync<ModelConfig>(RyzhukJson.Options);
        Assert.False(model!.IsPrimaryForRole);
        var pending = await (await _client.SendAsync(Get("/approvals"))).Content.ReadFromJsonAsync<List<ApprovalItemDto>>(RyzhukJson.Options);
        Assert.DoesNotContain(pending!, a => a.ResourceRef == "model:m-api-planner");
    }

    [Fact]
    public async Task Riattivare_un_primario_api_legacy_disabilitato_e_rifiutato_prima_del_gate()
    {
        // APIROLE1: a decision-role API primary written before DEC-040 p.5 stays disabled; the node enable action is refused.
        var models = _app.Services.GetRequiredService<ModelRegistry>();
        var store = _app.Services.GetRequiredService<ModelStore>();
        models.ApplyCreate(new ModelCreateRequest { Id = "m-api-legacy", Provider = ModelProvider.DeepSeekApi, Role = ModelRole.Planner });
        store.Upsert(store.Get("m-api-legacy")! with { IsPrimaryForRole = true, Status = ModelStatus.Disabled });

        var enable = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/nodes/model:m-api-legacy/actions/enable"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, enable.StatusCode);

        var model = await (await _client.SendAsync(Get("/models/m-api-legacy"))).Content.ReadFromJsonAsync<ModelConfig>(RyzhukJson.Options);
        Assert.Equal(ModelStatus.Disabled, model!.Status);
        var pending = await (await _client.SendAsync(Get("/approvals"))).Content.ReadFromJsonAsync<List<ApprovalItemDto>>(RyzhukJson.Options);
        Assert.DoesNotContain(pending!, a => a.ResourceRef == "model:m-api-legacy");
    }

    [Fact]
    public async Task Model_sconosciuto_su_capability_sconosciuta_nega_via_policy_evaluate()
    {
        // Verifica end-to-end (non solo unitaria su PolicyEngineTests) del fix del
        // requisito 1: una capability che non esiste ne' nella matrice ne' nel Control
        // Plane nega sempre, anche per owner_command.
        var response = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/policy/evaluate")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", _token) },
            Content = JsonContent.Create(
                new PolicyRequest { Capability = "capability_che_non_esiste_xyz", RiskClass = RiskClass.G1SafeOptimization, Origin = ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli) },
                options: RyzhukJson.Options),
        });
        response.EnsureSuccessStatusCode();
        var decision = await response.Content.ReadFromJsonAsync<PolicyDecision>(RyzhukJson.Options);
        Assert.Equal(PolicyOutcome.Deny, decision!.Decision);
        Assert.Contains("sconosciuta", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Model_promozione_a_stable_richiede_approvazione_poi_hash_cambiato_da_409()
    {
        await _client.SendAsync(OwnerJson(HttpMethod.Post, "/models", new ModelCreateRequest
        {
            Id = "m-promo",
            Provider = ModelProvider.Ollama,
            Role = ModelRole.Reviewer,
            BaseUrl = "http://127.0.0.1:1",
            Temperature = 0.1,
        }));

        var promote = await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/models/m-promo", new ModelPatchRequest { Status = ModelStatus.Stable }));
        Assert.Equal(HttpStatusCode.Accepted, promote.StatusCode);
        var promoteBody = await promote.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("require_approval", promoteBody.GetProperty("decision").GetProperty("decision").GetString());
        var approvalId = promoteBody.GetProperty("approval_id").GetString();
        Assert.NotNull(approvalId);

        // Un'altra patch (non promozione: g1, esegue subito) cambia l'hash della risorsa.
        var unrelatedPatch = await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/models/m-promo", new ModelPatchRequest { Temperature = 0.9 }));
        Assert.Equal(HttpStatusCode.OK, unrelatedPatch.StatusCode);

        var approve = await _client.SendAsync(OwnerJson(HttpMethod.Post, $"/approvals/{approvalId}/approve"));
        Assert.Equal(HttpStatusCode.Conflict, approve.StatusCode);
        var approveBody = await approve.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("hash", approveBody.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);

        // Il modello non e' stato promosso: la promozione non e' mai stata eseguita.
        var model = await (await _client.SendAsync(Get("/models/m-promo"))).Content.ReadFromJsonAsync<ModelConfig>(RyzhukJson.Options);
        Assert.Equal(ModelStatus.Experimental, model!.Status);
    }

    [Fact]
    public async Task Approvazione_scaduta_da_409_e_non_esegue_l_azione()
    {
        await _client.SendAsync(OwnerJson(HttpMethod.Post, "/models", new ModelCreateRequest
        {
            Id = "m-expire",
            Provider = ModelProvider.Ollama,
            Role = ModelRole.Researcher,
            BaseUrl = "http://127.0.0.1:1",
        }));

        var promote = await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/models/m-expire", new ModelPatchRequest { Status = ModelStatus.Stable }));
        Assert.Equal(HttpStatusCode.Accepted, promote.StatusCode);
        var approvalId = (await promote.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("approval_id").GetString()!;

        // Forza la scadenza direttamente nello store persistito (stesso store dell'host
        // in-process): nessuna attesa di 24h nel test.
        var store = _app.Services.GetRequiredService<ApprovalStore>();
        var record = store.Get(approvalId)!;
        store.Update(record with { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O") });

        var approve = await _client.SendAsync(OwnerJson(HttpMethod.Post, $"/approvals/{approvalId}/approve"));
        Assert.Equal(HttpStatusCode.Conflict, approve.StatusCode);
        var body = await approve.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("scadut", body.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);

        var model = await (await _client.SendAsync(Get("/models/m-expire"))).Content.ReadFromJsonAsync<ModelConfig>(RyzhukJson.Options);
        Assert.Equal(ModelStatus.Experimental, model!.Status);
    }

    [Fact]
    public async Task Approvals_deny_e_non_owner_command_sono_rifiutati()
    {
        await _client.SendAsync(OwnerJson(HttpMethod.Post, "/models", new ModelCreateRequest
        {
            Id = "m-deny",
            Provider = ModelProvider.Ollama,
            Role = ModelRole.Planner,
            BaseUrl = "http://127.0.0.1:1",
        }));
        var promote = await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/models/m-deny", new ModelPatchRequest { Status = ModelStatus.Stable }));
        var approvalId = (await promote.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("approval_id").GetString()!;

        // self_initiative non puo' approvare/negare (solo owner_command, requisito 6).
        var selfInitiativeDeny = new HttpRequestMessage(HttpMethod.Post, $"/v1/assistant/approvals/{approvalId}/deny");
        selfInitiativeDeny.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        selfInitiativeDeny.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "self_initiative");
        var forbidden = await _client.SendAsync(selfInitiativeDeny);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var deny = await _client.SendAsync(OwnerJson(HttpMethod.Post, $"/approvals/{approvalId}/deny"));
        Assert.Equal(HttpStatusCode.OK, deny.StatusCode);

        var pending = await (await _client.SendAsync(Get("/approvals"))).Content.ReadFromJsonAsync<List<ApprovalItemDto>>(RyzhukJson.Options);
        Assert.DoesNotContain(pending!, a => a.Id == approvalId);
    }

    [Fact]
    public async Task Model_test_e_discover_contro_un_vero_server_ollama_finto()
    {
        using var fakeOllama = FakeOllamaServer.Start();

        await _client.SendAsync(OwnerJson(HttpMethod.Post, "/models", new ModelCreateRequest
        {
            Id = "m-ollama",
            Provider = ModelProvider.Ollama,
            Role = ModelRole.ToolOperator,
            BaseUrl = fakeOllama.BaseUrl,
        }));

        var test = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/models/m-ollama/test"));
        Assert.Equal(HttpStatusCode.OK, test.StatusCode);
        var testBody = await test.Content.ReadFromJsonAsync<JsonElement>();
        var result = testBody.GetProperty("result");
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal("pong from fake ollama", result.GetProperty("response_excerpt").GetString());

        var discover = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/models/discover", new ModelDiscoverRequest
        {
            Provider = ModelProvider.Ollama,
            BaseUrl = fakeOllama.BaseUrl,
        }));
        Assert.Equal(HttpStatusCode.OK, discover.StatusCode);
        var discoverBody = await discover.Content.ReadFromJsonAsync<JsonElement>();
        var discoverResult = discoverBody.GetProperty("result");
        Assert.True(discoverResult.GetProperty("success").GetBoolean());
        var models = discoverResult.GetProperty("models").EnumerateArray().Select(m => m.GetProperty("id").GetString()).ToList();
        Assert.Contains("llama3:8b", models);
        Assert.Contains("phi3:mini", models);
    }

    // ============================= TOOLS (requisito 4) =============================

    [Fact]
    public async Task Tools_built_in_gia_presenti_e_on()
    {
        var list = await (await _client.SendAsync(Get("/tools"))).Content.ReadFromJsonAsync<List<ToolDescriptor>>(RyzhukJson.Options);
        foreach (var id in new[] { "fs.list", "fs.read", "fs.write", "fs.edit", "shell.run" })
        {
            var tool = Assert.Single(list!, t => t.Id == id);
            Assert.Equal(ToolProvider.Local, tool.Provider);
            Assert.Equal(PermissionToggle.On, tool.State);
        }
    }

    [Fact]
    public async Task Tool_call_fs_write_poi_fs_read_poi_fs_list_round_trip()
    {
        var write = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/tool-calls", new ToolCallRequest
        {
            ToolId = "fs.write",
            Input = new Dictionary<string, object?> { ["path"] = "note.txt", ["content"] = "hello t-016" },
        }));
        Assert.Equal(HttpStatusCode.OK, write.StatusCode);
        var writeBody = await write.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(writeBody.GetProperty("result").GetProperty("success").GetBoolean());

        var read = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/tool-calls", new ToolCallRequest
        {
            ToolId = "fs.read",
            Input = new Dictionary<string, object?> { ["path"] = "note.txt" },
        }));
        var readBody = await read.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("hello t-016", readBody.GetProperty("result").GetProperty("output_excerpt").GetString());

        var list = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/tool-calls", new ToolCallRequest
        {
            ToolId = "fs.list",
            Input = new Dictionary<string, object?> { ["path"] = "." },
        }));
        var listBody = await list.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("note.txt", listBody.GetProperty("result").GetProperty("output_excerpt").GetString());
    }

    [Fact]
    public async Task Tool_call_fuori_scope_viene_rifiutato_prima_del_filesystem()
    {
        var call = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/tool-calls", new ToolCallRequest
        {
            ToolId = "fs.read",
            Input = new Dictionary<string, object?> { ["path"] = "/etc/passwd" },
        }));
        Assert.Equal(HttpStatusCode.OK, call.StatusCode);
        var body = await call.Content.ReadFromJsonAsync<JsonElement>();
        var result = body.GetProperty("result");
        Assert.False(result.GetProperty("success").GetBoolean());
        Assert.Contains("scope", result.GetProperty("error").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Tool_preview_poi_approve_esegue_la_stessa_chiamata()
    {
        var preview = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/tool-calls/preview")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", _token) },
            Content = JsonContent.Create(new ToolCallRequest
            {
                ToolId = "fs.write",
                Input = new Dictionary<string, object?> { ["path"] = "preview.txt", ["content"] = "da anteprima" },
            }, options: RyzhukJson.Options),
        });
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var previewBody = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(previewBody.GetProperty("preview").GetProperty("validated_against_schema").GetBoolean());
        var previewId = previewBody.GetProperty("preview").GetProperty("preview_id").GetString()!;

        var approve = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/tool-calls/approve", new ToolCallApproveRequest { PreviewId = previewId }));
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        var read = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/tool-calls", new ToolCallRequest
        {
            ToolId = "fs.read",
            Input = new Dictionary<string, object?> { ["path"] = "preview.txt" },
        }));
        var readBody = await read.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("da anteprima", readBody.GetProperty("result").GetProperty("output_excerpt").GetString());
    }

    [Fact]
    public async Task Tool_preview_expires_at_follows_injected_clock()
    {
        // The preview deadline comes from the injected clock (fixed, far from the real one), the same instant the store enforces on approve.
        var clock = new FixedUtcClock(new DateTimeOffset(2031, 3, 4, 5, 6, 7, TimeSpan.Zero));
        var root = Path.Combine(Path.GetTempPath(), "rz-assistant-reg-clock-" + Guid.NewGuid().ToString("n"));
        await using var app = AssistantApiHost.Build(args: [], dataRootOverride: root, portOverride: 0, configureServices: services => services.AddSingleton<TimeProvider>(clock));
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            async Task<HttpResponseMessage> PostAsync(string path, object body)
            {
                var request = new HttpRequestMessage(HttpMethod.Post, "/v1/assistant" + path)
                {
                    Content = JsonContent.Create(body, options: RyzhukJson.Options),
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
                return await client.SendAsync(request);
            }

            var call = new ToolCallRequest { ToolId = "fs.read", Input = new Dictionary<string, object?> { ["path"] = "." } };
            var first = await (await PostAsync("/tool-calls/preview", call)).Content.ReadFromJsonAsync<JsonElement>();
            var expiresAt = DateTimeOffset.Parse(first.GetProperty("preview").GetProperty("expires_at").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(clock.GetUtcNow().AddMinutes(10), expiresAt);

            // The same clock decides expiry on approve: just before the deadline the preview is still there, after it it is gone.
            clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
            var late = await PostAsync("/tool-calls/approve", new ToolCallApproveRequest { PreviewId = first.GetProperty("preview").GetProperty("preview_id").GetString()! });
            Assert.Equal(HttpStatusCode.NotFound, late.StatusCode);

            var second = await (await PostAsync("/tool-calls/preview", call)).Content.ReadFromJsonAsync<JsonElement>();
            clock.Advance(TimeSpan.FromMinutes(9));
            var early = await PostAsync("/tool-calls/approve", new ToolCallApproveRequest { PreviewId = second.GetProperty("preview").GetProperty("preview_id").GetString()! });
            Assert.NotEqual(HttpStatusCode.NotFound, early.StatusCode);
            await app.StopAsync();
        }
        finally
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    private sealed class FixedUtcClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    [SkippableFact]
    public async Task Attivare_shell_run_e_invocarlo_davvero()
    {
        TestTools.Require("echo");
        var patch = await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/tools/shell.run", new ToolPatchRequest { State = PermissionToggle.On }));
        // G3 (alto rischio -> on) non forza require_approval per il proprietario in
        // perimetro (solo G4/self_improve_stable lo fanno, RFC-008 §4.2): allow diretto.
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);

        var run = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/tool-calls", new ToolCallRequest
        {
            ToolId = "shell.run",
            // working_directory e' obbligatoria (revisione requisito 3): deve stare nello
            // scope consentito, qui la radice di lavoro di default (".").
            Input = new Dictionary<string, object?> { ["command"] = "echo", ["args"] = new[] { "ciao-t016" }, ["working_directory"] = "." },
        }));
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var body = await run.Content.ReadFromJsonAsync<JsonElement>();
        var result = body.GetProperty("result");
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Contains("ciao-t016", result.GetProperty("output_excerpt").GetString());
    }

    [SkippableFact]
    public async Task Confirmation_required_forza_require_approval_anche_per_owner_command_in_perimetro()
    {
        TestTools.Require("echo");
        // T-016 revisione requisito 3 IMPORTANTE: confirmation_required=true diventa
        // EFFETTIVO, qualunque sia l'origine — anche owner_command dentro il perimetro,
        // che altrimenti (in supervised, il default) sarebbe allow diretto.
        await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/tools/shell.run", new ToolPatchRequest { State = PermissionToggle.On }));
        var confirm = await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/tools/shell.run", new ToolPatchRequest { ConfirmationRequired = true }));
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        var run = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/tool-calls", new ToolCallRequest
        {
            ToolId = "shell.run",
            Input = new Dictionary<string, object?> { ["command"] = "echo", ["args"] = new[] { "conferma-t016" }, ["working_directory"] = "." },
        }));
        Assert.Equal(HttpStatusCode.Accepted, run.StatusCode);
        var runBody = await run.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("require_approval", runBody.GetProperty("decision").GetProperty("decision").GetString());
        var approvalId = runBody.GetProperty("approval_id").GetString();
        Assert.NotNull(approvalId);

        var approve = await _client.SendAsync(OwnerJson(HttpMethod.Post, $"/approvals/{approvalId}/approve"));
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var approveBody = await approve.Content.ReadFromJsonAsync<JsonElement>();
        var executed = approveBody.GetProperty("result");
        Assert.True(executed.GetProperty("success").GetBoolean());
        Assert.Contains("conferma-t016", executed.GetProperty("output_excerpt").GetString());

        // Lo stesso tool, riportato a confirmation_required=false, torna ad essere
        // allow diretto: il default e' "niente conferma", non un residuo permanente.
        await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/tools/shell.run", new ToolPatchRequest { ConfirmationRequired = false }));
        var runAfter = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/tool-calls", new ToolCallRequest
        {
            ToolId = "shell.run",
            Input = new Dictionary<string, object?> { ["command"] = "echo", ["args"] = new[] { "senza-conferma" }, ["working_directory"] = "." },
        }));
        Assert.Equal(HttpStatusCode.OK, runAfter.StatusCode);
    }

    [Fact]
    public async Task Tools_export_import_round_trip()
    {
        var export = await _client.SendAsync(Get("/tools/export"));
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        var exported = await export.Content.ReadFromJsonAsync<List<ToolDescriptor>>(RyzhukJson.Options);
        Assert.NotEmpty(exported!);

        var import = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/tools/import", exported));
        Assert.Equal(HttpStatusCode.OK, import.StatusCode);

        var afterImport = await (await _client.SendAsync(Get("/tools"))).Content.ReadFromJsonAsync<List<ToolDescriptor>>(RyzhukJson.Options);
        Assert.Equal(exported!.Select(t => t.Id).OrderBy(x => x), afterImport!.Select(t => t.Id).OrderBy(x => x));
    }

    // ============================= MCP (requisito 4) ================================

    [Fact]
    public async Task Registra_un_vero_server_mcp_stdio_lo_aggiorna_e_invoca_un_tool()
    {
        var dll = TestBinaries.FindFakeMcpServerDll();
        using var ownerRoot = McpServerPin.AddOwnerRootForAllFlowsForTests(Path.GetDirectoryName(dll)!); // MCP1FIX-A (Kestrel host: no async-local flow): an interpreter script must sit under the owner MCP root

        var register = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/mcp/servers", new McpServerCreateRequest
        {
            Id = "fake-mcp",
            Name = "Fake MCP",
            Transport = McpTransportKind.Stdio,
            Command = "dotnet",
            Arguments = [dll],
            ToolAllowlist = ["echo"], // MCP1AFIX: a tool can be enabled and called only when the owner allowlisted it.
        }));
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);

        var refresh = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/mcp/servers/fake-mcp/refresh"));
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        var refreshBody = await refresh.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, refreshBody.GetProperty("result").GetProperty("tool_count").GetInt32());

        var tools = await (await _client.SendAsync(Get("/tools"))).Content.ReadFromJsonAsync<List<ToolDescriptor>>(RyzhukJson.Options);
        var echoTool = Assert.Single(tools!, t => t.SourceServer == "fake-mcp" && t.Name == "echo");
        Assert.Equal(ToolProvider.Mcp, echoTool.Provider);
        Assert.Equal(PermissionToggle.Off, echoTool.State); // default OFF, D8/D10.

        // Attiva il tool scoperto e invocalo davvero attraverso il gateway MCP.
        await _client.SendAsync(OwnerJson(HttpMethod.Patch, $"/tools/{echoTool.Id}", new ToolPatchRequest { State = PermissionToggle.On }));

        var call = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/tool-calls", new ToolCallRequest
        {
            ToolId = echoTool.Id,
            Input = new Dictionary<string, object?> { ["text"] = "ping-t016" },
        }));
        Assert.Equal(HttpStatusCode.OK, call.StatusCode);
        var callBody = await call.Content.ReadFromJsonAsync<JsonElement>();
        var callResult = callBody.GetProperty("result");
        Assert.True(callResult.GetProperty("success").GetBoolean());
        Assert.Equal("ping-t016", callResult.GetProperty("output_excerpt").GetString());
    }

    // ==================== PERMISSIONS / POLICIES (requisiti 5) ======================

    [Fact]
    public async Task Permissions_get_e_patch_persistono()
    {
        var before = await (await _client.SendAsync(Get("/permissions"))).Content.ReadFromJsonAsync<Dictionary<string, PermissionEntry>>(RyzhukJson.Options);
        Assert.Equal(PermissionToggle.On, before!["network_access"].State);

        var patch = await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/permissions", new Dictionary<string, PermissionEntry>
        {
            ["network_access"] = new PermissionEntry { State = PermissionToggle.Off },
        }));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);

        var after = await (await _client.SendAsync(Get("/permissions"))).Content.ReadFromJsonAsync<Dictionary<string, PermissionEntry>>(RyzhukJson.Options);
        Assert.Equal(PermissionToggle.Off, after!["network_access"].State);
    }

    // SELFIMPROVE1 (DEC-040 punto 2, RFC-008 R22): self_improve_stable non e' disattivabile.
    [Theory]
    [InlineData("/permissions")]
    [InlineData("/config")]
    public async Task SelfImproveStable_off_rifiutato_con_validation_error_senza_approvazione_ne_versione(string path)
    {
        var name = PermissionCatalog.SelfImproveStable;
        var permissionsBefore = await GetJsonAsync("/permissions");
        var approvalsBefore = (await GetJsonAsync("/approvals")).GetArrayLength();
        var versionsBefore = (await GetJsonAsync("/policies/versions")).GetArrayLength();

        var permissions = new Dictionary<string, PermissionEntry> { [name] = new PermissionEntry { State = PermissionToggle.Off } };
        object body = path == "/permissions" ? permissions : new ConfigPatch { Permissions = permissions };
        var patch = await _client.SendAsync(OwnerJson(HttpMethod.Patch, path, body));

        // Same validation contract as "permesso sconosciuto" (ApiHelpers.ValidationError: 422 validation_error).
        Assert.Equal(HttpStatusCode.UnprocessableEntity, patch.StatusCode);
        Assert.Equal("validation_error", (await patch.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(permissionsBefore.GetRawText(), (await GetJsonAsync("/permissions")).GetRawText());
        Assert.Equal(approvalsBefore, (await GetJsonAsync("/approvals")).GetArrayLength());
        Assert.Equal(versionsBefore, (await GetJsonAsync("/policies/versions")).GetArrayLength());
    }

    // Review finding: owner_command_only would make it Off for every other origin (PermissionCatalog.EffectiveState).
    [Theory]
    [InlineData("{\"self_improve_stable\":{\"state\":\"on\",\"owner_command_only\":true}}")]
    [InlineData("{\"self_improve_stable\":null}")]
    public async Task SelfImproveStable_patch_che_lo_spegne_per_qualche_origine_o_nulla_e_validation_error(string json)
    {
        var permissionsBefore = await GetJsonAsync("/permissions");
        var request = OwnerJson(HttpMethod.Patch, "/permissions");
        request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        var patch = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, patch.StatusCode);
        Assert.Equal(permissionsBefore.GetRawText(), (await GetJsonAsync("/permissions")).GetRawText());
    }

    // A non-owner patch would otherwise reach the approval queue: the rejection comes before any enqueue.
    [Fact]
    public async Task SelfImproveStable_off_da_self_initiative_rifiutato_prima_della_coda_di_approvazione()
    {
        var approvalsBefore = (await GetJsonAsync("/approvals")).GetArrayLength();
        var request = new HttpRequestMessage(HttpMethod.Patch, "/v1/assistant/permissions")
        {
            Content = JsonContent.Create(
                new Dictionary<string, PermissionEntry> { [PermissionCatalog.SelfImproveStable] = new PermissionEntry { State = PermissionToggle.Off } },
                options: RyzhukJson.Options),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "self_initiative");

        var patch = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, patch.StatusCode);
        Assert.Equal(approvalsBefore, (await GetJsonAsync("/approvals")).GetArrayLength());
    }

    [Fact]
    public async Task SelfImproveStable_restringere_lo_scope_lasciandolo_on_resta_ammesso()
    {
        var name = PermissionCatalog.SelfImproveStable;
        var patch = await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/permissions", new Dictionary<string, PermissionEntry>
        {
            [name] = new PermissionEntry { State = PermissionToggle.On, Scope = ["sandbox"] },
        }));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);

        var after = await (await _client.SendAsync(Get("/permissions"))).Content.ReadFromJsonAsync<Dictionary<string, PermissionEntry>>(RyzhukJson.Options);
        Assert.Equal(PermissionToggle.On, after![name].State);
        Assert.Equal(["sandbox"], after[name].Scope);
    }

    private async Task<JsonElement> GetJsonAsync(string path)
    {
        var response = await _client.SendAsync(Get(path));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Policies_get_elenca_le_3_regole_vive_e_patch_asr_min_confidence()
    {
        var list = await (await _client.SendAsync(Get("/policies"))).Content.ReadFromJsonAsync<List<PolicyRuleDto>>(RyzhukJson.Options);
        Assert.Equal(3, list!.Count);
        Assert.Contains(list, r => r.Id == "confirm_irreversible_external");
        Assert.Contains(list, r => r.Id == "asr_min_confidence");
        Assert.Contains(list, r => r.Id == "autonomy_mode" && r.ControlPlane);

        var patch = await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/policies/asr_min_confidence", new PolicyPatchRequest
        {
            Value = JsonSerializer.SerializeToElement(0.9),
        }));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);

        var config = await (await _client.SendAsync(Get("/config"))).Content.ReadFromJsonAsync<ConfigDto>(RyzhukJson.Options);
        Assert.Equal(0.9, config!.Authority.AsrMinConfidence);
    }

    // ============================= SNAPSHOTS (requisito 7) ==========================

    [Fact]
    public async Task Snapshot_poi_modifica_poi_rollback_ripristina_e_crea_snapshot_automatico()
    {
        var before = await (await _client.SendAsync(Get("/permissions"))).Content.ReadFromJsonAsync<Dictionary<string, PermissionEntry>>(RyzhukJson.Options);
        Assert.Equal(PermissionToggle.On, before!["network_access"].State);

        var snapshot = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/snapshots", new SnapshotCreateRequest { Scope = "full" }));
        Assert.Equal(HttpStatusCode.Created, snapshot.StatusCode);
        var snapshotBody = await snapshot.Content.ReadFromJsonAsync<JsonElement>();
        var snapshotId = snapshotBody.GetProperty("result").GetProperty("id").GetString()!;

        await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/permissions", new Dictionary<string, PermissionEntry>
        {
            ["network_access"] = new PermissionEntry { State = PermissionToggle.Off },
        }));

        var listBeforeRollback = await (await _client.SendAsync(Get("/snapshots"))).Content.ReadFromJsonAsync<List<SnapshotDto>>(RyzhukJson.Options);
        var countBefore = listBeforeRollback!.Count;

        var rollback = await _client.SendAsync(OwnerJson(HttpMethod.Post, $"/rollback/{snapshotId}"));
        Assert.Equal(HttpStatusCode.OK, rollback.StatusCode);

        var after = await (await _client.SendAsync(Get("/permissions"))).Content.ReadFromJsonAsync<Dictionary<string, PermissionEntry>>(RyzhukJson.Options);
        Assert.Equal(PermissionToggle.On, after!["network_access"].State);

        var listAfterRollback = await (await _client.SendAsync(Get("/snapshots"))).Content.ReadFromJsonAsync<List<SnapshotDto>>(RyzhukJson.Options);
        Assert.True(listAfterRollback!.Count > countBefore, "il rollback deve creare uno snapshot automatico dello stato precedente");
        Assert.Contains(listAfterRollback, s => s.Automatic && s.Scope.Contains("rollback"));
    }

    [Fact]
    public async Task Rollback_di_uno_snapshot_inesistente_da_404()
    {
        var response = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/rollback/snap-non-esiste"));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Snapshot_non_contiene_mai_token_chiavi_api_cifrate_o_audit_key()
    {
        // T-016 revisione requisito 5: uno snapshot e' testo (JSON canonico + SHA-256)
        // che passa dal disco (SnapshotStore) e viene riletto tale e quale: se il
        // segreto ci fosse dentro, questo test lo vedrebbe in chiaro.
        await _client.SendAsync(OwnerJson(HttpMethod.Post, "/models", new ModelCreateRequest
        {
            Id = "m-secret",
            Provider = ModelProvider.Ollama,
            Role = ModelRole.Coder,
            BaseUrl = "http://127.0.0.1:1",
            ApiKey = "chiave-segretissima-non-deve-uscire-mai",
        }));

        var snapshot = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/snapshots", new SnapshotCreateRequest { Scope = "full" }));
        var snapshotId = (await snapshot.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;

        var store = _app.Services.GetRequiredService<SnapshotStore>();
        var record = store.Get(snapshotId)!;

        Assert.DoesNotContain("chiave-segretissima-non-deve-uscire-mai", record.ContentJson, StringComparison.Ordinal);
        Assert.DoesNotContain("ApiKeyProtected", record.ContentJson, StringComparison.Ordinal);
        Assert.DoesNotContain("api_key_protected", record.ContentJson, StringComparison.Ordinal);
        Assert.DoesNotContain("audit.key", record.ContentJson, StringComparison.Ordinal);
        Assert.DoesNotContain("owner.token", record.ContentJson, StringComparison.Ordinal);

        var model = await (await _client.SendAsync(Get("/models/m-secret"))).Content.ReadFromJsonAsync<ModelConfig>(RyzhukJson.Options);
        Assert.True(model!.HasKey); // la chiave e' li' (fuori dallo snapshot): non e' sparita dal modello.
    }

    [Fact]
    public async Task Rollback_non_riattiva_mai_una_capability_sconosciuta()
    {
        // T-016 revisione requisito 5: uno snapshot "tampered" (contenuto manomesso, come
        // potrebbe capitare da una versione precedente del catalogo permessi o da un bug)
        // con una capability inventata a "on" non deve MAI far si' che quella capability
        // risulti concessa dopo un rollback: il motore di regole la nega comunque (fix
        // "capability sconosciuta nega sempre", commit 38526f6), qualunque cosa dica la
        // configurazione ripristinata.
        var assistant = _app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Runtime.AssistantService>();
        var currentConfig = assistant.GetConfig();
        var tamperedPermissions = new Dictionary<string, PermissionEntry>(currentConfig.Permissions)
        {
            ["capability_inventata_xyz"] = new PermissionEntry { State = PermissionToggle.On, Scope = ["*"] },
        };
        var tamperedContent = new SnapshotContent
        {
            Config = currentConfig with { Permissions = tamperedPermissions },
            Models = [],
            Tools = [],
            McpServers = [],
        };
        var contentJson = JsonSerializer.Serialize(tamperedContent, RyzhukJson.Options);

        var store = _app.Services.GetRequiredService<SnapshotStore>();
        var tamperedId = "snap-tampered-" + Guid.NewGuid().ToString("n");
        store.Insert(new SnapshotRecord
        {
            Id = tamperedId,
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
            Sha256 = "non-verificato-da-restore",
            Scope = "full",
            Automatic = false,
            ContentJson = contentJson,
        });

        var rollback = await _client.SendAsync(OwnerJson(HttpMethod.Post, $"/rollback/{tamperedId}"));
        Assert.Equal(HttpStatusCode.OK, rollback.StatusCode);

        var evaluate = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/policy/evaluate")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", _token) },
            Content = JsonContent.Create(
                new PolicyRequest { Capability = "capability_inventata_xyz", RiskClass = RiskClass.G1SafeOptimization, Origin = ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli) },
                options: RyzhukJson.Options),
        });
        var decision = await evaluate.Content.ReadFromJsonAsync<PolicyDecision>(RyzhukJson.Options);
        Assert.Equal(PolicyOutcome.Deny, decision!.Decision);
        Assert.Contains("sconosciuta", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    // ============================= NODES (requisito 8) ==============================

    [Fact]
    public async Task Nodes_get_patch_e_actions_su_model_e_tool()
    {
        await _client.SendAsync(OwnerJson(HttpMethod.Post, "/models", new ModelCreateRequest
        {
            Id = "m-node",
            Provider = ModelProvider.Ollama,
            Role = ModelRole.MemoryCurator,
            BaseUrl = "http://127.0.0.1:1",
        }));

        var node = await (await _client.SendAsync(Get("/nodes/model:m-node"))).Content.ReadFromJsonAsync<NodeDto>(RyzhukJson.Options);
        Assert.Equal("model", node!.Type);
        Assert.Equal("experimental", node.Status);

        var disable = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/nodes/model:m-node/actions/disable"));
        Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
        var afterDisable = await (await _client.SendAsync(Get("/nodes/model:m-node"))).Content.ReadFromJsonAsync<NodeDto>(RyzhukJson.Options);
        Assert.Equal("disabled", afterDisable!.Status);

        var toolNode = await (await _client.SendAsync(Get("/nodes/tool:fs.list"))).Content.ReadFromJsonAsync<NodeDto>(RyzhukJson.Options);
        Assert.Equal("on", toolNode!.Status);
        Assert.Equal("low", toolNode.RiskLevel);

        var unsupportedAction = await _client.SendAsync(OwnerJson(HttpMethod.Post, "/nodes/model:m-node/actions/reset"));
        Assert.Equal(HttpStatusCode.Conflict, unsupportedAction.StatusCode);

        var notFound = await _client.SendAsync(Get("/nodes/model:non-esiste"));
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
    }
}
