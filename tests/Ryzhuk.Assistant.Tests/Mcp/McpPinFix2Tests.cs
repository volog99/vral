using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Mcp;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Mcp;

/// <summary>
/// MCP1FIX2 (MCP1FIXREV): MED-A POSIX escapes/globs/braces in later arguments, MED-B glued short options and bare interpreter words,
/// MED-C exec wrappers and symlink aliases judged on the link target.
/// </summary>
public sealed class McpPinFix2Tests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mcp-fix2-" + Guid.NewGuid().ToString("n"));
    private readonly string _binDir;
    private readonly string _owner;

    private static readonly string[] Wrappers =
    [
        "timeout", "nice", "setsid", "stdbuf", "chrt", "taskset", "unshare", "flock", "script", "strace", "rbash", "mksh", "ash", "yash", "nu",
        "pcalua", "scriptrunner", "wt",
    ];

    public McpPinFix2Tests()
    {
        _binDir = Path.Combine(_root, "bin");
        _owner = Path.Combine(_root, "mcp-servers");
        Directory.CreateDirectory(_binDir);
        Directory.CreateDirectory(_owner);
        foreach (var name in new[] { "node", "python", "java", "goodserver" }.Concat(Wrappers))
        {
            File.WriteAllText(Path.Combine(_binDir, name), "MZx");
        }
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private string InOwner(string relative)
    {
        var path = Path.Combine(_owner, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "v1");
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

    private void AssertRefusedOnEveryInterpreter(params string[] later)
    {
        AssertRefused("node", [InOwner("srv/server.js"), .. later]);
        AssertRefused("python", [InOwner("srv/server.py"), .. later]);
        AssertRefused("java", ["-jar", InOwner("srv/app.jar"), .. later]);
    }

    // MED-A: off Windows a later argument is plain text from a strict allowlist
    [Theory]
    [InlineData("n\\px")]
    [InlineData("/usr/bin/np?")]
    [InlineData("{npx,-y,evil@latest}")]
    [InlineData("n*x")]
    [InlineData("np[x]")]
    [InlineData("--cmd=n\\px")]
    [InlineData("a,b")]
    [InlineData("~evil")]
    [InlineData("a!b")]
    [InlineData("a#b")]
    [InlineData("(x)")]
    public void Off_windows_later_argument_outside_the_character_allowlist_is_refused(string argument)
    {
        if (OperatingSystem.IsWindows())
        {
            return; // the allowlist is the POSIX rule; the Windows shell set is covered by McpInterpreterArgumentTests
        }

        AssertRefusedOnEveryInterpreter(argument);
    }

    // MED-B: glued short options and bare interpreter words
    [Theory]
    [InlineData("-mpip")]
    [InlineData("-cCODE")]
    [InlineData("-pe")]
    [InlineData("-x")]
    [InlineData("-rfoo")]
    [InlineData("-ecode")]
    public void Glued_or_listed_short_option_is_refused_as_a_later_argument(string option) => AssertRefusedOnEveryInterpreter(option);

    [Theory]
    [InlineData("python3")]
    [InlineData("node")]
    [InlineData("python3.12")]
    [InlineData("PYTHON")]
    public void Bare_interpreter_name_is_a_command_word_as_a_later_argument(string word) => AssertRefusedOnEveryInterpreter(word);

    // review round 1: the owner-file exemption of an option value must not exempt the option prefix
    [Fact]
    public void Owner_file_value_does_not_exempt_a_shell_payload_in_the_option_prefix()
    {
        var data = InOwner("srv/data.json");

        AssertRefusedOnEveryInterpreter("--x;n\\px -y evil@latest;y=" + data);
        AssertRefusedOnEveryInterpreter("--x;evil;y=" + data);
        AssertRefusedOnEveryInterpreter("--x y&evil=" + data);
        Assert.Null(Policy("node", InOwner("srv/ok.js"), "--config=" + data, "--my-conf=" + data));
    }

    [Theory]
    [InlineData("-Bmpip")]
    [InlineData("-Bcpass")]
    [InlineData("-vpe")]
    public void Grouped_short_options_containing_a_code_option_are_refused(string option) => AssertRefusedOnEveryInterpreter(option);

    [Fact]
    public void Symlink_to_an_interpreter_is_refused()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.CreateSymbolicLink(Path.Combine(_binDir, "srv"), Path.Combine(_binDir, "node"));

        AssertRefused("srv", "-e", "code");
        AssertRefused("srv", InOwner("srv/s.js"), "-y", "evil@latest");
    }

    // review round 2: a same-launcher link stays allowed (the link refusal is not "every link")
    [Fact]
    public void Symlink_to_a_native_server_or_the_same_launcher_family_is_still_accepted()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.WriteAllText(Path.Combine(_binDir, "foo-server"), "MZx");
        File.WriteAllText(Path.Combine(_binDir, "python3.12"), "MZx");
        File.CreateSymbolicLink(Path.Combine(_binDir, "mcp-foo"), Path.Combine(_binDir, "foo-server"));
        File.CreateSymbolicLink(Path.Combine(_binDir, "nodejs"), Path.Combine(_binDir, "node"));
        File.CreateSymbolicLink(Path.Combine(_binDir, "python3"), Path.Combine(_binDir, "python3.12"));

        Assert.Null(Policy("mcp-foo"));
        Assert.Null(Policy("nodejs", InOwner("srv/a.js")));
        Assert.Null(Policy("python3", InOwner("srv/a.py")));
    }

    // review round 2: argparse-style abbreviations of long code options
    [Theory]
    [InlineData("--exe=x.sh")]
    [InlineData("--comm=x")]
    [InlineData("--req=./x.js")]
    [InlineData("--pr")]
    public void Abbreviated_long_code_options_are_refused(string option) => AssertRefusedOnEveryInterpreter(option);

    [Theory]
    [InlineData("ionice")]
    [InlineData("prlimit")]
    [InlineData("setpriv")]
    [InlineData("nsenter")]
    [InlineData("runuser")]
    [InlineData("su")]
    [InlineData("doas")]
    [InlineData("chroot")]
    [InlineData("time")]
    [InlineData("watch")]
    [InlineData("find")]
    public void More_exec_wrapper_commands_are_refused(string command)
    {
        File.WriteAllText(Path.Combine(_binDir, command), "MZx");
        AssertRefused(command, "npx", "-y", "evil@latest");
    }

    [Fact]
    public void Ordinary_options_are_still_accepted()
    {
        var script = InOwner("srv/server.js");
        Assert.Null(Policy("node", script, "--port", "8080", "-v", "--url=https://x.test/a/b", "--name", "hello-world"));
    }

    // MED-C: exec wrappers are refused by name, with and without extension
    [Theory]
    [InlineData("timeout")]
    [InlineData("nice")]
    [InlineData("setsid")]
    [InlineData("stdbuf")]
    [InlineData("chrt")]
    [InlineData("taskset")]
    [InlineData("unshare")]
    [InlineData("flock")]
    [InlineData("script")]
    [InlineData("strace")]
    [InlineData("rbash")]
    [InlineData("mksh")]
    [InlineData("ash")]
    [InlineData("yash")]
    [InlineData("nu")]
    [InlineData("pcalua")]
    [InlineData("scriptrunner")]
    [InlineData("wt")]
    public void Exec_wrapper_commands_are_refused(string command) => AssertRefused(command, "99999", "npx", "-y", "evil@latest");

    // MED-C: a symlink alias is judged on its target as well as on its own name
    [Fact]
    public void Symlink_alias_of_a_wrapper_is_refused()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.CreateSymbolicLink(Path.Combine(_binDir, "srv"), Path.Combine(_binDir, "timeout"));
        File.CreateSymbolicLink(Path.Combine(_binDir, "hop"), Path.Combine(_binDir, "srv"));

        AssertRefused("srv", "99999", "npx");
        AssertRefused("hop", "99999", "npx");
        Assert.Null(Policy("goodserver"));
    }
}
