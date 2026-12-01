using System.Reflection;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.SelfImprovement;
using static Ryzhuk.Assistant.Tests.Architecture.MemoryStoreIlRuleTests;

namespace Ryzhuk.Assistant.Tests.Architecture;

/// <summary>
/// PERMREAL1F: the methods that move a branch ref (the approved patch commit, <c>CodingTaskBranchCommitter.CommitAsync</c>, and the forward merge,
/// <c>CodingTaskBranchMerger.CompleteAsync</c>) are called only from the sites that ask <c>git_commit</c> (<see cref="GitCommitGate"/>). Same IL reading as
/// <see cref="MemoryStoreIlRuleTests"/> (call, callvirt, newobj, ldftn, ldvirtftn; lambdas and state machines belong to the outer type). The rollback
/// (<c>CompleteRevertAsync</c>) is NOT in the list on purpose (D5: an approved undo never waits for the permission; the emergency stop still gates it).
/// </summary>
public sealed class GitCommitIlRuleTests
{
    private const string PlantedNamespace = "Ryzhuk.Assistant.Tests.Architecture.PlantedGit";

    private static readonly (Type Type, string Method)[] RefMovers = [(typeof(CodingTaskBranchCommitter), "CommitAsync"), (typeof(CodingTaskBranchMerger), "CompleteAsync")];

    /// <summary>
    /// Closed list: which METHOD (not type) may call a ref mover. The logical method is the one the author wrote: lambdas, local functions and the async
    /// state machine are folded into it (see <see cref="LogicalName"/>). Each listed method must also reach <see cref="GitCommitGate"/> (checked below).
    /// </summary>
    private static readonly Dictionary<TypeKey, string[]> Allowed = new()
    {
        [TypeKey.Of(typeof(CodingTaskService))] = ["PromoteApprovedAsync", "MergeApprovedAsync"],
        [TypeKey.Of(typeof(ExperimentService))] = ["PromoteApprovedAsync"],
    };

    /// <summary>One call/newobj/ldftn edge: the logical method <c>Method</c> of <c>Owner</c> references <c>TargetMethod</c> of <c>TargetOwner</c>.</summary>
    private readonly record struct Edge(TypeKey Owner, string Method, TypeKey TargetOwner, string TargetMethod, bool IsMover, bool IsGate)
    {
        public string Caller => $"{Owner.FullName[(Owner.FullName.LastIndexOf('.') + 1)..]}.{Method}";
    }

    /// <summary>
    /// The method the author wrote: <c>&lt;Name&gt;b__0_1</c> (lambda), <c>&lt;Name&gt;g__Local|0_0</c> (local function) and any member of the state machine
    /// <c>&lt;Name&gt;d__3</c> (MoveNext) map to <c>Name</c>; every other member keeps its name.
    /// </summary>
    private static string LogicalName(MethodBase member)
    {
        foreach (var name in new[] { member.Name, member.DeclaringType?.Name ?? "" })
        {
            if (name.StartsWith('<') && name.IndexOf('>') is > 1 and var end)
            {
                return name[1..end];
            }
        }

        return member.Name;
    }

    private static List<Edge> References(IEnumerable<Assembly> assemblies, Func<Type, bool> include)
    {
        var found = new List<Edge>();
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in assemblies.SelectMany(TypesOf).Where(include))
        {
            foreach (var member in type.GetMethods(All).Cast<MethodBase>().Concat(type.GetConstructors(All)))
            {
                if (member.GetMethodBody()?.GetILAsByteArray() is not { } il)
                {
                    continue;
                }

                foreach (var token in MethodTokens(il))
                {
                    var target = member.Module.ResolveMethod(token, type.IsGenericType ? type.GetGenericArguments() : null, member.IsGenericMethod ? member.GetGenericArguments() : null)
                        ?? throw new InvalidOperationException($"{type.FullName}.{member.Name}: token {token:x8} did not resolve");
                    var isMover = RefMovers.Any(m => target.DeclaringType == m.Type && target.Name == m.Method);
                    var isGate = target.DeclaringType == typeof(GitCommitGate);
                    var targetOwner = TypeKey.Of(Owner(target.DeclaringType!));
                    var owner = TypeKey.Of(Owner(type));
                    // Same-owner edges are kept too: they let a caller reach the gate through a helper of its own type (MergeClosedReason).
                    if (isMover || isGate || targetOwner == owner)
                    {
                        found.Add(new Edge(owner, LogicalName(member), targetOwner, isMover || isGate ? target.Name : LogicalName(target), isMover, isGate));
                    }
                }
            }
        }

