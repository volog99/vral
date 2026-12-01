using System.Reflection;
using NetArchTest.Rules;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Architecture;

/// <summary>
/// OPS2c F1: dependency rules read off the code as it is (2026-10-16). They are a ratchet, not a design wish: a new
/// dependency that breaks a rule fails the build of the test project and has to be justified by editing the table below.
/// 1. Assembly layering: Contracts &lt;- Core &lt;- Api &lt;- Host/Tray (nothing points back up).
/// 2. Leaf modules of Core (security, policy, storage, audit, ...) depend only on the modules listed for them.
/// 3. Only the listed types of Core start OS processes (ProcessStartInfo): the rest goes through them.
/// </summary>
public sealed class ArchitectureTests
{
    private const string Root = "Ryzhuk.Assistant";
    private const string CoreNamespace = Root + ".Core";

    private static readonly Assembly Contracts = typeof(ContractVersion).Assembly;
    private static readonly Assembly Core = typeof(AssistantDataPaths).Assembly;
    private static readonly Assembly Api = typeof(AssistantApiHost).Assembly;

    private static void AssertNone(Assembly assembly, string? namespaceFilter, params string[] forbidden)
    {
        var offenders = new List<string>();
        foreach (var target in forbidden)
        {
            var types = Types.InAssembly(assembly);
            var selected = namespaceFilter is null ? types.That().ResideInNamespace(Root) : types.That().ResideInNamespace(namespaceFilter);
            var result = selected.ShouldNot().HaveDependencyOn(target).GetResult();
            if (!result.IsSuccessful)
            {
                offenders.Add($"{target} <- {string.Join(", ", result.FailingTypeNames ?? [])}");
            }
        }

        Assert.True(offenders.Count == 0, "Forbidden dependency: " + string.Join(" | ", offenders));
    }

    [Fact]
    public void Contracts_depends_on_no_other_project() =>
        AssertNone(Contracts, null, $"{Root}.Core", $"{Root}.Api", $"{Root}.Host", $"{Root}.Tray");

    [Fact]
    public void Core_does_not_depend_on_Api_Host_or_Tray() =>
        AssertNone(Core, null, $"{Root}.Api", $"{Root}.Host", $"{Root}.Tray");

    [Fact]
    public void Api_does_not_depend_on_Host_or_Tray() =>
        AssertNone(Api, null, $"{Root}.Host", $"{Root}.Tray");

    [Fact]
    public void Tray_Core_does_not_depend_on_Api_or_Host()
    {
        var trayCore = Assembly.Load($"{Root}.Tray.Core");
        AssertNone(trayCore, null, $"{Root}.Api", $"{Root}.Host");
    }

    /// <summary>Core module -> the other Core modules it may use (today's dependencies; modules not listed are not constrained).</summary>
    private static readonly Dictionary<string, string[]> AllowedCoreDependencies = new()
    {
        ["Security"] = ["Audit", "Chat", "Policy", "Profile", "Runtime", "Safety", "Storage"],   // Profile: DuressPhraseMatcher normalizes with the shared TextFolding (NFKC is a no-op under invariant globalization, TRUST7); Safety: PlannerLeakGuard compares in the spotlighted form of UntrustedText (SPOTLIGHT2); Audit: Grants.ActionGrantService audits every issue/use (SEC1-S3b); Policy: Quarantine.ToolArgumentResolver emits the S1 TrustLabel/LabeledArgument (SEC1-S2a); Chat: QuarantinedExtractor calls the one model door, ChatModelInvoker (SEC1-S2b); Runtime: Trust.EventBusTrustAlertSink publishes on AssistantEventBus and TrustEngine reuses StoredSecretRedaction (TRUST3)
        ["Backup"] = ["Storage"],
        ["Policy"] = ["Audit", "Snapshots"],   // Audit: PermissionCheck writes the permission.denied record of a site denial (PERMREAL1B)
        ["Capabilities"] = ["Audit", "Runtime", "Storage"],   // Runtime: process.start puts its process in a WindowsProcessJob (SECFIX1 slice 5)
        ["Goals"] = ["Audit", "Evals", "Storage"],   // Evals: CompletionVerifier (QA1c), a pure helper
        ["Recovery"] = ["Audit", "Storage"],
        ["Fabric"] = ["Audit", "Security", "Storage"],
        ["Storage"] = ["Broker", "Policy", "Safety", "Security"],   // Broker: AssistantDataPaths uses the path guard
        ["Audit"] = ["Diagnostics", "Runtime", "RyzhukOs", "Security", "Storage"],   // Diagnostics: BackgroundErrorCounter traces swallowed background errors (STAB6)
        ["Approvals"] = ["Audit", "Diagnostics", "Runtime", "Storage"],   // Diagnostics: BackgroundErrorCounter traces a failed best-effort audit write (STAB6)
        ["Broker"] = ["Audit", "Capabilities", "Runtime", "Storage"],   // Capabilities: CommandBroker links its processes to CapabilityEmergencyStop (SECFIX1)
    };

    public static TheoryData<string> ConstrainedModules() => [.. AllowedCoreDependencies.Keys];

