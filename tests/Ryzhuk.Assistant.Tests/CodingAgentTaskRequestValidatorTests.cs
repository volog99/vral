using Ryzhuk.Assistant.Core.CodingAgents;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class CodingAgentTaskRequestValidatorTests
{
    [Fact]
    public void Accepts_bounded_read_only_task()
    {
        var request = ValidRequest();

        Assert.True(CodingAgentTaskRequestValidator.TryValidate(request, out var errorCode));
        Assert.Equal(string.Empty, errorCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("../outside")]
    [InlineData("task with spaces")]
    public void Rejects_invalid_task_ids(string taskId)
    {
        var request = ValidRequest() with { TaskId = taskId };

        Assert.False(CodingAgentTaskRequestValidator.TryValidate(request, out var errorCode));
        Assert.Equal("task_id_invalid", errorCode);
    }

    [Fact]
    public void Rejects_relative_working_directory()
    {
        var request = ValidRequest() with { WorkingDirectory = "relative/path" };

        Assert.False(CodingAgentTaskRequestValidator.TryValidate(request, out var errorCode));
        Assert.Equal("working_directory_must_be_absolute", errorCode);
    }

    [Fact]
    public void Rejects_prompt_over_limit()
    {
        var request = ValidRequest() with
        {
            Prompt = new string('x', CodingAgentTaskRequestValidator.MaxPromptCharacters + 1)
        };

        Assert.False(CodingAgentTaskRequestValidator.TryValidate(request, out var errorCode));
        Assert.Equal("prompt_length_out_of_range", errorCode);
    }

    [Fact]
    public void Rejects_prompt_with_unpaired_surrogate()
    {
        // Built from code points, not theory data: xUnit cannot serialize a lone surrogate for discovery.
        var high = ((char)0xD800).ToString();
        var low = ((char)0xDC00).ToString();
        foreach (var prompt in new[] { "abc" + high + "def", low + " low surrogate first", "ends with a high surrogate " + high })
        {
            Assert.False(CodingAgentTaskRequestValidator.TryValidate(ValidRequest() with { Prompt = prompt }, out var errorCode));
            Assert.Equal("prompt_invalid_text", errorCode);
        }
    }

    [Fact]
    public void Accepts_prompt_with_valid_surrogate_pair()
    {
        var pair = char.ConvertFromUtf32(0x1F600);
        Assert.True(CodingAgentTaskRequestValidator.TryValidate(ValidRequest() with { Prompt = "emoji " + pair + " ok" }, out _));
    }

    [Fact]
    public void Rejects_unbounded_timeout_and_output()
    {
        var tooLong = ValidRequest() with { Timeout = CodingAgentTaskRequestValidator.MaxTimeout + TimeSpan.FromSeconds(1) };
        var tooMuchOutput = ValidRequest() with { MaxOutputCharacters = CodingAgentTaskRequestValidator.MaxOutputCharacters + 1 };

        Assert.False(CodingAgentTaskRequestValidator.TryValidate(tooLong, out var timeoutError));
        Assert.Equal("timeout_out_of_range", timeoutError);
        Assert.False(CodingAgentTaskRequestValidator.TryValidate(tooMuchOutput, out var outputError));
        Assert.Equal("output_limit_out_of_range", outputError);
    }

    [Fact]
    public void Rejects_unknown_task_mode()
    {
        var request = ValidRequest() with { Mode = (CodingAgentTaskMode)999 };

        Assert.False(CodingAgentTaskRequestValidator.TryValidate(request, out var errorCode));
        Assert.Equal("task_mode_unsupported", errorCode);
    }

    private static CodingAgentTaskRequest ValidRequest() => new(
        "task-001",
        Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ryzhuk-assistant-test-worktree")),
        "Inspect the project structure without modifying files.",
        CodingAgentTaskMode.ReadOnlyInspection,
        TimeSpan.FromMinutes(2),
        8_000);
}
