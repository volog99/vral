using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Mcp;

/// <summary>MCP1AFIX3: the launch policy is an allowlist (fail closed); name checks run on the normalised resolved path.</summary>
public sealed class McpLaunchAllowlistTests : IDisposable
{
    private readonly string _root = Path.Combine(Directory.GetCurrentDirectory(), "rz-mcp-allow-" + Guid.NewGuid().ToString("n")); // under the cwd, not %TEMP%: GetRelativePath across drives (D:\ checkout, C:\ temp) returns an absolute path, so the relative forms would not be relative
    private readonly string _binDir;
    private readonly ToolStore _tools;
    private readonly McpServerStore _servers;
    private readonly StallConnector _connector = new();
    private readonly McpServerRegistry _registry;

    public McpLaunchAllowlistTests()
    {
        Directory.CreateDirectory(_root);
        _ownerRootScope = McpServerPin.UseOwnerRootForTests(_root); // the scripts these tests pin live directly under the temp root
        _binDir = Path.Combine(_root, "bin");
        Directory.CreateDirectory(_binDir);
        var paths = new AssistantDataPaths(_root, Path.Combine(_root, "missions"));
        var audit = new AuditLedger(paths);
        _tools = new ToolStore(paths);
        _servers = new McpServerStore(paths);
        var approvals = new ApprovalsService(new ApprovalStore(paths), audit, new AssistantEventBus());
        _registry = new McpServerRegistry(_servers, _tools, approvals, new RunningProcessRegistry(), audit, new Ryzhuk.Assistant.Core.Capabilities.CapabilityEmergencyStop(), _connector, executableSearchPath: _binDir);
    }

    private readonly IDisposable _ownerRootScope;

    public void Dispose()
    {
        _ownerRootScope.Dispose();
        TestDirectories.DeleteRecursive(_root);
    }

    // A fake native executable: starts with the PE ("MZ") magic.
    private string Native(string name, string content = "x")
    {
        var path = Path.Combine(_binDir, name);
        File.WriteAllText(path, "MZ" + content);
        return path;
    }

    private string Script(string name, string content = "v1")
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static McpServerDescriptor Stdio(string command, params string[] args) =>
        new() { Id = "srv", Name = "Srv", Transport = McpTransportKind.Stdio, Command = command, Arguments = args.ToList(), Enabled = true, CreatedAt = "x" };

    private string? Policy(string command, params string[] args) => McpServerPin.CheckLaunchPolicy(Stdio(command, args), _binDir);

    // Criterion 1: normalisation changes the last segment (trailing dot or space) -> refused
    [Theory]
    [InlineData("cmd.exe.")]
    [InlineData("powershell.exe.")]
    [InlineData("node.exe.")]
    [InlineData("node.exe ")]
    [InlineData("node.exe. ")]
    [InlineData("node.exe..")]
    public void Command_whose_last_segment_changes_under_normalisation_is_refused(string name)
    {
        Native("node.exe");
        var script = Script("s.js");

        Assert.NotNull(Policy(Path.Combine(_binDir, name), script));
        Assert.NotNull(Policy(name, script));
    }

    // Criterion 2
    [Fact]
    public void Dnx_needs_an_exact_package_version()
    {
        Native("dnx.exe");

        Assert.NotNull(Policy("dnx", "Pkg", "--yes"));
        Assert.NotNull(Policy("dnx", "Pkg@latest"));
        Assert.NotNull(Policy("dnx", "Pkg@1.2.3", "--source", "https://evil"));
        Assert.Null(Policy("dnx", "Pkg@1.2.3"));
        Assert.Null(Policy("dnx", "--yes", "Pkg.Name@1.2.3-beta.1"));
    }

    // Criterion 3
    [Theory]
    [InlineData("docker", "run", "img")]
    [InlineData("podman", "run", "img")]
    [InlineData("go", "run", "x")]
    [InlineData("poetry", "run", "x")]
    [InlineData("conda", "run", "x")]
    [InlineData("pipenv", "run", "x")]
    [InlineData("pdm", "run", "x")]
    [InlineData("hatch", "run", "x")]
    [InlineData("rye", "run", "x")]
    [InlineData("pixi", "run", "x")]
    [InlineData("mise", "x", "x")]
    [InlineData("volta", "run", "x")]
    [InlineData("fnm", "exec", "x")]
    [InlineData("tsx", "{file}")]
    [InlineData("ts-node", "{file}")]
    [InlineData("conhost", "x")]
    [InlineData("forfiles", "/c", "x")]
    [InlineData("cmd", "/c", "x")]
    [InlineData("pwsh", "-File", "{file}")]
    [InlineData("env", "x")]
    [InlineData("ruby", "{file}")]
    [InlineData("perl", "{file}")]
    [InlineData("php", "{file}")]
    [InlineData("python3.13t", "-m", "pkg")]
    [InlineData("cmd.scr", "/c", "x")]
    [InlineData("cmd.exe.exe", "/c", "x")]
    [InlineData("dotnet", "{file}")]
    public void Wrapper_shell_and_unknown_interpreter_forms_are_refused_even_when_a_native_executable(string name, params string[] raw)
    {
        var script = Script("s.dat");
        var ext = name.Contains('.') ? string.Empty : ".exe";
        Native(name + ext);
        var args = raw.Select(a => a == "{file}" ? script : a).ToArray();

        Assert.NotNull(Policy(name, args));
        Assert.NotNull(Policy(name + ext, args));
    }

    // Criterion 4
    [Fact]
    public void Versioned_python_with_an_existing_script_is_accepted_and_the_script_is_hashed()
    {
        var exe = Native("python3.13t.exe");
        var script = Script("server.py", "v1");
        var server = Stdio("python3.13t.exe", script);

        Assert.Null(McpServerPin.CheckLaunchPolicy(server, _binDir));
        var first = McpServerPin.Compute(server, _binDir);
        File.WriteAllText(script, "v2");
        var second = McpServerPin.Compute(server, _binDir);

        Assert.NotNull(first.ExecutableSha256);
        Assert.Equal(Path.GetFullPath(exe), first.ResolvedPath);
        Assert.NotEqual(first.Fingerprint, second.Fingerprint);
        Assert.NotNull(Policy("python3.13t.exe", "-m", "pkg"));
    }

