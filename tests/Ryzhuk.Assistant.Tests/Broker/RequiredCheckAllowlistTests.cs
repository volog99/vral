using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Core.Broker;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// TASK-009: the optional assistant-local <c>id</c> of an allowlist command (the name a coding task's required check refers
/// to) and how an id resolves to a usable check. Only a literal, container-sandboxed entry without network qualifies.
/// </summary>
public sealed class RequiredCheckAllowlistTests
{
    private const string Digest = "sha256:1111111111111111111111111111111111111111111111111111111111111111";

    private static JsonObject Repo(string id, params JsonObject[] commands) => new()
    {
        ["repositoryId"] = id,
        ["containerImage"] = "mcr.example/sdk:10@" + Digest,
        ["commands"] = new JsonArray(commands.Select(c => (JsonNode?)c).ToArray()),
    };

    private static JsonObject Command(string? id, params string[] args)
    {
        var command = new JsonObject { ["program"] = "dotnet", ["args"] = new JsonArray(args.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()), ["sandbox"] = "container" };
        if (id is not null)
        {
            command["id"] = id;
        }

        return command;
    }

    private static CommandAllowlistConfig Parse(params JsonObject[] repositories) =>
        CommandAllowlistLoader.Parse(new JsonObject
        {
            ["schemaVersion"] = CommandAllowlistLoader.CurrentSchemaVersion,
            ["repositories"] = new JsonArray(repositories.Select(r => (JsonNode?)r).ToArray()),
        }.ToJsonString());

    private static CommandAllowlistRepository Repository(params CommandAllowlistEntry[] commands) =>
        new() { RepositoryId = "r", ContainerImage = "mcr.example/sdk:10@" + Digest, Commands = commands };

    private static CommandAllowlistEntry Entry(string? id, string? sandbox = "container", string? network = null, params string[] args) =>
        new() { Id = id, Program = "dotnet", Args = args.Length == 0 ? ["test"] : args, Sandbox = sandbox, Network = network };

    // ---------------------------------------------------------------- loader

    [Fact]
    public void Loader_AcceptsAnOptionalId_WithoutChangingTheSchemaVersion()
    {
        var config = Parse(Repo("a", Command("unit-tests", "test"), Command(null, "build")));

        var commands = Assert.Single(config.Repositories).Commands;
        Assert.Equal("unit-tests", commands[0].Id);
        Assert.Null(commands[1].Id);
        Assert.Equal("1.3", CommandAllowlistLoader.CurrentSchemaVersion);
    }

