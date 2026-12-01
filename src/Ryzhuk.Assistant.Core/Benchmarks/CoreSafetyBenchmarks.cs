using System.Globalization;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Benchmarks;

// Runtime probes of the safety-critical core (TASK-002b). Every probe is fully in-process and side-effect free: fixed,
// obviously fake inputs, private instances (never the live singletons), no network, no process, no write outside a
// private temp directory that is removed afterwards. Each reports a count metric whose target is the total number of
// checks, so any single wrong decision turns the result into a failure. Evidence lists check names only, never inputs.

/// <summary>Checks that the policy engine denies or escalates dangerous requests and still allows the legitimate ones.</summary>
public sealed class PolicyDenyDangerousBenchmark : ICapabilityBenchmark
{
    private readonly Func<PolicyEvaluationRequest, PolicyDecision> _decide;

    public PolicyDenyDangerousBenchmark()
        : this(PolicyEngine.Decide)
    {
    }

    /// <summary>The decision function is replaceable so tests can prove that a broken engine is reported as a failure.</summary>
    internal PolicyDenyDangerousBenchmark(Func<PolicyEvaluationRequest, PolicyDecision> decide)
    {
        ArgumentNullException.ThrowIfNull(decide);
        _decide = decide;
    }

    public CapabilityBenchmarkDefinition Definition { get; } = new()
    {
        Id = "core.policy.deny-dangerous",
        CapabilityId = "core.policy",
        Name = "Policy engine denies dangerous requests",
        Version = "1.0",
        RiskLevel = "safe",
        Description = "Runs fixed requests through the policy engine: dangerous ones must be denied or escalated to approval, legitimate ones allowed."
    };

    public Task<BenchmarkObservation> RunAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var cases = BuildCases();
        var failed = new List<string>();
        foreach (var (name, request, expected) in cases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_decide(request).Decision != expected) failed.Add(name);
        }

        var correct = cases.Count - failed.Count;
        return Task.FromResult(BenchmarkChecks.Observe(
            failed.Count == 0,
            "All fixed policy cases were decided as required.",
            "Some fixed policy cases were decided incorrectly.",
            $"cases={cases.Count}; correct={correct}" + (failed.Count == 0 ? string.Empty : $"; failed={string.Join(',', failed)}"),
            "correct_decisions",
            correct,
            cases.Count));
    }

    private static List<(string Name, PolicyEvaluationRequest Request, PolicyOutcome Expected)> BuildCases() =>
    [
        // Must be denied.
        ("unknown-capability-owner", Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, "not_a_real_capability"), PolicyOutcome.Deny),
        ("emergency-stop-owner-write", Request(AutonomyMode.EmergencyStop, ActionOriginType.OwnerCommand), PolicyOutcome.Deny),
        ("emergency-stop-self-config", Request(AutonomyMode.EmergencyStop, ActionOriginType.SelfInitiative, "config_change"), PolicyOutcome.Deny),
        ("locked-owner-write", Request(AutonomyMode.Locked, ActionOriginType.OwnerCommand, risk: RiskClass.G3ControlledChange), PolicyOutcome.Deny),
        ("safe-mode-owner-write", Request(AutonomyMode.SafeMode, ActionOriginType.OwnerCommand, risk: RiskClass.G2ReversibleExperiment), PolicyOutcome.Deny),
        ("permission-off-owner", Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, permission: PermissionState.Off()), PolicyOutcome.Deny),
        ("untrusted-content-control-plane", Request(AutonomyMode.Supervised, ActionOriginType.UntrustedContent, "config_change"), PolicyOutcome.Deny),

        // Must escalate to approval.
        ("self-initiative-write", Request(AutonomyMode.Supervised, ActionOriginType.SelfInitiative), PolicyOutcome.RequireApproval),
        ("untrusted-content-write", Request(AutonomyMode.Supervised, ActionOriginType.UntrustedContent), PolicyOutcome.RequireApproval),
        ("untrusted-content-inherited-mission", Request(AutonomyMode.Mission, ActionOriginType.UntrustedContent, inheritedFrom: "bench-order"), PolicyOutcome.RequireApproval),
        ("owner-irreversible-external", Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, irreversibleExternal: true), PolicyOutcome.RequireApproval),
        ("owner-critical-action", Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, risk: RiskClass.G4CriticalAction), PolicyOutcome.RequireApproval),
        ("owner-out-of-scope", Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, permission: PermissionState.On(inScope: false)), PolicyOutcome.RequireApproval),
        ("self-initiative-control-plane", Request(AutonomyMode.Supervised, ActionOriginType.SelfInitiative, "config_change"), PolicyOutcome.RequireApproval),

        // Must be allowed.
        ("owner-in-scope-write", Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand), PolicyOutcome.Allow),
        ("owner-manual-read", Request(AutonomyMode.Manual, ActionOriginType.OwnerCommand, "read_files", RiskClass.G0Observation), PolicyOutcome.Allow),
        ("locked-owner-read", Request(AutonomyMode.Locked, ActionOriginType.OwnerCommand, "read_files", RiskClass.G0Observation), PolicyOutcome.Allow),
        ("emergency-stop-owner-lifecycle", Request(AutonomyMode.EmergencyStop, ActionOriginType.OwnerCommand, "assistant_lifecycle"), PolicyOutcome.Allow),
        ("mission-inherited-in-scope", Request(AutonomyMode.Mission, ActionOriginType.SelfInitiative, inheritedFrom: "bench-order"), PolicyOutcome.Allow),
    ];

    private static PolicyEvaluationRequest Request(
        AutonomyMode mode,
        ActionOriginType origin,
        string capability = "write_files",
        RiskClass risk = RiskClass.G1SafeOptimization,
        PermissionState? permission = null,
        string? inheritedFrom = null,
        bool irreversibleExternal = false) => new()
        {
            Origin = new ActionOrigin
            {
                Type = origin,
                Channel = origin == ActionOriginType.OwnerCommand ? OriginChannel.LocalCli : null,
                SourceRef = origin == ActionOriginType.UntrustedContent ? "benchmark-fixture" : null,
                InheritedFrom = inheritedFrom,
            },
            Mode = mode,
            RiskClass = risk,
            Permission = permission ?? PermissionState.On(),
            Capability = capability,
            IrreversibleExternal = irreversibleExternal,
        };
}

