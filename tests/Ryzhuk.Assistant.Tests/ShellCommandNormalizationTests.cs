using Ryzhuk.Assistant.Core.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>Collaudo reale del 28/09: un modello locale ha mandato <c>command: "git add"</c> a shell.run.</summary>
public sealed class ShellCommandNormalizationTests
{
    [Fact]
    public void Programma_e_sottocomando_nello_stesso_campo_vengono_separati()
    {
        var (program, args) = MissionRunner.NormalizeShellCommand("git add", ["hello.txt"]);
        Assert.Equal("git", program);
        Assert.Equal(["add", "hello.txt"], args);
    }

    [Fact]
    public void Forma_gia_corretta_resta_invariata()
    {
        var (program, args) = MissionRunner.NormalizeShellCommand("git", ["commit", "-m", "collaudo: hello.txt"]);
        Assert.Equal("git", program);
        Assert.Equal(["commit", "-m", "collaudo: hello.txt"], args);
    }

    [Fact]
    public void Spazi_in_eccesso_e_comando_vuoto()
    {
        var (program, args) = MissionRunner.NormalizeShellCommand("  dotnet   test  ", []);
        Assert.Equal("dotnet", program);
        Assert.Equal(["test"], args);

        var (empty, emptyArgs) = MissionRunner.NormalizeShellCommand("   ", ["x"]);
        Assert.Equal("", empty);
        Assert.Equal(["x"], emptyArgs);
    }
}
