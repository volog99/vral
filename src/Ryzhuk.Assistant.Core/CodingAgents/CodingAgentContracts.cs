namespace Ryzhuk.Assistant.Core.CodingAgents;

/// <summary>Stable provider identity. These are local CLI tools, not direct API clients.</summary>
public enum CodingAgentProvider
{
    ClaudeCode,
    OpenAiCodex
}

/// <summary>Safe, non-secret availability states exposed to the assistant UI.</summary>
public enum CodingAgentAvailability
{
    Available,
    Missing,
    AuthRequired,
    Unsupported,
    Error
}

/// <summary>
/// Sanitized provider status. Never include command output, credential material, raw
/// exception messages, environment values, or authentication file paths in this record.
/// <see cref="AuthMethod"/>, <see cref="ApiProvider"/> and <see cref="SubscriptionType"/> are the only
/// fields taken from <c>claude auth status --json</c>; they are non-identifying, length-bounded and
/// charset-restricted. Account e-mail, org id/name and local directories are never kept.
/// </summary>
public sealed record CodingAgentProviderStatus(
    CodingAgentProvider Provider,
    CodingAgentAvailability Availability,
    string? Version = null,
    string? DetailCode = null,
    string? AuthMethod = null,
    string? ApiProvider = null,
    string? SubscriptionType = null)
{
    public static CodingAgentProviderStatus Missing(CodingAgentProvider provider) =>
        new(provider, CodingAgentAvailability.Missing, DetailCode: "executable_not_found");

    public static CodingAgentProviderStatus AuthRequired(CodingAgentProvider provider) =>
        new(provider, CodingAgentAvailability.AuthRequired, DetailCode: "authentication_required");

    public static CodingAgentProviderStatus Unsupported(CodingAgentProvider provider) =>
        new(provider, CodingAgentAvailability.Unsupported, DetailCode: "required_cli_capability_unavailable");

    /// <summary>Auth output was malformed/unrecognised: never reported as authenticated.</summary>
    public static CodingAgentProviderStatus AuthUnknown(CodingAgentProvider provider) =>
        new(provider, CodingAgentAvailability.Unsupported, DetailCode: "auth_state_unknown");

    public static CodingAgentProviderStatus Error(CodingAgentProvider provider) =>
        new(provider, CodingAgentAvailability.Error, DetailCode: "provider_probe_failed");
}

/// <summary>Request for a bounded task sent to a local coding-agent CLI.</summary>
public sealed record CodingAgentTaskRequest(
    string TaskId,
    string WorkingDirectory,
    string Prompt,
    CodingAgentTaskMode Mode,
    TimeSpan Timeout,
    int MaxOutputCharacters);

public enum CodingAgentTaskMode
{
    ReadOnlyInspection,
    ApprovedCodeChange
}

/// <summary>
/// Sanitized completion envelope. Raw process output is deliberately not part of
/// status reporting; task output must be separately bounded and redacted by the adapter.
/// </summary>
public sealed record CodingAgentTaskResult(
    string TaskId,
    CodingAgentProvider Provider,
    bool Started,
    bool Completed,
    bool Cancelled,
    int? ExitCode,
    string Output,
    string? ErrorCode,
    TimeSpan Duration,
    long? InputTokens = null,
    long? OutputTokens = null,
    decimal? EstimatedCost = null);

/// <summary>
/// Provider-neutral boundary. Implementations must use a known executable, argument
/// arrays, bounded execution, and explicit approval checks; they must never invoke a shell
/// with model-generated command text.
/// </summary>
public interface ICodingAgentProviderAdapter
{
    CodingAgentProvider Provider { get; }

    Task<CodingAgentProviderStatus> GetStatusAsync(CancellationToken cancellationToken);

    Task<CodingAgentTaskResult> RunTaskAsync(
        CodingAgentTaskRequest request,
        CancellationToken cancellationToken);
}
