using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>INCARICO MIS requisito 3: contesto del repository (<see cref="RepositoryMapContextProvider"/>) su un repository finto.</summary>
public sealed class RepositoryMapContextProviderTests : IDisposable
{
    private const string Goal = "Correggi il calcolo dello sconto nella fattura del preventivo";
    private const string OpenAiLikeSecret = "sk-ABCDEFGHIJKLMNOPQRSTUVWXYZ123456";
    private readonly string _root;
    private readonly SecretRedactor _redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));

    public RepositoryMapContextProviderTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "rz-mis-ctx-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_root);
        Put("README.md", "# Monorepo di prova\nIstruzioni README-MARCATORE.\n");
        Put("AGENTS.md", "Regola AGENTS-MARCATORE: test prima del codice.\n");
        Put(".clinerules/01-stile.md", "Regola CLINE-MARCATORE.\n");
        Put("package.json", """{"name":"root","scripts":{"build":"turbo build","test":"vitest run"}}""");
        Put("apps/web/package.json", """{"name":"@rz/web","scripts":{"dev":"next dev"}}""");
        Put("pnpm-workspace.yaml", "packages:\n  - apps/*\n");
        Put("pyproject.toml", "[project]\nname = \"rz-py\"\n");
        Put("src/Api/Api.csproj", "<Project />");
        Put("apps/web/src/billing/fattura.ts", "export function calcolaSconto(fattura) {\n  // sconto applicato alla fattura del preventivo\n  return fattura.totale * 0.9;\n}\n");
        Put("apps/web/src/other.ts", "export const x = 1;\n");
        Put("node_modules/lib/fattura.js", "fattura sconto preventivo NODE-MODULES-MARCATORE\n");
        Put("dist/fattura.js", "fattura sconto DIST-MARCATORE\n");
        Put(".env", "ENV-MARCATORE fattura sconto preventivo\n");
        Put(".env.local", "fattura sconto\n");
        Put("config/keys.ts", "// fattura sconto preventivo\nexport const apiKey = \"" + OpenAiLikeSecret + "\";\n");
        Put(".git/config", "[core] fattura sconto GIT-MARCATORE\n");
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private void Put(string rel, string content)
    {
        var full = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    [Fact]
    public void Mappa_esclude_cartelle_rumorose_git_e_env()
    {
        var text = new RepositoryMapContextProvider(_redactor, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow).Build(_root, Goal);
        Assert.StartsWith(RepositoryMapContextProvider.Heading, text);
        Assert.Contains("apps/web/src/billing/fattura.ts\n", text);
        Assert.Contains("src/Api/Api.csproj", text);
        Assert.DoesNotContain("node_modules/", text.Split("### Mappa")[1]);
        Assert.DoesNotContain("NODE-MODULES-MARCATORE", text);
        Assert.DoesNotContain("dist/fattura.js", text);
        Assert.DoesNotContain("DIST-MARCATORE", text);
        Assert.DoesNotContain("GIT-MARCATORE", text);
        Assert.DoesNotContain(".git/config", text);
        Assert.DoesNotContain(".env", text.Split("### Mappa")[1]);
        Assert.DoesNotContain("ENV-MARCATORE", text);
    }

    [Fact]
    public void Istruzioni_e_manifest_presenti()
    {
        var text = new RepositoryMapContextProvider(_redactor, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow).Build(_root, Goal);
        Assert.Contains("README-MARCATORE", text);
        Assert.Contains("AGENTS-MARCATORE", text);
        Assert.Contains("--- .clinerules/01-stile.md", text);
        Assert.Contains("CLINE-MARCATORE", text);
        Assert.Contains("package.json (root): script build=\"turbo build\"; test=\"vitest run\"", text);
        Assert.Contains("apps/web/package.json (@rz/web): script dev=\"next dev\"", text);
        Assert.Contains("--- pnpm-workspace.yaml", text);
        Assert.Contains("name = \"rz-py\"", text);
        Assert.Contains(".NET: src/Api/Api.csproj", text);
    }

    [Fact]
    public void File_pertinenti_all_obiettivo_in_testa_e_segreti_mai_inclusi()
    {
        var text = new RepositoryMapContextProvider(_redactor, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow).Build(_root, Goal);
        var relevant = text.Split("### File piu' pertinenti all'obiettivo")[1];
        Assert.Contains("Parole cercate: correggi, calcolo, sconto, fattura, preventivo\n", relevant);
        var firstFile = relevant.Split('\n', StringSplitOptions.RemoveEmptyEntries)[1];
        Assert.StartsWith("apps/web/src/billing/fattura.ts (punteggio ", firstFile);
        Assert.Contains("2: // sconto applicato alla fattura del preventivo", relevant);
        Assert.DoesNotContain("apps/web/src/other.ts", relevant);
        // config/keys.ts corrisponde all'obiettivo ma contiene un pattern di segreto: mai il suo contenuto.
        Assert.DoesNotContain(OpenAiLikeSecret, text);
        Assert.DoesNotContain("config/keys.ts (punteggio", text);
    }

    [Fact]
    public void Parole_dell_obiettivo_senza_parole_vuote()
    {
        Assert.Equal(["calcolo", "sconto", "fattura", "preventivo"], RepositoryMapContextProvider.GoalWords("Aggiungi il calcolo dello sconto nella fattura del preventivo: sconto!"));
    }

    [Fact]
    public void Budget_rispettato_e_risultato_deterministico()
    {
        for (var i = 0; i < 400; i++)
        {
            Put($"packages/p{i % 7}/src/f{i}.ts", "export const v" + i + " = " + i + ";\n");
        }

        var full = new RepositoryMapContextProvider(_redactor, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow).Build(_root, Goal);
        Assert.Contains("riassunti per cartella", full);
        Assert.Contains("packages/p0/", full);
        Assert.DoesNotContain("packages/p0/src/f0.ts", full.Split("### Istruzioni")[0]);

        var small = new RepositoryMapContextProvider(_redactor, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow, budgetChars: 1500);
        var a = small.Build(_root, Goal);
        var b = small.Build(_root, Goal);
        Assert.True(a.Length <= 1500, $"lunghezza {a.Length}");
        Assert.Equal(a, b);
        Assert.Equal(full, new RepositoryMapContextProvider(_redactor, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow).Build(_root, Goal));

        Assert.Equal("", new RepositoryMapContextProvider(_redactor, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow, budgetChars: 0).Build(_root, Goal));
    }

    [Theory]
    [InlineData(null, RepositoryMapContextProvider.DefaultBudgetChars)]
    [InlineData("", RepositoryMapContextProvider.DefaultBudgetChars)]
    [InlineData("abc", RepositoryMapContextProvider.DefaultBudgetChars)]
    [InlineData("-5", RepositoryMapContextProvider.DefaultBudgetChars)]
    [InlineData("8000", 8000)]
    [InlineData("0", 0)]
    public void Budget_da_variabile_d_ambiente(string? raw, int expected) =>
        Assert.Equal(expected, RepositoryMapContextProvider.ResolveBudget(raw));
}