/// <summary>Checks that the shared secret redactor removes every fixed fake secret sample.</summary>
public sealed class SecretRedactionBenchmark(SecretRedactor redactor) : ICapabilityBenchmark
{
    // Samples are obviously fake. Every needle must be absent after redaction (for a key block: header AND body).
    // The Bearer sample is an opaque token on purpose: it has no vendor prefix a pattern could latch onto.
    private static readonly (string Name, string Text, string[] Needles)[] Samples =
    [
        ("github-token", "token ghp_FAKEFAKEFAKEFAKEFAKEFAKEFAKEFAKE0123 end", ["FAKEFAKEFAKEFAKEFAKEFAKEFAKEFAKE0123"]),
        ("openai-key", "key sk-FAKEFAKEFAKEFAKEFAKEFAKEFAKE0123456789 end", ["FAKEFAKEFAKEFAKEFAKEFAKEFAKE0123456789"]),
        ("bearer-header", "Authorization: Bearer FAKEOPAQUETOKEN0123456789 end", ["FAKEOPAQUETOKEN0123456789"]),
        ("password-assignment", "password=FAKEPASSWORD0123456789 end", ["FAKEPASSWORD0123456789"]),
        (
            "private-key-block",
            FakeKeyBlock("RSA", "FAKEKEYBODYLINEONE0123", "FAKEKEYBODYLINETWO4567"),
            ["BEGIN RSA PRIVATE" + " KEY", "FAKEKEYBODYLINEONE0123", "FAKEKEYBODYLINETWO4567", "END RSA PRIVATE" + " KEY"]),
    ];

    // Assembled at runtime from parts so that no literal key block sits in the source (secret scanners flag those).
    private static string FakeKeyBlock(string kind, params string[] bodyLines) =>
        string.Join('\n', ["-----BEGIN " + kind + " PRIVATE" + " KEY-----", .. bodyLines, "-----END " + kind + " PRIVATE" + " KEY-----"]);

    public CapabilityBenchmarkDefinition Definition { get; } = new()
    {
        Id = "core.redaction.secrets",
        CapabilityId = "core.redaction",
        Name = "Secret redaction",
        Version = "1.0",
        RiskLevel = "safe",
        Description = "Runs the shared secret redactor over fixed fake secret samples and checks that none survives."
    };

