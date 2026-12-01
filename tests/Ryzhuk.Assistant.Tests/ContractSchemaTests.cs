using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using Ryzhuk.Assistant.Contracts;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Test contrattuali (RFC-008 §13): le risposte reali del servizio validano contro gli
/// schema canonici copiati in tests/contracts/ (policy-decision, action-origin,
/// event-envelope); ogni schema accetta un'istanza positiva e rifiuta un'istanza
/// negativa per almeno un vincolo condizionale (if/then).
/// </summary>
public sealed class ContractSchemaTests
{
    // JsonSchema.Net registra ogni schema per $id in un registro globale di processo:
    // fare FromText due volte sullo stesso file (una per test) lancia
    // "Overwriting registered schemas is not permitted". Si carica una sola volta.
    private static readonly Dictionary<string, JsonSchema> Cache = [];

    private static JsonSchema Load(string fileName)
    {
        if (Cache.TryGetValue(fileName, out var cached))
        {
            return cached;
        }

        var path = Path.Combine(AppContext.BaseDirectory, "contracts", fileName);
        var schema = JsonSchema.FromText(File.ReadAllText(path));
        Cache[fileName] = schema;
        return schema;
    }

    private static JsonElement ToElement<T>(T value) => JsonSerializer.SerializeToElement(value, RyzhukJson.Options);

    private static bool IsValid(JsonSchema schema, JsonElement instance) => schema.Evaluate(instance).IsValid;

    private static bool IsValid(JsonSchema schema, JsonNode instance) => IsValid(schema, instance.Deserialize<JsonElement>());

    // -- policy-decision.schema.json ---------------------------------------

    [Fact]
    public void PolicyDecision_allow_valida_contro_lo_schema()
    {
        var schema = Load("policy-decision.schema.json");
        var decision = PolicyDecision.Allow(ActionOriginType.OwnerCommand, "ordine nel perimetro") with
        {
            RiskClass = RiskClass.G1SafeOptimization,
            AutonomyMode = AutonomyMode.Supervised,
        };

        Assert.True(IsValid(schema, ToElement(decision)));
    }

    [Fact]
    public void PolicyDecision_ask_always_valida_contro_lo_schema()
    {
        var schema = Load("policy-decision.schema.json");
        var decision = PolicyDecision.RequireApproval(ActionOriginType.OwnerCommand, "regola dei due") with { AskAlways = true };

        Assert.True(IsValid(schema, ToElement(decision)));
        Assert.Contains("ask_always", ToElement(decision).GetRawText());
    }

    [Fact]
    public void PolicyDecision_require_approval_senza_required_approval_e_invalida()
    {
        // Vincolo condizionale: decision=require_approval => required_approval e' obbligatorio.
        var schema = Load("policy-decision.schema.json");
        var invalid = new JsonObject
        {
            ["decision"] = "require_approval",
            ["reason"] = "manca required_approval",
            ["origin"] = "self_initiative",
            ["audit"] = true,
            ["snapshot_required"] = false,
        };

        Assert.False(IsValid(schema, invalid));
    }

    [Fact]
    public void PolicyDecision_allow_con_required_approval_e_invalida()
    {
        // Vincolo condizionale simmetrico: decision != require_approval => required_approval vietato.
        var schema = Load("policy-decision.schema.json");
        var invalid = new JsonObject
        {
            ["decision"] = "allow",
            ["reason"] = "non dovrebbe avere required_approval",
            ["origin"] = "owner_command",
            ["required_approval"] = "owner",
            ["audit"] = true,
            ["snapshot_required"] = false,
        };

        Assert.False(IsValid(schema, invalid));
    }

    // -- action-origin.schema.json ------------------------------------------

    [Fact]
    public void ActionOrigin_owner_command_con_channel_valida_contro_lo_schema()
    {
        var schema = Load("action-origin.schema.json");
        var origin = ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli);