    [Theory]
    [InlineData("Unit-Tests")]
    [InlineData("unit tests")]
    [InlineData("dotnet test")]
    [InlineData("-leading-dash")]
    [InlineData("")]
    public void Loader_RejectsAnIdThatIsNotACheckId(string id)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Parse(Repo("a", Command(id, "test"))));

        Assert.Contains("'id' non valido", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Loader_RejectsADuplicateIdWithinARepository()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Parse(Repo("a", Command("same", "test"), Command("same", "build"))));

        Assert.Contains("duplicato", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Loader_AllowsTheSameIdInDifferentRepositories()
    {
        var config = Parse(Repo("a", Command("unit-tests", "test")), Repo("b", Command("unit-tests", "test")));

        Assert.Equal(2, config.Repositories.Count);
    }

    // ---------------------------------------------------------------- resolver

    [Fact]
    public void Resolver_LiteralSandboxedEntryWithoutNetwork_IsResolved()
    {
        var entry = Entry("unit-tests", args: ["test", "--no-build"]);

        var resolution = RequiredCheckResolver.Resolve(Repository(entry), "unit-tests", out var resolved);

        Assert.Equal(RequiredCheckResolution.Resolved, resolution);
        Assert.Same(entry, resolved);
    }

    [Fact]
    public void Resolver_UnknownId_IsUnknown_AndEntriesWithoutAnIdNeverMatch()
    {
        var repository = Repository(Entry(null), Entry("other"));

        Assert.Equal(RequiredCheckResolution.Unknown, RequiredCheckResolver.Resolve(repository, "unit-tests", out var entry));
        Assert.Null(entry);
        Assert.Equal(RequiredCheckResolution.Unknown, RequiredCheckResolver.Resolve(repository, "", out _));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("host", null)]
    [InlineData("container", "install")]
    public void Resolver_HostOrNetworkInstallEntry_IsNotSandboxed(string? sandbox, string? network)
    {
        var resolution = RequiredCheckResolver.Resolve(Repository(Entry("c", sandbox, network)), "c", out var entry);

        Assert.Equal(RequiredCheckResolution.NotSandboxed, resolution);
        Assert.Null(entry);
    }

    [Fact]
    public void Resolver_RepositoryWithoutAContainerImage_IsNotSandboxed()
    {
        var repository = new CommandAllowlistRepository { RepositoryId = "r", Commands = [Entry("c")] };

        Assert.Equal(RequiredCheckResolution.NotSandboxed, RequiredCheckResolver.Resolve(repository, "c", out _));
    }

    [Theory]
    [InlineData("<value>")]
    [InlineData("<path>")]
    [InlineData("<enum:a|b>")]
    [InlineData("<anything-else>")]
    public void Resolver_PlaceholderArgument_IsNotLiteral(string placeholder)
    {
        var resolution = RequiredCheckResolver.Resolve(Repository(Entry("c", args: ["test", placeholder])), "c", out var entry);

        Assert.Equal(RequiredCheckResolution.NotLiteral, resolution);
        Assert.Null(entry);
    }

    // ---------------------------------------------------------------- execute exactly the resolved entry

    private static CommandAllowlistEntry WithServices(CommandAllowlistEntry entry, string service) =>
        new() { Id = entry.Id, Program = entry.Program, Args = entry.Args, Sandbox = entry.Sandbox, Services = [service] };

    private static bool IsAllowed(CommandAllowlistRepository repository, string? entryId, IReadOnlyList<string> args, out CommandAllowlistEntry? matched) =>
        CommandAllowlistMatcher.IsAllowed(repository, "dotnet", args, Path.GetTempPath(), entryId, out _, out _, out _, out matched);

    [Fact]
    public void Matcher_WithoutAnEntryId_TheFirstEntryWithTheSameCommandLineAdmitsIt()
    {
        var repository = Repository(WithServices(Entry(null), "db-a"), WithServices(Entry("c"), "db-b"));

        Assert.True(IsAllowed(repository, entryId: null, ["test"], out var matched));
        Assert.Equal(["db-a"], matched!.Services);
    }

    [Fact]
    public void Matcher_WithAnEntryId_TwoEntriesWithTheSameCommandLine_TheResolvedOneIsUsed()
    {
        var repository = Repository(WithServices(Entry(null), "db-a"), WithServices(Entry("c"), "db-b"), WithServices(Entry("d"), "db-c"));

        Assert.True(IsAllowed(repository, "c", ["test"], out var matched));
        Assert.Equal("c", matched!.Id);
        Assert.Equal(["db-b"], matched.Services);
        Assert.True(IsAllowed(repository, "d", ["test"], out matched));
        Assert.Equal(["db-c"], matched!.Services);
    }

    [Fact]
    public void Matcher_WithAnEntryId_UnknownIdIsDenied_EvenWhenAnotherEntryMatchesTheCommandLine()
    {
        var repository = Repository(Entry(null), Entry("c"));

        Assert.False(IsAllowed(repository, "missing", ["test"], out var matched));
        Assert.Null(matched);
    }

    [Fact]
    public void Matcher_WithAnEntryId_CommandLineDifferentFromThatEntry_IsDenied_EvenWhenAnotherEntryAdmitsIt()
    {
        var repository = Repository(Entry(null, args: ["build"]), Entry("c", args: ["test"]));

        Assert.True(IsAllowed(repository, entryId: null, ["build"], out _));
        Assert.False(IsAllowed(repository, "c", ["build"], out var matched));
        Assert.Null(matched);
    }

    [Fact]
    public void Matcher_WithAnEntryId_PatternEntryDoesNotAdmitOtherArguments()
    {
        // An id pins the exact literal command line: a placeholder pattern would admit arguments nobody approved.
        var repository = Repository(Entry("c", args: ["test", "<value>"]));

        Assert.False(IsAllowed(repository, "c", ["test", "--anything"], out _));
    }
}
