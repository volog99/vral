using System.Reflection;
using System.Text;

namespace Ryzhuk.Assistant.Api;

/// <summary>
/// PANEL-P1: the Strumento fonts (Inter 400/500/600, JetBrains Mono 400/500, latin subset, SIL OFL; see Fonts/PROVENIENZA.md) as
/// <c>@font-face</c> rules with <c>data:font/woff2;base64</c> sources, built once from the embedded resources. Inlined so the page needs
/// no new route: the owner-bearer middleware is unchanged and only <c>GET /assistant</c> stays unauthenticated (CSP <c>font-src data:</c>).
/// A missing resource throws at type initialization: the page must not fall back silently to system fonts.
/// </summary>
internal static class PanelFonts
{
    private const string ResourcePrefix = "Ryzhuk.Assistant.Api.Panels.Fonts.";

    private static readonly (string File, string Family, int Weight)[] Faces =
    [
        ("inter-latin-400-normal.woff2", "Inter", 400),
        ("inter-latin-500-normal.woff2", "Inter", 500),
        ("inter-latin-600-normal.woff2", "Inter", 600),
        ("jetbrains-mono-latin-400-normal.woff2", "JetBrains Mono", 400),
        ("jetbrains-mono-latin-500-normal.woff2", "JetBrains Mono", 500),
    ];

    public static string FontFaceCss { get; } = Build();

    private static string Build()
    {
        var assembly = typeof(PanelFonts).Assembly;
        var css = new StringBuilder();
        foreach (var (file, family, weight) in Faces)
        {
            using var stream = assembly.GetManifestResourceStream(ResourcePrefix + file)
                ?? throw new InvalidOperationException($"Embedded font resource missing: {ResourcePrefix}{file}");
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            css.Append("@font-face{font-family:\"").Append(family).Append("\";font-style:normal;font-weight:").Append(weight)
                .Append(";font-display:swap;src:url(data:font/woff2;base64,").Append(Convert.ToBase64String(buffer.ToArray()))
                .Append(")format(\"woff2\")}\n");
        }

        return css.ToString();
    }
}
