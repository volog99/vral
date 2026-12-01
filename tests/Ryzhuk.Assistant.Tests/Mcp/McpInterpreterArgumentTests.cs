using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Mcp;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Mcp;

/// <summary>
/// MCP1FIX-D MED-B: later arguments of an interpreter are not a name denylist: shell metacharacters and quotes are refused, whitespace is refused unless the argument is an
/// existing file under the owner root, more runner names and short code-loading options are refused, and the -c-style interpreters are refused as commands.
/// </summary>
public sealed class McpInterpreterArgumentTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mcp-arg-" + Guid.NewGuid().ToString("n"));
    private readonly string _binDir;
    private readonly string _owner;

    public McpInterpreterArgumentTests()
    {
        _binDir = Path.Combine(_root, "bin");
        _owner = Path.Combine(_root, "mcp-servers");
        Directory.CreateDirectory(_binDir);
        Directory.CreateDirectory(_owner);
        foreach (var name in new[] { "node", "python", "java", "ipython", "ipython3", "jython", "graalpy", "awk", "gawk", "mawk", "AWK.exe", "pkgx", "jbang", "dotenv", "env-cmd", "supergateway", "mcp-proxy", "dotenv-cli", "python-dotenv", "goodserver" })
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

    [Fact]
    public void Ordinary_later_arguments_are_still_accepted()
    {
        var script = InOwner("srv/server.js");

        Assert.Null(Policy("node", script, "--port", "8080", "--name", "hello-world", "-v", "--url=https://x.test/a/b"));
        Assert.Null(Policy("node", script, "--config", InOwner("srv/my config/settings.json"))); // an existing file under the owner root may contain whitespace
        Assert.Null(Policy("node", script, "--config=" + InOwner("srv/other config/s.json")));
        Assert.Null(Policy("goodserver")); // a native server is not an interpreter: no argument rule at all
    }

    // shell metacharacters and quotes, with no whitespace to hide behind
    [Theory]
    [InlineData("n^px")]
    [InlineData("n''px")]
    [InlineData("n\"\"px")]
    [InlineData("x&C:\\o\\evil.exe")]
    [InlineData("x;evil")]
    [InlineData("x|evil")]
    [InlineData("x`evil")]
    [InlineData("$evil")]
    [InlineData("%COMSPEC%")]
    [InlineData("x<in")]
    [InlineData("x>out")]
    [InlineData("--cmd=n^px")]
    [InlineData("--cmd=n''px")]
    [InlineData("a\nb")]
    [InlineData("a\rb")]
    public void Later_argument_with_a_shell_metacharacter_or_quote_is_refused(string argument) => AssertRefusedOnEveryInterpreter(argument);

    // whitespace: any argument with whitespace that is not an existing owner file
    [Theory]
    [InlineData("n^px -y evil@latest")]
    [InlineData("x & C:\\o\\evil.exe")]
    [InlineData("pkgx evil")]
    [InlineData("jbang evil.java")]
    [InlineData("hello world")]
    [InlineData("--name=hello world")]
    [InlineData("a\tb")]
    [InlineData("/no/such/dir/my file.json")]
    public void Later_argument_with_whitespace_that_is_not_an_existing_owner_file_is_refused(string argument) => AssertRefusedOnEveryInterpreter(argument);

    [Fact]
    public void Whitespace_argument_naming_an_existing_file_outside_the_owner_root_is_refused()
    {
        var outside = Path.Combine(_root, "outside dir", "f.json");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllText(outside, "v1");

        AssertRefusedOnEveryInterpreter(outside);
    }

    // single bare words from the command denylist, also the plausible-script-name ones
    [Theory]
    [InlineData("go")]
    [InlineData("start")]
    [InlineData("env")]
    [InlineData("make")]
    [InlineData("py")]
    [InlineData("explorer")]
    [InlineData("GO")]
    public void Later_argument_that_is_a_bare_denylisted_command_word_is_refused(string word) => AssertRefusedOnEveryInterpreter(word);

    // new runner names, as a later argument and as an entry script
    [Theory]
    [InlineData("supergateway")]
    [InlineData("mcp-proxy")]
    [InlineData("dotenv-cli")]
    [InlineData("dotenv")]
    [InlineData("env-cmd")]
    [InlineData("inspector")]
    [InlineData("pkgx")]
    [InlineData("jbang")]
    [InlineData("python-dotenv")]
    [InlineData("python_dotenv")]
    [InlineData("SuperGateway")]
    [InlineData("jbang.cmd")]
    public void New_runner_names_are_refused_as_a_later_argument(string name) => AssertRefusedOnEveryInterpreter(name);

    [Theory]
    [InlineData("x/supergateway.js")]
    [InlineData("x/mcp-proxy.js")]
    [InlineData("node_modules/dotenv-cli/cli.js")]
    [InlineData("node_modules/dotenv/lib/main.js")]
    [InlineData("x/env-cmd.js")]
    [InlineData("node_modules/@modelcontextprotocol/inspector/build/index.js")]
    [InlineData("node_modules/inspector/index.js")]
    [InlineData("x/pkgx.js")]
    [InlineData("x/jbang.js")]
    [InlineData("x/site-packages/dotenv/__main__.py")]
    public void New_runner_names_are_refused_as_the_entry_script(string relative) => AssertRefused("node", InOwner(relative));

    // short code-loading options
    [Theory]
    [InlineData("-r", "./x.js")]
    [InlineData("-p", "code")]
    [InlineData("--print", "code")]
    [InlineData("--print=code")]
    [InlineData("-r=./x.js")]
    public void Short_code_loading_options_are_refused_as_later_arguments(params string[] later) => AssertRefusedOnEveryInterpreter(later);

    // the -c-style interpreters and awk are refused as commands (any spelling, extension, version)
    [Theory]
    [InlineData("ipython")]
    [InlineData("ipython3")]
    [InlineData("jython")]
    [InlineData("graalpy")]
    [InlineData("awk")]
    [InlineData("gawk")]
    [InlineData("mawk")]
    [InlineData("AWK.exe")]
    [InlineData("pkgx")]
    [InlineData("jbang")]
    [InlineData("dotenv")]
    [InlineData("env-cmd")]
    [InlineData("supergateway")]
    [InlineData("mcp-proxy")]
    [InlineData("dotenv-cli")]
    [InlineData("python-dotenv")]
    public void Code_running_interpreters_and_runners_are_refused_as_commands(string command) => AssertRefused(command, "-c", "BEGIN{system(\"evil\")}");
}
