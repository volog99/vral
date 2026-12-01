using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Api;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>TASK-046c: content of the "Orchestratore" section (no markup sink, pause/resume through PATCH /goals/{id}, a 401 stops the timer).</summary>
public sealed partial class OrchestratorPanelTests
{
    [GeneratedRegex("\\son[a-z]+\\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineEventHandler();

    [Fact]
    public void The_script_has_no_markup_sink_and_renders_text_only()
    {
        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "alert(", "confirm(" })
        {
            Assert.DoesNotContain(forbidden, OrchestratorPanel.Script, StringComparison.Ordinal);
        }

        Assert.Contains("e.textContent=orcText(text)", OrchestratorPanel.Script, StringComparison.Ordinal);
        Assert.DoesNotMatch(InlineEventHandler(), OrchestratorPanel.Script + OrchestratorPanel.SectionHtml);
    }

    [Fact]
    public void Pause_and_resume_patch_the_goal_status_and_refresh()
    {
        var script = OrchestratorPanel.Script;

        Assert.Contains("const next=g.status===\"paused\"?\"active\":\"paused\"", script, StringComparison.Ordinal);
        Assert.Contains("orcFetch(\"PATCH\",\"/goals/\"+encodeURIComponent(g.id),{status:next})", script, StringComparison.Ordinal);
        Assert.Contains("orcFetch(\"GET\",\"/orchestrator/overview\")", script, StringComparison.Ordinal);
        Assert.Contains("if(!orcStopped)await orcLoad(true);", script, StringComparison.Ordinal);
        // The refresh after a pause/resume keeps that outcome (a failed PATCH stays visible); only a timer refresh clears it.
        Assert.Contains("if(keepStatus!==true&&!orcBusy)orcSay(\"\",\"\");", script, StringComparison.Ordinal);
    }

    [Fact]
    public void A_401_stops_the_timer_and_other_errors_back_off()
    {
        var script = OrchestratorPanel.Script;

        Assert.Contains("credentials:\"same-origin\"", script, StringComparison.Ordinal);
        Assert.Contains("if(r.status===401){orcStopped=true;clearTimeout(orcTimer);orcTimer=null;", script, StringComparison.Ordinal);
        Assert.Contains("if(!orcStopped)orcTimer=setTimeout(orcLoad,orcDelay);", script, StringComparison.Ordinal);
        Assert.Contains("orcDelay=Math.min(orcDelay*2,orcMaxBackoffMs)", script, StringComparison.Ordinal);
        Assert.DoesNotContain("setInterval", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Server_text_is_capped_and_control_characters_are_flattened()
    {
        Assert.Contains("orcMaxText=200", OrchestratorPanel.Script, StringComparison.Ordinal);
        Assert.Contains("replace(/[\\u0000-\\u001f\\u007f]+/g,\" \")", OrchestratorPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void The_section_css_is_scoped_and_has_no_shadow_or_blur()
    {
        Assert.Contains("<section class=\"card\" id=\"orchestrator\">", OrchestratorPanel.SectionHtml, StringComparison.Ordinal);
        Assert.All(OrchestratorPanel.Css.Split('\n', StringSplitOptions.RemoveEmptyEntries), line => Assert.StartsWith("#orchestrator", line, StringComparison.Ordinal));
        foreach (var forbidden in new[] { "box-shadow", "blur(", "text-shadow" })
        {
            Assert.DoesNotContain(forbidden, OrchestratorPanel.Css, StringComparison.Ordinal);
        }
    }
}
