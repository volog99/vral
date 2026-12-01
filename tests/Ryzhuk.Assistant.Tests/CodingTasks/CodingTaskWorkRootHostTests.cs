using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// Serialises the tests that set the process-wide <c>RYZHUK_ASSISTANT_CODING_WORK_DIR</c>: it runs alone, after the parallel
/// collections, so no other test can observe the temporary value.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CodingWorkDirEnvCollection
{
    public const string Name = "CodingWorkDirEnv";
}

/// <summary>
/// TASK-003c-fix-workroot: how the coding work root is wired into a host. A host on a temp data root must never reach the
/// owner's real work directory (the startup reconcile deletes below it), and an invalid work directory must stop the host
/// from starting instead of letting it run without the coding-task services.
/// </summary>
[Collection(CodingWorkDirEnvCollection.Name)]
public sealed class CodingTaskWorkRootHostTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "rz-ct-workroot-host-" + Guid.NewGuid().ToString("n"));

    private string DataRoot => Path.Combine(_base, "data");

    public void Dispose() => TestDirectories.DeleteRecursive(_base);

    [Fact]
    public async Task Host_WithTempDataRoot_IgnoresTheProcessWorkDirVariable()
    {
        var foreign = Path.Combine(_base, "owner-real-work");
        await using var app = AssistantApiHost.Build([], DataRoot, portOverride: 0);

        using (WithWorkDirVariable(foreign))
        {
            var dataPaths = app.Services.GetRequiredService<AssistantDataPaths>();
            var taskPaths = app.Services.GetRequiredService<CodingTaskPaths>();

            Assert.Equal(DataRoot + "-work", dataPaths.CodingWorkDirectory);
            Assert.Equal(Path.Combine(DataRoot + "-work", "coding-tasks"), taskPaths.Root);
            Assert.False(Directory.Exists(foreign));
        }
    }

    [Fact]
    public async Task Host_WithExplicitWorkRoot_UsesIt()
    {
        var explicitWork = Path.Combine(_base, "explicit-work");
        await using var app = AssistantApiHost.Build([], DataRoot, portOverride: 0, codingWorkRootOverride: explicitWork);

        using (WithWorkDirVariable(Path.Combine(_base, "owner-real-work")))
        {
            Assert.Equal(Path.Combine(explicitWork, "coding-tasks"), app.Services.GetRequiredService<CodingTaskPaths>().Root);
        }
    }

    [Theory]
    [InlineData("equal")]
    [InlineData("inside")]
    public async Task Host_WithInvalidWorkDirectory_FailsToStart_AndCreatesNoCodingTasksDirectory(string kind)
    {
        // Equal to the data directory, and a subfolder of it: the data directory is denied to the agent.
        var work = kind == "equal" ? DataRoot : Path.Combine(DataRoot, "work");
        var codingTasks = Path.Combine(work, "coding-tasks");

        // CodingTaskPaths is a lazy singleton, resolved when the hosted coding-task services are constructed at start:
        // the throw aborts the whole host start (it is not a skipped feature). Build may surface it already.
        var ex = await Record.ExceptionAsync(async () =>
        {
            await using var app = AssistantApiHost.Build([], DataRoot, portOverride: 0, codingWorkRootOverride: work);
            await app.StartAsync();
        });

        Assert.NotNull(ex);
        Assert.Contains(AssistantDataPaths.CodingWorkDirectoryVariable, Flatten(ex), StringComparison.Ordinal);
        Assert.False(Directory.Exists(codingTasks));
        Assert.False(Directory.Exists(Path.Combine(DataRoot, "coding-tasks")));
    }

    private static string Flatten(Exception? ex)
    {
        var text = new System.Text.StringBuilder();
        for (; ex is not null; ex = ex.InnerException)
        {
            text.Append(ex.Message).Append('\n');
        }

        return text.ToString();
    }

    private static EnvironmentVariableScope WithWorkDirVariable(string value) => new(AssistantDataPaths.CodingWorkDirectoryVariable, value);

    private sealed class EnvironmentVariableScope : IDisposable
    {
        private readonly string _name;
        private readonly string? _previous;

        public EnvironmentVariableScope(string name, string value)
        {
            _name = name;
            _previous = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }

        public void Dispose() => Environment.SetEnvironmentVariable(_name, _previous);
    }
}