        return found;
    }

    private static bool IsMoverType(TypeKey owner) => owner.FullName == typeof(CodingTaskBranchCommitter).FullName || owner.FullName == typeof(CodingTaskBranchMerger).FullName;

    private static string[] Violations(IEnumerable<Edge> references, IReadOnlyDictionary<TypeKey, string[]> allowed) =>
        [.. references
            .Where(r => r.IsMover && !IsMoverType(r.Owner) && !(allowed.TryGetValue(r.Owner, out var ok) && ok.Contains(r.Method, StringComparer.Ordinal)))
            .Select(r => $"{r.Caller} → {r.TargetMethod}").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>Logical methods of <paramref name="owner"/> that reference the gate, directly or through a method of the same type they call (to a fixed point).</summary>
    private static HashSet<string> MethodsReachingGate(IReadOnlyCollection<Edge> references, TypeKey owner)
    {
        var own = references.Where(r => r.Owner == owner).ToList();
        var reaching = own.Where(r => r.IsGate).Select(r => r.Method).ToHashSet(StringComparer.Ordinal);
        while (own.Where(r => r.TargetOwner == owner && !r.IsMover && !r.IsGate && reaching.Contains(r.TargetMethod)).Select(r => r.Method).Any(reaching.Add))
        {
        }

        return reaching;
    }

    [Fact]
    public void Ref_moving_methods_only_from_checked_sites()
    {
        var references = References(ProductionAssemblies(), _ => true);

        var violations = Violations(references, Allowed);
        Assert.True(violations.Length == 0, "A ref-moving method is called from a site outside the checked list: " + string.Join("; ", violations));
        foreach (var (owner, methods) in Allowed)
        {
            var stale = methods.Where(m => !references.Any(r => r.Owner == owner && r.IsMover && r.Method == m)).ToList();
            Assert.True(stale.Count == 0, $"Allow-list entry no longer calls a ref mover in {string.Join(", ", stale)} of {owner}, remove it.");

            // Per METHOD, not per type: a call site that stops composing the git_commit check must fail here even if the type asks it elsewhere.
            var reaching = MethodsReachingGate(references, owner);
            var unchecked_ = methods.Where(m => !reaching.Contains(m)).ToList();
            Assert.True(unchecked_.Count == 0, $"{owner}: {string.Join(", ", unchecked_)} moves a ref but neither references GitCommitGate nor calls a helper of its type that does: the check is missing.");
        }
    }

    [Fact]
    public void A_planted_ref_mover_is_detected()
    {
        var references = References([typeof(GitCommitIlRuleTests).Assembly], t => t.Namespace == PlantedNamespace || t.DeclaringType?.Namespace == PlantedNamespace);

        var violations = Violations(references, new Dictionary<TypeKey, string[]>());

        Assert.Contains("PlantedCommitCaller.Run → CommitAsync", violations);
        Assert.Contains("PlantedMergeCaller.Run → CompleteAsync", violations); // state machine folded into the async method
        Assert.Contains("PlantedLambdaCaller.Make → CommitAsync", violations); // lambda folded into its method
    }

    [Fact]
    public void A_method_that_reaches_the_gate_only_through_a_same_type_helper_is_recognised_and_one_that_does_not_is_not()
    {
        var references = References([typeof(GitCommitIlRuleTests).Assembly], t => t.Namespace == PlantedNamespace || t.DeclaringType?.Namespace == PlantedNamespace);

        var checkedOwner = TypeKey.Of(typeof(PlantedGit.PlantedCheckedMerge));
        var reaching = MethodsReachingGate(references, checkedOwner);
        Assert.Contains("Run", reaching); // Run -> ClosedReason (lambda) -> GitCommitGate
        Assert.DoesNotContain("Skips", reaching); // Skips -> PlainReason, no gate anywhere on its path
        Assert.DoesNotContain(
            "Run",
            MethodsReachingGate(references, TypeKey.Of(typeof(PlantedGit.PlantedCommitCaller)))); // a type that never references the gate
    }
}
