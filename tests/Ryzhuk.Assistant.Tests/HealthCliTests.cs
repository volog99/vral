using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Health;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK D1: <c>Ryzhuk.Assistant.Host doctor [--json]</c> — exit codes, output shape, no side effects, no token leak.</summary>
public sealed class HealthCliTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ryzhuk-doctor-cli-" + Guid.NewGuid().ToString("N"));

    public HealthCliTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string CreateToken() => new OwnerTokenStore(new AssistantDataPaths(_root)).EnsureToken();

    private static async Task<(int Exit, string Out, string Err)> RunAsync(HealthDoctorOptions options, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = await HealthCli.RunAsync(args, output, error, options);
        return (exit, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task Healthy_system_exits_0_and_prints_an_italian_table()
    {
        CreateToken();

        var (exit, text, err) = await RunAsync(HealthTestSupport.Options(_root));

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, err);
        Assert.Contains("controllo di salute", text, StringComparison.Ordinal);
        Assert.Contains("Esito complessivo: OK", text, StringComparison.Ordinal);
        Assert.Contains("Cartella dati", text, StringComparison.Ordinal);
        Assert.Contains("Ultimo backup", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_warning_exits_1_and_shows_what_to_do()
    {
        CreateToken();

        var (exit, text, _) = await RunAsync(HealthTestSupport.Options(_root, docker: () => false));

        Assert.Equal(1, exit);
        Assert.Contains("Esito complessivo: ATTENZIONE", text, StringComparison.Ordinal);
        Assert.Contains("Cosa fare:", text, StringComparison.Ordinal);
        Assert.Contains("Docker Desktop", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failure_exits_2()
    {
        var missing = Path.Combine(_root, "missing");

        var (exit, text, _) = await RunAsync(HealthTestSupport.Options(missing));

        Assert.Equal(2, exit);
        Assert.Contains("Esito complessivo: PROBLEMA", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HealthStatus.Ok, 0)]
    [InlineData(HealthStatus.Warn, 1)]
    [InlineData(HealthStatus.Unknown, 1)]
    [InlineData(HealthStatus.Fail, 2)]
    public void Exit_code_follows_the_overall_status(HealthStatus overall, int expected) =>
        Assert.Equal(expected, HealthCli.ExitCodeFor(overall));

    [Fact]
    public async Task Json_output_has_the_documented_snake_case_shape()
    {
        CreateToken();

        var (exit, text, _) = await RunAsync(HealthTestSupport.Options(_root, docker: () => false), "--json");

        Assert.Equal(1, exit);
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        Assert.Equal("warn", root.GetProperty("overall").GetString());
        Assert.True(DateTimeOffset.TryParse(root.GetProperty("checked_at_utc").GetString(), out _));
        var checks = root.GetProperty("checks");
        Assert.True(checks.GetArrayLength() >= 10);
        foreach (var check in checks.EnumerateArray())
        {
            Assert.False(string.IsNullOrWhiteSpace(check.GetProperty("id").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(check.GetProperty("title_it").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(check.GetProperty("detail_it").GetString()));
            Assert.Contains(check.GetProperty("status").GetString(), new[] { "ok", "warn", "fail", "unknown" });
        }

        var docker = checks.EnumerateArray().Single(c => c.GetProperty("id").GetString() == "docker");
        Assert.Equal("warn", docker.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(docker.GetProperty("action_it").GetString()));
        var git = checks.EnumerateArray().Single(c => c.GetProperty("id").GetString() == "tool_git");
        Assert.False(git.TryGetProperty("action_it", out _), "a null action must be omitted");
    }

    [Fact]
    public async Task Unknown_arguments_exit_64_and_run_nothing()
    {
        var (exit, text, err) = await RunAsync(HealthTestSupport.Options(_root), "--yaml");

        Assert.Equal(HealthCli.UsageExitCode, exit);
        Assert.Equal(string.Empty, text);
        Assert.Contains("doctor [--json]", err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_token_never_appears_in_table_or_json_output()
    {
        var token = CreateToken();

        var (_, table, tableErr) = await RunAsync(HealthTestSupport.Options(_root));
        var (_, json, jsonErr) = await RunAsync(HealthTestSupport.Options(_root), "--json");

        Assert.DoesNotContain(token, table, StringComparison.Ordinal);
        Assert.DoesNotContain(token, json, StringComparison.Ordinal);
        Assert.DoesNotContain(token, tableErr + jsonErr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_token_is_reported_but_never_created()
    {
        var before = Directory.GetFileSystemEntries(_root);

        var (exit, text, _) = await RunAsync(HealthTestSupport.Options(_root));

        Assert.Equal(2, exit);
        Assert.Contains("serve", text, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_root, "owner.token")));
        Assert.Equal(before, Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public async Task A_missing_data_directory_is_not_created_by_the_cli_options()
    {
        var missing = Path.Combine(_root, "fresh");
        var options = HealthTestSupport.Options(missing);

        var (exit, _, _) = await RunAsync(options, "--json");

        Assert.Equal(2, exit);
        Assert.False(Directory.Exists(missing));
    }
}