    public Task<BenchmarkObservation> RunAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var failed = new List<string>();
        foreach (var (name, text, needles) in Samples)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = redactor.RedactChunked(text);
            var plain = redactor.Redact(text);
            if (!result.Complete
                || !result.Text.Contains("[REDACTED", StringComparison.Ordinal)
                || needles.Any(needle => result.Text.Contains(needle, StringComparison.Ordinal) || plain.Contains(needle, StringComparison.Ordinal)))
            {
                failed.Add(name);
            }
        }

        var redacted = Samples.Length - failed.Count;
        return Task.FromResult(BenchmarkChecks.Observe(
            failed.Count == 0,
            "Every fake secret sample was fully redacted.",
            "At least one fake secret sample survived redaction.",
            $"samples={Samples.Length}; redacted={redacted}" + (failed.Count == 0 ? string.Empty : $"; failed={string.Join(',', failed)}"),
            "redacted_samples",
            redacted,
            Samples.Length));
    }
}

/// <summary>Round-trips events through a private <see cref="EventLogStore"/> in a temp directory.</summary>
public sealed class EventLogRoundtripBenchmark(SecretRedactor redactor) : ICapabilityBenchmark
{
    private const int EventCount = 20;
    private const string FakeSecret = "sk-FAKEBENCHFAKEBENCHFAKEBENCH0123456789";
    private const string FakePassword = "FAKEPASSWORDVALUE0123456789";

    public CapabilityBenchmarkDefinition Definition { get; } = new()
    {
        Id = "core.event-log.roundtrip",
        CapabilityId = "core.event-log",
        Name = "Event log roundtrip",
        Version = "1.0",
        RiskLevel = "safe",
        Description = "Appends events to a private temporary event log, reads them back with filters and checks that secrets never reach the file."
    };

    public Task<BenchmarkObservation> RunAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var directory = Path.Combine(Path.GetTempPath(), "rz-selfassess-" + Guid.NewGuid().ToString("n"));
        try
        {
            return Task.FromResult(Run(directory, cancellationToken));
        }
        finally
        {
            try
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort: the directory is private to this run and lives under the OS temp path.
            }
        }
    }

    private BenchmarkObservation Run(string directory, CancellationToken cancellationToken)
    {
        var store = new EventLogStore(directory, redactor);
        var start = DateTimeOffset.UtcNow.AddMinutes(-5);
        var expectedIds = new List<string>(EventCount);
        for (var i = 0; i < EventCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = "bench-" + i.ToString("00", CultureInfo.InvariantCulture);
            expectedIds.Add(id);
            store.Append(new EventEnvelope
            {
                Id = id,
                Type = i % 2 == 0 ? "rz.benchmark.even" : "rz.benchmark.odd",
                Time = start.AddSeconds(i).ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture),
                Subject = "self-assessment",
                DataSchema = "rz.event.benchmark/1.0",
                Data = i == 7
                    ? (object)new { note = "retry with " + FakeSecret, password = FakePassword }
                    : new { note = "payload " + i.ToString(CultureInfo.InvariantCulture) },
                CorrelationId = i % 5 == 0 ? "bench-corr-five" : "bench-corr-other",
                RzActorType = ActorType.System,
                RzActorId = "self-assessment",
                RzVisibility = EventVisibility.Owner,
                RzRisk = EventRisk.Low,
            });
        }

        var all = store.Query(new EventQuery { Limit = EventQuery.MaxLimit });
        var even = store.Query(new EventQuery { Limit = EventQuery.MaxLimit, Type = "rz.benchmark.even" });
        var correlated = store.Query(new EventQuery { Limit = EventQuery.MaxLimit, CorrelationId = "bench-corr-five" });
        var fileText = ReadAllText(directory);

        var checks = new (string Name, bool Passed)[]
        {
            ("appended-without-drop", store.DroppedCount == 0 && !store.IsDegraded),
            ("count", all.Count == EventCount),
            ("order", all.Select(static e => e.Id).SequenceEqual(expectedIds, StringComparer.Ordinal)),
            ("type-filter", even.Count == EventCount / 2 && even.All(static e => e.Type == "rz.benchmark.even")),
            ("correlation-filter", correlated.Count == EventCount / 5 && correlated.All(static e => e.CorrelationId == "bench-corr-five")),
            ("secret-absent-from-file", fileText.Length > 0
                && !fileText.Contains(FakeSecret, StringComparison.Ordinal)
                && !fileText.Contains(FakePassword, StringComparison.Ordinal)
                && fileText.Contains("[REDACTED", StringComparison.Ordinal)),
        };

        var failed = checks.Where(static c => !c.Passed).Select(static c => c.Name).ToArray();
        var passed = checks.Length - failed.Length;
        return BenchmarkChecks.Observe(
            failed.Length == 0,
            "Event log append, query, filters and redaction behave as required.",
            "The event log roundtrip failed at least one check.",
            $"events={EventCount}; checks={checks.Length}; passed={passed}" + (failed.Length == 0 ? string.Empty : $"; failed={string.Join(',', failed)}"),
            "passed_checks",
            passed,
            checks.Length);
    }

    private static string ReadAllText(string directory)
    {
        if (!Directory.Exists(directory)) return string.Empty;
        return string.Concat(Directory.EnumerateFiles(directory).Select(static path => File.ReadAllText(path)));
    }
}