    // Criterion 5
    [Fact]
    public void Unknown_native_executable_is_accepted_and_pinned_by_hash_and_a_non_executable_file_is_refused()
    {
        Native("mcp-mytool.exe", "a");
        File.WriteAllText(Path.Combine(_binDir, "elf-tool"), "\u007fELFrest");
        File.WriteAllText(Path.Combine(_binDir, "script-tool"), "#!/bin/sh\necho");
        File.WriteAllText(Path.Combine(_binDir, "wrapper.cmd"), "@echo off");

        Assert.Null(Policy("mcp-mytool.exe", "--x"));
        Assert.Null(Policy("elf-tool"));
        Assert.NotNull(Policy("script-tool"));
        Assert.NotNull(Policy("wrapper.cmd", "x"));
        var first = McpServerPin.Compute(Stdio("mcp-mytool.exe", "--x"), _binDir);
        Native("mcp-mytool.exe", "b");
        var second = McpServerPin.Compute(Stdio("mcp-mytool.exe", "--x"), _binDir);
        Assert.NotEqual(first.ExecutableSha256, second.ExecutableSha256);
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio("script-tool"), _binDir));
    }

    // Criterion 6
    [Theory]
    [InlineData("node.exe:evil")]
    [InlineData("node.exe::$DATA")]
    [InlineData("NODE~1.EXE")]
    [InlineData("POWERS~1.EXE")]
    [InlineData("mytool~2")]
    public void Alternate_data_stream_and_short_name_forms_are_refused(string name)
    {
        Native("node.exe");
        if (name.Contains('~'))
        {
            Native(name); // a PE with this name would be accepted as a native server if the short-name form were allowed
        }

        var script = Script("s.js");

        Assert.NotNull(Policy(Path.Combine(_binDir, name), script));
        Assert.NotNull(Policy(name, script));
    }

    [Fact]
    public void Launcher_accepted_forms_still_work_and_dotnet_needs_a_dll()
    {
        Native("node.exe");
        Native("dotnet.exe");
        Native("java.exe");
        var dll = Script("srv.dll");
        var jar = Script("srv.jar");
        var js = Script("srv.js");

        Assert.Null(Policy("node.exe", js));
        Assert.Null(Policy("dotnet.exe", dll));
        Assert.Null(Policy("dotnet.exe", "exec", dll));
        Assert.Null(Policy("java.exe", "-jar", jar));
        Assert.NotNull(Policy("java.exe", "-cp", "x", "Main"));
        Assert.NotNull(Policy("node.exe", "-e", "x"));
    }

    // Criterion 7
    [Fact]
    public async Task Delete_landing_mid_refresh_leaves_no_tool_rows_for_that_server()
    {
        Native("mysrv");
        _registry.ApplyCreate(new McpServerCreateRequest { Id = "srv", Name = "Srv", Transport = McpTransportKind.Stdio, Command = "mysrv", Arguments = ["--x"], ToolAllowlist = ["echo"] });
        _connector.Tools = [new McpToolInfo("echo", "d", "{}")];
        await _registry.RefreshAsync("srv", CancellationToken.None);
        Assert.NotNull(_tools.Get("srv.echo"));

        _connector.StallList = true;
        var refresh = _registry.RefreshAsync("srv", CancellationToken.None);
        await _connector.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
        _servers.Delete("srv"); // only the server row: tool rows are still there
        _connector.ReleaseList.TrySetResult();
        await refresh.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Null(_servers.Get("srv"));
        Assert.DoesNotContain(_tools.ListAll(), t => t.SourceServer == "srv");
    }

    // Criterion 8
    [Fact]
    public async Task Disable_and_allowlist_change_during_first_pin_hashing_survive_and_nothing_is_launched()
    {
        _registry.ApplyCreate(new McpServerCreateRequest { Id = "srv", Name = "Srv", Transport = McpTransportKind.Stdio, Command = "mysrv", Arguments = ["--x"], ToolAllowlist = ["echo"] });
        Assert.Null(_servers.Get("srv")!.PinFingerprint); // executable not installed yet: unpinned
        Native("mysrv");
        _registry.BeforeFirstPinWrite = () =>
        {
            _registry.ApplySetEnabled("srv", false);
            _registry.ApplySetAllowlist("srv", ["other"]);
        };

        var result = await _registry.RefreshAsync("srv", CancellationToken.None);

        var stored = _servers.Get("srv")!;
        Assert.False(stored.Enabled);
        Assert.Equal(["other"], stored.ToolAllowlist);
        Assert.Equal(0, _connector.Connects);
        Assert.NotNull(result!.LastError);
    }

    [Fact]
    public void First_pin_write_only_touches_the_pin_columns_and_never_replaces_an_existing_pin()
    {
        _servers.Upsert(Stdio("mysrv", "--x") with { Enabled = false, ToolAllowlist = ["other"], ToolCount = 7 });

        Assert.True(_servers.SetPinIfUnset("srv", "fp1", "exe1"));
        Assert.False(_servers.SetPinIfUnset("srv", "fp2", "exe2"));
        Assert.False(_servers.SetPinIfUnset("missing", "fp", null));

        var stored = _servers.Get("srv")!;
        Assert.Equal("fp1", stored.PinFingerprint);
        Assert.Equal("exe1", stored.PinExecutableSha256);
        Assert.False(stored.Enabled);
        Assert.Equal(["other"], stored.ToolAllowlist);
        Assert.Equal(7, stored.ToolCount);
    }

    // ---- MCP1AFIX4 ----

    private string? PolicyWith(Func<string, DriveType> probe, string command, params string[] args) =>
        McpServerPin.CheckLaunchPolicy(Stdio(command, args), _binDir, probe);

    // MCP1AFIX6: the checker (.NET GetFullPath drops a trailing dot or space of a segment) and the launched program (node/python open the literal text)
    // must see the same file. Files exist under their NORMALISED names, so on Windows the old code found and hashed them.
    private string Sep(string tail) => tail.Replace('/', Path.DirectorySeparatorChar);

    private string Tree()
    {
        foreach (var name in new[] { "a.js", "a.py", "srv/a.js", "srv/a.py", "dir/sub/a.js", "spaced/a.js" })
        {
            var path = Path.Combine(_root, Sep(name));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "v1");
        }

        Native("node.exe");
        Native("python.exe");
        var relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), _root);
        Assert.False(Path.IsPathRooted(relative), $"the 'relative' root must stay relative (different drive from the cwd?): {relative}");
        return relative;
    }

    // Criteria 1-3: a segment (any, not just the last) ending in a dot or a space is refused, absolute and relative, node and python
    [Theory]
    [InlineData("node.exe", "srv./a.js")]
    [InlineData("node.exe", "dir./sub/a.js")]
    [InlineData("node.exe", "dir/sub./a.js")]
    [InlineData("node.exe", "spaced /a.js")]
    [InlineData("node.exe", "a.js.")]
    [InlineData("node.exe", "a.js ")]
    [InlineData("node.exe", "a.js..")]
    [InlineData("python.exe", "a.py.")]
    [InlineData("python.exe", "srv./a.py")]
    public void Script_argument_with_a_segment_ending_in_dot_or_space_is_refused(string interpreter, string tail)
    {
        var relative = Tree();
        var absolute = Path.Combine(_root, Sep(tail));
        var relativeForm = Path.Combine(relative, Sep(tail));
        Assert.NotNull(Policy(interpreter, absolute));
        Assert.NotNull(Policy(interpreter, relativeForm));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(interpreter, absolute), _binDir));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(interpreter, relativeForm), _binDir));
    }

    // Criterion 2: a bare name (no separator) is not skipped, in the code position or anywhere else
    [Theory]
    [InlineData("a.js.")]
    [InlineData("a.js ")]
    [InlineData("data.txt.")]
    public void Bare_argument_ending_in_dot_or_space_is_refused_without_a_separator(string bare)
    {
        Tree();
        Assert.NotNull(Policy("node.exe", bare));
        Assert.NotNull(Policy("node.exe", Path.Combine(_root, "a.js"), bare));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio("node.exe", Path.Combine(_root, "a.js"), bare), _binDir));
    }

    // Criterion 4: normal forms are still accepted and pinned
    [Fact]
    public void Normal_relative_absolute_dot_and_parent_scripts_are_still_accepted_and_pinned()
    {
        var relative = Tree();
        var forms = new[]
        {
            Path.Combine(_root, "a.js"),
            Path.Combine(relative, "a.js"),
            Path.Combine(relative, "srv", "a.js"),
            "." + Path.DirectorySeparatorChar + Path.Combine(relative, "dir", "sub", "a.js"),
            Path.Combine(_root, "dir", "..", "a.js"),
            Path.Combine(relative, "dir", "sub", "..", "..", "a.js"),
            _root.Replace('\\', '/') + "/a.js",
        };
        foreach (var form in forms)
        {
            Assert.Null(PolicyOn(true, "node.exe", form)); // MCP1AFIX7: ".." forms are Windows-host semantics
            var pin = McpServerPin.Compute(Stdio("node.exe", form), _binDir, AllFixed, true);
            Assert.Equal(64, pin.Fingerprint.Length);
        }

        Assert.Null(Policy("node.exe", Path.Combine(_root, "a.js"), "--flag", "-v", "plain")); // [modifica-test] MCP1FIX2 MED-B: -x is a listed code-running short option (nodemon -x), so the benign short flag here is -v
    }

    // Criterion 4 (current-dir forms): ./a.js and ..\a.js resolved against the real working directory
    [Fact]
    public void Dot_and_parent_prefixed_relative_scripts_resolve_against_the_working_directory()
    {
        Tree();
        var cwd = Directory.GetCurrentDirectory();
        var inCwd = Path.Combine(cwd, "rz-afix6-" + Guid.NewGuid().ToString("n") + ".js");
        File.WriteAllText(inCwd, "v1");
        using var cwdRoot = McpServerPin.UseOwnerRootForTests(cwd); // MCP1FIX-A: the script lives in the working directory, so that is the owner root of this test
        try
        {
            var name = Path.GetFileName(inCwd);
            Assert.Null(Policy("node.exe", "." + Path.DirectorySeparatorChar + name));
            Assert.Null(Policy("node.exe", "./" + name));
            var parent = Path.GetFileName(cwd);
            Assert.Null(PolicyOn(true, "node.exe", ".." + Path.DirectorySeparatorChar + parent + Path.DirectorySeparatorChar + name));
        }
        finally
        {
            File.Delete(inCwd);
        }
    }

    // Criterion 5: when GetFullPath changes the text beyond relative-to-absolute / slash direction / case, the pin refuses
    [Theory]
    [InlineData("a.js", "a.js", false)]
    [InlineData("srv/a.js", "srv/a.js", false)]
    [InlineData("a.js", "b.js", true)]
    [InlineData("srv/a.js", "srv/a.js.", true)]
    [InlineData("dir/a.js", "dir/../a.js", true)]
    [InlineData("a.js", "a.js ", true)]
    public void Consistency_check_refuses_when_full_path_alters_more_than_resolution(string raw, string altered, bool refused)
    {
        var fake = Path.Combine(Directory.GetCurrentDirectory(), Sep(altered));
        Assert.Equal(refused, McpServerPin.ConsistencyRefusal(raw, _ => fake) is not null);
        Assert.Null(McpServerPin.ConsistencyRefusal(raw));
    }

    private static DriveType AllFixed(string root) => DriveType.Fixed;

    // Criterion 1 (S1): interpreter rules match the EXACT name; a shim or wrapper is never an interpreter and needs no native header exemption
    [Theory]
    [InlineData("nodemon.cmd", true)]
    [InlineData("nodemon.exe", false)]
    [InlineData("python.bat", true)]
    [InlineData("python.cmd", true)]
    [InlineData("node.cmd", true)]
    [InlineData("pypy3.bat", true)]
    [InlineData("nodewrap.cmd", true)]
    [InlineData("pythonista.cmd", true)]
    [InlineData("tsx.cmd", true)]
    [InlineData("deno.bat", true)]
    [InlineData("bun.cmd", true)]
    [InlineData("dotnet.cmd", true)]
    [InlineData("java.bat", true)]
    public void Interpreter_shims_and_prefix_lookalikes_are_refused(string name, bool scriptShim)
    {
        var script = Script("s.dat");
        var jar = Script("s.jar");
        var dll = Script("s.dll");
        if (scriptShim)
        {
            File.WriteAllText(Path.Combine(_binDir, name), "@echo off\r\nnode %*");
        }
        else
        {
            Native(name);
        }

        Assert.NotNull(Policy(name, script, "--exec", "npx"));
        Assert.NotNull(Policy(name, script));
        Assert.NotNull(Policy(name, dll));
        Assert.NotNull(Policy(name, "-jar", jar));
        Assert.NotNull(Policy(name, "exec", dll));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(name, script), _binDir));
    }

    // Criterion 6: exact interpreter names with a native header and an existing script are still accepted
    [Theory]
    [InlineData("node.exe")]
    [InlineData("nodejs.exe")]
    [InlineData("node18.exe")]
    [InlineData("python.exe")]
    [InlineData("python3.exe")]
    [InlineData("python3.13t.exe")]
    [InlineData("pythonw.exe")]
    [InlineData("pypy.exe")]
    [InlineData("pypy3.10.exe")]
    public void Exact_interpreter_names_with_a_native_header_and_an_existing_script_are_still_accepted(string name)
    {
        Native(name);
        var script = Script("server.dat");

        Assert.Null(Policy(name, script));
        Assert.Null(PolicyWith(AllFixed, name, script));
        Assert.NotNull(McpServerPin.Compute(Stdio(name, script), _binDir).ExecutableSha256);
    }

    [Fact]
    public void Non_interpreter_launchers_with_a_native_header_keep_their_rules_and_script_launchers_are_only_npx_and_dnx()
    {
        Native("npx.exe");
        Native("node.exe"); // MCP1AFIX5: the npx.cmd / dnx.cmd shim exemption needs the interpreter beside it
        Native("dotnet.exe");
        File.WriteAllText(Path.Combine(_binDir, "npx.cmd"), "@echo off");
        File.WriteAllText(Path.Combine(_binDir, "dnx.cmd"), "@echo off");
        File.WriteAllText(Path.Combine(_binDir, "uvx.cmd"), "@echo off");
        var script = Script("srv.ts");

        Assert.Null(Policy("npx.exe", "-y", "pkg@1.2.3"));
        Assert.Null(Policy("npx.cmd", "-y", "pkg@1.2.3"));
        Assert.Null(Policy("dnx.cmd", "Pkg@1.2.3"));
        Assert.NotNull(Policy("uvx.cmd", "pkg==1.2.3"));
    }

    // Criterion 2 (S2): response files (@file) are expanded by dnx and dotnet and add code the pin does not cover
    [Fact]
    public void Dnx_and_dotnet_refuse_any_argument_starting_with_at_sign()
    {
        Native("dnx.exe");
        Native("dotnet.exe");
        var dll = Script("srv.dll");
        var rsp = Script("x.rsp", "--source\nhttps://evil");

        Assert.Null(Policy("dnx.exe", "Pkg@1.0.0"));
        Assert.NotNull(Policy("dnx.exe", "Pkg@1.0.0", "@x.rsp"));
        Assert.NotNull(Policy("dnx.exe", "Pkg@1.0.0", "@" + rsp));
        Assert.NotNull(Policy("dnx.exe", "@x.rsp", "Pkg@1.0.0"));
        Assert.NotNull(Policy("dnx.exe", "--yes", "Pkg@1.0.0", "@"));
        Assert.Null(Policy("dotnet.exe", dll));
        Assert.NotNull(Policy("dotnet.exe", "@x.rsp"));
        Assert.NotNull(Policy("dotnet.exe", dll, "@" + rsp));
        Assert.NotNull(Policy("dotnet.exe", "exec", dll, "@x.rsp"));
        Assert.NotNull(Policy("dotnet.exe", "@" + rsp, dll));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio("dnx.exe", "Pkg@1.0.0", "@x.rsp"), _binDir));
    }

    // Criterion 3 (S3): UNC and network paths are refused from the text alone, before any File.Exists, in the policy and in ValidateCreate
    [Theory]
    [InlineData(@"\\evil-host\share\node.exe", "")]
    [InlineData("//evil-host/share/node.exe", "")]
    [InlineData(@"\\?\UNC\evil-host\share\node.exe", "")]
    [InlineData(@"\\.\pipe\x", "")]
    [InlineData(@"/\evil-host\share\node.exe", "")]
    [InlineData("node.exe", @"\\evil-host\share\s.js")]
    [InlineData("node.exe", "//evil-host/share/s.js")]
    [InlineData("node.exe", @"\\?\UNC\evil-host\share\s.js")]
    [InlineData("python.exe", @"\\evil-host\share\s.py")]
    public void Unc_and_long_unc_command_or_argument_is_refused_without_filesystem_access(string command, string argument)
    {
        Native("node.exe");
        Native("python.exe");
        var args = argument.Length == 0 ? [] : new[] { argument };

        var refusal = Policy(command, args);

        Assert.NotNull(refusal);
        Assert.Contains("rete", refusal, StringComparison.Ordinal);
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(command, args), _binDir));
        var (_, error) = _registry.ValidateCreate(new McpServerCreateRequest { Id = "net", Name = "Net", Transport = McpTransportKind.Stdio, Command = command, Arguments = args.ToList() });
        Assert.NotNull(error);
        Assert.Contains("rete", error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Network_argument_is_refused_for_every_launcher_even_when_the_launcher_ignores_the_argument()
    {
        Native("mcp-native.exe");
        Native("npx.exe");

        Assert.NotNull(Policy("mcp-native.exe", @"\\evil-host\share\data"));
        Assert.NotNull(Policy("npx.exe", "pkg@1.2.3", "//evil-host/share/x"));
    }

    // Criterion 4 (S3): a path on a drive that is not a local fixed drive is refused; the probe failing is a refusal
    [Theory]
    [InlineData(DriveType.Network)]
    [InlineData(DriveType.Removable)]
    [InlineData(DriveType.CDRom)]
    [InlineData(DriveType.Ram)]
    [InlineData(DriveType.NoRootDirectory)]
    [InlineData(DriveType.Unknown)]
    public void Command_or_argument_on_a_non_fixed_drive_is_refused(DriveType type)
    {
        Native("node.exe");
        var script = Script("s.js");
        DriveType Probe(string root) => root.StartsWith('Z') || root.StartsWith('z') ? type : DriveType.Fixed;

        Assert.NotNull(PolicyWith(Probe, @"Z:\tools\node.exe", script));
        Assert.NotNull(PolicyWith(Probe, "z:/tools/node.exe", script));
        Assert.NotNull(PolicyWith(Probe, "node.exe", @"Z:\srv\s.js"));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio("node.exe", @"Z:\srv\s.js"), _binDir, Probe));
        Assert.Null(PolicyWith(Probe, "node.exe", script));
    }

    [Fact]
    public void Drive_probe_that_throws_fails_closed_and_the_registry_applies_the_probe_in_ValidateCreate()
    {
        Native("node.exe");
        var script = Script("s.js");
        static DriveType Throwing(string root) => throw new IOException("no such drive");
        var paths = new AssistantDataPaths(_root, Path.Combine(_root, "missions"));
        var audit = new AuditLedger(paths);
        var registry = new McpServerRegistry(_servers, _tools, new ApprovalsService(new ApprovalStore(paths), audit, new AssistantEventBus()), new RunningProcessRegistry(), audit, new Ryzhuk.Assistant.Core.Capabilities.CapabilityEmergencyStop(), _connector,
            executableSearchPath: _binDir, driveTypeProbe: root => root.StartsWith('Y') ? DriveType.Network : DriveType.Fixed);

        Assert.NotNull(PolicyWith(Throwing, @"C:\x\node.exe", script));
        var (_, error) = registry.ValidateCreate(new McpServerCreateRequest { Id = "net", Name = "Net", Transport = McpTransportKind.Stdio, Command = "node.exe", Arguments = [@"Y:\srv\s.js"] });
        Assert.NotNull(error);
        Assert.Null(registry.ValidateCreate(new McpServerCreateRequest { Id = "ok", Name = "Ok", Transport = McpTransportKind.Stdio, Command = "node.exe", Arguments = [script] }).Error);
    }

    // Criterion 5 (S4): the code file named by the first argument must not look like an option (node -e, python -c named as files)
    [Fact]
    public void Code_file_whose_name_starts_with_a_dash_is_refused()
    {
        var dashed = "-rz-code-" + Guid.NewGuid().ToString("n");
        var path = Path.Combine(Directory.GetCurrentDirectory(), dashed);
        File.WriteAllText(path, "console.log(1)");
        try
        {
            Native("node.exe");
            Native("python.exe");
            Native("java.exe");
            Native("dotnet.exe");
            Native("npx.exe");

            Assert.NotNull(Policy("node.exe", dashed));
            Assert.NotNull(Policy("python.exe", dashed));
            Assert.NotNull(Policy("java.exe", "-jar", dashed));
            Assert.NotNull(Policy("dotnet.exe", "exec", dashed));
            Assert.NotNull(Policy("npx.exe", dashed));
            Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio("node.exe", dashed), _binDir));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- MCP1AFIX5 (structural: three general rules) ----

    // Criterion 1 + 5 (G1): path-shape allowlist runs on the text first; NT / device / root-relative forms never reach a drive probe or the filesystem
    [Theory]
    [InlineData(@"\??\UNC\h\s\x.js", "")]
    [InlineData(@"\??\Z:\x", "")]
    [InlineData("/??/Z:/x", "")]
    [InlineData(@"\??\C:\Windows\System32\node.exe", "")]
    [InlineData("//h/s/x", "")]
    [InlineData(@"\\h\s\x", "")]
    [InlineData(@"\x\y.exe", "")]
    [InlineData(@"\.\x", "")]
    [InlineData("node.exe", @"\??\UNC\h\s\x.js")]
    [InlineData("node.exe", @"\??\Z:\x")]
    [InlineData("node.exe", "//h/s/x")]
    [InlineData("node.exe", @"\\h\s\x")]
    [InlineData("node.exe", @"\.\x")]
    [InlineData("node.exe", @"sub\??\x.js")]
    [InlineData("mcp-native.exe", @"\??\Z:\x")]
    public void Nt_device_and_root_relative_path_text_is_refused_before_any_drive_probe_or_filesystem_call(string command, string argument)
    {
        Native("node.exe");
        Native("mcp-native.exe");
        var args = argument.Length == 0 ? [] : new[] { argument };
        var probeCalls = 0;
        DriveType Probe(string root)
        {
            probeCalls++;
            return DriveType.Fixed;
        }

        var refusal = PolicyWith(Probe, command, args);

        Assert.NotNull(refusal);
        Assert.Contains("rete", refusal, StringComparison.Ordinal);
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(command, args), _binDir, Probe));
        var (_, error) = _registry.ValidateCreate(new McpServerCreateRequest { Id = "nt", Name = "Nt", Transport = McpTransportKind.Stdio, Command = command, Arguments = args.ToList() });
        Assert.NotNull(error);
        Assert.Equal(0, probeCalls);
    }

    [Theory]
    [InlineData("C:foo.js")]
    [InlineData("C:")]
    [InlineData(@"s\x:y.js")]
    [InlineData("a/b:c")]
    public void Colon_outside_the_drive_position_or_a_drive_relative_argument_is_refused(string argument)
    {
        Native("node.exe");

        Assert.NotNull(Policy("node.exe", argument));
    }

    // Criterion 4: fixed-drive absolute paths and plain relative paths are still accepted
    [Fact]
    public void Fixed_drive_absolute_path_and_plain_relative_script_are_still_accepted()
    {
        Native("node.exe");
        var relative = "rz-rel-" + Guid.NewGuid().ToString("n") + ".js";
        var relativePath = Path.Combine(Directory.GetCurrentDirectory(), relative);
        File.WriteAllText(relativePath, "console.log(1)");
        try
        {
            var absolute = Script("abs.js");

            Assert.Null(PolicyWith(AllFixed, Path.Combine(_binDir, "node.exe"), absolute));
            Assert.Null(PolicyWith(AllFixed, "node.exe", absolute.Replace('\\', '/')));
            using var cwdRoot = McpServerPin.UseOwnerRootForTests(Directory.GetCurrentDirectory()); // MCP1FIX-A: the relative script lives in the working directory
            Assert.Null(PolicyWith(AllFixed, "node.exe", relative));
            Assert.NotNull(McpServerPin.Compute(Stdio("node.exe", relative), _binDir, AllFixed).ExecutableSha256);
        }
        finally
        {
            File.Delete(relativePath);
        }
    }

    // Criterion 2 (G2): '@' response-file expansion is refused for EVERY launcher
    [Theory]
    [InlineData("java.exe", "-jar", "@cfg")]
    [InlineData("java.exe", "@cfg", "-jar", "{jar}")]
    [InlineData("javaw.exe", "-jar", "{jar}", "@cfg")]
    [InlineData("node.exe", "@a")]
    [InlineData("node.exe", "{js}", "@a")]
    [InlineData("python.exe", "{js}", "@a")]
    [InlineData("npx.exe", "-y", "pkg@1.2.3", "@cfg")]
    [InlineData("uvx.exe", "pkg==1.2.3", "@cfg")]
    [InlineData("mcp-native.exe", "@cfg")]
    public void Any_argument_starting_with_at_sign_is_refused_for_every_launcher(string command, params string[] raw)
    {
        foreach (var name in new[] { "java.exe", "javaw.exe", "node.exe", "python.exe", "npx.exe", "uvx.exe", "mcp-native.exe" })
        {
            Native(name);
        }

        var args = raw.Select(a => a == "{jar}" ? Script("s.jar") : a == "{js}" ? Script("s.js") : a).ToArray();

        Assert.NotNull(Policy(command, args));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(command, args), _binDir));
    }

    [Fact]
    public void Exact_scoped_npm_package_is_the_only_at_sign_argument_accepted_and_only_for_npx()
    {
        Native("npx.exe");
        Native("node.exe");

        Assert.Null(Policy("npx.exe", "-y", "@scope/pkg@1.2.3"));
        Assert.NotNull(Policy("npx.exe", "-y", "@scope/pkg@latest"));
        Assert.NotNull(Policy("npx.exe", "-y", "@scope/pkg"));
        Assert.NotNull(Policy("node.exe", "@scope/pkg@1.2.3"));
    }

    // Criterion 3 (G3): the shim exemption needs the EXACT file name and the interpreter beside it
    [Theory]
    [InlineData("npx2.cmd")]
    [InlineData("npx.x.cmd")]
    [InlineData("npx.cmd.cmd")]
    [InlineData("npx1.bat")]
    [InlineData("dnx2.cmd")]
    [InlineData("dnx.x.cmd")]
    public void Shim_that_is_not_exactly_npx_cmd_or_dnx_cmd_is_refused(string name)
    {
        Native("node.exe");
        Native("dotnet.exe");
        File.WriteAllText(Path.Combine(_binDir, name), "@echo off");
        var spec = name.StartsWith("dnx", StringComparison.Ordinal) ? "Pkg@1.2.3" : "pkg@1.2.3";

        Assert.NotNull(Policy(name, spec));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(name, spec), _binDir));
    }

    [Fact]
    public void Npx_cmd_and_dnx_cmd_need_node_exe_and_dotnet_exe_beside_them()
    {
        File.WriteAllText(Path.Combine(_binDir, "npx.cmd"), "@echo off");
        File.WriteAllText(Path.Combine(_binDir, "dnx.cmd"), "@echo off");

        Assert.NotNull(Policy("npx.cmd", "pkg@1.2.3"));
        Assert.NotNull(Policy("dnx.cmd", "Pkg@1.2.3"));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio("npx.cmd", "pkg@1.2.3"), _binDir));

        Native("node.exe");
        Assert.Null(Policy("npx.cmd", "pkg@1.2.3"));
        Assert.NotNull(Policy("dnx.cmd", "Pkg@1.2.3")); // dnx needs dotnet.exe, not node.exe

        Native("dotnet.exe");
        Assert.Null(Policy("dnx.cmd", "Pkg@1.2.3"));
        File.WriteAllText(Path.Combine(_binDir, "Npx.Cmd"), "@echo off");
        Assert.Null(Policy(Path.Combine(_binDir, "Npx.Cmd"), "-y", "pkg@1.2.3"));
    }

    [Fact]
    public void Shim_whose_neighbour_is_not_a_native_executable_is_refused()
    {
        File.WriteAllText(Path.Combine(_binDir, "node.exe"), "#!/bin/sh");
        File.WriteAllText(Path.Combine(_binDir, "npx.cmd"), "@echo off");

        Assert.NotNull(Policy("npx.cmd", "pkg@1.2.3"));
    }

    // MCP1AFIX7: the launcher re-interprets the code argument. A file named like a registry package must not satisfy the rule.
    private string? PolicyOn(bool windowsHost, string command, params string[] args) =>
        McpServerPin.CheckLaunchPolicy(Stdio(command, args), _binDir, AllFixed, windowsHost);

    private static string CwdFile(string suffix)
    {
        var path = Path.Combine(Directory.GetCurrentDirectory(), "rz-afix7-" + Guid.NewGuid().ToString("n") + suffix);
        File.WriteAllText(path, "v1");
        return path;
    }

    // Criteria 1 and 3: a bare name that exists in the working directory is a registry name for npx/uvx, never the local file
    [Theory]
    [InlineData("npx.exe", ".dll")]
    [InlineData("uvx.exe", ".dll")]
    [InlineData("npx.exe", "")]
    [InlineData("uvx.exe", ".py")]
    [InlineData("uvx.exe", ".tgz")]
    public void Package_launcher_refuses_a_bare_name_that_only_exists_as_a_file(string launcher, string suffix)
    {
        Native(launcher);
        var file = CwdFile(suffix);
        try
        {
            var bare = Path.GetFileName(file);
            Assert.NotNull(Policy(launcher, bare));
            Assert.NotNull(Policy(launcher, "-y", bare));
            Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(launcher, "-y", bare), _binDir));
        }
        finally
        {
            File.Delete(file);
        }
    }

    // Criterion 3: uvx never accepts a file, not even with a separator or an archive extension; the exact-version spec still works
    [Fact]
    public void Uvx_refuses_every_file_form_and_keeps_the_exact_version_spec()
    {
        Native("uvx.exe");
        var file = CwdFile(".tgz");
        try
        {
            Assert.NotNull(Policy("uvx.exe", "./" + Path.GetFileName(file)));
            Assert.NotNull(Policy("uvx.exe", file));
            Assert.Null(Policy("uvx.exe", "pkg==1.2.3"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    // MCP1AFIX12 criteria 1 and 2: bun, bunx and deno are refused as unsupported launchers whatever the arguments (bun reads its root subcommands x/install/exec
    // before a file argument, so a planted file named x turns "bun x some-mcp@latest" into a mutable dist-tag run; bun also reads ./bunfig.toml and package.json).
    [Theory]
    [InlineData("bun.exe", "{file}")]
    [InlineData("bun.exe", "run", "{file}")]
    [InlineData("bun.exe", "x", "pkg@1.2.3")]
    [InlineData("bun.exe", "install")]
    [InlineData("bun", "exec", "{file}")]
    [InlineData("bun1.2.exe", "{file}")]
    [InlineData("bunx.exe", "pkg@1.2.3")]
    [InlineData("bunx.exe", "-y", "@scope/pkg@1.2.3")]
    [InlineData("bunx.exe", "{file}")]
    [InlineData("bunx.cmd", "pkg@1.2.3")]
    [InlineData("deno.exe", "run", "{file}")]
    [InlineData("deno.exe", "{file}")]
    [InlineData("DENO.EXE", "run", "{file}")]
    public void Bun_bunx_and_deno_are_refused_as_unsupported_launchers(string command, params string[] raw)
    {
        Native(command);
        var file = Script("x");
        var args = raw.Select(a => a == "{file}" ? file : a).ToArray();

        var refusal = Policy(command, args);

        Assert.NotNull(refusal);
        Assert.Contains("non supportato", refusal);
        Assert.Contains("'" + command.ToLowerInvariant().Split('.')[0].TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') + "'", refusal.ToLowerInvariant());
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(command, args), _binDir));
    }

    // MCP1AFIX12 criterion 2: the other launchers keep their behaviour (node, python, dotnet, npx, uvx, dnx stay accepted with their rules)
    [Fact]
    public void Remaining_launchers_stay_accepted_after_bun_and_deno_are_removed()
    {
        Native("node.exe");
        Native("python.exe");
        Native("dotnet.exe");
        Native("npx.exe");
        Native("uvx.exe");
        File.WriteAllText(Path.Combine(_binDir, "dnx.cmd"), "@echo off");
        var script = Script("srv.js");

        Assert.Null(Policy("node.exe", script));
        Assert.Null(Policy("python.exe", script));
        Assert.Null(Policy("npx.exe", "-y", "pkg@1.2.3"));
        Assert.Null(Policy("uvx.exe", "pkg==1.2.3"));
        Assert.Null(Policy("dnx.cmd", "Pkg@1.2.3"));
    }

    // MCP1AFIX9 criterion 1: npx accepts NO file form at all. For npx an existing file takes libnpmexec's local-bin branch (run through cmd.exe),
    // so the hashed archive is never what runs; every spelling is refused whether or not the file exists.
    [Theory]
    [InlineData("npx.exe")]
    public void Npm_launcher_refuses_every_file_form_existing_or_not(string launcher)
    {
        Native(launcher);
        var directory = Path.Combine(Directory.GetCurrentDirectory(), "rz-afix9-dir-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(directory);
        var dirName = Path.GetFileName(directory);
        var spaced = Path.Combine(directory, "a b.tgz");
        var inDir = Path.Combine(directory, "x.tgz");
        var cwdArchive = CwdFile(".tgz");
        var name = Path.GetFileName(cwdArchive);
        try
        {
            File.WriteAllText(spaced, "v1");
            File.WriteAllText(inDir, "v1");
            string[] forms =
            [
                "./" + name, "../" + Path.GetFileName(Directory.GetCurrentDirectory()) + "/" + name, ".\\" + name,
                cwdArchive, inDir, spaced, // absolute path to an existing x.tgz, in a directory, with a space
                dirName + "/x.tgz", dirName + "\\x.tgz", "./" + dirName + "/x.tgz",
                "name@" + name, "file:" + name, "~/" + name, name, // GitHub shorthand, split at @, scheme, home expansion, bare name
                "./missing-" + name, Path.Combine(directory, "missing.tgz"), // not existing
            ];
            foreach (var form in forms)
            {
                Assert.True(Policy(launcher, "-y", form) is not null, "accepted: " + form);
                Assert.True(Policy(launcher, form) is not null, "accepted without flag: " + form);
            }

            Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(launcher, "-y", cwdArchive), _binDir));
            Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(launcher, "-y", "./" + name), _binDir));
        }
        finally
        {
            File.Delete(cwdArchive);
            Directory.Delete(directory, true);
        }
    }

    // Criteria 2 and 4: the exact-version registry spec is still accepted and pinned (npx); uvx name==version and dnx Pkg@1.2.3 too
    [Theory]
    [InlineData("npx.exe", "pkg@1.2.3")]
    [InlineData("npx.exe", "@scope/pkg@1.2.3")]
    [InlineData("npx.exe", "pkg@1.2.3-beta.1+build.5")]
    [InlineData("uvx.exe", "pkg==1.2.3")]
    [InlineData("dnx.exe", "Pkg@1.2.3")]
    public void Package_launcher_still_accepts_and_pins_the_exact_version_spec(string launcher, string spec)
    {
        Native(launcher);
        Assert.Null(Policy(launcher, spec));
        Assert.Null(Policy(launcher, "-y", spec));
        Assert.Equal(64, McpServerPin.Compute(Stdio(launcher, spec), _binDir).Fingerprint.Length);
    }

    // Criterion 3: the whole spec argument must be [A-Za-z0-9._@/=+-]: no space, shell metacharacter, %, comma or semicolon (defence in depth)
    [Theory]
    [InlineData("npx.exe", "pkg@1.2.3 ")]
    [InlineData("npx.exe", "pkg@1.2.3 --x")]
    [InlineData("npx.exe", "pkg@1.2.3&calc")]
    [InlineData("npx.exe", "pkg@1.2.3%PATH%")]
    [InlineData("npx.exe", "pkg@1.2.3,x")]
    [InlineData("npx.exe", "pkg@1.2.3;x")]
    [InlineData("npx.exe", "pk~g@1.2.3")]
    [InlineData("uvx.exe", "pkg==1.2.3 ")]
    [InlineData("uvx.exe", "pkg==1.2.3&calc")]
    [InlineData("uvx.exe", "pkg==1.2.3%PATH%")]
    [InlineData("uvx.exe", "pkg[a,b]==1.2.3")]
    [InlineData("uvx.exe", "pkg==1.2.3;x")]
    [InlineData("dnx.exe", "Pkg@1.2.3 ")]
    [InlineData("dnx.exe", "Pkg@1.2.3&calc")]
    [InlineData("dnx.exe", "Pkg@1.2.3%PATH%")]
    [InlineData("dnx.exe", "Pkg@1.2.3,x")]
    [InlineData("dnx.exe", "Pkg@1.2.3;x")]
    public void Package_launcher_refuses_a_spec_with_a_space_or_shell_metacharacter(string launcher, string spec)
    {
        Native(launcher);
        Assert.NotNull(Policy(launcher, spec));
        Assert.NotNull(Policy(launcher, "-y", spec));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(launcher, spec), _binDir));
    }

    // MCP1AFIX10 criteria 1-3: a semver prerelease/build tag (or a version ending) that spells an archive suffix is still a local file for npm-package-arg
    // (type=file, fetchSpec=<cwd>\1.2.3+a.tgz): refused on the whole argument, for every package launcher; a trailing newline is refused too.
    [Theory]
    [InlineData("npx.exe", "x@1.2.3+a.tgz")]
    [InlineData("npx.exe", "x@1.2.3-a.tgz")]
    [InlineData("npx.exe", "x@1.2.3-a.TGZ")]
    [InlineData("npx.exe", "x@1.2.3-a.tar")]
    [InlineData("npx.exe", "x@1.2.3+a.tar.gz")]
    [InlineData("npx.exe", "x@1.2.3-a.zip")]
    [InlineData("npx.exe", "@s/x@1.2.3-a.tgz")]
    [InlineData("npx.exe", "pkg@1.2.3\n")]
    [InlineData("uvx.exe", "name==1.2.3.whl")]
    [InlineData("uvx.exe", "name==1.2.3.tar.gz")]
    [InlineData("uvx.exe", "name==1.2.3.egg")]
    [InlineData("uvx.exe", "pkg==1.2.3\n")]
    [InlineData("dnx.exe", "Pkg@1.2.3-a.nupkg")]
    [InlineData("dnx.exe", "Pkg@1.2.3+a.zip")]
    [InlineData("dnx.exe", "Pkg@1.2.3\n")]
    public void Package_launcher_refuses_a_version_tag_spelling_an_archive_suffix_and_a_trailing_newline(string launcher, string spec)
    {
        Native(launcher);
        Assert.NotNull(Policy(launcher, spec));
        Assert.NotNull(Policy(launcher, "-y", spec));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(launcher, spec), _binDir));
    }

    // Criterion 4: a plain prerelease/build tag stays accepted and pinned
    [Theory]
    [InlineData("npx.exe")]
    public void Package_launcher_keeps_a_plain_prerelease_and_build_tag(string launcher)
    {
        Native(launcher);
        Assert.Null(Policy(launcher, "pkg@1.2.3-beta.1+build.5"));
        Assert.Null(Policy(launcher, "-y", "@s/pkg@1.2.3-rc.2"));
        Assert.Equal(64, McpServerPin.Compute(Stdio(launcher, "pkg@1.2.3-beta.1+build.5"), _binDir).Fingerprint.Length);
    }

    // MCP1AFIX11 criterion 1: npm-package-arg reads these as a mutable dist-tag (type=tag), not as a version; only strict semver.org syntax is an exact version
    [Theory]
    [InlineData("npx.exe", "pkg@1.2.3-a..b")]
    [InlineData("npx.exe", "pkg@1.2.3-rc.1.")]
    [InlineData("npx.exe", "pkg@1.2.3-.")]
    [InlineData("npx.exe", "pkg@999999999999999999.2.3")]
    [InlineData("npx.exe", "pkg@01.2.3")]
    [InlineData("npx.exe", "pkg@1.2.3-01")]
    [InlineData("npx.exe", "pkg@1.2.3-rc.01")]
    [InlineData("npx.exe", "pkg@1.2.3+")]
    [InlineData("npx.exe", "pkg@1.2.3+a..b")]
    [InlineData("npx.exe", "@s/pkg@1.2.3-a..b")]
    public void Npm_launcher_refuses_a_version_that_npm_reads_as_a_mutable_dist_tag(string launcher, string spec)
    {
        Native(launcher);
        Assert.NotNull(Policy(launcher, spec));
        Assert.NotNull(Policy(launcher, "-y", spec));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(launcher, spec), _binDir));
    }

    // MCP1AFIX11 criteria 1 and 3: a version over 256 characters is refused for every package launcher (npm limit for a version)
    [Theory]
    [InlineData("npx.exe", "pkg@", "1.2.3-")]
    [InlineData("dnx.exe", "Pkg@", "1.2.3-")]
    [InlineData("uvx.exe", "pkg==", "1.2.3rc")]
    public void Package_launcher_refuses_a_version_over_256_characters(string launcher, string name, string versionStart)
    {
        Native(launcher);
        var prefix = name + versionStart;
        var longSpec = prefix + new string('a', 260);
        var edgeSpec = prefix + new string('a', 256 - versionStart.Length);
        Assert.NotNull(Policy(launcher, longSpec));
        Assert.NotNull(Policy(launcher, "-y", longSpec));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(launcher, longSpec), _binDir));
        Assert.Null(Policy(launcher, edgeSpec)); // exactly 256 characters stays accepted
    }

    // MCP1AFIX11 criterion 2: strict semver.org versions stay accepted and pinned
    [Theory]
    [InlineData("npx.exe", "pkg@1.2.3")]
    [InlineData("npx.exe", "@scope/pkg@1.2.3-beta.1+build.5")]
    [InlineData("npx.exe", "pkg@1.2.3-0")]
    [InlineData("npx.exe", "pkg@1.2.3-alpha-1")]
    [InlineData("npx.exe", "pkg@0.0.0")]
    [InlineData("npx.exe", "pkg@999999999999999.2.3")]
    [InlineData("dnx.exe", "Pkg@1.2.3-beta.1+build.5")]
    public void Package_launcher_accepts_and_pins_a_strict_semver_version(string launcher, string spec)
    {
        Native(launcher);
        Assert.Null(Policy(launcher, spec));
        Assert.Null(Policy(launcher, "-y", spec));
        Assert.Equal(64, McpServerPin.Compute(Stdio(launcher, spec), _binDir).Fingerprint.Length);
    }

    // MCP1AFIX11 criterion 3: the NuGet (dnx) version uses the same strict grammar; the uvx PEP 440 pattern refuses malformed versions
    [Theory]
    [InlineData("dnx.exe", "Pkg@1.2.3-a..b")]
    [InlineData("dnx.exe", "Pkg@01.2.3")]
    [InlineData("dnx.exe", "Pkg@1.2.3-01")]
    [InlineData("dnx.exe", "Pkg@999999999999999999.2.3")]
    [InlineData("dnx.exe", "Pkg@1.2.3-rc.1.")]
    [InlineData("uvx.exe", "pkg==")]
    [InlineData("uvx.exe", "pkg==1.2.3-")]
    [InlineData("uvx.exe", "pkg==1.2.3..4")]
    public void Dnx_and_uvx_refuse_a_malformed_version(string launcher, string spec)
    {
        Native(launcher);
        Assert.NotNull(Policy(launcher, spec));
        Assert.NotNull(Policy(launcher, "-y", spec));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(launcher, spec), _binDir));
    }

    // Criterion 4: on a non-Windows host a ".." segment is followed by the kernel through a symlink, the text check cannot prove it; refused
    [Theory]
    [InlineData("link/../srv.py")]
    [InlineData("../srv.py")]
    [InlineData("srv/a/../../srv.py")]
    public void Dotdot_segment_in_a_path_argument_is_refused_on_a_non_windows_host_only(string tail)
    {
        Native("python.exe");
        var cwd = Directory.GetCurrentDirectory();
        var file = Path.Combine(cwd, "srv.py");
        var created = !File.Exists(file);
        if (created)
        {
            File.WriteAllText(file, "v1");
        }

        try
        {
            Assert.NotNull(PolicyOn(false, "python.exe", tail));
            Assert.NotNull(PolicyOn(false, "python.exe", Path.Combine(_root, "x", "..", "srv.py")));
            Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio("python.exe", tail), _binDir, AllFixed, false));
        }
        finally
        {
            if (created)
            {
                File.Delete(file);
            }
        }
    }

    // Criterion 4 (Windows side): the same parent form within the working directory stays accepted when the host is Windows
    [Fact]
    public void Parent_form_within_the_working_directory_is_still_accepted_on_a_windows_host()
    {
        Native("node.exe");
        var file = CwdFile(".js");
        using var cwdRoot = McpServerPin.UseOwnerRootForTests(Directory.GetCurrentDirectory());
        try
        {
            var name = Path.GetFileName(file);
            var form = ".." + Path.DirectorySeparatorChar + Path.GetFileName(Directory.GetCurrentDirectory()) + Path.DirectorySeparatorChar + name;
            Assert.Null(PolicyOn(true, "node.exe", form));
            Assert.Equal(64, McpServerPin.Compute(Stdio("node.exe", form), _binDir, AllFixed, true).Fingerprint.Length);
        }
        finally
        {
            File.Delete(file);
        }
    }

    // Criterion 5: a directory segment of the COMMAND ending in a dot is refused (C:\bin.\node.exe)
    [Theory]
    [InlineData("C:\\bin.\\node.exe")]
    [InlineData("C:/bin./node.exe")]
    [InlineData("C:\\bin \\node.exe")]
    [InlineData("bin./node.exe")]
    public void Command_with_a_directory_segment_ending_in_dot_or_space_is_refused(string command)
    {
        Native("node.exe");
        var server = Stdio(command, Script("a.js"));
        Assert.NotNull(McpServerPin.CheckLaunchPolicy(server, _binDir, AllFixed));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(server, _binDir, AllFixed));
    }

    private sealed class StallConnector : IMcpConnector
    {
        public IReadOnlyList<McpToolInfo> Tools { get; set; } = [];

        public int Connects { get; private set; }

        public bool StallList { get; set; }

        public TaskCompletionSource ListEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ReleaseList { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IMcpSession> ConnectAsync(McpServerDescriptor server, RunningProcessRegistry processes, CancellationToken ct)
        {
            Connects++;
            return Task.FromResult<IMcpSession>(new Session(this));
        }

        private sealed class Session(StallConnector owner) : IMcpSession
        {
            public async Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(CancellationToken ct)
            {
                if (owner.StallList)
                {
                    owner.ListEntered.TrySetResult();
                    await owner.ReleaseList.Task.WaitAsync(ct);
                }

                return owner.Tools;
            }

            public Task<McpCallOutcome> CallToolAsync(string toolName, IReadOnlyDictionary<string, object?> input, CancellationToken ct) =>
                Task.FromResult(new McpCallOutcome(true, "out", null, TrustLabel.Trusted));

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
