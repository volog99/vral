using Ryzhuk.Assistant.Core.Broker;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security;

/// <summary>
/// Revisione di sicurezza T-061 (REVIEW-T061.md): controparte di negazione di A4
/// (<c>RevAttackTests.cs</c>, dove i primi tre <c>Assert.True</c> PASSAVANO = l'attacco
/// riusciva) per i BLOCCANTI B5 (<c>&lt;path&gt;</c>/<c>&lt;value&gt;</c> che accettano
/// opzioni) e il MINORE M6 (<c>ForbiddenGitSubcommands</c> guardava solo <c>args[0]</c>),
/// piu' le varianti richieste dalla revisione (<c>-C</c>, <c>--output=</c>,
/// <c>-c x=y</c>). Unitario e diretto sul matcher: nessun host/agente necessario.
/// </summary>
public sealed class CommandAllowlistMatcherNegationTests
{
    private static readonly string Wt = Path.GetTempPath().TrimEnd('/', '\\');

    private static CommandAllowlistRepository Repo(params CommandAllowlistEntry[] entries) =>
        new() { RepositoryId = "r", Commands = entries };

    // B5: '<path>' non accetta piu' opzioni che iniziano per '-' (lette da git come
    // opzione, non come nome di file, indipendentemente da come PathScope le risolve).
    [Theory]
    [InlineData("--pathspec-from-file=/etc/hostname")]
    [InlineData("--chmod=+x")]
    [InlineData("-x")]
    public void B5_negato_path_che_inizia_per_trattino(string maliciousArg)
    {
        var repo = Repo(new CommandAllowlistEntry { Program = "git", Args = ["add", "<path>"] });
        Assert.False(CommandAllowlistMatcher.IsAllowed(repo, "git", ["add", maliciousArg], Wt, out var reason, out _));
        Assert.Contains("'-'", reason);
    }

    // B5: stesso principio per '<value>' — variante richiesta dalla revisione,
    // 'git diff --output=...' scriverebbe un file arbitrario fuori dal worktree.
    [Fact]
    public void B5_negato_value_che_inizia_per_trattino_output()
    {
        var repo = Repo(new CommandAllowlistEntry { Program = "git", Args = ["diff", "<value>"] });
        Assert.False(CommandAllowlistMatcher.IsAllowed(repo, "git", ["diff", "--output=/etc/passwd"], Wt, out var reason, out _));
        Assert.Contains("'-'", reason);
    }

    // Forma legittima invariata: un percorso/valore che non inizia per '-' resta consentito.
    [Fact]
    public void Percorso_legittimo_resta_consentito_dopo_B5()
    {
        // T-061h requisito 2: ProgramsAllowedOnHost e' ora VUOTO — una voce 'git' resta
        // AMMESSA per FORMA solo con "sandbox": "container" (schema 1.1), altrimenti il
        // Matcher la negherebbe per il programma, non per la forma degli argomenti (non
        // il punto di questo test, che verifica B5/la forma <path>).
        var repo = Repo(new CommandAllowlistEntry { Program = "git", Args = ["add", "<path>"], Sandbox = "container" });
        Assert.True(CommandAllowlistMatcher.IsAllowed(repo, "git", ["add", "hello.txt"], Wt, out _, out _));
    }

    // M6: il sottocomando si cerca DOPO le opzioni globali, non solo in args[0] — e le
    // opzioni globali stesse (-c/-C/--exec-path/--git-dir/--work-tree) sono negate.
    [Theory]
    [InlineData(new object[] { new[] { "-c", "x=y", "push" } })] // aggirava ForbiddenGitSubcommands guardando solo args[0]="-c".
    [InlineData(new object[] { new[] { "-C", "/x", "status" } })]
    [InlineData(new object[] { new[] { "--exec-path=/tmp/evil", "status" } })]
    [InlineData(new object[] { new[] { "--git-dir=/tmp/evil", "status" } })]
    [InlineData(new object[] { new[] { "--work-tree=/tmp/evil", "status" } })]
    public void M6_negato_opzioni_globali_git_e_sottocomando_dopo_le_opzioni(string[] args)
    {
        var repo = Repo(new CommandAllowlistEntry { Program = "git", Args = ["status"] }, new CommandAllowlistEntry { Program = "git", Args = ["push"] });
        Assert.False(CommandAllowlistMatcher.IsAllowed(repo, "git", args, Wt, out var reason, out _));
        Assert.Contains("opzione globale", reason);
    }

    // M6 di controllo: 'git -c x=y push' resta negato anche se (per errore) 'push'
    // comparisse nell'elenco consentito per il repository (difesa in profondita', come
    // ForbiddenGitSubcommands su args[0] gia' garantiva prima della correzione).
    [Fact]
    public void M6_negato_git_dash_c_push_anche_con_push_in_elenco()
    {
        var repo = Repo(new CommandAllowlistEntry { Program = "git", Args = ["-c", "x=y", "push"] });
        Assert.False(CommandAllowlistMatcher.IsAllowed(repo, "git", ["-c", "x=y", "push"], Wt, out var reason, out _));
    }

    // Forma legittima invariata: nessuna opzione globale, il sottocomando in args[0] si comporta come prima.
    [Fact]
    public void Sottocomando_semplice_resta_consentito_dopo_M6()
    {
        // T-061h requisito 2: idem sopra, "sandbox": "container" per isolare la verifica
        // (M6/il sottocomando dopo le opzioni globali) dalla negazione per programma.
        var repo = Repo(new CommandAllowlistEntry { Program = "git", Args = ["status"], Sandbox = "container" });
        Assert.True(CommandAllowlistMatcher.IsAllowed(repo, "git", ["status"], Wt, out _, out _));
    }
}
