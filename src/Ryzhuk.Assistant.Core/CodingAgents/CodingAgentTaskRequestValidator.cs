using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.CodingAgents;

/// <summary>
/// Cheap, deterministic input bounds for coding-agent work orders. Adapters must still
/// enforce repository/worktree scope, approvals, process limits, and output redaction.
/// </summary>
public static partial class CodingAgentTaskRequestValidator
{
    public const int MaxTaskIdLength = 64;
    public const int MaxPromptCharacters = 20_000;
    public const int MaxOutputCharacters = 100_000;
    public static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(15);

    // Every error code TryValidate can return. Public so that callers mapping codes elsewhere (the HTTP layer) can be
    // checked against this list by a drift test instead of duplicating it silently.
    public const string RequestMissing = "request_missing";
    public const string TaskIdInvalid = "task_id_invalid";
    public const string WorkingDirectoryMustBeAbsolute = "working_directory_must_be_absolute";
    public const string PromptLengthOutOfRange = "prompt_length_out_of_range";
    public const string PromptInvalidText = "prompt_invalid_text";
    public const string TimeoutOutOfRange = "timeout_out_of_range";
    public const string OutputLimitOutOfRange = "output_limit_out_of_range";
    public const string TaskModeUnsupported = "task_mode_unsupported";

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex TaskIdPattern();

    public static bool TryValidate(CodingAgentTaskRequest? request, out string errorCode)
    {
        errorCode = string.Empty;

        if (request is null)
            return Fail(RequestMissing, out errorCode);

        if (string.IsNullOrWhiteSpace(request.TaskId) ||
            request.TaskId.Length > MaxTaskIdLength ||
            !TaskIdPattern().IsMatch(request.TaskId))
            return Fail(TaskIdInvalid, out errorCode);

        if (string.IsNullOrWhiteSpace(request.WorkingDirectory) ||
            !Path.IsPathFullyQualified(request.WorkingDirectory))
            return Fail(WorkingDirectoryMustBeAbsolute, out errorCode);

        if (string.IsNullOrWhiteSpace(request.Prompt) ||
            request.Prompt.Length > MaxPromptCharacters)
            return Fail(PromptLengthOutOfRange, out errorCode);

        // A lone surrogate cannot be encoded as UTF-8 (stdin, hashing): reject it up front instead of failing later.
        if (HasUnpairedSurrogate(request.Prompt))
            return Fail(PromptInvalidText, out errorCode);

        if (request.Timeout <= TimeSpan.Zero || request.Timeout > MaxTimeout)
            return Fail(TimeoutOutOfRange, out errorCode);

        if (request.MaxOutputCharacters <= 0 ||
            request.MaxOutputCharacters > MaxOutputCharacters)
            return Fail(OutputLimitOutOfRange, out errorCode);

        if (!Enum.IsDefined(request.Mode))
            return Fail(TaskModeUnsupported, out errorCode);

        return true;
    }

    private static bool HasUnpairedSurrogate(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
                continue;
            }

            if (char.IsSurrogate(text[i]))
                return true;
        }

        return false;
    }

    private static bool Fail(string code, out string errorCode)
    {
        errorCode = code;
        return false;
    }
}
