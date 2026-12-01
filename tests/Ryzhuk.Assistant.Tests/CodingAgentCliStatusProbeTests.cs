using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class CodingAgentCliStatusProbeTests
{
    [Fact]
    public async Task Claude_probe_reports_available_without_exposing_auth_payload()
    {
        var executor = new FakeExecutor(
            new SafeProcessResult(true, 0, "2.1.50\n", string.Empty, TimeSpan.FromMilliseconds(3), null),
            new SafeProcessResult(true, 0, "{\"loggedIn\":true,\"secret\":\"never-return-this\"}", string.Empty, TimeSpan.FromMilliseconds(3), null));
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FakeLocator());

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Available, status.Availability);
        Assert.Equal("2.1.50", status.Version);
        Assert.DoesNotContain("never-return-this", System.Text.Json.JsonSerializer.Serialize(status));
        Assert.Equal(2, executor.Calls.Count);
        Assert.Equal("--version", string.Join(" ", executor.Calls[0].Arguments));
        Assert.Equal("auth status --json", string.Join(" ", executor.Calls[1].Arguments));
    }

    [Fact]
    public async Task Claude_probe_maps_not_logged_in_to_auth_required()
    {
        var executor = new FakeExecutor(
            new SafeProcessResult(true, 0, "2.1.50", string.Empty, TimeSpan.Zero, null),
            new SafeProcessResult(true, 0, "{\"loggedIn\":false}", string.Empty, TimeSpan.Zero, null));
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FakeLocator());

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.AuthRequired, status.Availability);
        Assert.Null(status.Version);
    }

    [Fact]
    public async Task Malformed_auth_output_is_unsupported_not_exposed()
    {
        var executor = new FakeExecutor(
            new SafeProcessResult(true, 0, "2.1.50", string.Empty, TimeSpan.Zero, null),
            new SafeProcessResult(true, 0, "credential=private-value", string.Empty, TimeSpan.Zero, null));
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FakeLocator());

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Unsupported, status.Availability);
        Assert.DoesNotContain("private-value", System.Text.Json.JsonSerializer.Serialize(status));
    }

    [Fact]
    public async Task Codex_probe_uses_documented_login_status_command()
    {
        var executor = new FakeExecutor(
            new SafeProcessResult(true, 0, "codex-cli 0.1.0", string.Empty, TimeSpan.Zero, null),
            new SafeProcessResult(true, 0, "Logged in using ChatGPT", string.Empty, TimeSpan.Zero, null));
        var adapter = new CodingAgentCliAdapter.OpenAiCodexAdapter(executor, new FakeLocator());

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Available, status.Availability);
        Assert.Equal("codex-cli 0.1.0", status.Version);
        Assert.Equal("login status", string.Join(" ", executor.Calls[1].Arguments));
    }

    private sealed class FakeLocator : ICodingAgentExecutableLocator
    {
        // The adapter runs the real-OS launch policy: on Windows only .exe/.cmd/.bat are launchable.
        public string? Resolve(string executableName) =>
            OperatingSystem.IsWindows() ? @"C:\fake\" + executableName + ".exe" : "/fake/" + executableName;
    }

    private sealed class FakeExecutor(params SafeProcessResult[] results) : ICodingAgentProcessExecutor
    {
        private readonly Queue<SafeProcessResult> _results = new(results);
        public List<(string Executable, IReadOnlyList<string> Arguments)> Calls { get; } = [];

        public Task<SafeProcessResult> RunAsync(
            string executable,
            IReadOnlyList<string> arguments,
            string workingDirectory,
            TimeSpan timeout,
            CancellationToken cancellationToken,
            int maxOutputCharacters,
            string userHomeDirectory,
            string? standardInput = null,
            IReadOnlyDictionary<string, string>? extraEnvironment = null,
            bool requireJob = false)
        {
            Calls.Add((executable, arguments.ToArray()));
            return Task.FromResult(_results.Dequeue());
        }
    }
}
