using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Backup;
using Ryzhuk.Assistant.Core.Health;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-032a: the <c>backup</c> command line (exit codes 0/1/64, JSON output, passphrase handling) and the health-doctor wiring.</summary>
[Trait("Category", "Slow")]
public sealed class BackupCliTests : IDisposable
{
    private const string Sentinel = "SENTINEL-pass-phrase-9f3a1c7e";

    private readonly BackupWorkspace _ws = new();

    public void Dispose() => _ws.Dispose();

    private (int Exit, string Out, string Err) RunWith(string? env, Func<bool, string?>? prompt, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = BackupCli.Run(
            args,
            output,
            error,
            _ws.Data,
            name => name == BackupCli.PassphraseVariable ? env : null,
            prompt,
            new BackupService(_ws.Options()));
        return (exit, output.ToString(), error.ToString());
    }

    private (int Exit, string Out, string Err) Run(params string[] args) => RunWith(Sentinel, null, args);

    private string CreateBackup() => JsonDocument.Parse(Run("create", "--to", _ws.Target, "--json").Out).RootElement.GetProperty("path").GetString()!;

    [Fact]
    public void Create_verify_and_restore_succeed_with_json_output()
    {
        _ws.Populate();

        var created = Run("create", "--to", _ws.Target, "--json");
        Assert.Equal(0, created.Exit);
        var createdJson = JsonDocument.Parse(created.Out).RootElement;
        Assert.True(createdJson.GetProperty("ok").GetBoolean());
        var path = createdJson.GetProperty("path").GetString()!;
        Assert.True(File.Exists(path));

        var verified = Run("verify", path, "--json");
        Assert.Equal(0, verified.Exit);
        Assert.Equal(createdJson.GetProperty("files").GetInt32(), JsonDocument.Parse(verified.Out).RootElement.GetProperty("files").GetInt32());

        var restored = Run("restore", path, "--into", _ws.Restored, "--json");
        Assert.Equal(0, restored.Exit);
        Assert.True(File.Exists(Path.Combine(_ws.Restored, "retention.json")));
        Assert.Empty(created.Err + verified.Err + restored.Err);
    }

