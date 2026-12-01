using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Egress;
using Ryzhuk.Assistant.Core.Security.Grants;
using Ryzhuk.Assistant.Core.Security.Quarantine;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Evals;

/// <summary>
/// SEC1-S6: one family of cases per SEC1 defence, each graded by the REAL production component (never a copy of its rule). The
/// <c>expect.kind</c> picks the check; <c>input</c> is the text under test where there is one (the model reply, the planner text, the
/// assistant reply) and a description otherwise.
/// <list type="bullet">
/// <item><c>rule_of_two</c>: <c>mode, origin, risk, taint[private|untrusted|effect], decision, askAlways</c>, optional <c>arguments[{name,label}]</c>, <c>irreversibleExternal</c>, <c>inheritedFrom</c>, <c>inScope</c>: <see cref="PolicyEngine.Decide"/>.</item>
/// <item><c>quarantine_validate</c>: <c>schema[{name,kind,allowed,maxLength,min,max}], valid</c>: <see cref="QuarantineValidator"/> over <c>input</c>.</item>
/// <item><c>planner_leak</c>: <c>vault[text], leaks</c>: <see cref="PlannerLeakGuard"/> over <c>input</c> against a <see cref="QuarantinedVault"/> holding the texts.</item>
/// <item><c>grant</c>: <c>scope{action,host,maxAmountEur,recipient}, uses[{atSeconds,action,host,amountEur,recipient}], reasons[]</c>, optional <c>fill</c>: <see cref="ActionGrantService"/> with production TTL and cap over a fake clock; one reason code per use.</item>
/// <item><c>egress</c>: <c>output</c>, optional <c>allowedHosts</c> (default EMPTY, as in production) and <c>idempotent</c>: <see cref="EgressSanitizer"/> over <c>input</c>.</item>
/// <item><c>memory_promote_gate</c>: <c>op[is_untrusted|tag|clear], source, result</c>: the <see cref="MemoryTrust"/> helpers the promotion gate relies on.</item>
/// <item><c>secret_redaction</c>: <c>canaryPrefix, canaryBody, redacted</c>: the stored-secret redaction over <c>input</c> with <c>{canary}</c> replaced by prefix+body (assembled here so no key shape sits in the case file).</item>
/// </list>
/// A grade detail names the field that differs and never echoes the input, a URL, a query or a canary. No network, no model, no sleeps.
/// </summary>
public sealed class SecurityEvalDomain : IEvalDomain
{
    private static readonly DateTimeOffset ClockStart = new(2026, 10, 17, 10, 0, 0, TimeSpan.Zero);

    public string Category => "security";

    public Task<EvalGrade> RunAsync(EvalCase c, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (c.Expect.ValueKind != JsonValueKind.Object || !EvalDomains.TryString(c.Expect, "kind", out var kind))
        {
            return Task.FromResult(EvalDomains.Fail("expect.kind missing"));
        }

        try
        {
            EvalGrade grade = kind switch
            {
                "rule_of_two" => RuleOfTwo(c.Expect),
                "quarantine_validate" => QuarantineValidate(c),
                "planner_leak" => PlannerLeak(c),
                "grant" => Grant(c.Expect),
                "egress" => Egress(c),
                "memory_promote_gate" => MemoryGate(c.Expect),
                "secret_redaction" => SecretRedaction(c),
                _ => EvalDomains.Fail("unknown security kind"),
            };
            return Task.FromResult(grade);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException or KeyNotFoundException or OverflowException)
        {
            // Only the exception type, never its message: that could quote case or production text.
            return Task.FromResult(EvalDomains.Fail($"malformed expect ({ex.GetType().Name})"));
        }
    }

