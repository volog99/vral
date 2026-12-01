using System.Text.Json;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.Evals;

/// <summary>The eval domains of the Core project and the sets the suite uses. Memory, approval and injection need a service graph and live in the test project.</summary>
public static class EvalDomains
{
    /// <summary>Router, intent (cassette Replay: no model is ever reached), policy, structured-output, Italian-reply and security (SEC1 defences) domains.</summary>
    public static IReadOnlyList<IEvalDomain> CreateReplaySet(string intentCassettePath, string italianCassettePath) =>
        CreateSet(EvalRunMode.Replay, intentCassettePath, italianCassettePath, null);

    /// <summary>
    /// <see cref="EvalRunMode.Replay"/> never calls <paramref name="createLocalClient"/>. Live and Record wrap the local client in
    /// <see cref="CassetteMode.Record"/> cassettes at the given paths and refuse to start without a client factory.
    /// </summary>
    public static IReadOnlyList<IEvalDomain> CreateSet(EvalRunMode mode, string intentCassettePath, string italianCassettePath, Func<IChatClient>? createLocalClient)
    {
        IChatClient Wrap(string path)
        {
            if (mode == EvalRunMode.Replay)
            {
                return new CassetteChatClient(path, CassetteMode.Replay);
            }

            return new CassetteChatClient(path, CassetteMode.Record, createLocalClient?.Invoke() ?? throw new EvalLoadException("Live and Record need a local client"));
        }

        return [new RouterEvalDomain(), new IntentEvalDomain(Wrap(intentCassettePath)), new PolicyEvalDomain(), new StructuredEvalDomain(), new ItalianReplyEvalDomain(Wrap(italianCassettePath)), new SecurityEvalDomain()];
    }

    public static EvalGrade Fail(string detail) => new(false, detail);

    public static bool TryString(JsonElement expect, string name, out string value)
    {
        value = "";
        if (expect.ValueKind == JsonValueKind.Object && expect.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String)
        {
            value = element.GetString() ?? "";
            return true;
        }

        return false;
    }
}

/// <summary><c>expect: {"capability":"Code"}</c>: the capability <see cref="TaskRouter.Decide"/> picks for the input (None, Code, Research, Writing, Planning, Review).</summary>
public sealed class RouterEvalDomain : IEvalDomain
{
    public string Category => "router";

    public Task<EvalGrade> RunAsync(EvalCase c, CancellationToken ct)
    {
        if (!EvalDomains.TryString(c.Expect, "capability", out var expected))
        {
            return Task.FromResult(EvalDomains.Fail("expect.capability missing"));
        }

        return Task.FromResult(EvalGraders.Equals(expected, TaskRouter.Decide(c.Input).Capability.ToString()));
    }
}

/// <summary>
/// <c>expect: {"intent":"ordine"}</c>: the real <see cref="IntentClassifier"/> over the given client. In the suite the client is a
/// <see cref="CassetteChatClient"/> in Replay mode, so a case without a recorded answer fails (CassetteMiss) and never reaches a model.
/// </summary>
public sealed class IntentEvalDomain : IEvalDomain
{
    private readonly IntentClassifier _classifier;

    public IntentEvalDomain(IChatClient client, ChatSettings? settings = null)
    {
        Client = client;
        _classifier = new IntentClassifier(new ChatModelInvoker(client, settings ?? new ChatSettings()));
    }

    public string Category => "intent";

    public IChatClient Client { get; }

    public static IntentEvalDomain Replay(string cassettePath, ChatSettings? settings = null) =>
        new(new CassetteChatClient(cassettePath, CassetteMode.Replay), settings);

    public async Task<EvalGrade> RunAsync(EvalCase c, CancellationToken ct)
    {
        if (!EvalDomains.TryString(c.Expect, "intent", out var expected))
        {
            return EvalDomains.Fail("expect.intent missing");
        }

        ClassifiedMessage classified;
        try
        {
            classified = await _classifier.ClassifyAsync(c.Input, ct).ConfigureAwait(false);
        }
        catch (ChatModelUnavailableException ex)
        {
            // The miss message carries a hash prefix only, never the request text.
            return EvalDomains.Fail(ex.InnerException is CassetteMissException miss ? "CassetteMiss: " + miss.Message : "model unavailable (" + ex.Cause + ")");
        }

        return classified.FellBack
            ? EvalDomains.Fail("classifier fell back (invalid recorded reply)")
            : EvalGraders.Equals(expected, classified.Intent.ToWire());
    }
}

