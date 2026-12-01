using System.Text;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Roadmap;

namespace Ryzhuk.Assistant.Tests;

public sealed class RoadmapReaderTests : IDisposable
{
    private static readonly SecretRedactor Redactor =
        SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "ryzhuk-roadmap-" + Guid.NewGuid().ToString("N"));

    public RoadmapReaderTests() => Directory.CreateDirectory(_temp);

    public void Dispose()
    {
        try
        {
            TestDirectories.DeleteRecursive(_temp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // best effort cleanup of a temp dir
        }
    }

    private static string Doc(string taskBody = "\"id\":\"T-1\",\"title\":\"Titolo\",\"status\":\"done\"", string phaseStatus = "done") =>
        "{\"version\":1,\"phases\":[{\"id\":\"p1\",\"title\":\"Fase\",\"status\":\"" + phaseStatus + "\",\"tasks\":[{" + taskBody + "}]}]}";

    private static RoadmapLoadResult Parse(string json) => RoadmapReader.Parse(json, Redactor);

    private string WriteRoadmap(string root, byte[] bytes)
    {
        var docs = Path.Combine(root, "docs");
        Directory.CreateDirectory(docs);
        var file = Path.Combine(docs, "ROADMAP.json");
        File.WriteAllBytes(file, bytes);
        return file;
    }

    private string NewRoot(string name)
    {
        var root = Path.Combine(_temp, name);
        Directory.CreateDirectory(root);
        return root;
    }

    private RoadmapReader Reader(string? configuredRoot) =>
        new(new RepositorySelfInspectionOptions { ConfiguredSourceRoot = configuredRoot, StartDirectory = _temp, MaxDiscoveryLevels = 0 }, Redactor);

    // ---- Parse ---------------------------------------------------------------------------

    [Fact]
    public void Parse_MinimalValid_ReturnsDocument()
    {
        var json = "{\"version\":1,\"updated_at\":\"2026-10-13T20:47:00+02:00\",\"project\":\"Mio\",\"phases\":[{\"id\":\"p1\",\"title\":\"Fase uno\",\"status\":\"in_progress\",\"completed_on\":\"2026-10-12\",\"tasks\":["
            + "{\"id\":\"T-1\",\"title\":\"Primo\",\"status\":\"next\",\"summary\":\"Sintesi\",\"now\":\"Adesso\",\"result\":\"Esito\","
            + "\"steps\":[{\"title\":\"Passo\",\"status\":\"done\",\"note\":\"Nota\"}],"
            + "\"work\":[{\"role\":\"Implementatore\",\"agent_type\":\"dotnet-implementer\",\"what\":\"Ha scritto il codice\"}],"
            + "\"issues\":[{\"title\":\"Intoppo\",\"text\":\"Spiegazione\"}]}]}]}";

        var result = Parse(json);

        Assert.Null(result.Error);
        Assert.Empty(result.Warnings);
        var roadmap = Assert.IsType<RoadmapDocument>(result.Roadmap);
        Assert.Equal(1, roadmap.Version);
        Assert.Equal(DateTimeOffset.Parse("2026-10-13T20:47:00+02:00"), roadmap.UpdatedAt);
        Assert.Equal("Mio", roadmap.Project);
        var phase = Assert.Single(roadmap.Phases);
        Assert.Equal(("p1", "Fase uno", RoadmapStatus.InProgress), (phase.Id, phase.Title, phase.Status));
        Assert.Equal(new DateOnly(2026, 10, 12), phase.CompletedOn);
        var task = Assert.Single(phase.Tasks);
        Assert.Equal(("T-1", "Primo", RoadmapStatus.Next, "Sintesi", "Adesso", "Esito"), (task.Id, task.Title, task.Status, task.Summary, task.Now, task.Result));
        Assert.Equal(new RoadmapStep("Passo", RoadmapStatus.Done, "Nota"), Assert.Single(task.Steps));
        Assert.Equal(new RoadmapWork("Implementatore", "dotnet-implementer", "Ha scritto il codice"), Assert.Single(task.Work));
        Assert.Equal(new RoadmapIssue("Intoppo", "Spiegazione"), Assert.Single(task.Issues));
    }

    [Fact]
    public void Parse_MissingOptionalFields_UsesDefaults()
    {
        var result = Parse("{\"version\":1,\"phases\":[{\"id\":\"p1\",\"title\":\"F\",\"status\":\"todo\",\"tasks\":[{\"id\":\"T\",\"title\":\"T\",\"status\":\"todo\"}]}]}");

        Assert.Null(result.Error);
        Assert.Empty(result.Warnings);
        Assert.Equal("Ryzhuk Assistant", result.Roadmap!.Project);
        Assert.Null(result.Roadmap.UpdatedAt);
        var task = result.Roadmap.Phases[0].Tasks[0];
        Assert.Null(task.Summary);
        Assert.Empty(task.Steps);
        Assert.Empty(task.Work);
        Assert.Empty(task.Issues);
    }

    [Fact]
    public void Parse_UnknownStatus_IsUnknownWithWarning()
    {
        var result = Parse(Doc("\"id\":\"T\",\"title\":\"T\",\"status\":\"quasi\""));

        Assert.Null(result.Error);
        Assert.Equal(RoadmapStatus.Unknown, result.Roadmap!.Phases[0].Tasks[0].Status);
        Assert.Contains("unknown_status: phases[0].tasks[0].status", result.Warnings);
    }

    [Fact]
    public void Parse_MissingTaskStatus_IsUnknownWithWarning()
    {
        var result = Parse(Doc("\"id\":\"T\",\"title\":\"T\""));

        Assert.Equal(RoadmapStatus.Unknown, result.Roadmap!.Phases[0].Tasks[0].Status);
        Assert.Contains("unknown_status: phases[0].tasks[0].status", result.Warnings);
    }

    [Fact]
    public void Parse_StatusNotAllowedForLevel_IsUnknown()
    {
        // "paused" is a task status but not a phase status.
        var result = Parse(Doc(phaseStatus: "paused"));

        Assert.Equal(RoadmapStatus.Unknown, result.Roadmap!.Phases[0].Status);
        Assert.Contains("unknown_status: phases[0].status", result.Warnings);
    }

    [Fact]
    public void Parse_StatusIsNormalized()
    {
        var result = Parse(Doc("\"id\":\"T\",\"title\":\"T\",\"status\":\" Done \""));

        Assert.Equal(RoadmapStatus.Done, result.Roadmap!.Phases[0].Tasks[0].Status);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Parse_TrailingCommaAndComment_Accepted()
    {
        var json = "{\n// hand-edited\n\"version\":1,\n\"phases\":[{\"id\":\"p\",\"title\":\"F\",\"status\":\"done\",\"tasks\":[{\"id\":\"T\",\"title\":\"T\",\"status\":\"done\",},],},],}";

        var result = Parse(json);

        Assert.Null(result.Error);
        Assert.Empty(result.Warnings);
        Assert.Single(result.Roadmap!.Phases[0].Tasks);
    }

    [Fact]
    public void Parse_TaskMissingTitle_SkippedWithWarning()
    {
        var result = Parse(Doc("\"id\":\"T\",\"status\":\"done\""));

        Assert.Null(result.Error);
        Assert.Empty(result.Roadmap!.Phases[0].Tasks);
        Assert.Contains("missing_field: phases[0].tasks[0].title", result.Warnings);
    }

    [Fact]
    public void Parse_TaskTitleBlankAfterSanitizing_CountsAsMissing()
    {
        var result = Parse(Doc("\"id\":\"T\",\"title\":\"\\u202e\\u200b\",\"status\":\"done\""));

        Assert.Empty(result.Roadmap!.Phases[0].Tasks);
        Assert.Contains("missing_field: phases[0].tasks[0].title", result.Warnings);
    }

    [Fact]
    public void Parse_Version2_UnsupportedVersion()
    {
        var result = Parse("{\"version\":2,\"phases\":[]}");

        Assert.Equal("unsupported_version", result.Error);
        Assert.Null(result.Roadmap);
    }

    [Fact]
    public void Parse_MissingVersion_UnsupportedVersion()
    {
        Assert.Equal("unsupported_version", Parse("{\"phases\":[]}").Error);
        Assert.Equal("unsupported_version", Parse("{\"version\":\"1\",\"phases\":[]}").Error);
    }

    [Fact]
    public void Parse_NotJson_InvalidJson()
    {
        var result = Parse("this is not json");

        Assert.Equal("invalid_json", result.Error);
        Assert.Null(result.Roadmap);
    }

    [Theory]
    [InlineData("\"title\":\"\\ud800\"")]
    [InlineData("\"summary\":\"x\\udc00y\"")]
    public void Parse_LoneSurrogateEscape_InvalidJson(string extra)
    {
        var result = Parse(Doc("\"id\":\"T\",\"title\":\"T\",\"status\":\"done\"," + extra));

        Assert.Equal("invalid_json", result.Error);
        Assert.Null(result.Roadmap);
    }

    [Fact]
    public void Parse_ArrayRoot_InvalidJson() => Assert.Equal("invalid_json", Parse("[1,2,3]").Error);

    [Fact]
    public void Parse_TooDeep_InvalidJson()
    {
        var json = new string('[', 40) + new string(']', 40);

        Assert.Equal("invalid_json", Parse(json).Error);
    }

    [Fact]
    public void Parse_StringsSanitized()
    {
        var token = "ghp_" + new string('a', 36);
        var title = "Ti‮tolo " + token;
        var json = Doc("\"id\":\"T\",\"title\":\"" + title + "\",\"status\":\"done\",\"summary\":\"" + new string('x', 2000) + "\"");

        var result = Parse(json);

        var task = result.Roadmap!.Phases[0].Tasks[0];
        Assert.DoesNotContain('‮', task.Title);
        Assert.DoesNotContain(token, task.Title, StringComparison.Ordinal);
        Assert.StartsWith("Titolo", task.Title, StringComparison.Ordinal);
        Assert.True(task.Summary!.Length <= 600);
    }

    [Fact]
    public void Parse_IdAndTitleAreBounded()
    {
        var json = Doc("\"id\":\"" + new string('i', 200) + "\",\"title\":\"" + new string('t', 500) + "\",\"status\":\"done\"");

        var task = Parse(json).Roadmap!.Phases[0].Tasks[0];

        Assert.True(task.Id.Length <= 40);
        Assert.True(task.Title.Length <= 160);
    }

    [Fact]
    public void Parse_HtmlIsKeptAsPlainText()
    {
        const string html = "<img src=x onerror=alert(1)>";

        var result = Parse(Doc("\"id\":\"T\",\"title\":\"" + html + "\",\"status\":\"done\""));

        Assert.Equal(html, result.Roadmap!.Phases[0].Tasks[0].Title);
    }

    [Fact]
    public void Parse_Caps_TruncateWithWarning()
    {
        var tasks = string.Join(",", Enumerable.Range(0, 60).Select(i => "{\"id\":\"T" + i + "\",\"title\":\"T\",\"status\":\"todo\"}"));
        var json = "{\"version\":1,\"phases\":[{\"id\":\"p\",\"title\":\"F\",\"status\":\"todo\",\"tasks\":[" + tasks + "]}]}";

        var result = Parse(json);

        Assert.Equal(50, result.Roadmap!.Phases[0].Tasks.Count);
        Assert.Contains("truncated: phases[0].tasks", result.Warnings);
    }

    [Fact]
    public void Parse_PhaseAndStepCaps_Truncate()
    {
        var phases = string.Join(",", Enumerable.Range(0, 25).Select(i => "{\"id\":\"p" + i + "\",\"title\":\"F\",\"status\":\"todo\"}"));
        var steps = string.Join(",", Enumerable.Range(0, 40).Select(i => "{\"title\":\"S" + i + "\",\"status\":\"todo\"}"));
        var result = Parse("{\"version\":1,\"phases\":[" + phases + "]}");

        Assert.Equal(20, result.Roadmap!.Phases.Count);
        Assert.Contains("truncated: phases", result.Warnings);

        var steppedJson = "{\"version\":1,\"phases\":[{\"id\":\"x\",\"title\":\"x\",\"status\":\"todo\",\"tasks\":[{\"id\":\"T\",\"title\":\"T\",\"status\":\"todo\",\"steps\":[" + steps + "]}]}]}";
        var stepped = Parse(steppedJson);
        Assert.Equal(30, stepped.Roadmap!.Phases[0].Tasks[0].Steps.Count);
        Assert.Contains("truncated: phases[0].tasks[0].steps", stepped.Warnings);
    }

    [Fact]
    public void Parse_WarningsAreCapped()
    {
        var tasks = string.Join(",", Enumerable.Range(0, 50).Select(i => "{\"id\":\"T" + i + "\",\"title\":\"T\",\"status\":\"bogus\"}"));
        var phases = string.Join(",", Enumerable.Range(0, 3).Select(i => "{\"id\":\"p" + i + "\",\"title\":\"F\",\"status\":\"todo\",\"tasks\":[" + tasks + "]}"));

        var result = Parse("{\"version\":1,\"phases\":[" + phases + "]}");

        Assert.Equal(50, result.Warnings.Count);
    }

    [Fact]
    public void Parse_WarningsNeverContainFileText()
    {
        var result = Parse(Doc("\"id\":\"T\",\"title\":\"T\",\"status\":\"SECRET-STATUS-TEXT\""));

        Assert.All(result.Warnings, w => Assert.DoesNotContain("SECRET-STATUS-TEXT", w, StringComparison.Ordinal));
    }

    [Fact]
    public void Parse_InvalidDate_NullWithWarning()
    {
        var json = "{\"version\":1,\"updated_at\":\"ieri\",\"phases\":[{\"id\":\"p\",\"title\":\"F\",\"status\":\"done\",\"completed_on\":\"13/10/2026\",\"tasks\":[]}]}";

        var result = Parse(json);

        Assert.Null(result.Error);
        Assert.Null(result.Roadmap!.UpdatedAt);
        Assert.Null(result.Roadmap.Phases[0].CompletedOn);
        Assert.Contains("invalid_date: updated_at", result.Warnings);
        Assert.Contains("invalid_date: phases[0].completed_on", result.Warnings);
    }

    [Fact]
    public void Parse_WrongTypes_DoNotThrow()
    {
        var result = Parse("{\"version\":1,\"project\":5,\"phases\":{\"a\":1}}");

        Assert.Null(result.Error);
        Assert.Empty(result.Roadmap!.Phases);
        Assert.Equal("Ryzhuk Assistant", result.Roadmap.Project);

        var result2 = Parse("{\"version\":1,\"phases\":[1,\"x\",null,{\"id\":\"p\",\"title\":\"F\",\"status\":\"todo\",\"tasks\":[7,{\"id\":\"T\",\"title\":\"T\",\"status\":\"todo\",\"steps\":\"no\"}]}]}");

        Assert.Null(result2.Error);
        var phase = Assert.Single(result2.Roadmap!.Phases);
        Assert.Single(phase.Tasks);
    }

    // ---- ReadFile ------------------------------------------------------------------------

    [Fact]
    public void ReadFile_Missing_NotFound()
    {
        var result = Reader(null).ReadFile(NewRoot("missing"));

        Assert.Equal("not_found", result.Error);
        Assert.Null(result.Roadmap);
    }

    [Fact]
    public void ReadFile_TooLarge_TooLarge()
    {
        var root = NewRoot("big");
        WriteRoadmap(root, new byte[RoadmapReader.MaxBytes + 1]);

        Assert.Equal("too_large", Reader(null).ReadFile(root).Error);
    }

    [Fact]
    public void ReadFile_Bom_Accepted()
    {
        var root = NewRoot("bom");
        WriteRoadmap(root, [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(Doc())]);

        var result = Reader(null).ReadFile(root);

        Assert.Null(result.Error);
        Assert.NotNull(result.Roadmap);
    }

    [Fact]
    public void ReadFile_Valid_ParsesAndRedacts()
    {
        var root = NewRoot("ok");
        WriteRoadmap(root, Encoding.UTF8.GetBytes(Doc("\"id\":\"T\",\"title\":\"Perché sì\",\"status\":\"done\"")));

        var result = Reader(null).ReadFile(root);

        Assert.Equal("Perché sì", result.Roadmap!.Phases[0].Tasks[0].Title);
    }

    [Fact]
    public void ReadFile_LoneSurrogateEscape_InvalidJson()
    {
        var root = NewRoot("surrogate");
        WriteRoadmap(root, Encoding.UTF8.GetBytes(Doc("\"id\":\"T\",\"title\":\"\\ud800\",\"status\":\"done\"")));

        var result = Reader(null).ReadFile(root);

        Assert.Equal("invalid_json", result.Error);
        Assert.Null(result.Roadmap);
    }

    [SkippableFact]
    public void ReadFile_SymlinkedRoadmapFile_LinkSkipped()
    {
        var root = NewRoot("filelink");
        var real = NewRoot("filelink-target");
        var target = WriteRoadmap(real, Encoding.UTF8.GetBytes(Doc()));
        Directory.CreateDirectory(Path.Combine(root, "docs"));
        var link = Path.Combine(root, "docs", "ROADMAP.json");
        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Skip.If(true, "file symbolic links cannot be created in this environment");
        }

        var result = Reader(null).ReadFile(root);

        Assert.Equal("link_skipped", result.Error);
        Assert.Null(result.Roadmap);
    }

    [SkippableFact]
    public void ReadFile_JunctionDocsFolder_LinkSkipped()
    {
        var root = NewRoot("junction");
        var real = NewRoot("junction-target");
        WriteRoadmap(real, Encoding.UTF8.GetBytes(Doc()));
        // WriteRoadmap created <real>/docs/ROADMAP.json; link <root>/docs -> <real>/docs.
        Skip.IfNot(TryCreateDirectoryLink(Path.Combine(root, "docs"), Path.Combine(real, "docs")), "directory links cannot be created in this environment");

        var result = Reader(null).ReadFile(root);

        Assert.Equal("link_skipped", result.Error);
        Assert.Null(result.Roadmap);
    }

    // ---- Read ----------------------------------------------------------------------------

    [Fact]
    public void Read_NoRepositoryRoot_SourceRootNotFound()
    {
        var empty = NewRoot("empty");
        var reader = new RoadmapReader(new RepositorySelfInspectionOptions { ConfiguredSourceRoot = null, StartDirectory = empty, MaxDiscoveryLevels = 0 }, Redactor);

        var result = reader.Read();

        Assert.Equal("source_root_not_found", result.Error);
        Assert.Null(result.Roadmap);
    }

    [Fact]
    public void Read_InvalidConfiguredRoot_SourceRootNotFound()
    {
        var result = Reader(Path.Combine(_temp, "does-not-exist")).Read();

        Assert.Equal("source_root_not_found", result.Error);
    }

    [Fact]
    public void Read_ConfiguredRoot_ReadsFile()
    {
        var root = NewRoot("repo");
        File.WriteAllText(Path.Combine(root, "AGENTS.md"), "# agents");
        File.WriteAllText(Path.Combine(root, "X.sln"), "");
        WriteRoadmap(root, Encoding.UTF8.GetBytes(Doc()));

        var result = Reader(root).Read();

        Assert.Null(result.Error);
        Assert.Equal("T-1", result.Roadmap!.Phases[0].Tasks[0].Id);
    }

    private static bool TryCreateDirectoryLink(string link, string target)
    {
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
}
