using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Tests.Tray;

/// <summary>
/// USE1a: the one-click scripts run for real in a child PowerShell (Windows PowerShell or pwsh), always with temp data/port/app dirs.
/// Dry runs must be side-effect free; the stop script must refuse every process that is not our published host.
/// </summary>
[Trait("Category", "Slow")]
public sealed class Use1aScriptsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-use1a-" + Guid.NewGuid().ToString("n"));
    private readonly string _data;
    private readonly string _app;
    private readonly string _missions;
    private readonly List<Process> _children = [];

    public Use1aScriptsTests()
    {
        _data = Path.Combine(_root, "data");
        _app = Path.Combine(_root, "app");
        _missions = Path.Combine(_root, "missions");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        foreach (var child in _children)
        {
            try
            {
                if (!child.HasExited)
                {
                    child.Kill(entireProcessTree: true);
                    child.WaitForExit(5000);
                }
            }
            catch (InvalidOperationException)
            {
            }
            finally
            {
                child.Dispose();
            }
        }

        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string? FindShell() => FindOnPath(OperatingSystem.IsWindows() ? ["powershell.exe", "pwsh.exe"] : ["pwsh"]);

    private static string? FindOnPath(string[] names)
    {
        foreach (var name in names)
        {
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(dir, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static string ScriptPath(string name)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "scripts", name)))
        {
            dir = Path.GetDirectoryName(dir);
        }

        return dir is null ? throw new FileNotFoundException(name) : Path.Combine(dir, "scripts", name);
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed record Run(int ExitCode, string Output);

    private Task<Run> RunScriptAsync(string script, params string[] args) => RunScriptAtAsync(ScriptPath(script), null, args);

    private async Task<Run> RunScriptAtAsync(string scriptPath, IReadOnlyDictionary<string, string>? env, params string[] args)
    {
        var shell = FindShell()!;
        var psi = new ProcessStartInfo(shell)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", scriptPath }.Concat(args))
        {
            psi.ArgumentList.Add(a);
        }

        // Never the real data dir: every variable the host reads points into the temp root.
        psi.Environment["RYZHUK_ASSISTANT_DATA"] = _data;
        psi.Environment["RYZHUK_ASSISTANT_PORT"] = FreePort().ToString(System.Globalization.CultureInfo.InvariantCulture);
        psi.Environment["RYZHUK_ASSISTANT_MISSIONS_DIR"] = _missions;
        foreach (var (key, value) in env ?? new Dictionary<string, string>())
        {
            psi.Environment[key] = value;
        }

        using var process = Process.Start(psi)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
        return new Run(process.ExitCode, await stdout + await stderr);
    }

    private static void SkipUnlessWindowsShell() =>
        Skip.IfNot(OperatingSystem.IsWindows() && FindShell() is not null, "needs Windows PowerShell");

    [SkippableFact]
    public async Task Use1a_start_script_whatif_exits_zero_prints_every_step_and_changes_nothing()
    {
        SkipUnlessWindowsShell();
        var port = FreePort();

        var run = await RunScriptAsync("start-assistant.ps1", "-WhatIf", "-Port", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "-DataDir", _data, "-AppDir", _app);

        Assert.True(run.ExitCode == 0, run.Output);
        for (var step = 1; step <= 6; step++)
        {
            Assert.Contains($"[WhatIf] {step}/6", run.Output);
        }

        Assert.Contains("ollama", run.Output);
        Assert.Contains("publish", run.Output);
        Assert.Contains(port.ToString(System.Globalization.CultureInfo.InvariantCulture), run.Output);
        Assert.False(Directory.Exists(_app), "dry run must not create the app folder");
        Assert.False(Directory.Exists(_data), "dry run must not create the data folder");
        Assert.False(Directory.Exists(_missions));
    }

    [SkippableFact]
    public async Task Use1a_start_script_whatif_never_prints_a_token_or_login_code()
    {
        SkipUnlessWindowsShell();

        var run = await RunScriptAsync("start-assistant.ps1", "-WhatIf", "-DataDir", _data, "-AppDir", _app);

        Assert.Equal(0, run.ExitCode);
        Assert.DoesNotContain("code=", run.Output);
        Assert.DoesNotContain("Bearer", run.Output);
    }

    [SkippableTheory]
    [InlineData("-Port", "abc")]
    [InlineData("-Port", "0")]
    [InlineData("-Port", "65536")]
    [InlineData("-Port", "8802; calc")]
    public async Task Use1a_start_script_rejects_a_bad_port_before_doing_anything(string name, string value)
    {
        SkipUnlessWindowsShell();

        var run = await RunScriptAsync("start-assistant.ps1", "-WhatIf", name, value, "-AppDir", _app);

        Assert.NotEqual(0, run.ExitCode);
        Assert.False(Directory.Exists(_app));
    }

    [SkippableFact]
    public async Task Use1a_start_script_treats_hostile_paths_as_plain_data()
    {
        SkipUnlessWindowsShell();
        var marker = Path.Combine(_root, "pwned.txt");
        var hostile = _data + "'; New-Item -ItemType File -Path '" + marker + "'; '";

        var run = await RunScriptAsync("start-assistant.ps1", "-WhatIf", "-DataDir", hostile, "-AppDir", _app);

        Assert.False(File.Exists(marker), run.Output);
    }

    [SkippableFact]
    public async Task Use1a_stop_script_whatif_exits_zero_prints_steps_and_stops_nothing()
    {
        SkipUnlessWindowsShell();
        var child = SpawnFakeHost();
        var pidFile = Path.Combine(_app, "host.pid");
        File.WriteAllText(pidFile, PidFileContent(child));

        var run = await RunScriptAsync("stop-assistant.ps1", "-WhatIf", "-AppDir", _app);

        Assert.True(run.ExitCode == 0, run.Output);
        for (var step = 1; step <= 3; step++)
        {
            Assert.Contains($"[WhatIf] {step}/3", run.Output);
        }

        Assert.False(child.HasExited);
        Assert.True(File.Exists(pidFile), "dry run must keep the pid file");
    }

    [SkippableFact]
    public async Task Use1a_stop_script_stops_exactly_our_published_host_and_removes_the_pid_file()
    {
        SkipUnlessWindowsShell();
        var host = SpawnFakeHost();
        var bystander = SpawnSleeper();
        var pidFile = Path.Combine(_app, "host.pid");
        File.WriteAllText(pidFile, PidFileContent(host));

        var run = await RunScriptAsync("stop-assistant.ps1", "-AppDir", _app);

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.True(host.HasExited);
        Assert.False(bystander.HasExited, "only the recorded pid may be stopped");
        Assert.False(File.Exists(pidFile));
    }

    [SkippableFact]
    public async Task Use1a_stop_script_refuses_a_recycled_pid_whose_start_time_differs()
    {
        SkipUnlessWindowsShell();
        var host = SpawnFakeHost();
        var pidFile = Path.Combine(_app, "host.pid");
        File.WriteAllText(pidFile, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{host.Id};{host.StartTime.ToUniversalTime().AddHours(-3).Ticks}"));

        var run = await RunScriptAsync("stop-assistant.ps1", "-AppDir", _app);

        Assert.NotEqual(0, run.ExitCode);
        Assert.False(host.HasExited, run.Output);
        Assert.True(File.Exists(pidFile));
    }

    [SkippableFact]
    public async Task Use1a_stop_script_whatif_without_pid_file_still_exits_zero()
    {
        SkipUnlessWindowsShell();

        var run = await RunScriptAsync("stop-assistant.ps1", "-WhatIf", "-AppDir", _app);

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.False(Directory.Exists(_app));
    }

    [SkippableFact]
    public async Task Use1a_stop_script_refuses_a_pid_that_is_not_our_published_host()
    {
        SkipUnlessWindowsShell();
        var child = SpawnSleeper();
        Directory.CreateDirectory(_app);
        File.WriteAllText(Path.Combine(_app, "host.pid"), PidFileContent(child));

        var run = await RunScriptAsync("stop-assistant.ps1", "-AppDir", _app);

        Assert.NotEqual(0, run.ExitCode);
        Assert.False(child.HasExited, "a foreign process must never be stopped: " + run.Output);
    }

    [SkippableTheory]
    [InlineData("1")]
    [InlineData("0;0")]
    [InlineData("abc;def")]
    [InlineData("-1;5")]
    [InlineData("4;5; calc")]
    [InlineData("")]
    [InlineData("99999999999999999999;1")]
    public async Task Use1a_stop_script_ignores_a_malformed_pid_file_without_killing_anything(string content)
    {
        SkipUnlessWindowsShell();
        var bystander = SpawnSleeper();
        Directory.CreateDirectory(_app);
        File.WriteAllText(Path.Combine(_app, "host.pid"), content);

        var run = await RunScriptAsync("stop-assistant.ps1", "-AppDir", _app);

        Assert.False(bystander.HasExited, run.Output);
        Assert.NotEqual(0, run.ExitCode);
    }

    [SkippableFact]
    public async Task Use1a_stop_script_removes_a_stale_pid_file_and_exits_zero()
    {
        SkipUnlessWindowsShell();
        var child = SpawnSleeper();
        var content = PidFileContent(child);
        child.Kill();
        await child.WaitForExitAsync();
        Directory.CreateDirectory(_app);
        var pidFile = Path.Combine(_app, "host.pid");
        File.WriteAllText(pidFile, content);

        var run = await RunScriptAsync("stop-assistant.ps1", "-AppDir", _app);

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.False(File.Exists(pidFile));
    }

    [SkippableFact]
    public async Task Use1a_install_shortcut_whatif_creates_nothing()
    {
        SkipUnlessWindowsShell();
        var dir = Path.Combine(_root, "desk");
        Directory.CreateDirectory(dir);

        SeedPublishedScripts("abc12345");

        var run = await RunScriptAsync("install-shortcut.ps1", "-WhatIf", "-Path", dir, "-AppDir", _app);

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Empty(Directory.GetFiles(dir));
    }

    [SkippableFact]
    public async Task Use1a_install_shortcut_is_idempotent_and_targets_the_hidden_start_script()
    {
        SkipUnlessWindowsShell();
        var dir = Path.Combine(_root, "desk");
        Directory.CreateDirectory(dir);

        SeedPublishedScripts("abc12345");

        var first = await RunScriptAsync("install-shortcut.ps1", "-Path", dir, "-AppDir", _app);
        var second = await RunScriptAsync("install-shortcut.ps1", "-Path", dir, "-AppDir", _app);

        Assert.True(first.ExitCode == 0, first.Output);
        Assert.True(second.ExitCode == 0, second.Output);
        var link = Assert.Single(Directory.GetFiles(dir));
        Assert.Equal("Ryzhuk Assistant.lnk", Path.GetFileName(link));
        var inspect = await InspectShortcutAsync(link);
        Assert.Contains("powershell.exe", inspect, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("-NoProfile", inspect);
        Assert.Contains("-WindowStyle Hidden", inspect);
        Assert.Contains("start-assistant.ps1", inspect);
    }

    [SkippableFact]
    public async Task Use1a_install_shortcut_points_at_the_published_script_copy_not_the_editable_checkout()
    {
        SkipUnlessWindowsShell();
        var dir = Path.Combine(_root, "desk");
        Directory.CreateDirectory(dir);
        var published = SeedPublishedScripts("abc12345");

        var run = await RunScriptAsync("install-shortcut.ps1", "-Path", dir, "-AppDir", _app);

        Assert.True(run.ExitCode == 0, run.Output);
        var inspect = await InspectShortcutAsync(Path.Combine(dir, "Ryzhuk Assistant.lnk"));
        Assert.Contains(published, inspect, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Path.GetDirectoryName(ScriptPath("install-shortcut.ps1"))!, inspect, StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public async Task Use1a_install_shortcut_refuses_modified_checkout_scripts_when_nothing_is_published()
    {
        SkipUnlessWindowsShell();
        SkipUnlessGit();
        var repo = MakeRepo();
        File.AppendAllText(Path.Combine(repo, "scripts", "start-assistant.ps1"), "\r\n# local edit\r\n");
        var dir = Path.Combine(_root, "desk");
        Directory.CreateDirectory(dir);

        var run = await RunScriptAtAsync(Path.Combine(repo, "scripts", "install-shortcut.ps1"), IsolatedEnv(), "-Path", dir, "-AppDir", _app);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Empty(Directory.GetFiles(dir));
    }

    [SkippableFact]
    public async Task Use1a_install_shortcut_accepts_the_checkout_scripts_when_clean_and_nothing_is_published()
    {
        SkipUnlessWindowsShell();
        SkipUnlessGit();
        var repo = MakeRepo();
        var dir = Path.Combine(_root, "desk");
        Directory.CreateDirectory(dir);

        var run = await RunScriptAtAsync(Path.Combine(repo, "scripts", "install-shortcut.ps1"), IsolatedEnv(), "-Path", dir, "-AppDir", _app);

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Single(Directory.GetFiles(dir));
    }

    [SkippableFact]
    public async Task Use1a_start_script_publishes_a_clean_export_of_main_never_the_dirty_checkout()
    {
        SkipUnlessWindowsShell();
        SkipUnlessGit();
        var repo = MakeRepo();
        var log = Path.Combine(_root, "publish.log");
        var bin = Path.Combine(_root, "fakebin");
        Directory.CreateDirectory(bin);
        File.WriteAllText(
            Path.Combine(bin, "dotnet.cmd"),
            "@echo off\r\necho %~2>>\"%RZ_PUBLISH_LOG%\"\r\nxcopy /E /I /Y /Q \"%~2\" \"%~6\" >nul\r\ncopy /Y \"%~2\\..\\..\\Directory.Build.props\" \"%~6\\Directory.Build.props\" >nul\r\nexit /b 0\r\n");
        // Dirty checkout: edited source, edited build props, edited script, untracked file.
        File.WriteAllText(Path.Combine(repo, "src", "Ryzhuk.Assistant.Host", "Program.cs"), "DIRTY-host");
        File.WriteAllText(Path.Combine(repo, "Directory.Build.props"), "DIRTY-props");
        File.WriteAllText(Path.Combine(repo, "scripts", "stop-assistant.ps1"), "# DIRTY-stop");
        File.WriteAllText(Path.Combine(repo, "src", "Ryzhuk.Assistant.Host", "evil.cs"), "untracked");
        var env = IsolatedEnv(bin);
        env["RZ_PUBLISH_LOG"] = log;

        var run = await RunScriptAtAsync(Path.Combine(repo, "scripts", "start-assistant.ps1"), env, "-Port", FreePort().ToString(System.Globalization.CultureInfo.InvariantCulture), "-DataDir", _data, "-AppDir", _app);

        Assert.Contains("pubblicato in", run.Output);
        var pub = Assert.Single(Directory.GetDirectories(_app), d => File.Exists(Path.Combine(d, ".published")));
        Assert.Equal("committed-host", File.ReadAllText(Path.Combine(pub, "host", "Program.cs")));
        Assert.Equal("committed-props", File.ReadAllText(Path.Combine(pub, "host", "Directory.Build.props")));
        Assert.False(File.Exists(Path.Combine(pub, "host", "evil.cs")));
        Assert.Equal("# committed-stop", File.ReadAllText(Path.Combine(pub, "scripts", "stop-assistant.ps1")).Trim());
        Assert.True(File.Exists(Path.Combine(pub, "scripts", "start-assistant.ps1")));
        foreach (var line in File.ReadAllLines(log).Where(l => l.Length > 0))
        {
            Assert.False(line.StartsWith(repo, StringComparison.OrdinalIgnoreCase), "publish source must not be the checkout: " + line);
        }

        // The temporary export is gone: only the publication and the logs remain.
        Assert.DoesNotContain(Directory.GetDirectories(_app), d => !d.Equals(pub, StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(d).Equals("logs", StringComparison.OrdinalIgnoreCase));
    }

    [SkippableFact]
    public async Task Use1a_start_script_does_not_send_the_owner_token_to_a_foreign_listener()
    {
        SkipUnlessWindowsShell();
        SkipUnlessGit();
        var repo = MakeRepo();
        SeedPublicationForRepo(repo);
        WriteOwnerToken();
        var port = FreePort();
        // Plain TcpListener (HttpListener would be owned by the kernel's http.sys, not by this process).
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        var loginRequests = 0;
        var serve = Task.Run(async () =>
        {
            while (true)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(); } catch (Exception) { return; }
                using (client)
                {
                    var stream = client.GetStream();
                    var buffer = new byte[8192];
                    var read = await stream.ReadAsync(buffer);
                    var post = Encoding.ASCII.GetString(buffer, 0, read).StartsWith("POST", StringComparison.Ordinal);
                    if (post)
                    {
                        Interlocked.Increment(ref loginRequests);
                    }

                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(post ? "403 Forbidden" : "200 OK")}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
                }
            }
        });

        var run = await RunScriptAtAsync(Path.Combine(repo, "scripts", "start-assistant.ps1"), IsolatedEnv(), "-Port", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "-DataDir", _data, "-AppDir", _app);
        listener.Stop();
        await serve;

        Assert.Equal(0, Volatile.Read(ref loginRequests));
        Assert.Contains("non invio il token", run.Output);
    }

    [SkippableFact]
    public async Task Use1a_start_script_sends_the_owner_token_to_our_published_host()
    {
        SkipUnlessWindowsShell();
        SkipUnlessGit();
        var repo = MakeRepo();
        var pub = SeedPublicationForRepo(repo);
        WriteOwnerToken();
        var port = FreePort();
        var record = Path.Combine(_root, "login-request.txt");
        // A renamed copy of powershell.exe under <AppDir>\<sha>\host plays the published host (answers 403 to the login code: no browser opens).
        var hostDir = Path.Combine(pub, "host");
        Directory.CreateDirectory(hostDir);
        var fakeHost = Path.Combine(hostDir, "Ryzhuk.Assistant.Host.exe");
        File.Copy(FindShell()!, fakeHost);
        var psi = new ProcessStartInfo(fakeHost) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        psi.Environment["RZ_REC"] = record;
        foreach (var a in new[]
        {
            "-NoProfile", "-NonInteractive", "-Command",
            $"$l=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,{port}); $l.Start(); $crlf=[string][char]13+[string][char]10; while($true){{ $c=$l.AcceptTcpClient(); $s=$c.GetStream(); $b=New-Object byte[] 8192; $n=$s.Read($b,0,8192); $q=[Text.Encoding]::ASCII.GetString($b,0,$n); if($q.StartsWith('POST')){{ [IO.File]::WriteAllText($env:RZ_REC,$q); $k='403 Forbidden' }} else {{ $k='200 OK' }}; $r=[Text.Encoding]::ASCII.GetBytes('HTTP/1.1 '+$k+$crlf+'Content-Length: 0'+$crlf+'Connection: close'+$crlf+$crlf); $s.Write($r,0,$r.Length); $s.Flush(); $c.Close() }}",
        })
        {
            psi.ArgumentList.Add(a);
        }

        var process = Process.Start(psi)!;
        _children.Add(process);
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline && !CanConnect(port))
        {
            await Task.Delay(200);
        }

        Assert.True(CanConnect(port), "fake host did not start");

        var run = await RunScriptAtAsync(Path.Combine(repo, "scripts", "start-assistant.ps1"), IsolatedEnv(), "-Port", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "-DataDir", _data, "-AppDir", _app);

        Assert.True(File.Exists(record), run.Output);
        Assert.Contains("Authorization: Bearer ", File.ReadAllText(record), StringComparison.Ordinal);
    }

    private static bool CanConnect(int port)
    {
        try
        {
            using var client = new TcpClient();
            return client.ConnectAsync(IPAddress.Loopback, port).Wait(500) && client.Connected;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void SkipUnlessGit() => Skip.IfNot(FindOnPath(["git.exe"]) is not null, "needs git");

    /// <summary>PATH with only git and the system folders (plus an optional fake bin): the scripts must not find ollama or the real dotnet.</summary>
    private static Dictionary<string, string> IsolatedEnv(string? fakeBin = null)
    {
        var parts = new List<string>();
        if (fakeBin is not null)
        {
            parts.Add(fakeBin);
        }

        parts.Add(Path.GetDirectoryName(FindOnPath(["git.exe"]))!);
        parts.Add(Environment.SystemDirectory);
        parts.Add(Path.GetDirectoryName(Environment.SystemDirectory)!);
        return new Dictionary<string, string> { ["PATH"] = string.Join(Path.PathSeparator, parts) };
    }

    private string SeedPublishedScripts(string sha)
    {
        var scripts = Path.Combine(_app, sha, "scripts");
        Directory.CreateDirectory(scripts);
        File.WriteAllText(Path.Combine(_app, sha, ".published"), sha);
        File.Copy(ScriptPath("start-assistant.ps1"), Path.Combine(scripts, "start-assistant.ps1"));
        return Path.Combine(scripts, "start-assistant.ps1");
    }

    private string SeedPublicationForRepo(string repo)
    {
        var main = Git(repo, "rev-parse", "main");
        var pub = Path.Combine(_app, main[..8]);
        Directory.CreateDirectory(pub);
        File.WriteAllText(Path.Combine(pub, ".published"), main);
        return pub;
    }

    private void WriteOwnerToken()
    {
        Directory.CreateDirectory(_data);
        File.WriteAllBytes(Path.Combine(_data, "owner.token"), LocalSecretBox.Protect(Encoding.UTF8.GetBytes(new string('A', 43))));
    }

    /// <summary>A throw-away git repo (branch main, one commit) holding copies of the scripts and two tiny "projects".</summary>
    private string MakeRepo()
    {
        var repo = Path.Combine(_root, "repo");
        Directory.CreateDirectory(Path.Combine(repo, "scripts"));
        foreach (var name in new[] { "start-assistant.ps1", "install-shortcut.ps1" })
        {
            File.Copy(ScriptPath(name), Path.Combine(repo, "scripts", name));
        }

        File.WriteAllText(Path.Combine(repo, "scripts", "stop-assistant.ps1"), "# committed-stop");
        File.WriteAllText(Path.Combine(repo, "Directory.Build.props"), "committed-props");
        foreach (var project in new[] { "Ryzhuk.Assistant.Host", "Ryzhuk.Assistant.Tray" })
        {
            Directory.CreateDirectory(Path.Combine(repo, "src", project));
            File.WriteAllText(Path.Combine(repo, "src", project, "Program.cs"), project.EndsWith("Host", StringComparison.Ordinal) ? "committed-host" : "committed-tray");
        }

        Git(repo, "init", "-q", "-b", "main");
        Git(repo, "add", "-A");
        Git(repo, "commit", "-q", "-m", "init");
        return repo;
    }

    private static string Git(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false", "-c", "core.autocrlf=false" }.Concat(args))
        {
            psi.ArgumentList.Add(a);
        }

        using var process = Process.Start(psi)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0 ? output.Trim() : throw new InvalidOperationException("git " + string.Join(' ', args) + ": " + error);
    }

    private async Task<string> InspectShortcutAsync(string link)
    {
        var shell = FindShell()!;
        var psi = new ProcessStartInfo(shell) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", "$s=(New-Object -ComObject WScript.Shell).CreateShortcut($env:RZ_LNK); $s.TargetPath; $s.Arguments" })
        {
            psi.ArgumentList.Add(a);
        }

        psi.Environment["RZ_LNK"] = link;

        using var process = Process.Start(psi)!;
        var text = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return text;
    }

    /// <summary>A harmless stand-in for the published host: a renamed copy of ping.exe under the expected folder layout.</summary>
    private Process SpawnFakeHost()
    {
        var dir = Path.Combine(_app, "abc12345", "host");
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "Ryzhuk.Assistant.Host.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var a in new[] { "-n", "120", "127.0.0.1" })
        {
            psi.ArgumentList.Add(a);
        }

        var process = Process.Start(psi)!;
        _children.Add(process);
        return process;
    }

    private Process SpawnSleeper()
    {
        var shell = FindShell()!;
        var psi = new ProcessStartInfo(shell) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", "Start-Sleep -Seconds 120" })
        {
            psi.ArgumentList.Add(a);
        }

        var process = Process.Start(psi)!;
        _children.Add(process);
        return process;
    }

    private static string PidFileContent(Process process) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{process.Id};{process.StartTime.ToUniversalTime().Ticks}");
}