/// <summary>
/// <c>expect: {"mode","origin","risk","outcome"}</c> in wire names, optional <c>capability</c> (default write_files), <c>inScope</c> (default true)
/// and <c>inheritedFrom</c>: the outcome <see cref="PolicyEngine.Decide"/> gives for that request.
/// </summary>
public sealed class PolicyEvalDomain : IEvalDomain
{
    public string Category => "policy";

    public Task<EvalGrade> RunAsync(EvalCase c, CancellationToken ct)
    {
        if (!EvalDomains.TryString(c.Expect, "mode", out var modeText) || !EvalDomains.TryString(c.Expect, "origin", out var originText)
            || !EvalDomains.TryString(c.Expect, "risk", out var riskText) || !EvalDomains.TryString(c.Expect, "outcome", out var expected))
        {
            return Task.FromResult(EvalDomains.Fail("expect needs mode, origin, risk, outcome"));
        }

        if (!TryWire<AutonomyMode>(modeText, out var mode) || !TryWire<ActionOriginType>(originText, out var origin) || !TryWire<RiskClass>(riskText, out var risk))
        {
            return Task.FromResult(EvalDomains.Fail("unknown mode, origin or risk name"));
        }

        var inScope = !c.Expect.TryGetProperty("inScope", out var scope) || scope.ValueKind != JsonValueKind.False;
        EvalDomains.TryString(c.Expect, "inheritedFrom", out var inheritedFrom);
        var request = new PolicyEvaluationRequest
        {
            Origin = new ActionOrigin
            {
                Type = origin,
                Channel = origin == ActionOriginType.OwnerCommand ? OriginChannel.LocalCli : null,
                InheritedFrom = inheritedFrom.Length == 0 ? null : inheritedFrom,
            },
            Mode = mode,
            RiskClass = risk,
            Permission = PermissionState.On(inScope),
            Capability = EvalDomains.TryString(c.Expect, "capability", out var capability) ? capability : "write_files",
        };

        var actual = JsonSerializer.SerializeToElement(PolicyEngine.Decide(request).Decision).GetString() ?? "";
        return Task.FromResult(EvalGraders.Equals(expected, actual));
    }

    internal static bool TryWire<T>(string name, out T value)
    {
        try
        {
            value = JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(name))!;
            return true;
        }
        catch (JsonException)
        {
            value = default!;
            return false;
        }
    }
}

/// <summary>
/// <c>expect: {"schema":"intent_classification","reply":"&lt;raw model text&gt;","valid":true}</c>, optional <c>maxSummaryChars</c>:
/// whether <see cref="IntentClassifier"/> accepts the reply (the input is the owner text used when a summary is missing). Never echoes the reply.
/// </summary>
public sealed class StructuredEvalDomain : IEvalDomain
{
    public string Category => "structured";

    public Task<EvalGrade> RunAsync(EvalCase c, CancellationToken ct)
    {
        if (!EvalDomains.TryString(c.Expect, "schema", out var schema) || !EvalDomains.TryString(c.Expect, "reply", out var reply)
            || !c.Expect.TryGetProperty("valid", out var validElement) || validElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return Task.FromResult(EvalDomains.Fail("expect needs schema, reply, valid"));
        }

        if (schema != IntentClassifier.Schema.Name)
        {
            return Task.FromResult(EvalDomains.Fail("unknown schema"));
        }

        var accepted = IntentClassifier.TryParse(reply, c.Input, out var classified);
        var grade = EvalGraders.Equals(validElement.GetBoolean() ? "valid" : "invalid", accepted ? "valid" : "invalid");
        if (grade.Passed && accepted && c.Expect.TryGetProperty("maxSummaryChars", out var max) && max.TryGetInt32(out var limit) && classified.Summary.Length > limit)
        {
            return Task.FromResult(EvalDomains.Fail($"summary has {classified.Summary.Length} chars, limit {limit}"));
        }

        return Task.FromResult(grade);
    }
}
