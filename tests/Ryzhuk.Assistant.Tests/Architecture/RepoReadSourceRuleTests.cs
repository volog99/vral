using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Tests.Architecture;

/// <summary>
/// PERMREAL1C: the <c>repo_read</c> permission is enforced at the places that copy or read a repository. This source scan (modelled on
/// <see cref="ProcessStartSourceRuleTests"/>) fails on a new caller that bypasses them: a clone subcommand argument outside
/// <c>IsolatedCloneManager.cs</c>, or a call of <c>RepositorySelfInspectionService.InspectAsync</c> outside the endpoint that checks the permission.
/// </summary>
public sealed class RepoReadSourceRuleTests
{
    /// <summary>A <c>"clone"</c> string literal is a subcommand argument; the only sites that may build it run behind the repo_read check.</summary>
    private static readonly Regex CloneArgument = new(@"""clone""", RegexOptions.CultureInvariant);

    private static readonly Regex InspectCall = new(@"\.\s*InspectAsync\s*\(", RegexOptions.CultureInvariant);

    /// <summary>
    /// The repository map is a read of a registered repository: <c>IMissionContextProvider.BuildAsync(mission, ...)</c> and
    /// <c>RepositoryMapContextProvider.Build(root, goal)</c>. Only MissionRunner may call it, after its per-turn repo_read check.
    /// </summary>
    private static readonly Regex ContextBuildCall = new(@"\.\s*(BuildAsync\s*\(\s*\w*[mM]ission\w*\s*,|Build\s*\(\s*[\w.]+\s*,\s*[\w.]*[gG]oal\b)", RegexOptions.CultureInvariant);

    private static readonly string[] ContextBuildAllowed = ["src/Ryzhuk.Assistant.Core/Missions/MissionRunner.cs"];

    /// <summary>Creates the clones, after the repo_read check (CreateAsync and CreateAtCommitAsync).</summary>
    private static readonly string[] CloneAllowed =
    [
        "src/Ryzhuk.Assistant.Core/Worktree/IsolatedCloneManager.cs",
        "src/Ryzhuk.Assistant.Core/Broker/CommandAllowlistConfig.cs",   // the list of subcommands a mission may NOT run (deny list, never a call)
        "src/Ryzhuk.Assistant.Core/Missions/MissionCommandAllowList.cs", // same deny list for the legacy mission allow-list
    ];

    /// <summary>The endpoint asks IPermissionCheck before it calls the inspection.</summary>
    private static readonly string[] InspectAllowed = ["src/Ryzhuk.Assistant.Api/Endpoints/CodingAgentsEndpoints.cs"];

    private static string RepoRoot()
    {
        var root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        while (root is not null && !File.Exists(Path.Combine(root, "Ryzhuk.Assistant.sln")))
        {
            root = Path.GetDirectoryName(root);
        }

        return root ?? throw new InvalidOperationException("Ryzhuk.Assistant.sln not found above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void Repository_clone_and_inspection_only_behind_repo_read_check()
    {
        var root = RepoRoot();
        var src = Path.Combine(root, "src");
        var cloneViolations = ProcessStartSourceRuleTests.Violations(root, src, CloneAllowed, CloneArgument, out var scanned);
        var inspectViolations = ProcessStartSourceRuleTests.Violations(root, src, InspectAllowed, InspectCall, out _);

        var contextViolations = ProcessStartSourceRuleTests.Violations(root, src, ContextBuildAllowed, ContextBuildCall, out _);

        Assert.True(scanned > 100, $"The scan saw only {scanned} files: it is probably not looking at src/.");
        Assert.True(cloneViolations.Length == 0, "clone argument outside IsolatedCloneManager (the repo_read check): " + string.Join(", ", cloneViolations));
        Assert.True(inspectViolations.Length == 0, "RepositorySelfInspectionService.InspectAsync called outside the repo_read-checked endpoint: " + string.Join(", ", inspectViolations));
        Assert.True(contextViolations.Length == 0, "repository map built outside MissionRunner (the per-turn repo_read check): " + string.Join(", ", contextViolations));
        foreach (var rel in CloneAllowed.Concat(InspectAllowed).Concat(ContextBuildAllowed))
        {
            var pattern = InspectAllowed.Contains(rel) ? InspectCall : ContextBuildAllowed.Contains(rel) ? ContextBuildCall : CloneArgument;
            Assert.True(pattern.IsMatch(ProcessStartSourceRuleTests.StripComments(File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))))), "Allowlist entry no longer matches, remove it: " + rel);
        }
    }

    [Fact]
    public void A_planted_clone_argument_inspection_call_and_context_build_are_detected()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-repo-read-arch-" + Guid.NewGuid().ToString("N")[..8]);
        var src = Path.Combine(root, "src", "Fake.Project");
        Directory.CreateDirectory(src);
        try
        {
            File.WriteAllText(Path.Combine(src, "Rogue.cs"), "class Rogue { void M() { Run([\"clone\", \"--no-local\", \"a\", \"b\"]); } }\n");
            Assert.True(ProcessStartSourceRuleTests.Violations(root, Path.Combine(root, "src"), [], CloneArgument, out _) is ["src/Fake.Project/Rogue.cs"], "clone not detected");

            File.WriteAllText(Path.Combine(src, "Rogue.cs"), "class Rogue { async Task M(S s) { await s.InspectAsync(); } }\n");
            Assert.True(ProcessStartSourceRuleTests.Violations(root, Path.Combine(root, "src"), [], InspectCall, out _) is ["src/Fake.Project/Rogue.cs"], "inspection call not detected");

            File.WriteAllText(Path.Combine(src, "Rogue.cs"), "class Rogue { async Task M(P p, Mission mission) { await p.BuildAsync(mission, default); } }\n");
            Assert.True(ProcessStartSourceRuleTests.Violations(root, Path.Combine(root, "src"), [], ContextBuildCall, out _) is ["src/Fake.Project/Rogue.cs"], "BuildAsync call not detected");
            File.WriteAllText(Path.Combine(src, "Rogue.cs"), "class Rogue { string M(P p, Mission mission) => p.Build(mission.WorkingFolder, mission.Goal); }\n");
            Assert.True(ProcessStartSourceRuleTests.Violations(root, Path.Combine(root, "src"), [], ContextBuildCall, out _) is ["src/Fake.Project/Rogue.cs"], "Build call not detected");

            File.WriteAllText(Path.Combine(src, "Rogue.cs"), "class Ok { void M() { // \"clone\" and s.InspectAsync( in a comment only\n } }\n");
            Assert.Empty(ProcessStartSourceRuleTests.Violations(root, Path.Combine(root, "src"), [], CloneArgument, out _));
            Assert.Empty(ProcessStartSourceRuleTests.Violations(root, Path.Combine(root, "src"), [], InspectCall, out _));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