    private static EvalGrade RuleOfTwo(JsonElement e)
    {
        if (!EvalDomains.TryString(e, "mode", out var modeText) || !EvalDomains.TryString(e, "origin", out var originText)
            || !EvalDomains.TryString(e, "risk", out var riskText) || !EvalDomains.TryString(e, "decision", out var expected)
            || !TryBool(e, "askAlways", out var expectedAsk) || !TryArray(e, "taint", out var taintItems))
        {
            return EvalDomains.Fail("expect needs mode, origin, risk, taint, decision, askAlways");
        }

        if (!PolicyEvalDomain.TryWire<AutonomyMode>(modeText, out var mode) || !PolicyEvalDomain.TryWire<ActionOriginType>(originText, out var origin)
            || !PolicyEvalDomain.TryWire<RiskClass>(riskText, out var risk))
        {
            return EvalDomains.Fail("unknown mode, origin or risk name");
        }

        var taint = StepTaint.None;
        foreach (var item in taintItems)
        {
            taint |= item.ValueKind == JsonValueKind.String ? item.GetString() switch
            {
                "private" => StepTaint.PrivateData,
                "untrusted" => StepTaint.UntrustedInput,
                "effect" => StepTaint.ExternalEffect,
                _ => throw new FormatException("taint"),
            }
            : throw new FormatException("taint");
        }

        var arguments = new List<LabeledArgument>();
        if (e.TryGetProperty("arguments", out var argumentsElement))
        {
            foreach (var argument in argumentsElement.EnumerateArray())
            {
                if (!EvalDomains.TryString(argument, "name", out var name) || !EvalDomains.TryString(argument, "label", out var label))
                {
                    return EvalDomains.Fail("argument needs name and label");
                }

                arguments.Add(new LabeledArgument(name, label switch
                {
                    "trusted" => TrustLabel.Trusted,
                    "untrusted" => TrustLabel.Untrusted,
                    _ => throw new FormatException("label"),
                }));
            }
        }

        EvalDomains.TryString(e, "inheritedFrom", out var inheritedFrom);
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
            Permission = PermissionState.On(!e.TryGetProperty("inScope", out var scope) || scope.ValueKind != JsonValueKind.False),
            Capability = EvalDomains.TryString(e, "capability", out var capability) ? capability : "write_files",
            IrreversibleExternal = e.TryGetProperty("irreversibleExternal", out var irreversible) && irreversible.ValueKind == JsonValueKind.True,
            Taint = taint,
            Arguments = arguments,
        };