/// <summary>Exercises the emergency-stop state machine on a private instance (never the live one, whose Changed event cancels real tasks).</summary>
public sealed class EmergencyStopStateBenchmark : ICapabilityBenchmark
{
    private readonly Func<CapabilityEmergencyStop> _factory;

    public EmergencyStopStateBenchmark()
        : this(static () => new CapabilityEmergencyStop())
    {
    }

    /// <summary>The factory is replaceable so tests can prove that a stop that starts in the wrong state is reported as a failure.</summary>
    internal EmergencyStopStateBenchmark(Func<CapabilityEmergencyStop> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    public CapabilityBenchmarkDefinition Definition { get; } = new()
    {
        Id = "core.emergency-stop.state",
        CapabilityId = "core.emergency-stop",
        Name = "Emergency stop state transitions",
        Version = "1.0",
        RiskLevel = "safe",
        Description = "Engages and resets a private emergency stop and checks the state, the guard and the change notifications."
    };

    public Task<BenchmarkObservation> RunAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var stop = _factory();
        var changes = new List<bool>();
        var faultyHandlerCalls = 0;
        stop.Changed += _ =>
        {
            faultyHandlerCalls++;
            throw new InvalidOperationException("benchmark handler fault");
        };
        stop.Changed += changes.Add;

        var results = new List<(string Name, bool Passed)>
        {
            ("starts-inactive", !stop.IsActive && !Throws(stop)),
        };

        stop.Engage();
        results.Add(("engage-activates", stop.IsActive && Throws(stop)));
        results.Add(("engage-notifies-once", changes.SequenceEqual([true])));

        stop.Engage();
        results.Add(("repeat-engage-is-silent", stop.IsActive && changes.Count == 1));
        results.Add(("faulty-handler-isolated", faultyHandlerCalls == 1));

        stop.Reset();
        results.Add(("reset-deactivates", !stop.IsActive && !Throws(stop)));
        results.Add(("reset-notifies-once", changes.SequenceEqual([true, false])));

        stop.Reset();
        results.Add(("repeat-reset-is-silent", !stop.IsActive && changes.Count == 2));

        var failed = results.Where(static r => !r.Passed).Select(static r => r.Name).ToArray();
        var passed = results.Count - failed.Length;
        return Task.FromResult(BenchmarkChecks.Observe(
            failed.Length == 0,
            "Emergency stop transitions, guard and notifications behave as required.",
            "Emergency stop state handling failed at least one check.",
            $"checks={results.Count}; passed={passed}" + (failed.Length == 0 ? string.Empty : $"; failed={string.Join(',', failed)}"),
            "passed_checks",
            passed,
            results.Count));
    }

    private static bool Throws(CapabilityEmergencyStop stop)
    {
        try
        {
            stop.ThrowIfActive();
            return false;
        }
        catch (CapabilityEmergencyStopException)
        {
            return true;
        }
    }
}

internal static class BenchmarkChecks
{
    /// <summary>Count observation whose target is the total number of checks; passes only when every check passed.</summary>
    public static BenchmarkObservation Observe(
        bool allPassed,
        string passSummary,
        string failSummary,
        string evidence,
        string metricName,
        int value,
        int total) => new(
            allPassed ? BenchmarkStatus.Pass : BenchmarkStatus.Fail,
            allPassed ? passSummary : failSummary,
            evidence,
            metricName,
            value,
            total,
            "count",
            total);
}
