using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Api;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>MEMARCH1E (D6): the Memory panel never deletes. Forget archives through the confirm header, the Archive view lists and restores.</summary>
public sealed partial class MemoryPanelArchiveTests
{
    [GeneratedRegex("\\son[a-z]+\\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineEventHandler();

    [Fact]
    public void MemoryPanel_Forget_UsesArchiveRouteWithConfirmHeader()
    {
        var script = MemoryPanel.Script;

        Assert.Contains("\"/archive\"", script, StringComparison.Ordinal);
        Assert.Contains("X-Confirm-Id", script, StringComparison.Ordinal);
        Assert.Contains("function memArchive(", script, StringComparison.Ordinal);
        Assert.Contains("function memAskArchive(", script, StringComparison.Ordinal);
        Assert.DoesNotContain("memCall(\"DELETE\"", script, StringComparison.Ordinal);
        Assert.DoesNotContain("\"DELETE\"", script, StringComparison.Ordinal);
        Assert.DoesNotContain("memDelete", script, StringComparison.Ordinal);
        Assert.DoesNotContain("memAskDelete", script, StringComparison.Ordinal);
        Assert.Contains("Dimentica: il ricordo esce dalla memoria attiva ma resta nell'Archivio, da cui puoi ripristinarlo.", script, StringComparison.Ordinal);
        Assert.Contains("\"Sì, dimentica\"", script, StringComparison.Ordinal);
        Assert.Contains("\"Archiviato.\"", script, StringComparison.Ordinal);
    }

    [Fact]
    public void MemoryPanel_ArchiveView_ListsAndRestores()
    {
        var script = MemoryPanel.Script;

        Assert.Contains("\"/memories/archive", script, StringComparison.Ordinal);
        Assert.Contains("\"/restore\"", script, StringComparison.Ordinal);
        Assert.Contains("\"Ripristina\"", script, StringComparison.Ordinal);
        foreach (var id in new[] { "id=\"memArchiveToggle\"", "id=\"memArchiveList\"" })
        {
            Assert.Contains(id, MemoryPanel.SectionHtml, StringComparison.Ordinal);
        }

        foreach (var name in new[] { "function memRestore(", "function memArchiveLoad(" })
        {
            Assert.Contains(name, script, StringComparison.Ordinal);
        }

        Assert.Contains(">Archivio<", MemoryPanel.SectionHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void MemoryPanel_Texts_NeverPromiseDeletion()
    {
        // The one sentence allowed to say «cancellato» is the promise that nothing is.
        const string Promise = "non viene mai cancellato";
        var text = (MemoryPanel.SectionHtml + "\n" + MemoryPanel.Script).Replace(Promise, string.Empty, StringComparison.Ordinal);

        Assert.Contains("Puoi correggere tutto; quello che dimentichi va nell'Archivio, non viene mai cancellato.", MemoryPanel.SectionHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("Puoi correggere o cancellare tutto", MemoryPanel.SectionHtml, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "cancell", "elimin", "Eliminare", "Sì, elimina" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void MemoryPanel_Archive_SafeDom()
    {
        var script = MemoryPanel.Script;

        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "alert(", "confirm(", "prompt(" })
        {
            Assert.DoesNotContain(forbidden, script, StringComparison.Ordinal);
        }

        Assert.DoesNotMatch(InlineEventHandler(), script + MemoryPanel.SectionHtml);
        Assert.DoesNotContain("style=", script + MemoryPanel.SectionHtml, StringComparison.OrdinalIgnoreCase);
    }
}
