using System.Reflection;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Api;

namespace Ryzhuk.Assistant.Tests.Mcp;

/// <summary>MCP1BB: the "Server MCP" panel section (per-server tool allowlist toggles saved with PUT /mcp/servers/{id}/allowlist).</summary>
public sealed partial class McpPanelTests
{
    [GeneratedRegex(@"\son[a-z]+\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineHandlerAttribute();

    [GeneratedRegex(@"\.on[a-z]+\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex HandlerProperty();

    private static string RenderedPage() =>
        (string)typeof(DashboardEndpoints).GetField("Html", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    [Fact]
    public void Dashboard_contains_section()
    {
        var html = RenderedPage();

        Assert.DoesNotContain("MCP_CSS", html, StringComparison.Ordinal);
        Assert.DoesNotContain("MCP_SECTION", html, StringComparison.Ordinal);
        Assert.DoesNotContain("MCP_SCRIPT", html, StringComparison.Ordinal);
        Assert.Contains(McpPanel.SectionHtml, html, StringComparison.Ordinal);
        Assert.Contains(McpPanel.Css, html, StringComparison.Ordinal);
        Assert.Contains(McpPanel.Script, html, StringComparison.Ordinal);
        Assert.Equal("sistema", Panel.PanelHtml.LensOf(html, "mcp"));
        Assert.Contains("<section class=\"card\" id=\"mcp\">", html, StringComparison.Ordinal);
        Assert.Contains("id=\"mcpList\"", html, StringComparison.Ordinal);
        Assert.Contains("role=\"status\"", McpPanel.SectionHtml, StringComparison.Ordinal);
        Assert.Contains("exLoad(),mcpLoad()", html, StringComparison.Ordinal);
        foreach (var route in new[] { "\"/mcp/servers\"", "\"/tools\"", "/allowlist", "method:\"PUT\"", "X-Ryzhuk-Origin-Type", "tool_allowlist", "source_server" })
        {
            Assert.Contains(route, McpPanel.Script, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Script_never_uses_markup_sinks()
    {
        var own = McpPanel.Script + McpPanel.SectionHtml;

        Assert.NotEmpty(McpPanel.Script);
        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "alert(", "confirm(", "prompt(", "<script", "javascript:", "href", "setAttribute", ".style" })
        {
            Assert.DoesNotContain(forbidden, own, StringComparison.Ordinal);
        }

        // Tool descriptions are untrusted server text: labelled as such next to the owner's toggle.
        Assert.Contains("Descrizione dichiarata dal server (non verificata): ", McpPanel.Script, StringComparison.Ordinal);
        Assert.Contains("\"/mcp/servers/\"+encodeURIComponent(id)+\"/allowlist\"", McpPanel.Script, StringComparison.Ordinal);
        Assert.DoesNotMatch(InlineHandlerAttribute(), McpPanel.SectionHtml);
        Assert.DoesNotMatch(HandlerProperty(), McpPanel.Script);
        Assert.Contains("textContent", McpPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void No_token_in_storage()
    {
        Assert.NotEmpty(McpPanel.Script);
        foreach (var forbidden in new[] { "localStorage", "sessionStorage", "document.cookie", "location.", "history.", "indexedDB", "?token=" })
        {
            Assert.DoesNotContain(forbidden, McpPanel.Script, StringComparison.Ordinal);
        }

        // Every call goes through the page's shared api() helper, which adds the bearer from authHeaders().
        Assert.DoesNotContain("fetch(", McpPanel.Script, StringComparison.Ordinal);
        Assert.Contains("api(", McpPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_handles_pending_approval_and_error_without_showing_the_list_as_saved()
    {
        var script = McpPanel.Script;

        // Pending: a 202 body carries approval_id; the panel says so and re-renders the server's current toggles, not the requested ones.
        Assert.Matches(@"if\(res&&res\.approval_id\)\{mcpSay\(""[^""]*in attesa di approvazione[^""]*"",""warn""\);mcpRender\(\);return;\}", script);
        // Error: the message is shown and the toggles go back to the last server state.
        Assert.Matches(@"catch\(e\)\{mcpSay\(e&&e\.message\?e\.message:""[^""]*"",""bad""\);mcpRender\(\);\}", script);
        // Only a 200 (executed) reloads and reports the list as saved.
        Assert.Contains("if(await mcpLoad())mcpSay(\"Allowlist salvata", script, StringComparison.Ordinal);
        // Names in the PUT body come from the GET /tools entries of that server, never from typed or rendered text.
        Assert.Contains("JSON.stringify({allowlist:boxes.filter(b=>b.box.checked).map(b=>b.name)})", script, StringComparison.Ordinal);
        Assert.Contains("t.source_server===s.id", script, StringComparison.Ordinal);
        // Stale allowlist names with no tool read from the server can still be cleared: "Salva" is offered for them too.
        Assert.Contains("if(mine.length||missing.length){const save=", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_failure_shows_an_error_not_an_empty_server_list()
    {
        Assert.Matches(@"catch\(e\)\{mcpData=null;\$\(""mcpList""\)\.replaceChildren\(mcpEl\(""div"",""empty"",""[^""]*non caricati[^""]*""\)\)", McpPanel.Script);
    }
}
