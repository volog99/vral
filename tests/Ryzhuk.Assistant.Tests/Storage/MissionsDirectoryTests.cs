using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Storage;

/// <summary>
/// Collaudo reale del 28/09: Docker Desktop su Windows non vedeva i cloni creati sotto
/// %LOCALAPPDATA%. La radice delle missioni e' configurabile con
/// RYZHUK_ASSISTANT_MISSIONS_DIR (solo percorsi assoluti), altrimenti &lt;dati&gt;/missions.
/// </summary>
public sealed class MissionsDirectoryTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "rz-root-" + Guid.NewGuid().ToString("n"));

    [Fact]
    public void Senza_configurazione_usa_la_cartella_missions_dei_dati()
    {
        Assert.Equal(Path.Combine(Root, "missions"), AssistantDataPaths.ResolveMissionsDirectory(Root, null));
        Assert.Equal(Path.Combine(Root, "missions"), AssistantDataPaths.ResolveMissionsDirectory(Root, "   "));
    }

    [Fact]
    public void Un_percorso_relativo_e_ignorato()
    {
        Assert.Equal(Path.Combine(Root, "missions"), AssistantDataPaths.ResolveMissionsDirectory(Root, "missioni"));
        Assert.Equal(Path.Combine(Root, "missions"), AssistantDataPaths.ResolveMissionsDirectory(Root, Path.Combine("..", "altrove")));
    }

    [Fact]
    public void Un_percorso_assoluto_diventa_la_radice_delle_missioni()
    {
        var custom = Path.Combine(Path.GetTempPath(), "rz-missioni-" + Guid.NewGuid().ToString("n"));
        Assert.Equal(Path.GetFullPath(custom), AssistantDataPaths.ResolveMissionsDirectory(Root, "  " + custom + "  "));
    }
}
