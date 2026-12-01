using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Ryzhuk.Assistant.Api;

namespace Ryzhuk.Assistant.Tests.Opportunities;

/// <summary>
/// OPPUI1: the «Analisi con modello» switch and the per-item «Analizza» / «Mostra analisi» of the "Opportunità" panel, run under node with
/// the fake DOM and stubbed fetch of <see cref="Harness"/> plus the analysis scenarios below.
/// </summary>
public sealed partial class OpportunitiesPanelTests
{
    [Fact]
    public void Analysis_controls_are_in_the_section()
    {
        foreach (var id in new[] { "oppAnaState", "oppAnaAckRow", "oppAnaAck", "oppAnaToggle" })
        {
            Assert.Contains($"id=\"{id}\"", OpportunitiesPanel.SectionHtml, StringComparison.Ordinal);
        }

        Assert.Contains("Analisi con modello", OpportunitiesPanel.SectionHtml, StringComparison.Ordinal);
        foreach (var route in new[] { "/opportunities/analysis-switch", "/analysis", "/collect", "/analyses" })
        {
            Assert.Contains(route, OpportunitiesPanel.Script, StringComparison.Ordinal);
        }
    }

    [SkippableFact]
    [Trait("Category", "Slow")]
    public void Analysis_switch_needs_the_ack_and_maps_errors()
    {
        var r = RunAnalysisScenario("anaSwitch");

        Assert.Equal("Spenta", r.GetProperty("stateOff").GetString());
        Assert.Equal("Analisi con modello spenta: accendila qui sopra.", r.GetProperty("disabled").GetString());
        Assert.Equal(0, r.GetProperty("putsWithoutAck").GetInt32());
        Assert.Equal(["{\"enabled\":true}"], r.GetProperty("putsWithAck").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal("Accesa", r.GetProperty("stateOn").GetString());
        Assert.False(r.GetProperty("ackAfter").GetBoolean());
        Assert.Equal("{\"enabled\":false}", r.GetProperty("offBody").GetString());
        Assert.Equal("Spenta", r.GetProperty("stateOffAgain").GetString());
        Assert.Equal("Arresto: <b>non</b> attivabile.", r.GetProperty("stop409").GetString());
        Assert.Equal("Analisi spenta, approvazioni non chiuse.", r.GetProperty("deny503").GetString());
        Assert.Equal("Ripeti spegnimento", r.GetProperty("retryLabel").GetString());
        Assert.Equal("{\"enabled\":false}", r.GetProperty("retryBody").GetString());
        Assert.Equal("Accendi", r.GetProperty("afterRetry").GetString());
        Assert.True(r.GetProperty("rereadAfterError").GetBoolean());
        Assert.Equal(0, r.GetProperty("imgs").GetInt32());
    }

    [SkippableFact]
    [Trait("Category", "Slow")]
    public void Analysis_waits_for_approval_then_collects()
    {
        var r = RunAnalysisScenario("anaPending");

        Assert.Contains("In attesa della tua approvazione", r.GetProperty("afterAnalyze").GetString(), StringComparison.Ordinal);
        Assert.True(r.GetProperty("collectShown").GetBoolean());
        Assert.Equal(1, r.GetProperty("analyzePosts").GetInt32());
        Assert.Equal("/v1/assistant/opportunities/op%2F1/analysis", r.GetProperty("analyzeUrl").GetString());
        Assert.Contains("In attesa della tua approvazione", r.GetProperty("afterPending").GetString(), StringComparison.Ordinal);
        Assert.True(r.GetProperty("collectStillShown").GetBoolean());
        Assert.Equal("/v1/assistant/opportunities/op%2F1/analysis/ap%2F1/collect", r.GetProperty("collectUrl").GetString());
        Assert.Equal("Analisi pronta.", r.GetProperty("afterCollect").GetString());
        Assert.Equal("Analisi non prodotta: model_failed", r.GetProperty("conflict").GetString());
    }

    [SkippableFact]
    [Trait("Category", "Slow")]
    public void Analysis_text_is_inert_and_cut()
    {
        var r = RunAnalysisScenario("anaHostile");

        var tags = r.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ToList();
        Assert.DoesNotContain("IMG", tags);
        Assert.DoesNotContain("A", tags);
        Assert.DoesNotContain("SCRIPT", tags);
        Assert.Empty(r.GetProperty("badAttrs").EnumerateArray());
        var shown = r.GetProperty("shown").GetString()!;
        Assert.StartsWith("<img src=x onerror=alert(1)><a href=javascript:alert(1)>x</a>", shown, StringComparison.Ordinal);
        Assert.Equal(2001, shown.Length);
        Assert.EndsWith("…", shown, StringComparison.Ordinal);
        // «Mostra analisi»: only the latest 3 of 5, newest first as the server sends them, each cut too.
        Assert.Equal(["a5", "a4", "a3"], r.GetProperty("listed").EnumerateArray().Select(e => e.GetString()![..2]).ToArray());
        Assert.Equal(2001, r.GetProperty("listed")[0].GetString()!.Length);
    }

    private static JsonElement RunAnalysisScenario(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "rz-oppanel-ana-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            var scriptFile = Path.Combine(dir, "panel.js");
            var harnessFile = Path.Combine(dir, "harness.js");
            File.WriteAllText(scriptFile, OpportunitiesPanel.Script);
            File.WriteAllText(harnessFile, Harness.Replace("__HOSTILE__", JsonSerializer.Serialize(Hostile), StringComparison.Ordinal) + AnalysisScenarios);

            var info = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8 };
            info.ArgumentList.Add(harnessFile);
            info.ArgumentList.Add(scriptFile);
            info.ArgumentList.Add(name);
            Process process;
            try
            {
                process = Process.Start(info)!;
            }
            catch (Win32Exception)
            {
                Skip.If(true, "node is not installed in this environment");
                throw;
            }

            using (process)
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(120_000))
                {
                    try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                    Assert.Fail("node harness timed out");
                }

