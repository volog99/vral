using Xunit;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// Verifica che la copia locale <c>Broker/secret-patterns.json</c> (T-061) sia
/// identica alla fonte del sito, <c>docs/contracts/data/secret-patterns.json</c> di
/// www.ryzhukai.net (RFC-010 §4.2), QUANDO quella fonte e' raggiungibile: in CI dove
/// il repository del sito non e' presente accanto a questo, il test si limita a
/// passare (nessuna fonte da confrontare), come richiesto dal contratto T-061.
/// </summary>
public sealed class SecretPatternsParityTests
{
    [Fact]
    public void Copia_locale_uguale_alla_fonte_del_sito_se_raggiungibile()
    {
        var localCopy = Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json");
        Assert.True(File.Exists(localCopy), "copia locale mancante: " + localCopy);

        var sitePath = FindSiteSourcePath();
        if (sitePath is null)
        {
            return; // fonte non raggiungibile in questo ambiente: nessuna divergenza da segnalare.
        }

        var localContent = File.ReadAllText(localCopy);
        var siteContent = File.ReadAllText(sitePath);
        Assert.Equal(siteContent, localContent);
    }

    private static string? FindSiteSourcePath()
    {
        var overridePath = Environment.GetEnvironmentVariable("RYZHUK_SITE_SECRET_PATTERNS");
        if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath))
        {
            return overridePath;
        }

        var candidates = new List<string>
        {
            "/home/claude/ryzhukai.net/docs/contracts/data/secret-patterns.json",
        };

        // Ricerca per fratelli di cartella (checkout locale sviluppatore/CI: repository
        // del sito clonato accanto a questo), fino a 4 livelli sopra la cartella corrente.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "ryzhukai.net", "docs", "contracts", "data", "secret-patterns.json");
            candidates.Add(candidate);
            var sibling = Path.Combine(dir.FullName, "..", "ryzhukai.net", "docs", "contracts", "data", "secret-patterns.json");
            candidates.Add(sibling);
        }

        return candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
    }
}
