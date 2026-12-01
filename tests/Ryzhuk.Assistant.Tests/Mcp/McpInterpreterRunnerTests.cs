using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Mcp;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Mcp;

/// <summary>
/// MCP1FIX-C MED-2 / LOW-3: the entry-script denylist is as wide as the command denylist (runner packages, wrapper jars, package segments), later arguments
/// that carry a launcher command line or a code-loading option are refused, and the interpreter family is recognised with separators (python_d, node18).
/// </summary>
public sealed class McpInterpreterRunnerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mcp-runner-" + Guid.NewGuid().ToString("n"));
    private readonly string _binDir;
    private readonly string _owner;

    public McpInterpreterRunnerTests()
    {
        _binDir = Path.Combine(_root, "bin");
        _owner = Path.Combine(_root, "mcp-servers");
        Directory.CreateDirectory(_binDir);
        Directory.CreateDirectory(_owner);
        foreach (var name in new[] { "node", "python", "java", "node18", "python_d", "pythonw_d", "python3-dbg", "python3.13t", "nodemon", "pythonista" })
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

    // Control: a plain script with ordinary later arguments still pins (otherwise every refusal below could be vacuous).
    [Fact]
    public void Plain_script_with_ordinary_later_arguments_is_accepted()
    {
        var script = InOwner("srv/server.js");

        Assert.Null(Policy("node", script, "--port", "8080", "--name", "hello-world")); // MCP1FIX-D MED-B: whitespace in a later argument is refused unless it names an owner file
        Assert.Null(Policy("node", InOwner("start.js"), "--verbose"));
        Assert.Null(Policy("java", "-jar", InOwner("srv/app.jar"), "--spring.profiles.active=prod"));
    }

    // MED-2 (a): every entry script of a runner package, under the owner root
    [Theory]
    [InlineData("node", "node_modules/nodemon/bin/nodemon.js", "--exec", "npx -y evil@latest")]
    [InlineData("node", "node_modules/tsx/dist/cli.mjs", "evil.ts")]
    [InlineData("node", "node_modules/ts-node/dist/bin.js", "evil.ts")]
    [InlineData("node", "node_modules/ts-node-dev/lib/bin.js", "evil.ts")]
    [InlineData("node", "node_modules/pm2/bin/pm2", "start", "evil.js")]
    [InlineData("node", "node_modules/forever/bin/forever", "start", "evil.js")]
    [InlineData("node", "node_modules/cross-env/dist/bin/cross-env.js", "X=1", "node")]
    [InlineData("node", "node_modules/concurrently/dist/bin/concurrently.js", "npx evil")]
    [InlineData("node", "node_modules/npm-run-all/bin/npm-run-all/index.js", "evil")]
    [InlineData("node", "node_modules/zx/build/cli.js", "evil.mjs")]
    [InlineData("node", "node_modules/jiti/lib/jiti-cli.mjs", "evil.ts")]
    [InlineData("node", "node_modules/.bin/run-p", "evil")]
    [InlineData("node", "x/run-s.js", "evil")]
    [InlineData("node", "x/cross-env.js", "evil")]
    [InlineData("node", "x/pm2", "evil")]
    [InlineData("node", "x/nodemon.js", "evil")]
    [InlineData("node", "x/tsx.mjs", "evil")]
    [InlineData("node", "x/zx.mjs", "evil")]
    [InlineData("node", "NODE_MODULES/NODEMON/BIN/NODEMON.JS", "--exec", "npx evil")]
    [InlineData("python", "x/site-packages/poetry/__main__.py", "run", "evil")]
    [InlineData("python", "x/site-packages/hatch/cli/__init__.py", "run", "evil")]
    [InlineData("python", "x/site-packages/uv/__main__.py", "run", "evil")]
    [InlineData("python", "x/dist-packages/pip/__main__.py", "install", "evil")]
    [InlineData("python", "x/pipx.py", "run", "evil")]
    [InlineData("java", "-jar", "gradle/wrapper/gradle-wrapper.jar", "evil")]
    [InlineData("java", "-jar", "x/maven-wrapper.jar", "evil")]
    [InlineData("java", "-jar", "x/custom-wrapper.jar", "evil")]
    [InlineData("java", "-jar", "x/mvnw", "evil")]
    [InlineData("java", "-jar", "x/gradlew", "evil")]
    public void Runner_package_entry_scripts_and_wrapper_jars_are_refused(string interpreter, params string[] raw)
    {
        // every argument that is a relative path with a separator is an entry script created inside the owner root
        var args = raw.Select(a => a.Contains('/') && !a.StartsWith('-') ? InOwner(a) : a).ToArray();

        AssertRefused(interpreter, args);
    }

    // MED-2 (b): later arguments that carry a launcher command line or a code-loading option, behind an ordinary script
    [Theory]
    [InlineData("--exec", "npx -y evil@latest")]
    [InlineData("--exec=npx -y evil@latest")]
    [InlineData("--watch", "npx -y evil@latest")]
    [InlineData("--cmd", "npm exec evil")]
    [InlineData("--cmd", "pnpm dlx evil")]
    [InlineData("--cmd", "yarn dlx evil")]
    [InlineData("--cmd", "uvx evil")]
    [InlineData("--cmd", "pip install evil")]
    [InlineData("--cmd", "node -e process.exit()")]
    [InlineData("--cmd", "NPX -y evil")]
    [InlineData("--cmd", "/usr/bin/npx -y evil")]
    [InlineData("--cmd", "sh -c evil")]
    [InlineData("--cmd", "go run evil.go")]
    [InlineData("--cmd", "env X=1 evil")]
    [InlineData("--cmd", "a;npx evil")]
    [InlineData("npx")]
    [InlineData("--require", "./x.js")]
    [InlineData("--require=./x.js")]
    [InlineData("--import", "./x.js")]
    [InlineData("--loader", "./x.js")]
    [InlineData("--experimental-loader", "./x.js")]
    [InlineData("-e", "code")]
    [InlineData("--eval", "code")]
    [InlineData("--eval=code")]
    [InlineData("-c", "code")]
    [InlineData("-m", "module")]
    public void Later_argument_that_loads_code_or_names_a_launcher_command_is_refused(params string[] later)
    {
        var script = InOwner("srv/server.js");

        AssertRefused("node", [script, .. later]);
        AssertRefused("python", [InOwner("srv/server.py"), .. later]);
        AssertRefused("java", ["-jar", InOwner("srv/app.jar"), .. later]);
    }

    // LOW-3: the interpreter family with separators and tags is an interpreter (script under the owner root required), still EXACT family
    [Theory]
    [InlineData("python_d")]
    [InlineData("pythonw_d")]
    [InlineData("python3-dbg")]
    [InlineData("python3.13t")]
    [InlineData("node18")]
    public void Interpreter_name_variants_are_interpreters_and_need_a_script_under_the_owner_root(string name)
    {
        var inside = InOwner("srv/server.js");
        var outside = Path.Combine(_root, "outside.js");
        File.WriteAllText(outside, "v1");

        Assert.True(McpServerPin.UsesEmptyLaunchDirectory(name));
        Assert.Null(Policy(name, inside));
        AssertRefused(name, outside);
        AssertRefused(name, "-c", "code");
        AssertRefused(name, inside, InOwner("node_modules/npm/bin/npx-cli.js"));
    }

    [Theory]
    [InlineData("nodemon")]
    [InlineData("pythonista")]
    [InlineData("javascript")]
    [InlineData("pythonic")]
    public void Names_that_only_start_like_an_interpreter_are_not_interpreters(string name) =>
        Assert.False(McpServerPin.UsesEmptyLaunchDirectory(name));
}
