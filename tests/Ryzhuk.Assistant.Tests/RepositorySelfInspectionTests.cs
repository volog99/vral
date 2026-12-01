using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-003b: deterministic, read-only repository self-inspection. Every test builds its own
/// fixture repository in a temp directory; nothing touches the real source tree or environment.
/// </summary>
[Trait("Category", "Slow")]
public sealed class RepositorySelfInspectionTests : IDisposable
{
    private const string MainSha = "0123456789abcdef0123456789abcdef01234567";
    private const string FeatureSha = "fedcba9876543210fedcba9876543210fedcba98";
    private const string PackedSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private static readonly SecretRedactor Redactor =
        SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));

    private readonly string _base = Path.Combine(Path.GetTempPath(), "rz-selfinspect-" + Guid.NewGuid().ToString("n"));

    public RepositorySelfInspectionTests() => Directory.CreateDirectory(_base);

    public void Dispose()
    {
        try { Directory.Delete(_base, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- fixture helpers ----------------------------------------------------------------

    private string Repo => Path.Combine(_base, "repo");

    private string Write(string relativePath, string content, string? root = null)
    {
        var full = Path.Combine(root ?? Repo, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content, new UTF8Encoding(false));
        return full;
    }

    private const string NextMd = "Preamble\n# Next task — TASK-999: demo\n\nbody\n";

    private static string Csproj(string tfm) =>
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>" + tfm + "</TargetFramework>\n  </PropertyGroup>\n</Project>\n";

    /// <summary>Repository with AGENTS.md, X.sln, src/A, tests/A.Tests, NEXT.md and a plain .git directory on main.</summary>
    private void CreateFixtureRepo()
    {
        Write("AGENTS.md", "# Agents\nrules\n");
        Write("X.sln", "Microsoft Visual Studio Solution File\n");
        Write("NEXT.md", NextMd);
        Write("src/A/A.csproj", Csproj("net10.0"));
        Write("src/A/One.cs", "class One {}\n");
        Write("src/A/Sub/Two.cs", "class Two {}\n");
        Write("tests/A.Tests/A.Tests.csproj", Csproj("net10.0"));
        Write("tests/A.Tests/T.cs", "class T {}\n");
        Write(".git/HEAD", "ref: refs/heads/main\n");
        Write(".git/refs/heads/main", MainSha + "\n");
    }

    private RepositorySelfInspectionService Service() =>
        new(Redactor, new RepositorySelfInspectionOptions { ConfiguredSourceRoot = Repo, StartDirectory = _base }, FixedTime());

    private static RepositorySelfInspectionOptions Options(string? configured, string start, Func<RepositorySelfInspectionOptions, RepositorySelfInspectionOptions>? tweak = null)
    {
        var options = new RepositorySelfInspectionOptions { ConfiguredSourceRoot = configured, StartDirectory = start };
        return tweak is null ? options : tweak(options);
    }

    // FLAKE-LOAD: fixed wall clock, and the 10 s inspection budget fires only on cue: a loaded machine (the inspection queued on a
    // starved thread pool) can no longer turn a fixture run into a timeout. The budget itself is driven by the timeout tests.
    private static ManualBudgetTimers FixedTime() => new(new DateTimeOffset(2026, 10, 13, 12, 0, 0, TimeSpan.Zero));

    private static string Json(RepositorySelfInspectionReport report) => JsonSerializer.Serialize(report, RyzhukJson.Options);

    private void AssertNoAbsolutePathLeak(RepositorySelfInspectionReport report)
    {
        var json = Json(report);
        var guid = Path.GetFileName(_base);
        Assert.DoesNotContain(guid, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(_base, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(_base.Replace("\\", "\\\\"), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), json, StringComparison.OrdinalIgnoreCase);
    }


    // ---- 1. fixture repository ----------------------------------------------------------

    [Fact]
    public async Task Fixture_repository_reports_git_projects_instruction_files_task_and_evidence()
    {
        CreateFixtureRepo();

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.Ok, report.Status);
        Assert.Equal(new DateTimeOffset(2026, 10, 13, 12, 0, 0, TimeSpan.Zero), report.InspectedAtUtc);
        Assert.Equal(".", report.RootPath);
        Assert.Equal("repo", report.RootName);
        Assert.Equal(new SelfInspectionGit("ok", "main", MainSha, false), report.Git);
        Assert.Equal(new[] { "X.sln" }, report.Solutions);
        Assert.False(report.HasAndroid);

        Assert.Equal(
            new[]
            {
                new SelfInspectionProject("src/A/A.csproj", "src", "net10.0", 2),
                new SelfInspectionProject("tests/A.Tests/A.Tests.csproj", "tests", "net10.0", 1),
            },
            report.Projects);

        var next = Assert.Single(report.InstructionFiles!, f => f.Path == "NEXT.md");
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Repo, "NEXT.md")))).ToLowerInvariant(), next.Sha256);
        Assert.Equal(4, next.LineCount);
        Assert.Null(next.Note);
        var agents = Assert.Single(report.InstructionFiles!, f => f.Path == "AGENTS.md");
        Assert.Equal(2, agents.LineCount);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Repo, "AGENTS.md")))).ToLowerInvariant(), agents.Sha256);
        Assert.DoesNotContain(report.InstructionFiles!, f => f.Path == "README.md");

        Assert.Equal("# Next task — TASK-999: demo", report.ActiveTask);
        Assert.Contains(new SelfInspectionEvidence("NEXT.md", 2, 2, "active task heading (first level-1 heading)"), report.Evidence!);
        Assert.Contains(report.Evidence!, e => e.Path == "src/A/A.csproj" && e.LineStart == 3 && e.LineEnd == 3);
        Assert.Contains(report.Evidence!, e => e.Path == "tests/A.Tests/A.Tests.csproj" && e.LineStart == 3);

        AssertNoAbsolutePathLeak(report);
    }

    [Fact]
    public async Task Report_is_deterministic_for_the_same_tree()
    {
        CreateFixtureRepo();

        var first = Json(await Service().InspectAsync(CancellationToken.None));
        var second = Json(await Service().InspectAsync(CancellationToken.None));

        Assert.Equal(first, second);
    }

    [Fact]
    public void Status_serializes_as_snake_case_string_not_a_number()
    {
        var json = Json(RepositorySelfInspectionReport.Unavailable(SelfInspectionStatus.SourceRootNotFound, FixedTime().GetUtcNow()));

        Assert.Contains("\"status\":\"source_root_not_found\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("root_name", json, StringComparison.Ordinal); // no other data for a non-ok status
    }

    [Fact]
    public async Task Target_framework_falls_back_to_directory_build_props_with_its_own_evidence_line()
    {
        Write("AGENTS.md", "x\n");
        Write("X.sln", "x\n");
        Write("Directory.Build.props", "<Project>\n  <PropertyGroup>\n\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n");
        Write("src/A/A.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal("net10.0", Assert.Single(report.Projects!).TargetFramework);
        Assert.Contains(report.Evidence!, e => e.Path == "Directory.Build.props" && e.LineStart == 4 && e.LineEnd == 4);
    }

    // ---- 2. git variants ----------------------------------------------------------------

    [Fact]
    public async Task Worktree_git_file_with_absolute_gitdir_resolves_branch_and_commit_through_commondir()
    {
        CreateFixtureRepo();
        Directory.Delete(Path.Combine(Repo, ".git"), recursive: true);
        var main = Path.Combine(_base, "main", ".git");
        Write("refs/heads/feature/x", FeatureSha + "\n", main);
        var worktreeGit = Path.Combine(main, "worktrees", "wt");
        Write("HEAD", "ref: refs/heads/feature/x\n", worktreeGit);
        Write("commondir", "../..\n", worktreeGit);
        Write(".git", "gitdir: " + worktreeGit + "\n");

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(new SelfInspectionGit("ok", "feature/x", FeatureSha, false), report.Git);
        AssertNoAbsolutePathLeak(report);
    }

    [Fact]
    public async Task Worktree_git_file_with_relative_gitdir_resolves()
    {
        CreateFixtureRepo();
        Directory.Delete(Path.Combine(Repo, ".git"), recursive: true);
        var worktreeGit = Path.Combine(_base, "main", ".git", "worktrees", "wt");
        Write("HEAD", "ref: refs/heads/main\n", worktreeGit);
        Write("refs/heads/main", MainSha + "\n", worktreeGit);
        Write(".git", "gitdir: ../main/.git/worktrees/wt\n");

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(new SelfInspectionGit("ok", "main", MainSha, false), report.Git);
    }

    [Fact]
    public async Task Packed_refs_are_used_when_the_loose_ref_is_missing()
    {
        CreateFixtureRepo();
        File.Delete(Path.Combine(Repo, ".git", "refs", "heads", "main"));
        Write(".git/packed-refs", "# pack-refs with: peeled fully-peeled sorted\n" + FeatureSha + " refs/heads/other\n" + PackedSha + " refs/heads/main\n^" + FeatureSha + "\n");

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(new SelfInspectionGit("ok", "main", PackedSha, false), report.Git);
    }

    [Fact]
    public async Task Detached_head_reports_commit_without_branch()
    {
        CreateFixtureRepo();
        Write(".git/HEAD", FeatureSha + "\n");

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(new SelfInspectionGit("ok", null, FeatureSha, true), report.Git);
    }

    [Fact]
    public async Task Unborn_branch_is_partial()
    {
        CreateFixtureRepo();
        File.Delete(Path.Combine(Repo, ".git", "refs", "heads", "main"));

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(new SelfInspectionGit("partial", "main", null, false), report.Git);
    }

    [Theory]
    [InlineData("ref: refs/heads/../../../etc/passwd")]
    [InlineData("ref: /etc/passwd")]
    [InlineData("ref: refs/heads/a b")]
    [InlineData("garbage")]
    [InlineData("")]
    public async Task Malformed_or_traversing_head_is_unknown(string head)
    {
        CreateFixtureRepo();
        Write(".git/HEAD", head);

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.Ok, report.Status);
        Assert.Equal(new SelfInspectionGit("unknown", null, null, false), report.Git);
    }

    [Fact]
    public async Task Missing_git_metadata_is_unknown_not_an_error()
    {
        CreateFixtureRepo();
        Directory.Delete(Path.Combine(Repo, ".git"), recursive: true);

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.Ok, report.Status);
        Assert.Equal("unknown", report.Git!.State);
    }

    // ---- 3. source root resolution ------------------------------------------------------

    [Fact]
    public async Task No_source_root_reports_source_root_not_found_without_other_data()
    {
        var start = Path.Combine(_base, "empty", "deeper");
        Directory.CreateDirectory(start);

        var report = await new RepositorySelfInspectionService(Redactor, Options(null, start, o => o with { MaxDiscoveryLevels = 2 }), FixedTime())
            .InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.SourceRootNotFound, report.Status);
        Assert.Null(report.RootName);
        Assert.Null(report.Git);
        Assert.Null(report.Projects);
        Assert.Null(report.InstructionFiles);
    }

    [Fact]
    public async Task Discovery_walks_up_from_the_start_directory_to_agents_md_and_a_solution()
    {
        CreateFixtureRepo();
        var start = Path.Combine(Repo, "tests", "A.Tests", "bin", "Release", "net10.0");
        Directory.CreateDirectory(start);

        var report = await new RepositorySelfInspectionService(Redactor, Options(null, start), FixedTime()).InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.Ok, report.Status);
        Assert.Equal("repo", report.RootName);
    }

    [Fact]
    public async Task Discovery_does_not_climb_past_the_level_limit()
    {
        CreateFixtureRepo();
        var start = Path.Combine(Repo, "a", "b", "c", "d");
        Directory.CreateDirectory(start);

        var report = await new RepositorySelfInspectionService(Redactor, Options(null, start, o => o with { MaxDiscoveryLevels = 2 }), FixedTime())
            .InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.SourceRootNotFound, report.Status);
    }

    [Fact]
    public async Task Walk_up_requires_both_agents_md_and_a_solution_file()
    {
        Write("AGENTS.md", "x\n"); // no .sln
        var start = Path.Combine(Repo, "src");
        Directory.CreateDirectory(start);

        var report = await new RepositorySelfInspectionService(Redactor, Options(null, start, o => o with { MaxDiscoveryLevels = 2 }), FixedTime())
            .InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.SourceRootNotFound, report.Status);
    }

    [Fact]
    public async Task Configured_source_root_takes_precedence_over_discovery()
    {
        CreateFixtureRepo();
        var other = Path.Combine(_base, "other");
        Write("AGENTS.md", "x\n", other);
        Write("Other.sln", "x\n", other);

        var report = await new RepositorySelfInspectionService(Redactor, Options(Repo, other), FixedTime()).InspectAsync(CancellationToken.None);

        Assert.Equal("repo", report.RootName);
    }

    [Theory]
    [InlineData("relative/path")]
    [InlineData("..")]
    [InlineData(@"\\server\share\repo")]
    [InlineData("//server/share/repo")]
    [InlineData(@"\\?\C:\repo")]
    [InlineData(@"\\.\C:\repo")]
    [InlineData("MISSING")]
    [InlineData("FILE")]
    [InlineData("DOTDOT")]
    public async Task Invalid_configured_source_root_is_rejected_and_never_falls_back_to_discovery(string configured)
    {
        CreateFixtureRepo(); // discovery from _base\repo would succeed: it must NOT be used
        if (configured == "MISSING")
        {
            configured = Path.Combine(_base, "does-not-exist");
        }
        else if (configured == "FILE")
        {
            configured = Write("not-a-dir.txt", "x", _base);
        }
        else if (configured == "DOTDOT")
        {
            configured = Path.Combine(Repo, "src", "..", "src");
        }

        var report = await new RepositorySelfInspectionService(Redactor, Options(configured, Repo), FixedTime()).InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.SourceRootInvalid, report.Status);
        Assert.Null(report.RootName);
        Assert.DoesNotContain(configured, Json(report), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Blank_configured_source_root_is_treated_as_unset()
    {
        CreateFixtureRepo();

        var report = await new RepositorySelfInspectionService(Redactor, Options("   ", Repo), FixedTime()).InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.Ok, report.Status);
    }

    // ---- 4. secrets and noise -----------------------------------------------------------

    [Fact]
    public async Task Secret_named_files_and_noise_directories_never_appear_or_count()
    {
        CreateFixtureRepo();
        Write(".env", "API_KEY=never-read\n");
        Write("secret.key", "k");
        Write("owner.token", "t");
        Write("cert.pem", "c");
        Write("src/A/bin/Debug/Fake.csproj", Csproj("net9.0"));
        Write("src/A/bin/Generated.cs", "class G {}\n");
        Write("src/A/obj/Generated2.cs", "class G2 {}\n");
        Write("node_modules/pkg/Pkg.csproj", Csproj("net8.0"));
        Write("obj/Root.csproj", Csproj("net8.0"));
        Write(".git/Hidden.csproj", Csproj("net8.0"));

        var report = await Service().InspectAsync(CancellationToken.None);

        var json = Json(report);
        Assert.Equal(2, report.Projects!.Count);
        Assert.Equal(2, report.Projects[0].CsFileCount); // bin/obj .cs files are not counted
        foreach (var forbidden in new[] { ".env", "secret.key", "owner.token", "cert.pem", "Fake.csproj", "Pkg.csproj", "Root.csproj", "Hidden.csproj", "never-read" })
        {
            Assert.DoesNotContain(forbidden, json, StringComparison.Ordinal);
        }

        AssertNoAbsolutePathLeak(report);
    }

    [Fact]
    public async Task Instruction_file_matching_a_secret_pattern_is_listed_but_never_hashed_or_read()
    {
        CreateFixtureRepo();
        var secret = "AKIA" + "ABCDEFGHIJKLMNOP"; // assembled at runtime; matches the aws-access-key-id pattern
        Write("README.md", "# Readme\nkey " + secret + "\n");
        Write("NEXT.md", "# Next task — " + secret + "\n");

        var report = await Service().InspectAsync(CancellationToken.None);

        var readme = Assert.Single(report.InstructionFiles!, f => f.Path == "README.md");
        Assert.Null(readme.Sha256);
        Assert.Null(readme.LineCount);
        Assert.Equal("secret_pattern", readme.Note);
        Assert.Null(report.ActiveTask); // NEXT.md withheld as a whole, heading included
        Assert.DoesNotContain(report.Evidence!, e => e.Path == "NEXT.md");
        Assert.DoesNotContain(secret, Json(report), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Project_file_matching_a_secret_pattern_is_not_parsed()
    {
        CreateFixtureRepo();
        Write("src/A/A.csproj", Csproj("net9.0") + "<!-- ghp_" + new string('a', 36) + " -->\n");

        var report = await Service().InspectAsync(CancellationToken.None);

        var project = Assert.Single(report.Projects!, p => p.Path == "src/A/A.csproj");
        Assert.Null(project.TargetFramework);
        Assert.DoesNotContain("net9.0", Json(report), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Active_task_is_trimmed_stripped_of_control_characters_and_bounded()
    {
        CreateFixtureRepo();
        Write("NEXT.md", "# " + new string('x', 500) + "\u0007\n");

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(200, report.ActiveTask!.Length);
        Assert.DoesNotContain('\u0007', report.ActiveTask);
    }

    [Fact]
    public async Task Active_task_drops_bidi_override_zero_width_and_private_use_characters()
    {
        CreateFixtureRepo();
        // RIGHT-TO-LEFT OVERRIDE, ZERO WIDTH SPACE, a private-use char and LINE SEPARATOR, spelled as code points.
        Write("NEXT.md", "# Safe" + (char)0x202E + "title" + (char)0x200B + " with" + (char)0xE000 + " marks" + (char)0x2028 + "!\n");

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal("# Safetitle with marks!", report.ActiveTask);
    }

    [Fact]
    public async Task Active_task_truncation_never_splits_a_surrogate_pair()
    {
        CreateFixtureRepo();
        // "# " (2) + 197 x = 199 chars; the emoji (2 UTF-16 units) would straddle the 200-unit limit.
        Write("NEXT.md", "# " + new string('x', 197) + "\U0001F600 tail\n");

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(199, report.ActiveTask!.Length);
        Assert.DoesNotContain(report.ActiveTask, char.IsSurrogate);
        Assert.EndsWith("x", report.ActiveTask, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Active_task_keeps_a_whole_surrogate_pair_that_fits()
    {
        CreateFixtureRepo();
        Write("NEXT.md", "# Rocket \U0001F680 launch\n");

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal("# Rocket \U0001F680 launch", report.ActiveTask);
    }

    // ---- 5. links -----------------------------------------------------------------------

    [SkippableFact]
    public async Task Symlinks_pointing_outside_the_root_are_not_followed()
    {
        CreateFixtureRepo();
        var outside = Path.Combine(_base, "outside");
        Write("Evil/Evil.csproj", Csproj("net1.0"), outside);
        Write("Evil/Evil.cs", "class E {}\n", outside);
        var outsideFile = Write("outside-claude.md", "# Outside\n", _base);
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(Repo, "src", "Linked"), Path.Combine(outside, "Evil"));
            File.CreateSymbolicLink(Path.Combine(Repo, "CLAUDE.md"), outsideFile);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Skip.If(true, "symbolic links cannot be created in this environment");
        }

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.DoesNotContain(report.Projects!, p => p.Path.Contains("Linked", StringComparison.Ordinal) || p.Path.Contains("Evil", StringComparison.Ordinal));
        Assert.Equal(2, report.Projects![0].CsFileCount); // Evil.cs behind the link is not counted
        Assert.DoesNotContain(report.InstructionFiles!, f => f.Path == "CLAUDE.md");
        Assert.DoesNotContain("net1.0", Json(report), StringComparison.Ordinal);
    }

    /// <summary>
    /// Directory link for the test: a real NTFS junction (<c>mklink /J</c>, no privilege needed) on Windows, otherwise a symlink.
    /// Returns false when links cannot be created in this environment (the caller skips).
    /// </summary>
    internal static bool TryCreateDirectoryLink(string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                foreach (var argument in new[] { "/d", "/c", "mklink", "/J", link, target })
                {
                    psi.ArgumentList.Add(argument);
                }

                using var process = System.Diagnostics.Process.Start(psi);
                if (process is null)
                {
                    return false;
                }

                process.StandardOutput.ReadToEnd();
                process.StandardError.ReadToEnd();
                process.WaitForExit();
                return process.ExitCode == 0 && Directory.Exists(link);
            }

            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static void RemoveLink(string link)
    {
        try { Directory.Delete(link, recursive: false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [SkippableFact]
    public async Task Junction_directory_is_not_scanned_or_counted()
    {
        CreateFixtureRepo();
        var outside = Path.Combine(_base, "outside");
        Write("Evil/Evil.csproj", Csproj("net1.0"), outside);
        Write("Evil/Evil.cs", "class E {}\n", outside);
        var link = Path.Combine(Repo, "src", "A", "Linked");
        Skip.IfNot(TryCreateDirectoryLink(link, Path.Combine(outside, "Evil")), "directory links cannot be created in this environment");
        try
        {
            var report = await Service().InspectAsync(CancellationToken.None);

            Assert.DoesNotContain(report.Projects!, p => p.Path.Contains("Evil", StringComparison.Ordinal) || p.Path.Contains("Linked", StringComparison.Ordinal));
            Assert.Equal(2, report.Projects![0].CsFileCount);
            Assert.DoesNotContain("net1.0", Json(report), StringComparison.Ordinal);
        }
        finally
        {
            RemoveLink(link);
        }
    }

    [SkippableFact]
    public async Task Junction_as_refs_heads_inside_the_git_dir_is_not_followed()
    {
        CreateFixtureRepo();
        var outside = Path.Combine(_base, "outside-heads");
        Write("main", MainSha + "\n", outside);
        Directory.Delete(Path.Combine(Repo, ".git", "refs", "heads"), recursive: true);
        var link = Path.Combine(Repo, ".git", "refs", "heads");
        Skip.IfNot(TryCreateDirectoryLink(link, outside), "directory links cannot be created in this environment");
        try
        {
            var report = await Service().InspectAsync(CancellationToken.None);

            Assert.Equal(new SelfInspectionGit("partial", "main", null, false), report.Git);
        }
        finally
        {
            RemoveLink(link);
        }
    }

    [SkippableFact]
    public async Task Gitdir_pointing_at_a_linked_directory_is_unknown()
    {
        CreateFixtureRepo();
        Directory.Delete(Path.Combine(Repo, ".git"), recursive: true);
        var realGit = Path.Combine(_base, "real-git");
        Write("HEAD", "ref: refs/heads/main\n", realGit);
        Write("refs/heads/main", MainSha + "\n", realGit);
        var link = Path.Combine(_base, "linked-git");
        Skip.IfNot(TryCreateDirectoryLink(link, realGit), "directory links cannot be created in this environment");
        try
        {
            Write(".git", "gitdir: " + link + "\n");

            var report = await Service().InspectAsync(CancellationToken.None);

            Assert.Equal(new SelfInspectionGit("unknown", null, null, false), report.Git);
        }
        finally
        {
            RemoveLink(link);
        }
    }

    [SkippableFact]
    public async Task Commondir_pointing_at_a_linked_directory_is_ignored()
    {
        CreateFixtureRepo();
        Directory.Delete(Path.Combine(Repo, ".git"), recursive: true);
        var realCommon = Path.Combine(_base, "real-common");
        Write("refs/heads/main", MainSha + "\n", realCommon);
        var worktreeGit = Path.Combine(_base, "wt-git");
        Write("HEAD", "ref: refs/heads/main\n", worktreeGit);
        var link = Path.Combine(_base, "linked-common");
        Skip.IfNot(TryCreateDirectoryLink(link, realCommon), "directory links cannot be created in this environment");
        try
        {
            Write("commondir", link + "\n", worktreeGit);
            Write(".git", "gitdir: " + worktreeGit + "\n");

            var report = await Service().InspectAsync(CancellationToken.None);

            Assert.Equal(new SelfInspectionGit("partial", "main", null, false), report.Git);
        }
        finally
        {
            RemoveLink(link);
        }
    }

    // ---- 5b. UNC / device paths with mixed separators ------------------------------------

    [SkippableTheory]
    [InlineData(@"/\server\share\x")]
    [InlineData(@"\/server\share\x")]
    [InlineData(@"/\.\pipe\x")]
    [InlineData(@"\\server\share\x")]
    [InlineData("//server/share/x")]
    [InlineData(@"\\?\C:\x")]
    public void Local_path_gate_rejects_unc_and_device_forms_in_every_separator_mix(string value)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "mixed-separator UNC forms only exist on Windows (elsewhere they are ordinary file names)");

        Assert.Null(RepositorySelfInspectionService.TryGetLocalFullPath(value));
    }

    [Fact]
    public void Local_path_gate_accepts_a_plain_local_absolute_path_and_rejects_nul()
    {
        Assert.Equal(Path.GetFullPath(_base), RepositorySelfInspectionService.TryGetLocalFullPath(_base));
        Assert.Null(RepositorySelfInspectionService.TryGetLocalFullPath(_base + "\0x"));
    }

    [Theory]
    [InlineData(@"/\server\share\x")]
    [InlineData(@"\/server\share\x")]
    [InlineData(@"/\.\pipe\x")]
    public async Task Mixed_separator_unc_env_root_is_rejected(string configured)
    {
        CreateFixtureRepo();

        var report = await new RepositorySelfInspectionService(Redactor, Options(configured, Repo), FixedTime()).InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.SourceRootInvalid, report.Status);
    }

    [Theory]
    [InlineData(@"/\server\share\x")]
    [InlineData(@"\/server\share\x")]
    [InlineData(@"/\.\pipe\x")]
    public async Task Mixed_separator_unc_gitdir_is_rejected(string target)
    {
        CreateFixtureRepo();
        Directory.Delete(Path.Combine(Repo, ".git"), recursive: true);
        Write(".git", "gitdir: " + target + "\n");

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.Ok, report.Status);
        Assert.Equal(new SelfInspectionGit("unknown", null, null, false), report.Git);
    }

    [Theory]
    [InlineData(@"/\server\share\x")]
    [InlineData(@"\/server\share\x")]
    [InlineData(@"/\.\pipe\x")]
    public async Task Mixed_separator_unc_commondir_is_ignored(string target)
    {
        CreateFixtureRepo();
        Write(".git/commondir", target + "\n");
        File.Delete(Path.Combine(Repo, ".git", "refs", "heads", "main"));

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(new SelfInspectionGit("partial", "main", null, false), report.Git);
    }

    [Fact]
    public async Task Oversized_single_line_packed_refs_is_partial_not_an_exception()
    {
        CreateFixtureRepo();
        File.Delete(Path.Combine(Repo, ".git", "refs", "heads", "main"));
        var packed = Path.Combine(Repo, ".git", "packed-refs");
        using (var stream = new FileStream(packed, FileMode.Create, FileAccess.Write))
        {
            var chunk = new byte[1024 * 1024];
            Array.Fill(chunk, (byte)'a');
            for (var i = 0; i < 9; i++) // 9 MiB, no newline: larger than the 8 MiB cap
            {
                stream.Write(chunk);
            }
        }

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.Ok, report.Status);
        Assert.Equal(new SelfInspectionGit("partial", "main", null, false), report.Git);
    }

    // ---- 5c. TASK-003c follow-ups L1-L3 --------------------------------------------------

    [Fact]
    public async Task PackedRefs_SingleOversizedLine_RejectedWithoutBufferingWholeLine()
    {
        CreateFixtureRepo();
        File.Delete(Path.Combine(Repo, ".git", "refs", "heads", "main"));
        using (var stream = new FileStream(Path.Combine(Repo, ".git", "packed-refs"), FileMode.Create, FileAccess.Write))
        {
            var line = new byte[RepositorySelfInspectionService.MaxPackedRefsChars + 10]; // one line, no newline
            Array.Fill(line, (byte)'a');
            stream.Write(line);
        }

        var report = await Service().InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.Ok, report.Status);
        Assert.Equal(new SelfInspectionGit("partial", "main", null, false), report.Git);
    }

    [Fact]
    public void PackedRefs_GrowsAfterLengthCheck_StillCapped()
    {
        const int cap = 100;
        var overCap = Write("over.txt", new string('a', cap + 1));
        var atCap = Write("at.txt", new string('a', cap));
        var multiByteAtCap = Write("multibyte.txt", new string('é', cap)); // 200 bytes, 100 chars: the cap counts characters

        Assert.Null(RepositorySelfInspectionService.ReadBounded(overCap, cap));
        Assert.Equal(new string('a', cap), RepositorySelfInspectionService.ReadBounded(atCap, cap));
        Assert.Equal(new string('é', cap), RepositorySelfInspectionService.ReadBounded(multiByteAtCap, cap));
        Assert.Equal(string.Empty, RepositorySelfInspectionService.ReadBounded(Write("empty.txt", ""), cap));
    }

    [SkippableFact]
    public async Task GitDir_JunctionInsteadOfDirectory_NotFollowed()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "NTFS junctions only exist on Windows");
        CreateFixtureRepo();
        Directory.Delete(Path.Combine(Repo, ".git"), recursive: true);
        var realGit = Path.Combine(_base, "real-git-dir");
        Write("HEAD", "ref: refs/heads/main\n", realGit);
        Write("refs/heads/main", MainSha + "\n", realGit);
        var link = Path.Combine(Repo, ".git");
        Skip.IfNot(TryCreateDirectoryLink(link, realGit), "directory links cannot be created in this environment");
        try
        {
            var report = await Service().InspectAsync(CancellationToken.None);

            Assert.Equal(SelfInspectionStatus.Ok, report.Status);
            Assert.Equal(new SelfInspectionGit("unknown", null, null, false), report.Git);
        }
        finally
        {
            RemoveLink(link);
        }
    }

    [Theory]
    [InlineData(10L, 1024 * 1024, 11)]
    [InlineData(2L * 1024 * 1024, 1024 * 1024, 1024 * 1024 + 1)]
    [InlineData(0L, 1024 * 1024, 1)]
    [InlineData(-1L, 1024 * 1024, 1)] // a length that could not be measured never yields a negative size
    public void ReadSafe_SmallFile_BufferSizedToLength(long length, int max, int expected)
    {
        Assert.Equal(expected, RepositorySelfInspectionService.ComputeReadBufferSize(length, max));
    }

    [Fact]
    public async Task TargetFramework_DirectoryBuildPropsReadOncePerRun()
    {
        CreateFixtureRepo();
        const string noTfm = "<Project Sdk=\"Microsoft.NET.Sdk\">\n</Project>\n";
        Write("src/A/A.csproj", noTfm);
        Write("src/B/B.csproj", noTfm);
        Write("tests/A.Tests/A.Tests.csproj", noTfm);
        Write("Directory.Build.props", "<Project>\n  <PropertyGroup>\n    <TargetFramework>net9.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n");
        var reads = new List<string>();
        var service = new RepositorySelfInspectionService(
            Redactor, new RepositorySelfInspectionOptions { ConfiguredSourceRoot = Repo, StartDirectory = _base }, FixedTime())
        {
            FileReadObserver = reads.Add,
        };

        var report = await service.InspectAsync(CancellationToken.None);

        Assert.Equal(3, report.Projects!.Count);
        Assert.All(report.Projects, p => Assert.Equal("net9.0", p.TargetFramework));
        Assert.Single(reads, path => path == "Directory.Build.props");
        Assert.Equal(1, reads.Count(path => path == "src/A/A.csproj"));
    }

    // ---- 6. bounds ----------------------------------------------------------------------

    [Fact]
    public async Task Oversized_instruction_file_omits_hash_and_line_count_with_a_note()
    {
        CreateFixtureRepo();
        Write("README.md", new string('a', 200) + "\n");

        var report = await new RepositorySelfInspectionService(Redactor, Options(Repo, _base, o => o with { MaxFileBytes = 100 }), FixedTime())
            .InspectAsync(CancellationToken.None);

        var readme = Assert.Single(report.InstructionFiles!, f => f.Path == "README.md");
        Assert.Equal(201, readme.SizeBytes);
        Assert.Null(readme.Sha256);
        Assert.Null(readme.LineCount);
        Assert.Equal("too_large", readme.Note);
        Assert.Equal(SelfInspectionStatus.Ok, report.Status);
    }

    [Fact]
    public async Task Entry_cap_truncates_enumeration_and_says_so()
    {
        CreateFixtureRepo();
        for (var i = 0; i < 30; i++)
        {
            Write($"zzz/file{i:D2}.txt", "x");
        }

        var report = await new RepositorySelfInspectionService(Redactor, Options(Repo, _base, o => o with { MaxEntries = 20 }), FixedTime())
            .InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.Ok, report.Status);
        Assert.Contains("enumeration_truncated", report.Notes!);
    }

    [Fact]
    public async Task Project_cap_truncates_and_says_so()
    {
        CreateFixtureRepo();

        var report = await new RepositorySelfInspectionService(Redactor, Options(Repo, _base, o => o with { MaxProjects = 1 }), FixedTime())
            .InspectAsync(CancellationToken.None);

        Assert.Single(report.Projects!);
        Assert.Contains("projects_truncated", report.Notes!);
    }

    // ---- 7. cancellation and timeout ----------------------------------------------------

    [Fact]
    public async Task Pre_cancelled_token_throws_operation_cancelled()
    {
        CreateFixtureRepo();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().InspectAsync(cts.Token));
    }

    [Fact]
    public async Task Expired_internal_budget_reports_timeout_with_no_partial_data()
    {
        CreateFixtureRepo();

        var report = await new RepositorySelfInspectionService(Redactor, Options(Repo, _base, o => o with { Timeout = TimeSpan.Zero }), FixedTime())
            .InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.Timeout, report.Status);
        Assert.Null(report.RootName);
        Assert.Null(report.Projects);
        Assert.Null(report.Git);
        Assert.Null(report.InstructionFiles);
    }

    [Fact]
    public async Task A_slow_walk_is_not_cut_when_the_fake_time_provider_does_not_advance()
    {
        CreateFixtureRepo();
        var service = new RepositorySelfInspectionService(Redactor, Options(Repo, _base, o => o with { Timeout = TimeSpan.FromMilliseconds(1) }), FixedTime())
        {
            FileReadObserver = _ => Thread.Sleep(100),
        };

        var report = await service.InspectAsync(CancellationToken.None);

        Assert.Equal(SelfInspectionStatus.Ok, report.Status);
    }

    [Fact]
    public async Task Budget_expiring_during_the_walk_reports_timeout_with_no_partial_data()
    {
        CreateFixtureRepo();
        var time = FixedTime();
        var budget = new RepositorySelfInspectionOptions().Timeout; // the production default
        var fired = 0;
        var service = new RepositorySelfInspectionService(Redactor, Options(Repo, _base), time)
        {
            FileReadObserver = _ => fired += time.Fire(budget), // the first file read finds the budget armed and expires it
        };

        var report = await service.InspectAsync(CancellationToken.None);

        Assert.Equal(1, fired);
        Assert.Equal(SelfInspectionStatus.Timeout, report.Status);
        Assert.Null(report.RootName);
        Assert.Null(report.Projects);
        Assert.Null(report.Git);
        Assert.Null(report.InstructionFiles);
    }
}