                process.WaitForExit();
                Assert.True(process.ExitCode == 0, "node harness failed: " + stderr.Result);
                return JsonDocument.Parse(stdout.Result).RootElement.Clone();
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    // Appended after Harness: the base scenarios ignore these names, so only this block prints.
    private const string AnalysisScenarios = """

(async () => {
  if (!scenario.startsWith("ana")) return;
  let enabled = false;
  const json = (status, body) => ({ status, body });
  const sw = { put: null };
  let analyze = () => json(403, { error: "capability_disabled", message: "x" });
  let collect = () => json(202, { outcome: "pending", approval_id: "ap/1" });
  let analyses = () => json(200, []);
  handler = route({ status: 200, body: [item()] }, { status: 200, body: scoutStatus() }, (m, u) => {
    if (u.endsWith("/analysis-switch")) return m === "GET" ? json(200, { enabled }) : (sw.put ?? ((b) => { enabled = JSON.parse(b).enabled; return json(200, { enabled }); }))(calls.at(-1).body);
    if (m === "POST" && u.endsWith("/collect")) return collect();
    if (m === "POST" && u.endsWith("/analysis")) return analyze();
    if (u.endsWith("/analyses")) return analyses();
    return null;
  });
  await panel.oppLoad();
  const btn = label => byText(ids.oppList, "BUTTON", label);
  const anaBox = () => all(ids.oppList).find(e => e.className === "opp-ana");
  const of = (m, suffix) => calls.filter(c => c.method === m && c.url.endsWith(suffix));
  const r = {};
  if (scenario === "anaSwitch") {
    r.stateOff = ids.oppAnaState.textContent;
    btn("Analizza").fire(); await settle();
    r.disabled = anaBox().textContent;
    ids.oppAnaToggle.fire(); await settle();
    r.putsWithoutAck = of("PUT", "/analysis-switch").length;
    ids.oppAnaAck.checked = true;
    ids.oppAnaToggle.fire(); ids.oppAnaToggle.fire(); await settle();
    r.putsWithAck = of("PUT", "/analysis-switch").map(c => c.body);
    r.stateOn = ids.oppAnaState.textContent;
    r.ackAfter = ids.oppAnaAck.checked;
    ids.oppAnaToggle.fire(); await settle();
    r.offBody = of("PUT", "/analysis-switch").at(-1).body;
    r.stateOffAgain = ids.oppAnaState.textContent;
    sw.put = () => json(409, { error: "emergency_stop", message: "Arresto: <b>non</b> attivabile." });
    ids.oppAnaAck.checked = true;
    const gets = of("GET", "/analysis-switch").length;
    ids.oppAnaToggle.fire(); await settle();
    r.stop409 = ids.oppMessage.textContent;
    r.rereadAfterError = of("GET", "/analysis-switch").length > gets;
    enabled = true; await panel.oppLoad();
    // As in production the switch is already off when 503 deny_failed comes back: the panel must still offer the repeat of OFF.
    sw.put = () => { enabled = false; return json(503, { error: "deny_failed", message: "Analisi spenta, approvazioni non chiuse." }); };
    ids.oppAnaToggle.fire(); await settle();
    r.deny503 = ids.oppMessage.textContent;
    r.retryLabel = ids.oppAnaToggle.textContent;
    sw.put = null;
    ids.oppAnaToggle.fire(); await settle();
    r.retryBody = of("PUT", "/analysis-switch").at(-1).body;
    r.afterRetry = ids.oppAnaToggle.textContent;
    r.imgs = all(ids.oppMessage).filter(e => e.tagName !== "DIV").length;
  } else if (scenario === "anaPending") {
    analyze = () => json(202, { outcome: "approval_required", approval_id: "ap/1" });
    btn("Analizza").fire(); btn("Analizza").fire(); await settle();
    r.afterAnalyze = anaBox().textContent;
    r.collectShown = !!btn("Raccogli");
    r.analyzePosts = of("POST", "/analysis").length;
    r.analyzeUrl = of("POST", "/analysis")[0]?.url;
    btn("Raccogli").fire(); await settle();
    r.afterPending = anaBox().textContent;
    r.collectStillShown = !!btn("Raccogli");
    r.collectUrl = of("POST", "/collect")[0]?.url;
    collect = () => json(201, { opportunity_id: "op/1", at: "2026-10-30T00:00:00Z", run_id: "run", text: "Analisi pronta." });
    btn("Raccogli").fire(); await settle();
    r.afterCollect = anaBox().textContent;
    analyze = () => json(409, { error: "analysis_not_produced", message: "Analisi non prodotta: model_failed" });
    btn("Analizza").fire(); await settle();
    r.conflict = anaBox().textContent;
  } else if (scenario === "anaHostile") {
    const evil = "<img src=x onerror=alert(1)><a href=javascript:alert(1)>x</a>";
    analyze = () => json(201, { opportunity_id: "op/1", at: "2026-10-30T00:00:00Z", run_id: "run", text: evil + "a".repeat(10000) });
    btn("Analizza").fire(); await settle();
    const nodes = all(anaBox());
    r.shown = nodes.find(e => e.className === "opp-ana-text").textContent;
    analyses = () => json(200, [5, 4, 3, 2, 1].map(n => ({ at: "2026-10-30T00:00:0" + n + "Z", run_id: "r" + n, text: "a" + n + evil + "b".repeat(3000) })));
    btn("Mostra analisi").fire(); await settle();
    nodes.push(...all(anaBox()));
    r.listed = all(anaBox()).filter(e => e.className === "opp-ana-text").map(e => e.textContent);
    r.tags = [...new Set(nodes.map(e => e.tagName))];
    r.badAttrs = nodes.flatMap(e => Object.entries(e.attrs ?? {})).filter(([k, v]) => /^on|href|src/i.test(k) || /javascript:|onerror|<img/i.test(v)).map(([k]) => k);
  }
  out(r);
})().catch(e => { console.error(e && e.stack || String(e)); process.exit(1); });
""";
}
