using System.Diagnostics;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Mcp;

/// <summary>
/// MCP1FIX-A HIGH-1/MED-3: an interpreter (node, python, dotnet, java) is not a trampoline to a package launcher. The script must sit under the owner MCP root,
/// no option may precede it, no launcher entry script may be named, and the interpreter runs in an empty launch directory with the allowlisted environment.
/// </summary>
public sealed class McpInterpreterTrampolineTests : IDisposable
{
    private readonly string _root = Path.Combine(Directory.GetCurrentDirectory(), "rz-mcp-tramp-" + Guid.NewGuid().ToString("n")); // under the cwd, not %TEMP%: GetRelativePath across drives (D:\ checkout, C:\ temp) returns an absolute path, so the relative forms would not be relative
    private readonly string _binDir;
    private readonly string _owner;
    private readonly string _hostOnlyVariable = "RYZHUK_TEST_HOST_ONLY_" + Guid.NewGuid().ToString("n");

    public McpInterpreterTrampolineTests()
    {
        _binDir = Path.Combine(_root, "bin");
        _owner = Path.Combine(_root, "mcp-servers");
        Directory.CreateDirectory(_binDir);
        Directory.CreateDirectory(_owner);
        foreach (var name in new[] { "node", "python", "python3", "pypy", "dotnet", "java" })
        {
            File.WriteAllText(Path.Combine(_binDir, name), "MZx");
        }
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(_hostOnlyVariable, null);
        TestDirectories.DeleteRecursive(_root);
    }

    private string InOwner(string relative, string content = "v1")
    {
        var path = Path.Combine(_owner, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static McpServerDescriptor Stdio(string command, params string[] args) =>
        new() { Id = "srv", Name = "Srv", Transport = McpTransportKind.Stdio, Command = command, Arguments = args.ToList(), Enabled = true, CreatedAt = "x" };

    private string? Policy(string command, params string[] args) => McpServerPin.CheckLaunchPolicy(Stdio(command, args), _binDir, ownerRoot: _owner);

    private void AssertRefused(string command, params string[] args)
    {
        Assert.NotNull(Policy(command, args));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio(command, args), _binDir, ownerRoot: _owner));
    }

    // Control: a plain script under the owner root still pins (otherwise every refusal below could be vacuous).
    [Theory]
    [InlineData("node", "srv/server.js")]
    [InlineData("python", "srv/server.py")]
    [InlineData("python3", "server.py")]
    [InlineData("dotnet", "srv/server.dll")]
    public void Script_under_the_owner_root_is_accepted_and_pinned(string interpreter, string script)
    {
        var path = InOwner(script);

        Assert.Null(Policy(interpreter, path));
        Assert.NotNull(McpServerPin.Compute(Stdio(interpreter, path), _binDir, ownerRoot: _owner).Fingerprint);
        Assert.Null(Policy(interpreter, path, "--flag", "value"));
    }

    [Fact]
    public void Dotnet_exec_and_java_jar_under_the_owner_root_are_accepted()
    {
        Assert.Null(Policy("dotnet", "exec", InOwner("a/srv.dll")));
        Assert.Null(Policy("java", "-jar", InOwner("a/srv.jar")));
    }

    // HIGH-1: every trampoline spelling, the script INSIDE the owner root so that only the launcher-entry rule can refuse it
    [Theory]
    [InlineData("node", "node_modules/npm/bin/npx-cli.js", "-y", "evil@latest")]
    [InlineData("node", "node_modules/npm/bin/npm-cli.js", "exec", "evil")]
    [InlineData("node", "NODE_MODULES/NPM/BIN/NPX-CLI.JS", "-y", "evil@latest")]
    [InlineData("node", "x/npx-cli.js", "-y", "evil@latest")]
    [InlineData("node", "x/Npm-Cli.JS", "install")]
    [InlineData("node", "x/npx", "-y", "evil@latest")]
    [InlineData("node", "x/npm", "exec", "evil")]
    [InlineData("node", "x/pnpm.cjs", "dlx", "evil")]
    [InlineData("node", "x/pnpm.js", "dlx", "evil")]
    [InlineData("node", "x/yarn.js", "dlx", "evil")]
    [InlineData("node", "x/corepack", "pnpm")]
    [InlineData("node", "lib/node_modules/corepack/dist/corepack.js", "pnpm")]
    [InlineData("node", "lib/node_modules/npm/index.js")]
    [InlineData("python", "x/site-packages/pipx/__main__.py", "run", "evil")]
    [InlineData("python", "x/site-packages/pip/__main__.py", "install", "evil")]
    [InlineData("python", "x/site-packages/uv/__main__.py", "tool", "run", "evil")]
    [InlineData("python3", "x/SITE-PACKAGES/PIPX/__MAIN__.PY", "run", "evil")]
    [InlineData("python", "x/pipx.py", "run", "evil")]
    [InlineData("python", "x/uvx", "evil")]
    [InlineData("pypy", "x/site-packages/pipx/__main__.py", "run", "evil")]
    [InlineData("dotnet", "sdk/9.0.100/dotnet.dll", "tool", "exec", "evil")]
    [InlineData("dotnet", "x/Dotnet.DLL", "new", "console")]
    [InlineData("dotnet", "x/sdk/9.0.100/MSBuild.dll", "-t:restore")]
    public void Interpreter_naming_a_package_launcher_entry_script_is_refused(string interpreter, string script, params string[] rest)
    {
        var path = InOwner(script);

        AssertRefused(interpreter, [path, .. rest]);
    }

