using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// .NET's <c>$</c> also matches before a final "\n", so an identifier validated with <c>^...$</c> would accept
/// "valid-id\n". Identifier/path/ref validators must anchor with <c>\z</c>.
/// </summary>
public sealed class TrailingNewlineValidationTests
{
    [Fact]
    public void TaskId_WithTrailingNewline_IsRejected()
    {
        var request = new CodingAgentTaskRequest(
            "valid-id\n",
            Path.GetFullPath(Path.GetTempPath()),
            "Inspect the project structure without modifying files.",
            CodingAgentTaskMode.ReadOnlyInspection,
            TimeSpan.FromMinutes(1),
            8_000);

        Assert.False(CodingAgentTaskRequestValidator.TryValidate(request, out var errorCode));
        Assert.Equal("task_id_invalid", errorCode);
    }

    [Fact]
    public void RepositoryId_WithTrailingNewline_IsRejectedByLoader()
    {
        const string json = """
            {
              "schemaVersion": "1.0",
              "repositories": [
                {
                  "repositoryId": "valid-repo\n",
                  "commands": [
                    { "program": "git", "args": ["status"] }
                  ]
                }
              ]
            }
            """;

        var ex = Assert.Throws<InvalidOperationException>(() => CommandAllowlistLoader.Parse(json));
        Assert.Contains("repositoryId", ex.Message);
    }

    [Fact]
    public void ContainerImage_WithTrailingNewline_IsRejected()
    {
        var digest = new string('a', 64);

        Assert.True(CommandAllowlistLoader.IsValidContainerImage($"sha256:{digest}"));
        Assert.False(CommandAllowlistLoader.IsValidContainerImage($"sha256:{digest}\n"));
    }
}
