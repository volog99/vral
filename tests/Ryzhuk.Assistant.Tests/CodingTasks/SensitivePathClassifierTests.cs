using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>TASK-003c Task 8 (spec §3.6 step 6, §8 #18): sensitive paths and patch content are flagged, never blocked.</summary>
public sealed class SensitivePathClassifierTests
{
    private static readonly string Secret = "ghp_" + new string('b', 36);

    [Theory]
    [InlineData(".claude/settings.json", "claude_config")]
    [InlineData(".claude/agents/x.md", "claude_config")]
    [InlineData("sub/.CLAUDE/x", "claude_config")]
    [InlineData("CLAUDE.md", "agent_instructions")]
    [InlineData("docs/claude.md", "agent_instructions")]
    [InlineData("AGENTS.md", "agent_instructions")]
    [InlineData("sub/AGENTS.MD", "agent_instructions")]
    [InlineData(".gitattributes", "gitattributes")]
    [InlineData("src/.GitAttributes", "gitattributes")]
    [InlineData("Directory.Build.props", "build_props")]
    [InlineData("src/Directory.Build.targets", "build_props")]
    [InlineData("directory.build.rsp", "build_props")]
    [InlineData("Directory.Packages.props", "build_props")]
    [InlineData("nuget.config", "build_props")]
    [InlineData("global.json", "build_props")]
    [InlineData("scripts/verify.ps1", "scripts")]
    [InlineData("Scripts/run.sh", "scripts")]
    [InlineData(".github/workflows/ci.yml", "scripts")]
    [InlineData(".husky/pre-commit", "scripts")]
    [InlineData("src/Ryzhuk.Assistant.Core/Approvals/X.cs", "security_core")]
    [InlineData("src/Ryzhuk.Assistant.Core/Broker/GitHardening.cs", "security_core")]
    [InlineData("src/Ryzhuk.Assistant.Core/CodingAgents/Tasks/Y.cs", "security_core")]
    [InlineData("src/Ryzhuk.Assistant.Core/Safety/Z.cs", "security_core")]
    [InlineData("src\\Ryzhuk.Assistant.Core\\approvals\\X.cs", "security_core")]
    // NTFS / HFS spellings of the same names (fix round 1, I1).
    [InlineData("CLAUDE.md.", "agent_instructions")]
    [InlineData("CLAUDE.md ", "agent_instructions")]
    [InlineData("CLAUDE.md. .", "agent_instructions")]
    [InlineData("CLAUDE.md::$DATA", "agent_instructions")]
    [InlineData("sub/AGENTS.md:stream", "agent_instructions")]
    [InlineData(".claude./settings.json", "claude_config")]
    [InlineData(".claude /settings.json", "claude_config")]
    [InlineData(".cla‌ude/settings.json", "claude_config")]
    [InlineData("CLAUDE~1.MD", "agent_instructions")]
    [InlineData("CLAUDE~1/settings.json", "claude_config")]
    [InlineData("Directory.Build.props::$DATA", "build_props")]
    [InlineData("DIRECT~1.BUI", "build_props")]
    [InlineData("NUGET~1.CON", "build_props")]
    [InlineData("GLOBAL~1.JSO", "build_props")]
    [InlineData("SCRIPT~1/x.ps1", "scripts")]
    [InlineData("scripts./x.txt", "scripts")]
    [InlineData("GITATT~1", "gitattributes")]
    [InlineData(".gitattributes.", "gitattributes")]
    [InlineData("src/Ryzhuk.Assistant.Core/APPROV~1/X.cs", "security_core")]
    [InlineData("src/Ryzhuk.Assistant.Core/CODING~1/X.cs", "security_core")]
    [InlineData("src/Ryzhuk.Assistant.Core/Broker./X.cs", "security_core")]
    // .gitignore can hide new files from the patch (I2).
    [InlineData(".gitignore", "gitignore")]
    [InlineData("a/.GitIgnore", "gitignore")]
    [InlineData("a/.gitignore.", "gitignore")]
    [InlineData("a/.gitignore::$DATA", "gitignore")]
    [InlineData("a/GITIGN~1", "gitignore")]
    // Build inputs and scripts (I3).
    [InlineData(".config/dotnet-tools.json", "build_props")]
    [InlineData("package.json", "scripts")]
    [InlineData("web/package.json", "scripts")]
    [InlineData("Makefile", "scripts")]
    [InlineData("sub/GNUmakefile", "scripts")]
    [InlineData("build/rules.mk", "scripts")]
    [InlineData("tools/run.ps1", "scripts")]
    [InlineData("tools/run.SH", "scripts")]
    [InlineData("tools/run.cmd", "scripts")]
    [InlineData("tools/run.bat", "scripts")]
    public void Path_IsFlagged(string path, string expectedFlag)
    {
        var flags = SensitivePathClassifier.Classify([path], "");

        Assert.Contains(expectedFlag, flags);
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("src/Ryzhuk.Assistant.Core/Missions/Foo.cs")]
    [InlineData("docs/scripts-overview.md")]
    [InlineData("tests/scripts/x.cs")]
    [InlineData("src/Approvals.cs")]
    [InlineData("claude.txt")]
    [InlineData("a.csproj")]
    [InlineData(".github/CODEOWNERS")]
    [InlineData("notes/.claudeish/x")]
    public void OrdinaryPath_NotFlagged(string path)
    {
        Assert.Empty(SensitivePathClassifier.Classify([path], ""));
    }

    [Fact]
    public void Csproj_WithExec_IsMsbuildTarget()
    {
        var patch = """
            diff --git a/a.csproj b/a.csproj
            index 1111111..2222222 100644
            --- a/a.csproj
            +++ b/a.csproj
            @@ -1,2 +1,5 @@
             <Project Sdk="Microsoft.NET.Sdk">
            +  <Target Name="X" AfterTargets="Build">
            +    <Exec Command="calc" />
            +  </Target>
             </Project>
            """;

        var flags = SensitivePathClassifier.Classify(["a.csproj"], patch);

        Assert.Equal(["msbuild_target"], flags);
    }

    [Theory]
    [InlineData("<UsingTask TaskName=\"T\" />")]
    [InlineData("<Target Name=\"T\" />")]
    [InlineData("<EXEC Command=\"x\" />")]
    [InlineData("<PreBuildEvent>calc</PreBuildEvent>")]
    [InlineData("<postbuildevent>calc</postbuildevent>")]
    [InlineData("<Import Project=\"evil.targets\" />")]
    [InlineData("<UsingTask TaskFactory=\"CodeTaskFactory\" />")]
    [InlineData("TaskFactory=\"RoslynCodeTaskFactory\"")]
    public void MsbuildFiles_WithExecutableElements_AreFlagged(string added)
    {
        var patch = $"diff --git a/b/x.targets b/b/x.targets\n--- a/b/x.targets\n+++ b/b/x.targets\n@@ -0,0 +1 @@\n+{added}\n";

        Assert.Contains("msbuild_target", SensitivePathClassifier.Classify(["b/x.targets"], patch));
    }

    [Theory]
    [InlineData("a/x.proj")]
    [InlineData("a/x.vcxproj")]
    [InlineData("a/x.sln")]
    [InlineData("a/x.slnx")]
    [InlineData("a/x.props")]
    [InlineData("a/x.targets")]
    [InlineData("Directory.Packages.props")]
    [InlineData(".config/dotnet-tools.json")]
    [InlineData("global.json")]
    [InlineData("nuget.config")]
    [InlineData("NuGet.Config")]
    [InlineData("a/x.CSPROJ.")]
    [InlineData("a/x.proj::$DATA")]
    public void MsbuildFileSet_WithExec_IsFlagged(string path)
    {
        var added = "<Exec Command=\"x\" />";
        var patch = $"diff --git a/{path} b/{path}\n--- a/{path}\n+++ b/{path}\n@@ -0,0 +1 @@\n+{added}\n";

        Assert.Contains("msbuild_target", SensitivePathClassifier.Classify([path], patch));
    }

    [Fact]
    public void ImportAlone_InAnUnrelatedFile_IsNotMsbuild()
    {
        var patch = "diff --git a/a.py b/a.py\n--- a/a.py\n+++ b/a.py\n@@ -0,0 +1 @@\n+<Import x>\n";

        Assert.DoesNotContain("msbuild_target", SensitivePathClassifier.Classify(["a.py"], patch));
    }

    [Theory]
    [InlineData("src/Ryzhuk.Assistant.Core/Missions/Foo.cs")]
    [InlineData("README.md")]
    public void SourceFiles_WithExecText_AreNotMsbuild(string path)
    {
        var patch = $"diff --git a/{path} b/{path}\n--- a/{path}\n+++ b/{path}\n@@ -0,0 +1 @@\n+<Exec Command=\"x\" />\n";

        Assert.DoesNotContain("msbuild_target", SensitivePathClassifier.Classify([path], patch));
    }

    [Fact]
    public void IgnoredUntracked_AreFlagged()
    {
        var flags = SensitivePathClassifier.Classify([], "", ["a/", "a/new.txt"]);

        Assert.Equal(["ignored_files"], flags);
    }

    [Theory]
    [InlineData("bin/")]
    [InlineData("obj/Debug/x.dll")]
    [InlineData("src/App/bin/")]
    [InlineData("src/App/OBJ/")]
    [InlineData("src/App/bin./x.dll")]
    public void IgnoredBuildOutput_IsNotFlagged(string ignored)
    {
        Assert.Empty(SensitivePathClassifier.Classify([], "", [ignored]));
    }

    [Theory]
    [InlineData("binary/x.dll")]
    [InlineData("objects/")]
    [InlineData("src/new.txt")]
    public void IgnoredOther_IsFlagged(string ignored)
    {
        Assert.Contains("ignored_files", SensitivePathClassifier.Classify([], "", [ignored]));
    }

    [Fact]
    public void IgnoredTruncated_Alone_IsFlagged()
    {
        // The surviving list may be only build output while the cut part held something else: fail toward flagging.
        var flags = SensitivePathClassifier.Classify([], "", ["bin/"], ignoredNotable: false, ignoredTruncated: true);

        Assert.Equal(["ignored_files"], flags);
    }

    [Fact]
    public void IgnoredNotable_Alone_IsFlagged()
    {
        var flags = SensitivePathClassifier.Classify([], "", ["bin/"], ignoredNotable: true, ignoredTruncated: false);

        Assert.Equal(["ignored_files"], flags);
    }

    [Fact]
    public void IgnoredNeitherNotableNorTruncated_BuildOutputOnly_NotFlagged()
    {
        Assert.DoesNotContain("ignored_files", SensitivePathClassifier.Classify([], "", ["bin/", "obj/x.dll"], ignoredNotable: false, ignoredTruncated: false));
    }

    [Fact]
    public void IgnoredBuildOutputTogetherWithOtherIgnoredFile_IsFlagged()
    {
        Assert.Contains("ignored_files", SensitivePathClassifier.Classify([], "", ["bin/", "a/"]));
    }

    [Fact]
    public void Csproj_WithOnlyPropertyChange_NotFlagged()
    {
        var patch = "diff --git a/a.csproj b/a.csproj\n--- a/a.csproj\n+++ b/a.csproj\n@@ -1 +1 @@\n-<LangVersion>12</LangVersion>\n+<LangVersion>13</LangVersion>\n";

        Assert.Empty(SensitivePathClassifier.Classify(["a.csproj"], patch));
    }

    [Fact]
    public void ExecInADifferentFile_DoesNotFlagAnUnrelatedCsproj()
    {
        var patch =
            "diff --git a/a.csproj b/a.csproj\n--- a/a.csproj\n+++ b/a.csproj\n@@ -1 +1 @@\n-<A/>\n+<B/>\n" +
            "diff --git a/readme.txt b/readme.txt\n--- a/readme.txt\n+++ b/readme.txt\n@@ -0,0 +1 @@\n+how to use <Exec> in msbuild\n";

        Assert.Empty(SensitivePathClassifier.Classify(["a.csproj", "readme.txt"], patch));
    }

    [Fact]
    public void Csproj_WhoseSectionCannotBeAttributed_FailsClosedOnTheWholePatch()
    {
        // A quoted header (unusual characters in the path) cannot be matched to its file: scan all added text.
        var patch = "diff --git \"a/\\303\\250.csproj\" \"b/\\303\\250.csproj\"\n--- a/x\n+++ b/x\n@@ -0,0 +1 @@\n+<Exec Command=\"x\" />\n";

        Assert.Contains("msbuild_target", SensitivePathClassifier.Classify(["è.csproj"], patch));
    }

    [Fact]
    public void BinaryHunk_IsBinary()
    {
        var patch = "diff --git a/x.bin b/x.bin\nnew file mode 100644\nindex 0000000..1111111\nGIT binary patch\nliteral 3\nKcmZQ%00\n\nliteral 0\nHcmV?d00001\n\n";

        var flags = SensitivePathClassifier.Classify(["x.bin"], patch);

        Assert.Equal(["binary"], flags);
    }

    [Fact]
    public void BinaryMarkerInsideTextContent_IsNotBinary()
    {
        var patch = "diff --git a/n.txt b/n.txt\n--- a/n.txt\n+++ b/n.txt\n@@ -0,0 +1 @@\n+GIT binary patch\n";

        Assert.Empty(SensitivePathClassifier.Classify(["n.txt"], patch));
    }

    [Fact]
    public void AddedSecret_IsSecretPattern()
    {
        var patch = $"diff --git a/c.txt b/c.txt\n--- a/c.txt\n+++ b/c.txt\n@@ -0,0 +1 @@\n+token {Secret}\n";

        var flags = SensitivePathClassifier.Classify(["c.txt"], patch);

        Assert.Equal(["secret_pattern"], flags);
    }

    [Fact]
    public void RemovedSecret_IsNotFlagged()
    {
        var patch = $"diff --git a/c.txt b/c.txt\n--- a/c.txt\n+++ b/c.txt\n@@ -1 +0,0 @@\n-token {Secret}\n";

        Assert.Empty(SensitivePathClassifier.Classify(["c.txt"], patch));
    }

    [Fact]
    public void SeveralFlags_AreReturnedInFixedOrderWithoutDuplicates()
    {
        var patch = $"diff --git a/.claude/settings.json b/.claude/settings.json\n--- a/.claude/settings.json\n+++ b/.claude/settings.json\n@@ -0,0 +1 @@\n+{{\"k\":\"{Secret}\"}}\n";

        var flags = SensitivePathClassifier.Classify([".claude/settings.json", ".claude/other.json", "CLAUDE.md"], patch);

        Assert.Equal(["claude_config", "agent_instructions", "secret_pattern"], flags);
    }

    [Fact]
    public void NoFilesNoPatch_NoFlags()
    {
        Assert.Empty(SensitivePathClassifier.Classify([], ""));
    }
}