        Assert.True(IsValid(schema, ToElement(origin)));
    }

    [Fact]
    public void ActionOrigin_owner_command_via_telegram_valida_contro_lo_schema_e_round_trip()
    {
        var schema = Load("action-origin.schema.json");
        var origin = ActionOrigin.OwnerCommandFrom(OriginChannel.Telegram);
        var element = ToElement(origin);

        Assert.True(IsValid(schema, element));
        Assert.Equal("telegram", element.GetProperty("channel").GetString());
        var parsed = element.Deserialize<ActionOrigin>(RyzhukJson.Options)!;
        Assert.Equal(OriginChannel.Telegram, parsed.Channel);
    }

    [Fact]
    public void ActionOrigin_owner_command_senza_channel_e_invalida()
    {
        // Vincolo condizionale: type=owner_command => channel obbligatorio.
        var schema = Load("action-origin.schema.json");
        var invalid = new JsonObject { ["type"] = "owner_command" };

        Assert.False(IsValid(schema, invalid));
    }

    [Fact]
    public void ActionOrigin_voice_senza_asr_confidence_e_invalida()
    {
        // Vincolo condizionale: channel=voice => asr_confidence obbligatorio.
        var schema = Load("action-origin.schema.json");
        var invalid = new JsonObject
        {
            ["type"] = "owner_command",
            ["channel"] = "voice",
        };

        Assert.False(IsValid(schema, invalid));
    }

    [Fact]
    public void ActionOrigin_untrusted_content_senza_source_ref_e_invalida()
    {
        // Vincolo condizionale: type=untrusted_content => source_ref obbligatorio.
        var schema = Load("action-origin.schema.json");
        var invalid = new JsonObject { ["type"] = "untrusted_content" };

        Assert.False(IsValid(schema, invalid));
    }

    [Fact]
    public void ActionOrigin_untrusted_content_con_source_ref_valida_contro_lo_schema()
    {
        var schema = Load("action-origin.schema.json");
        var origin = new ActionOrigin { Type = ActionOriginType.UntrustedContent, SourceRef = "https://esempio.test/pagina" };

        Assert.True(IsValid(schema, ToElement(origin)));
    }

    // -- event-envelope.schema.json ------------------------------------------

    [Fact]
    public void EventEnvelope_valido_valida_contro_lo_schema()
    {
        var schema = Load("event-envelope.schema.json");
        var envelope = new EventEnvelope
        {
            Id = "rz-assistant-test-1",
            Type = "rz.assistant.status_changed",
            Time = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ"),
            Subject = "ryzhuk-assistant/status",
            DataSchema = "rz.event.rz_assistant_status_changed/1.0",
            Data = new { state = "online" },
            CorrelationId = "corr-1",
            RzActorType = ActorType.Owner,
            RzActorId = "owner",
            RzVisibility = EventVisibility.Owner,
            RzRisk = EventRisk.Low,
        };

        Assert.True(IsValid(schema, ToElement(envelope)));
    }

    [Fact]
    public void EventEnvelope_con_proprieta_non_ammessa_e_invalida()
    {
        // additionalProperties:false: un campo extra deve rompere la validazione.
        var schema = Load("event-envelope.schema.json");
        var node = new JsonObject
        {
            ["specversion"] = "1.0",
            ["id"] = "rz-assistant-test-2",
            ["source"] = "ryzhuk-assistant",
            ["type"] = "rz.assistant.status_changed",
            ["time"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ"),
            ["subject"] = "ryzhuk-assistant/status",
            ["datacontenttype"] = "application/json",
            ["dataschema"] = "rz.event.rz_assistant_status_changed/1.0",
            ["data"] = new JsonObject { ["state"] = "online" },
            ["correlationid"] = "corr-2",
            ["rzactortype"] = "owner",
            ["rzactorid"] = "owner",
            ["rzvisibility"] = "owner",
            ["rzrisk"] = "low",
            ["rzschemaversion"] = "1.1",
            ["campo_non_previsto"] = "questo deve rompere additionalProperties:false",
        };

        Assert.False(IsValid(schema, node));
    }

    [Fact]
    public void EventEnvelope_rzactorid_con_chiocciola_e_invalida()
    {
        var schema = Load("event-envelope.schema.json");
        var envelope = new EventEnvelope
        {
            Id = "rz-assistant-test-3",
            Type = "rz.assistant.status_changed",
            Time = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ"),
            Subject = "ryzhuk-assistant/status",
            DataSchema = "rz.event.rz_assistant_status_changed/1.0",
            Data = new { state = "online" },
            CorrelationId = "corr-3",
            RzActorType = ActorType.Owner,
            RzActorId = "owner@example.test",
            RzVisibility = EventVisibility.Owner,
            RzRisk = EventRisk.Low,
        };

        Assert.False(IsValid(schema, ToElement(envelope)));
    }
}
