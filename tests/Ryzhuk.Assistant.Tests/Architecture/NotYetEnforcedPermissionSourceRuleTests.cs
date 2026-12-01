using Ryzhuk.Assistant.Core.Policy;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Architecture;

/// <summary>
/// AUDITFIX1C (GAP-S2): every catalog permission either has an enforcement site (its name as a string literal in a src .cs file other
/// than the catalog and the Ryzhuk OS sync mapping) or is marked in <see cref="PermissionCatalog.NotYetEnforced"/> (denied by the
/// engine). A marked name that gained a site is a stale marker and fails too, so the marker cannot outlive the gap.
/// No permission is exempt by name: governor_manage (no gate caller today) is in the marker like the others (PERMREAL1A).
/// Like <see cref="ProcessStartSourceRuleTests"/> this is a text scan: a literal is evidence of a site, not proof the site is correct.
/// </summary>
public sealed class NotYetEnforcedPermissionSourceRuleTests
{
    private static readonly string[] Excluded =
    [
        "src/Ryzhuk.Assistant.Core/Policy/PermissionCatalog.cs",
        "src/Ryzhuk.Assistant.Core/RyzhukOs/PermissionSyncService.cs",
    ];

    private static string RepoRoot()
    {
        var root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        while (root is not null && !File.Exists(Path.Combine(root, "Ryzhuk.Assistant.sln")))
        {
            root = Path.GetDirectoryName(root);
        }

        return root ?? throw new InvalidOperationException("Ryzhuk.Assistant.sln not found above " + AppContext.BaseDirectory);
    }

    /// <summary>Problems found: a name with neither a site nor a marker, or a marked name that has a site.</summary>
    internal static string[] Problems(string root, IEnumerable<string> names, IReadOnlySet<string> marked)
    {
        var sources = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal) || Excluded.Contains(rel, StringComparer.Ordinal))
            {
                continue;
            }

            sources.Add(ProcessStartSourceRuleTests.StripComments(File.ReadAllText(file)));
        }

        var problems = new List<string>();
        foreach (var name in names.Order(StringComparer.Ordinal))
        {
            var literal = "\"" + name + "\"";
            var hasSite = sources.Any(s => s.Contains(literal, StringComparison.Ordinal));
            if (marked.Contains(name) && hasSite)
            {
                problems.Add("stale NotYetEnforced marker (the permission now has a site, remove it from the marker): " + name);
            }
            else if (!marked.Contains(name) && !hasSite)
            {
                problems.Add("permission without an enforcement site, add it to PermissionCatalog.NotYetEnforced: " + name);
            }
        }

        return [.. problems];
    }

    [Fact]
    public void Every_catalog_permission_has_a_site_or_is_marked_not_yet_enforced_and_no_marker_is_stale()
    {
        var problems = Problems(RepoRoot(), PermissionCatalog.Names, PermissionCatalog.NotYetEnforced);
        Assert.True(problems.Length == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Marker_holds_exactly_the_audited_labels_plus_governor_manage_and_only_catalog_names()
    {
        string[] audited = ["browser_control", "delete_files", "governor_manage", "self_improve_experimental"]; // PERMREAL1E2: memory_delete now has a site (MemoryDeleteGate); PERMREAL1F: git_commit has one (GitCommitGate)
        Assert.Equal(audited, PermissionCatalog.NotYetEnforced.Order(StringComparer.Ordinal).ToArray());
        Assert.All(PermissionCatalog.NotYetEnforced, n => Assert.Contains(n, PermissionCatalog.Names));
    }

    [Fact]
    public void Rule_reports_a_missing_marker_and_a_stale_marker_by_name()
    {
        var root = Path.Combine(Path.GetTempPath(), "ryzhuk-nye-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "src", "A"));
            File.WriteAllText(Path.Combine(root, "src", "A", "Site.cs"), "class S { string c = \"has_site\"; /* \"only_in_comment\" */ }");
            var none = new HashSet<string>(StringComparer.Ordinal);

            var missing = Problems(root, ["has_site", "only_in_comment"], none);
            Assert.Equal(["permission without an enforcement site, add it to PermissionCatalog.NotYetEnforced: only_in_comment"], missing);

            var stale = Problems(root, ["has_site"], new HashSet<string>(["has_site"], StringComparer.Ordinal));
            Assert.Equal(["stale NotYetEnforced marker (the permission now has a site, remove it from the marker): has_site"], stale);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