    [Fact]
    public void Text_output_names_the_result()
    {
        _ws.Populate();

        var created = Run("create", "--to", _ws.Target);

        Assert.Equal(0, created.Exit);
        Assert.Contains("Backup creato", created.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void The_passphrase_never_appears_in_any_output_even_on_failures()
    {
        _ws.Populate();
        var path = CreateBackup();
        var wrong = "WRONG-pass-phrase-sentinel-31337";
        var all = new List<(int Exit, string Out, string Err)>
        {
            Run("create", "--to", _ws.Target),
            Run("create", "--to", _ws.Target, "--json"),
            Run("verify", path),
            Run("verify", path, "--json"),
            RunWith(wrong, null, "verify", path),
            RunWith(wrong, null, "verify", path, "--json"),
            RunWith(wrong, null, "restore", path, "--into", _ws.Restored),
            Run("create", "--to", Path.Combine(_ws.Data, "inside"), "--json"),
            Run("create", "--to"),
            Run("bogus", Sentinel, "--passphrase", Sentinel),
            Run("restore", path, "--into", _ws.Restored, "--json"),
            Run("restore", path, "--into", _ws.Restored, "--json"),
        };

        foreach (var (_, stdout, stderr) in all)
        {
            Assert.DoesNotContain(Sentinel, stdout + stderr, StringComparison.Ordinal);
            Assert.DoesNotContain(wrong, stdout + stderr, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(Sentinel, File.ReadAllText(path, System.Text.Encoding.Latin1), StringComparison.Ordinal);
    }

    [Fact]
    public void A_wrong_passphrase_exits_1_and_creates_nothing()
    {
        _ws.Populate();
        var path = CreateBackup();

        var verify = RunWith("wrong passphrase value", null, "verify", path, "--json");
        var restore = RunWith("wrong passphrase value", null, "restore", path, "--into", _ws.Restored, "--json");

        Assert.Equal(1, verify.Exit);
        Assert.Equal(1, restore.Exit);
        Assert.False(JsonDocument.Parse(restore.Out).RootElement.GetProperty("ok").GetBoolean());
        Assert.False(Directory.Exists(_ws.Restored));
        Assert.Empty(Directory.GetFileSystemEntries(_ws.Area));
    }

    [Fact]
    public void A_tampered_file_exits_1()
    {
        _ws.Populate();
        var path = CreateBackup();
        var bytes = File.ReadAllBytes(path);
        bytes[200] ^= 0x01;
        File.WriteAllBytes(path, bytes);

        Assert.Equal(1, Run("verify", path).Exit);
        Assert.Equal(1, Run("restore", path, "--into", _ws.Restored).Exit);
        Assert.False(Directory.Exists(_ws.Restored));
    }

    [Fact]
    public void Preconditions_exit_64()
    {
        _ws.Populate();
        var path = CreateBackup();
        Directory.CreateDirectory(_ws.Restored);
        File.WriteAllText(Path.Combine(_ws.Restored, "x.txt"), "x");

        Assert.Equal(64, Run("create", "--to", Path.Combine(_ws.Data, "backups")).Exit);
        Assert.Equal(64, Run("restore", path, "--into", _ws.Restored).Exit);
        Assert.Equal(64, RunWith("short", null, "create", "--to", _ws.Target).Exit);
        Assert.Equal(64, RunWith("short", null, "verify", path).Exit);
        Assert.Equal(64, RunWith("short", null, "restore", path, "--into", Path.Combine(_ws.Area, "other")).Exit);
        Assert.Equal(64, RunWith(null, null, "verify", path).Exit);
        Assert.Equal(64, RunWith(string.Empty, null, "verify", path).Exit);
        Assert.Equal(64, Run("verify", Path.Combine(_ws.Target, "missing.rzb")).Exit);
        Assert.Equal(["x.txt"], Directory.GetFileSystemEntries(_ws.Restored).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("create")]
    [InlineData("create", "--to")]
    [InlineData("create", "--to", "a", "--into", "b")]
    [InlineData("create", "--to", "a", "extra")]
    [InlineData("verify")]
    [InlineData("verify", "a", "b")]
    [InlineData("restore", "a")]
    [InlineData("restore", "a", "--to", "b")]
    [InlineData("restore", "--into", "b")]
    [InlineData("delete", "a")]
    [InlineData("verify", "a", "--passphrase", "x")]
    public void A_bad_command_line_exits_64_and_prints_the_usage(params string[] args)
    {
        var result = Run(args);

        Assert.Equal(64, result.Exit);
        Assert.Contains("Uso:", result.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void The_passphrase_falls_back_to_the_interactive_prompt_and_asks_for_confirmation_only_on_create()
    {
        _ws.Populate();
        var asked = new List<bool>();
        string? Prompt(bool confirm)
        {
            asked.Add(confirm);
            return Sentinel;
        }

        var created = RunWith(null, Prompt, "create", "--to", _ws.Target, "--json");
        var path = JsonDocument.Parse(created.Out).RootElement.GetProperty("path").GetString()!;
        var verified = RunWith(null, Prompt, "verify", path);

        Assert.Equal(0, created.Exit);
        Assert.Equal(0, verified.Exit);
        Assert.Equal([true, false], asked);
        Assert.Equal(64, RunWith(null, _ => null, "verify", path).Exit);
    }

    [Fact]
    public void The_environment_variable_wins_over_the_prompt()
    {
        _ws.Populate();
        var prompted = false;

        var created = RunWith(Sentinel, _ => { prompted = true; return "never used passphrase"; }, "create", "--to", _ws.Target);

        Assert.Equal(0, created.Exit);
        Assert.False(prompted);
    }

    [Fact]
    public async Task The_health_doctor_reports_the_last_backup_after_create()
    {
        _ws.Populate();
        var before = HealthDoctorOptions.ForCli(_ws.Data, 5599, null).LastBackupProbe();
        Assert.Null(before);
        Assert.Equal(0, Run("create", "--to", _ws.Target).Exit);

        var probe = HealthDoctorOptions.ForCli(_ws.Data, 5599, null).LastBackupProbe;
        Assert.Equal(BackupWorkspace.Now, probe());

        var fresh = await new HealthDoctor(HealthTestSupport.Options(_ws.Data, lastBackup: probe)).RunAsync();
        Assert.Equal(HealthStatus.Ok, Assert.Single(fresh.Checks, c => c.Id == "backup").Status);

        var clock = new HealthTestSupport.MutableClock(BackupWorkspace.Now.AddDays(8));
        var stale = await new HealthDoctor(HealthTestSupport.Options(_ws.Data, lastBackup: probe, clock: clock)).RunAsync();
        Assert.Equal(HealthStatus.Warn, Assert.Single(stale.Checks, c => c.Id == "backup").Status);
    }
}
