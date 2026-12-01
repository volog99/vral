using System.Text;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>PANEL-P1 Task 2: content assertions on the fonts and the tokens/base CSS constants (spec §7).</summary>
public sealed partial class ShellPanelTests
{
    /// <summary>Spec §7: effects the Strumento panel never uses (checked on the constants here and on the whole page in ShellPageTests).</summary>
    internal static readonly string[] BannedEffects =
        ["box-shadow", "blur(", "radial-gradient", "text-shadow", "backdrop-filter", "shadowBlur", "createRadialGradient"];

    /// <summary>Spec §7.1 tokens, verbatim (name and value).</summary>
    private static readonly string[] Tokens =
    [
        "--bg:#08090b", "--s1:#0e1013", "--s2:#14171c", "--s3:#1c2027", "--line:#1f232a", "--line2:#2c313a", "--ctl:#575d68",
        "--text:#ededef", "--muted:#a3a8b3", "--dim:#7b818d", "--faint:#5f6570", "--accent:#4f8cff", "--calm:#2fd08a",
        "--warn:#f5a524", "--danger:#ff4d5e",
    ];

    [GeneratedRegex(@"@font-face\{font-family:""(?<family>[^""]+)"";font-style:normal;font-weight:(?<weight>\d+);font-display:swap;src:url\(data:font/woff2;base64,(?<b64>[A-Za-z0-9+/]+={0,2})\)format\(""woff2""\)\}")]
    private static partial Regex FontFace();