    [Fact]
    public void Dotnet_exec_naming_the_dotnet_host_dll_is_refused()
    {
        AssertRefused("dotnet", "exec", InOwner("sdk/9.0.100/dotnet.dll"), "tool", "exec", "evil");
    }

    // The same entry script reached through a relative path (resolved against the host cwd), a dot segment and a backslash spelling
    [Fact]
    public void Trampoline_script_is_refused_in_relative_dot_and_mixed_separator_spellings()
    {
        var path = InOwner("node_modules/npm/bin/npx-cli.js");
        var relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), path);
        var dotted = Path.Combine(_owner, "node_modules", ".", "npm", "bin", "npx-cli.js");

        AssertRefused("node", relative, "-y", "evil@latest");
        AssertRefused("node", dotted, "-y", "evil@latest");
    }

    // HIGH-1 (b): the script must be under the owner root, whatever its name
    [Fact]
    public void Script_outside_the_owner_root_is_refused()
    {
        var outside = Path.Combine(_root, "other", "server.js");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllText(outside, "v1");
        var sibling = Path.Combine(_root, "mcp-servers-evil", "server.js"); // shares the root text as a prefix
        Directory.CreateDirectory(Path.GetDirectoryName(sibling)!);
        File.WriteAllText(sibling, "v1");
        InOwner("srv/ok.js");
        var traversal = Path.Combine(_owner, "srv", "..", "..", "other", "server.js");

        AssertRefused("node", outside);
        AssertRefused("node", sibling);
        AssertRefused("node", traversal);
        AssertRefused("python", outside);
        AssertRefused("dotnet", "exec", outside);
        AssertRefused("java", "-jar", outside);
    }

    [Fact]
    public void Script_reached_through_a_link_inside_the_owner_root_is_refused()
    {
        var outside = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "server.js"), "v1");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(_owner, "link"), outside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return; // symbolic links are not available here
        }

        AssertRefused("node", Path.Combine(_owner, "link", "server.js"));
    }

    // Fail closed: no owner root on disk means no interpreter script can be pinned
    [Fact]
    public void Missing_owner_root_refuses_every_interpreter_script()
    {
        var script = InOwner("srv/server.js");
        var absentRoot = Path.Combine(_root, "no-such-root");

        Assert.NotNull(McpServerPin.CheckLaunchPolicy(Stdio("node", script), _binDir, ownerRoot: absentRoot));
        Assert.Throws<McpLaunchPolicyException>(() => McpServerPin.Compute(Stdio("node", script), _binDir, ownerRoot: absentRoot));
    }

    // Production default options: no explicit root, the default is <data>/mcp-servers, so a script in a temp directory is refused
    [Fact]
    public void Default_owner_root_is_the_mcp_servers_folder_of_the_data_directory_and_refuses_a_script_elsewhere()
    {
        var script = InOwner("srv/server.js");

        Assert.Equal(Path.Combine(AssistantDataPaths.ResolveRootDirectory(), McpServerPin.OwnerRootFolderName), McpServerPin.DefaultOwnerRoot());
        Assert.Equal("mcp-servers", McpServerPin.OwnerRootFolderName);
        Assert.NotNull(McpServerPin.CheckLaunchPolicy(Stdio("node", script), _binDir));
    }

    // HIGH-1 (c): options before the script load code (node -r, python -c) or change what runs
    [Theory]
    [InlineData("node", "-r", "{s}", "{s}")]
    [InlineData("node", "--require", "{s}", "{s}")]
    [InlineData("node", "--require={s}", "{s}")]
    [InlineData("node", "--import", "{s}", "{s}")]
    [InlineData("node", "--loader", "{s}", "{s}")]
    [InlineData("node", "--experimental-loader=x", "{s}")]
    [InlineData("node", "-e", "x", "{s}")]
    [InlineData("node", "--eval", "x", "{s}")]
    [InlineData("node", "-p", "x", "{s}")]
    [InlineData("node", "--inspect", "{s}")]
    [InlineData("python", "-c", "x", "{s}")]
    [InlineData("python", "-m", "pipx", "{s}")]
    [InlineData("python", "-i", "{s}")]
    [InlineData("python", "-W", "ignore", "{s}")]
    [InlineData("python", "-X", "importtime", "{s}")]
    [InlineData("pypy", "-c", "x", "{s}")]
    [InlineData("dotnet", "--roll-forward", "Major", "{d}")]
    [InlineData("dotnet", "exec", "--depsfile", "{d}", "{d}")]
    [InlineData("dotnet", "tool", "exec", "{d}")]
    [InlineData("java", "-cp", "{s}", "-jar", "{s}")]
    [InlineData("java", "-Dx=1", "-jar", "{s}")]
    public void Option_before_the_script_is_refused(string interpreter, params string[] raw)
    {
        var script = InOwner("srv/server.js");
        var dll = InOwner("srv/server.dll");
        var args = raw.Select(a => a.Replace("{s}", script).Replace("{d}", dll)).ToArray();

        AssertRefused(interpreter, args);
    }

    // HIGH-1 (c): later arguments that name a launcher entry script (absolute, relative, case variant) are refused too
    [Fact]
    public void Argument_after_the_script_naming_a_launcher_entry_script_is_refused()
    {
        var script = InOwner("srv/server.js");
        var npx = InOwner("node_modules/npm/bin/npx-cli.js");
        var pipx = InOwner("x/site-packages/pipx/__main__.py");

        AssertRefused("node", script, npx);
        AssertRefused("node", script, "--flag", npx.ToUpperInvariant());
        AssertRefused("node", script, Path.GetRelativePath(Directory.GetCurrentDirectory(), npx));
        AssertRefused("python", InOwner("srv/server.py"), pipx);
        AssertRefused("node", script, "npx-cli.js");
    }

    // HIGH-1 (d): interpreters run in a dedicated empty launch directory, like the package launchers
    [Theory]
    [InlineData("node", true)]
    [InlineData("node.exe", true)]
    [InlineData("python3.13", true)]
    [InlineData("pythonw.exe", true)]
    [InlineData("pypy3", true)]
    [InlineData("dotnet", true)]
    [InlineData("java", true)]
    [InlineData("javaw.exe", true)]
    [InlineData("npx", true)]
    [InlineData("uvx", true)]
    [InlineData("mcp-native.exe", false)]
    [InlineData("nodemon", false)]
    [InlineData("", false)]
    public void Interpreters_and_package_launchers_use_an_empty_launch_directory(string command, bool expected) =>
        Assert.Equal(expected, McpServerPin.UsesEmptyLaunchDirectory(command));

    [Fact]
    public void Interpreter_starts_in_a_fresh_empty_directory_and_its_script_argument_becomes_absolute()
    {
        var script = InOwner("srv/server.js");
        var relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), script);
        var provider = new McpLaunchDirectoryProvider(_root);

        var psi = McpGatewayClient.BuildStartInfo(Stdio("node", relative, "--flag"), provider, out var launchPath);

        Assert.NotNull(launchPath);
        Assert.Equal(launchPath, psi.WorkingDirectory);
        Assert.Empty(Directory.GetFileSystemEntries(launchPath));
        Assert.Equal([script, "--flag"], psi.ArgumentList);
    }

    [Fact]
    public void Interpreter_without_a_launch_directory_provider_is_refused()
    {
        Assert.Throws<McpLaunchDirectoryException>(() => McpGatewayClient.BuildStartInfo(Stdio("node", InOwner("srv/server.js")), null, out _));
    }

    // MED-3: the child gets the allowlisted environment only, with HOME/USERPROFILE redirected to its launch directory
    [Fact]
    public void Child_environment_drops_host_only_variables_and_redirects_home_to_the_launch_directory()
    {
        Environment.SetEnvironmentVariable(_hostOnlyVariable, "host-secret-value");
        var provider = new McpLaunchDirectoryProvider(_root);

        var psi = McpGatewayClient.BuildStartInfo(Stdio("node", InOwner("srv/server.js")), provider, out var launchPath);

        Assert.DoesNotContain(psi.Environment.Keys, key => string.Equals(key, _hostOnlyVariable, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(psi.Environment.Values, value => value == "host-secret-value");
        Assert.Equal(launchPath, psi.Environment["HOME"]);
        Assert.Equal(launchPath, psi.Environment["USERPROFILE"]);
        foreach (var key in psi.Environment.Keys)
        {
            Assert.True(
                key is "HOME" or "USERPROFILE" || Ryzhuk.Assistant.Core.Runtime.ProcessEnvironmentAllowlist.AllowedNames.Contains(key),
                "unexpected variable " + key);
        }
    }

    [Fact]
    public void Native_server_without_a_launch_directory_gets_the_allowlisted_environment_and_no_home()
    {
        Environment.SetEnvironmentVariable(_hostOnlyVariable, "host-secret-value");
        var host = Environment.GetEnvironmentVariable("HOME");

        var psi = McpGatewayClient.BuildStartInfo(Stdio("mcp-native.exe"), null, out var launchPath);

        Assert.Null(launchPath);
        Assert.DoesNotContain(psi.Environment.Keys, key => string.Equals(key, _hostOnlyVariable, StringComparison.OrdinalIgnoreCase));
        Assert.False(psi.Environment.TryGetValue("HOME", out var home) && host is not null && home == host, "the real HOME must not reach the child");
    }
}