    [Theory]
    [MemberData(nameof(ConstrainedModules))]
    public void Core_module_depends_only_on_its_listed_modules(string module)
    {
        var allModules = Core.GetTypes()
            .Select(static t => t.Namespace)
            .Where(static ns => ns is not null && ns.StartsWith(CoreNamespace + ".", StringComparison.Ordinal))
            .Select(static ns => ns!.Split('.')[3])
            .Distinct()
            .ToArray();
        Assert.Contains(module, allModules);   // a renamed module must not silently turn its rule into a no-op
        var forbidden = allModules
            .Where(m => m != module && !AllowedCoreDependencies[module].Contains(m))
            .Select(m => $"{CoreNamespace}.{m}")
            .ToArray();
        AssertNone(Core, $"{CoreNamespace}.{module}", forbidden);
    }

    /// <summary>Types of Core that may start a process directly. Everything else must go through SafeProcessRunner / the Broker.</summary>
    private static readonly string[] ProcessStarters =
    [
        "Ryzhuk.Assistant.Core.Broker.DockerAvailability",
        "Ryzhuk.Assistant.Core.Broker.RegularFileGuard",
        "Ryzhuk.Assistant.Core.Broker.SafeProcessRunner",
        "Ryzhuk.Assistant.Core.Capabilities.WindowsCapabilities",
        "Ryzhuk.Assistant.Core.Capabilities.WindowsGitCapability",
        "Ryzhuk.Assistant.Core.Capabilities.WindowsPowerShellCapability",
        "Ryzhuk.Assistant.Core.Capabilities.WindowsProcessStartCapability",
        "Ryzhuk.Assistant.Core.CodingAgents.CodingAgentLaunch",
        "Ryzhuk.Assistant.Core.Infrastructure.HetznerSshAdapter",
        "Ryzhuk.Assistant.Core.Mcp.McpGatewayClient",
        "Ryzhuk.Assistant.Core.Registries.LocalTools",
        "Ryzhuk.Assistant.Core.Runtime.ProcessEnvironmentAllowlist",
        "Ryzhuk.Assistant.Core.Runtime.WindowsJobLauncher",   // SECFIX-JOB1
    ];

    [Fact]
    public void Only_the_listed_Core_types_start_processes()
    {
        var offenders = Types.InAssembly(Core).ShouldNot().HaveDependencyOn("System.Diagnostics.ProcessStartInfo").GetResult().FailingTypeNames ?? [];
        var unexpected = offenders
            .Where(name => !ProcessStarters.Any(allowed => name == allowed || name.StartsWith(allowed + "+", StringComparison.Ordinal)))
            .ToArray();
        Assert.True(offenders.Count > 0, "The rule found no process starter at all: it is probably not looking at the right thing.");
        Assert.True(unexpected.Length == 0, "Process start outside the allowlist: " + string.Join(", ", unexpected));
    }

    [Fact]
    public void Api_never_starts_processes() =>
        AssertNone(Api, null, "System.Diagnostics.ProcessStartInfo");

    /// <summary>Positive control: Api really uses Core and Core really uses Contracts, so the rules above can fail (they are not vacuous).</summary>
    [Fact]
    public void The_rules_can_detect_a_dependency()
    {
        Assert.Throws<Xunit.Sdk.TrueException>(() => AssertNone(Api, null, $"{CoreNamespace}"));
        Assert.Throws<Xunit.Sdk.TrueException>(() => AssertNone(Core, null, $"{Root}.Contracts"));
    }

    /// <summary>
    /// IDENT1C (spec sec. 5.6, CaMeL): identity can make the assistant bolder in proposing, never in doing. Every namespace below exists today
    /// (checked in the test: a renamed one fails here instead of passing silently); none may be missing from the list or reference Identity.
    /// </summary>
    [Fact]
    public void PolicyApprovalsAutonomyBrokerOwnerRules_DoNotReferenceIdentity()
    {
        string[] guarded = ["Policy", "Autonomy", "Approvals", "Broker", "PrivilegedBroker", "OwnerRules"];
        foreach (var module in guarded)
        {
            var ns = $"{CoreNamespace}.{module}";
            Assert.True(Core.GetTypes().Any(t => t.Namespace == ns || (t.Namespace?.StartsWith(ns + ".", StringComparison.Ordinal) ?? false)), $"namespace {ns} selects no type");
            Assert.True(Types.InAssembly(Core).That().ResideInNamespace(ns).GetTypes().Any(), $"filter {ns} selects no type");
            AssertNone(Core, ns, $"{CoreNamespace}.Identity");
        }

        // The privileged broker is its own assembly (src/Ryzhuk.PrivilegedBroker): the Core namespace of that name is not the whole broker.
        var brokerAssembly = typeof(Ryzhuk.PrivilegedBroker.BrokerDispatcher).Assembly;
        Assert.True(Types.InAssembly(brokerAssembly).That().ResideInNamespace("Ryzhuk.PrivilegedBroker").GetTypes().Any(), "filter Ryzhuk.PrivilegedBroker selects no type");
        AssertNone(brokerAssembly, "Ryzhuk.PrivilegedBroker", $"{CoreNamespace}.Identity");

        // Positive controls: Identity does depend on Profile, and the broker assembly does depend on Core, so the same calls can fail.
        Assert.Throws<Xunit.Sdk.TrueException>(() => AssertNone(Core, $"{CoreNamespace}.Identity", $"{CoreNamespace}.Profile"));
        Assert.Throws<Xunit.Sdk.TrueException>(() => AssertNone(brokerAssembly, "Ryzhuk.PrivilegedBroker", $"{CoreNamespace}.PrivilegedBroker"));
    }
}