    [Fact]
    public void Font_faces_are_five_inlined_woff2()
    {
        var css = PanelFonts.FontFaceCss;

        var faces = FontFace().Matches(css);
        Assert.Equal(5, Regex.Matches(css, "@font-face").Count);
        Assert.Equal(5, faces.Count);
        var seen = faces.Select(m => (m.Groups["family"].Value, m.Groups["weight"].Value)).OrderBy(x => x).ToArray();
        Assert.Equal(
            new[] { ("Inter", "400"), ("Inter", "500"), ("Inter", "600"), ("JetBrains Mono", "400"), ("JetBrains Mono", "500") }.OrderBy(x => x).ToArray(),
            seen);
        foreach (Match face in faces)
        {
            // Each payload is a real WOFF2 file (magic "wOF2"), not a stub or a text placeholder.
            var bytes = Convert.FromBase64String(face.Groups["b64"].Value);
            Assert.True(bytes.Length > 10_000, $"{face.Groups["family"].Value} {face.Groups["weight"].Value}: only {bytes.Length} bytes");
            Assert.Equal("wOF2", Encoding.ASCII.GetString(bytes, 0, 4));
        }

        // No external reference: fonts are data: URLs only (CSP font-src data:).
        Assert.DoesNotContain("http://", css, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", css, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Shell_css_defines_tokens_and_legacy_aliases()
    {
        var css = ShellPanel.Css;

        foreach (var token in Tokens)
        {
            Assert.Contains(token, css, StringComparison.Ordinal);
        }

        Assert.Contains("--panel:var(--s1)", css, StringComparison.Ordinal);
        Assert.Contains("--ok:var(--calm)", css, StringComparison.Ordinal);
        Assert.Contains("--bad:var(--danger)", css, StringComparison.Ordinal);
        Assert.Contains("--sans:\"Inter\",\"Segoe UI Variable Text\",\"Segoe UI\",system-ui,sans-serif", css, StringComparison.Ordinal);
        Assert.Contains("--mono:\"JetBrains Mono\",\"Cascadia Mono\",Consolas,ui-monospace,monospace", css, StringComparison.Ordinal);
        Assert.Contains("rgba(255,255,255,.026)", css, StringComparison.Ordinal);
        Assert.Contains("background-size:32px 32px", css, StringComparison.Ordinal);
        Assert.Contains("font:14px/1.5 var(--sans)", css, StringComparison.Ordinal);
        Assert.Contains("code,kbd,pre,.mono{font-family:var(--mono);font-variant-ligatures:none}", css, StringComparison.Ordinal);
        Assert.Contains(":focus-visible{outline:1px solid var(--accent);outline-offset:2px}", css, StringComparison.Ordinal);
        Assert.Contains("@media (prefers-reduced-motion:reduce){*,*::before,*::after{animation:none!important;transition:none!important}}", css, StringComparison.Ordinal);
        // The old palette is gone.
        Assert.DoesNotContain("#0b1020", css, StringComparison.Ordinal);
    }

    [Fact]
    public void Shell_script_uses_no_markup_sinks()
    {
        Assert.NotEmpty(ShellPanel.Script);
        foreach (var sink in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "scrollIntoView", "eval(", "localStorage", "sessionStorage" })
        {
            Assert.DoesNotContain(sink, ShellPanel.Script, StringComparison.OrdinalIgnoreCase);
        }

        // Same scan as the page-wide inline-handler test: no property or option named onX after whitespace.
        Assert.DoesNotMatch(@"\son[a-z]+\s*=", ShellPanel.Script);
        foreach (var banned in BannedEffects)
        {
            Assert.DoesNotContain(banned, ShellPanel.Script, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Shell_script_sits_after_the_last_legacy_listener_and_connect_dispatches_panel_connected()
    {
        var html = DashboardEndpoints.RenderPage(new ProductInfo("Prova"), "n0nce", hasSession: false);

        var shell = html.IndexOf(ShellPanel.Script, StringComparison.Ordinal);
        Assert.True(shell > html.LastIndexOf("$(\"refreshObservations\").addEventListener", StringComparison.Ordinal), "the shell script must come after the legacy core (TDZ)");
        Assert.DoesNotContain("SHELL_SCRIPT", html, StringComparison.Ordinal);
        Assert.Contains("await refreshStatus();document.dispatchEvent(new Event(\"panel:connected\"));", html, StringComparison.Ordinal);
        Assert.Contains(".conn.is-connected label{display:none}", ShellPanel.Css, StringComparison.Ordinal);
    }

    [Fact]
    public void Battito_script_uses_no_markup_sinks()
    {
        Assert.NotEmpty(BattitoPanel.Script);
        foreach (var sink in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "scrollIntoView", "eval(", "localStorage", "sessionStorage" })
        {
            Assert.DoesNotContain(sink, BattitoPanel.Script, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotMatch(@"\son[a-z]+\s*=", BattitoPanel.Script);
        foreach (var banned in BannedEffects)
        {
            Assert.DoesNotContain(banned, BattitoPanel.Script, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(banned, BattitoPanel.Css, StringComparison.OrdinalIgnoreCase);
        }

        // The hold is a timer (reduced motion never fires transitionend) and the plain health call never forces the rate-limited refresh.
        Assert.DoesNotContain("transitionend", BattitoPanel.Script, StringComparison.Ordinal);
        Assert.DoesNotContain("refresh=1", BattitoPanel.Script, StringComparison.Ordinal);
        Assert.Contains("setTimeout(()=>{holdTimer=null;", BattitoPanel.Script, StringComparison.Ordinal);
        Assert.Contains("HOLD_MS=1000", BattitoPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Stop_button_has_an_accessible_hold_instruction()
    {
        Assert.Contains("id=\"stop\"", BattitoPanel.Html, StringComparison.Ordinal);
        Assert.Contains("aria-describedby=\"stopHelp\"", BattitoPanel.Html, StringComparison.Ordinal);
        Assert.Contains("Ferma tutto", BattitoPanel.Html, StringComparison.Ordinal);
        Assert.Contains("id=\"stopHelp\">Tieni premuto per un secondo: ferma subito ogni attività dell'assistente.</span>", BattitoPanel.Html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"state\" id=\"state\" role=\"status\" aria-live=\"polite\"", BattitoPanel.Html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"banner\" id=\"estopBanner\" hidden>", BattitoPanel.BannerHtml, StringComparison.Ordinal);
        Assert.Contains("<button id=\"estopResume\"", BattitoPanel.BannerHtml, StringComparison.Ordinal);
        // The CSS fill is a transform only, and the button is never smaller than a tap target.
        Assert.Contains("transform:scaleX(0)", BattitoPanel.Css, StringComparison.Ordinal);
        Assert.Contains("min-height:44px", BattitoPanel.Css, StringComparison.Ordinal);
    }

    [Fact]
    public void Battito_is_spliced_after_the_shell_script_and_no_placeholder_is_left()
    {
        var html = DashboardEndpoints.RenderPage(new ProductInfo("Prova"), "n0nce", hasSession: false);

        var shell = html.IndexOf(ShellPanel.Script, StringComparison.Ordinal);
        var battito = html.IndexOf(BattitoPanel.Script, StringComparison.Ordinal);
        Assert.True(shell >= 0 && battito > shell + ShellPanel.Script.Length - 1, "the Battito script must follow the shell script, still after the legacy core (TDZ)");
        Assert.Contains(BattitoPanel.Html, html, StringComparison.Ordinal);
        Assert.True(html.IndexOf(BattitoPanel.Css, StringComparison.Ordinal) > html.IndexOf(ShellPanel.Css, StringComparison.Ordinal), "Battito CSS comes after the shell CSS");
        Assert.DoesNotContain("BATTITO", html, StringComparison.Ordinal);
        Assert.Contains("<h1>Prova</h1>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Shell_css_has_no_banned_effects()
    {
        Assert.NotEmpty(ShellPanel.Css);
        foreach (var banned in BannedEffects)
        {
            Assert.DoesNotContain(banned, ShellPanel.Css, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(banned, PanelFonts.FontFaceCss, StringComparison.OrdinalIgnoreCase);
        }
    }
}
