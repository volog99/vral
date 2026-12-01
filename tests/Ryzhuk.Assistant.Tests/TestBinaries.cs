namespace Ryzhuk.Assistant.Tests;

/// <summary>Percorsi di binari di supporto ai test, condivisi fra piu' classi (T-016).</summary>
internal static class TestBinaries
{
    /// <summary>Risale dalla cartella di output di questo assembly alla radice del repository, cercando la soluzione.</summary>
    private static string RepoRoot()
    {
        var testBinDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var repoRoot = testBinDir;
        while (repoRoot is not null && !File.Exists(Path.Combine(repoRoot, "Ryzhuk.Assistant.sln")))
        {
            repoRoot = Path.GetDirectoryName(repoRoot);
        }

        return repoRoot ?? throw new InvalidOperationException("Ryzhuk.Assistant.sln non trovato risalendo da " + testBinDir);
    }

    public static string FindFakeMcpServerDll()
    {
        var testBinDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var tfm = Path.GetFileName(testBinDir);
        var configuration = Path.GetFileName(Path.GetDirectoryName(testBinDir)!);

        var dll = Path.Combine(RepoRoot(), "tests", "Ryzhuk.Assistant.FakeMcpServer", "bin", configuration, tfm, "Ryzhuk.Assistant.FakeMcpServer.dll");
        if (!File.Exists(dll))
        {
            throw new FileNotFoundException("Ryzhuk.Assistant.FakeMcpServer.dll non trovato (build il progetto prima dei test)", dll);
        }

        return dll;
    }
}