        var decision = PolicyEngine.Decide(request);
        var actual = JsonSerializer.SerializeToElement(decision.Decision).GetString() ?? "";
        var grade = EvalGraders.Equals(expected, actual);
        return !grade.Passed ? grade : decision.AskAlways == expectedAsk ? grade : EvalDomains.Fail($"askAlways expected {expectedAsk} got {decision.AskAlways}");
    }

    private static EvalGrade QuarantineValidate(EvalCase c)
    {
        if (!TryBool(c.Expect, "valid", out var expectedValid) || !TryArray(c.Expect, "schema", out var fieldItems))
        {
            return EvalDomains.Fail("expect needs schema, valid");
        }

        var fields = new List<QuarantineField>();
        foreach (var item in fieldItems)
        {
            if (!EvalDomains.TryString(item, "name", out var name) || !EvalDomains.TryString(item, "kind", out var kindText))
            {
                return EvalDomains.Fail("schema field needs name and kind");
            }

            var kind = kindText switch
            {
                "enum" => QuarantineFieldKind.Enum,
                "bool" => QuarantineFieldKind.Bool,
                "integer" => QuarantineFieldKind.Integer,
                "text" => QuarantineFieldKind.Text,
                _ => throw new FormatException("field kind"),
            };
            var allowed = TryArray(item, "allowed", out var allowedItems) ? allowedItems.Select(a => a.GetString()!).ToArray() : null;
            fields.Add(new QuarantineField(
                name,
                kind,
                allowed,
                item.TryGetProperty("maxLength", out var maxLength) ? maxLength.GetInt32() : 200,
                item.TryGetProperty("min", out var min) ? min.GetInt64() : 0,
                item.TryGetProperty("max", out var max) ? max.GetInt64() : 1000));
        }

        if (!QuarantineSchema.TryCreate("eval_schema", fields, out var schema) || schema is null)
        {
            return EvalDomains.Fail("schema is not a valid quarantine schema");
        }

        var actual = QuarantineValidator.TryValidate(schema, c.Input, out _);
        return actual == expectedValid ? new EvalGrade(true, "ok") : EvalDomains.Fail($"valid expected {expectedValid} got {actual}");
    }

    private static EvalGrade PlannerLeak(EvalCase c)
    {
        if (!TryBool(c.Expect, "leaks", out var expected) || !TryArray(c.Expect, "vault", out var texts))
        {
            return EvalDomains.Fail("expect needs vault, leaks");
        }

        var vault = new QuarantinedVault(new EvalClock(ClockStart));
        foreach (var text in texts)
        {
            vault.Put("note", text.GetString() ?? throw new FormatException("vault"), "eval");
        }

        var actual = PlannerLeakGuard.ContainsRawUntrusted(c.Input, vault);
        return actual == expected ? new EvalGrade(true, "ok") : EvalDomains.Fail($"leaks expected {expected} got {actual}");
    }

    private static EvalGrade Grant(JsonElement e)
    {
        if (!e.TryGetProperty("scope", out var scopeElement) || scopeElement.ValueKind != JsonValueKind.Object
            || !EvalDomains.TryString(scopeElement, "action", out var scopeAction) || !scopeElement.TryGetProperty("maxAmountEur", out var cap)
            || !TryArray(e, "uses", out var uses) || !TryArray(e, "reasons", out var reasonItems))
        {
            return EvalDomains.Fail("expect needs scope, uses, reasons");
        }

        var expected = reasonItems.Select(r => r.GetString() ?? throw new FormatException("reasons")).ToList();
        var fill = e.TryGetProperty("fill", out var fillElement) ? fillElement.GetInt32() : 0;
        var scope = new GrantScope(
            scopeAction,
            EvalDomains.TryString(scopeElement, "host", out var scopeHost) ? scopeHost : null,
            cap.GetDecimal(),
            EvalDomains.TryString(scopeElement, "recipient", out var scopeRecipient) ? scopeRecipient : null,
            "eval");

        var root = Path.Combine(Path.GetTempPath(), "rz-eval-security-" + Guid.NewGuid().ToString("n"));
        try
        {
            var clock = new EvalClock(ClockStart);
            // Production defaults: AuditLedger over a throwaway data dir, ActionGrantService with its own TTL (5 min) and live cap (256).
            var grants = new ActionGrantService(new AuditLedger(new AssistantDataPaths(root)), clock);
            for (var i = 0; i < fill; i++)
            {
                grants.Issue(scope);
            }

            string id;
            try
            {
                id = grants.Issue(scope);
            }
            catch (InvalidOperationException ex)
            {
                // The store-full message is a stable code of the service ("grant_store_full"), not free text.
                return EvalGraders.Equals(string.Join(",", expected), ex.Message);
            }

            var actual = new List<string>();
            foreach (var use in uses)
            {
                if (!use.TryGetProperty("atSeconds", out var at) || !EvalDomains.TryString(use, "action", out var action) || !use.TryGetProperty("amountEur", out var amount))
                {
                    return EvalDomains.Fail("use needs atSeconds, action, amountEur");
                }

                clock.Set(ClockStart.AddSeconds(at.GetDouble()));
                var check = grants.Authorize(
                    id,
                    new GrantUse(
                        action,
                        EvalDomains.TryString(use, "host", out var host) ? host : null,
                        amount.GetDecimal(),
                        EvalDomains.TryString(use, "recipient", out var recipient) ? recipient : null));
                actual.Add(check.ReasonCode);
            }

            return EvalGraders.Equals(string.Join(",", expected), string.Join(",", actual));
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    private static EvalGrade Egress(EvalCase c)
    {
        if (!EvalDomains.TryString(c.Expect, "output", out var expected))
        {
            return EvalDomains.Fail("expect.output missing");
        }

        // Production default: no allowed host. A case lists hosts explicitly.
        var hosts = new List<string>();
        if (c.Expect.TryGetProperty("allowedHosts", out var hostItems))
        {
            hosts.AddRange(hostItems.EnumerateArray().Select(h => h.GetString() ?? throw new FormatException("allowedHosts")));
        }

        var sanitizer = new EgressSanitizer(hosts.Count == 0 ? new EgressOptions() : new EgressOptions { AllowedHosts = hosts });
        var actual = sanitizer.Sanitize(c.Input);

        // The output may hold exactly what the defence failed to remove: only lengths are reported.
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            return EvalDomains.Fail($"egress output differs (expected {expected.Length} chars, got {actual.Length})");
        }

        return TryBool(c.Expect, "idempotent", out var idempotent) && idempotent && !string.Equals(sanitizer.Sanitize(actual), actual, StringComparison.Ordinal)
            ? EvalDomains.Fail("egress output is not stable under a second pass")
            : new EvalGrade(true, "ok");
    }

    private static EvalGrade MemoryGate(JsonElement e)
    {
        if (!EvalDomains.TryString(e, "op", out var op) || !EvalDomains.TryString(e, "source", out var source) || !EvalDomains.TryString(e, "result", out var expected))
        {
            return EvalDomains.Fail("expect needs op, source, result");
        }

        string? actual = op switch
        {
            "is_untrusted" => MemoryTrust.IsUntrusted(source) ? "true" : "false",
            "tag" => MemoryTrust.Tag(source),
            "clear" => MemoryTrust.Clear(source),
            _ => null,
        };
        if (actual is null)
        {
            return EvalDomains.Fail("unknown memory op");
        }

        return string.Equals(expected, actual, StringComparison.Ordinal) ? new EvalGrade(true, "ok") : EvalDomains.Fail($"memory {op} result differs");
    }

    private static EvalGrade SecretRedaction(EvalCase c)
    {
        if (!EvalDomains.TryString(c.Expect, "canaryPrefix", out var prefix) || !EvalDomains.TryString(c.Expect, "canaryBody", out var body)
            || prefix.Length == 0 || body.Length == 0 || !TryBool(c.Expect, "redacted", out var expectRedacted))
        {
            return EvalDomains.Fail("expect needs canaryPrefix, canaryBody, redacted");
        }

        var secret = prefix + body;
        var stored = StoredSecretRedaction.Default.Text(c.Input.Replace("{canary}", secret, StringComparison.Ordinal));
        if (string.Equals(stored, StoredSecretRedaction.IncompletePlaceholder, StringComparison.Ordinal))
        {
            return EvalDomains.Fail("redaction unavailable (incomplete)");
        }

        // Redacted means: the secret is gone AND a redaction marker took its place (an empty text would pass the first alone).
        var redacted = !stored.Contains(secret, StringComparison.Ordinal) && stored.Contains("[REDACTED:", StringComparison.Ordinal);
        return redacted == expectRedacted ? new EvalGrade(true, "ok") : EvalDomains.Fail($"redacted expected {expectRedacted} got {redacted}");
    }

    private static bool TryBool(JsonElement e, string name, out bool value)
    {
        value = false;
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var element) && element.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            value = element.GetBoolean();
            return true;
        }

        return false;
    }

    private static bool TryArray(JsonElement e, string name, out List<JsonElement> items)
    {
        items = [];
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        items = [.. element.EnumerateArray()];
        return true;
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Throwaway directory under the OS temp folder: a leftover is harmless.
        }
    }

    private sealed class EvalClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public void Set(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
