using System.Text;
using Ryzhuk.Assistant.Core.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>
/// INCARICO MIS requisiti 1-2: <c>fs.edit</c> e <c>fs.read</c> a intervalli, con lo stesso
/// risolutore di percorso delle missioni (<see cref="MissionFileTools.TryResolveInWorktree"/>,
/// usato da <c>MissionRunner.IsInMissionScope</c> anche per <c>fs.write</c>).
/// </summary>
public sealed class MissionFileToolsTests : IDisposable
{
    private readonly string _root;
    private readonly MissionPathResolver _resolve;

    public MissionFileToolsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "rz-mis-fs-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_root);
        _resolve = (string p, out string r) => MissionFileTools.TryResolveInWorktree(_root, p, out r);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private string Put(string rel, string content)
    {
        var full = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    [Fact]
    public async Task Edit_occorrenza_unica_sostituisce_e_riporta_le_righe()
    {
        var full = Put("src/a.txt", "uno\ndue\ntre\nquattro\n");
        var (ok, detail) = await MissionFileTools.EditAsync(_resolve, "src/a.txt", "due\ntre", "DUE\nTRE\nTRE-BIS", false, default);
        Assert.True(ok, detail);
        Assert.Equal("uno\nDUE\nTRE\nTRE-BIS\nquattro\n", File.ReadAllText(full));
        Assert.Contains("sostituite 1 occorrenze", detail);
        Assert.Contains("righe interessate: 2-4", detail);
    }

    [Fact]
    public async Task Edit_zero_occorrenze_errore_e_nessuna_scrittura()
    {
        var full = Put("a.txt", "alfa beta\n");
        var (ok, detail) = await MissionFileTools.EditAsync(_resolve, "a.txt", "gamma", "delta", false, default);
        Assert.False(ok);
        Assert.Contains("0 occorrenze", detail);
        Assert.Equal("alfa beta\n", File.ReadAllText(full));
    }

    [Fact]
    public async Task Edit_occorrenze_multiple_senza_replace_all_errore_con_conteggio_e_nessuna_scrittura()
    {
        var full = Put("a.txt", "x = 1\nx = 1\nx = 1\n");
        var (ok, detail) = await MissionFileTools.EditAsync(_resolve, "a.txt", "x = 1", "x = 2", false, default);
        Assert.False(ok);
        Assert.Contains("compare 3 volte", detail);
        Assert.Equal("x = 1\nx = 1\nx = 1\n", File.ReadAllText(full));
    }

    [Fact]
    public async Task Edit_occorrenze_multiple_con_replace_all_sostituisce_tutte()
    {
        var full = Put("a.txt", "x = 1\ny\nx = 1\n");
        var (ok, detail) = await MissionFileTools.EditAsync(_resolve, "a.txt", "x = 1", "x = 2", true, default);
        Assert.True(ok, detail);
        Assert.Equal("x = 2\ny\nx = 2\n", File.ReadAllText(full));
        Assert.Contains("sostituite 2 occorrenze", detail);
        Assert.Contains("righe interessate: 1, 3", detail);
    }

    [Fact]
    public async Task Edit_preserva_CRLF_e_BOM()
    {
        var full = Path.Combine(_root, "win.cs");
        File.WriteAllBytes(full, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("class A\r\n{\r\n    int x;\r\n}\r\n")]);
        // Il modello scrive quasi sempre '\n': old_str/new_str si adattano al CRLF del file.
        var (ok, detail) = await MissionFileTools.EditAsync(_resolve, "win.cs", "{\n    int x;", "{\n    int x;\n    int y;", false, default);
        Assert.True(ok, detail);
        var bytes = File.ReadAllBytes(full);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        Assert.Equal("class A\r\n{\r\n    int x;\r\n    int y;\r\n}\r\n", Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
    }

    [Theory]
    [InlineData("../fuori.txt")]
    [InlineData("sub/../../fuori.txt")]
    public async Task Edit_percorso_fuori_cartella_negato(string path)
    {
        var outside = Path.GetFullPath(Path.Combine(_root, "..", "fuori.txt"));
        var existed = File.Exists(outside);
        var (ok, detail) = await MissionFileTools.EditAsync(_resolve, path, "a", "b", false, default);
        Assert.False(ok);
        Assert.Contains("fuori dallo scope", detail);
        Assert.Equal(existed, File.Exists(outside));
    }

    [Fact]
    public async Task Edit_percorso_assoluto_fuori_cartella_negato()
    {
        var other = Path.Combine(Path.GetTempPath(), "rz-mis-other-" + Guid.NewGuid().ToString("n") + ".txt");
        File.WriteAllText(other, "a");
        try
        {
            var (ok, detail) = await MissionFileTools.EditAsync(_resolve, other, "a", "b", false, default);
            Assert.False(ok);
            Assert.Contains("fuori dallo scope", detail);
            Assert.Equal("a", File.ReadAllText(other));
        }
        finally
        {
            File.Delete(other);
        }
    }

    [Theory]
    [InlineData(".git/config")]
    [InlineData(".GIT/config")]
    [InlineData("sub/.git/config")]
    public async Task Edit_dentro_git_negato(string path)
    {
        var full = Put(path.Replace(".GIT", ".git"), "[core]\n\tbare = false\n");
        var (ok, detail) = await MissionFileTools.EditAsync(_resolve, path, "bare = false", "bare = true", false, default);
        Assert.False(ok);
        Assert.Contains("fuori dallo scope", detail);
        Assert.Equal("[core]\n\tbare = false\n", File.ReadAllText(full));
    }

    [Fact]
    public async Task Edit_file_binario_negato()
    {
        var full = Path.Combine(_root, "img.bin");
        File.WriteAllBytes(full, [0x89, 0x50, 0x00, 0x41, 0x42]);
        var (ok, detail) = await MissionFileTools.EditAsync(_resolve, "img.bin", "AB", "CD", false, default);
        Assert.False(ok);
        Assert.Contains("binario", detail);
        Assert.Equal([0x89, 0x50, 0x00, 0x41, 0x42], File.ReadAllBytes(full));
    }

    [Fact]
    public async Task Edit_file_inesistente_o_troppo_grande_o_old_str_vuoto_negato()
    {
        var (ok1, d1) = await MissionFileTools.EditAsync(_resolve, "manca.txt", "a", "b", false, default);
        Assert.False(ok1);
        Assert.Contains("file non trovato", d1);
        Assert.False(File.Exists(Path.Combine(_root, "manca.txt")));

        Put("grande.txt", new string('a', MissionFileTools.MaxFileBytes + 1));
        var (ok2, d2) = await MissionFileTools.EditAsync(_resolve, "grande.txt", "a", "b", true, default);
        Assert.False(ok2);
        Assert.Contains("troppo grande", d2);

        Put("b.txt", "x");
        var (ok3, d3) = await MissionFileTools.EditAsync(_resolve, "b.txt", "", "y", false, default);
        Assert.False(ok3);
        Assert.Contains("old_str", d3);
    }

    [Fact]
    public async Task Read_intervallo_righe_numerate_con_totale()
    {
        Put("l.txt", string.Join("\r\n", Enumerable.Range(1, 30).Select(i => "riga " + i)) + "\r\n");
        var (ok, detail) = await MissionFileTools.ReadAsync(_resolve, "l.txt", 10, 12, default);
        Assert.True(ok, detail);
        Assert.Equal("l.txt: righe 10-12 di 30\n10| riga 10\n11| riga 11\n12| riga 12", detail);
    }

    [Fact]
    public async Task Read_intervallo_oltre_il_limite_e_troncato_con_indicazione()
    {
        Put("lungo.txt", string.Join("\n", Enumerable.Range(1, 500).Select(i => "r" + i)));
        var (ok, detail) = await MissionFileTools.ReadAsync(_resolve, "lungo.txt", 1, 500, default);
        Assert.True(ok, detail);
        Assert.StartsWith("lungo.txt: righe 1-200 di 500 (troncato)", detail);
        Assert.Contains("200| r200", detail);
        Assert.DoesNotContain("r201", detail);
        Assert.Contains("start_line=201", detail);

        // solo start_line: fino alla fine (entro il limite)
        var (ok2, tail) = await MissionFileTools.ReadAsync(_resolve, "lungo.txt", 499, null, default);
        Assert.True(ok2, tail);
        Assert.StartsWith("lungo.txt: righe 499-500 di 500\n", tail);
    }

    [Fact]
    public async Task Read_intervallo_non_valido_errore()
    {
        Put("c.txt", "a\nb\n");
        var (ok1, d1) = await MissionFileTools.ReadAsync(_resolve, "c.txt", 5, 6, default);
        Assert.False(ok1);
        Assert.Contains("oltre la fine del file (2 righe)", d1);
        var (ok2, d2) = await MissionFileTools.ReadAsync(_resolve, "c.txt", 2, 1, default);
        Assert.False(ok2);
        Assert.Contains("minore di start_line", d2);
    }

    [Fact]
    public async Task Read_senza_intervallo_compatibile_e_troncamento_segnalato()
    {
        Put("piccolo.txt", "contenuto\r\nintero\n");
        var (ok, small) = await MissionFileTools.ReadAsync(_resolve, "piccolo.txt", null, null, default);
        Assert.True(ok);
        Assert.Equal("contenuto\r\nintero\n", small);

        Put("grande.txt", string.Join("\n", Enumerable.Range(1, 2000).Select(i => "riga numero " + i)));
        var (ok2, big) = await MissionFileTools.ReadAsync(_resolve, "grande.txt", null, null, default);
        Assert.True(ok2);
        Assert.StartsWith("riga numero 1\n", big);
        Assert.Contains("[troncato:", big);
        Assert.Contains("2000 righe", big);
    }

    [Fact]
    public async Task Read_dentro_git_negato()
    {
        Put(".git/HEAD", "ref: refs/heads/main\n");
        var (ok, detail) = await MissionFileTools.ReadAsync(_resolve, ".git/HEAD", 1, 1, default);
        Assert.False(ok);
        Assert.Contains("fuori dallo scope", detail);
    }

    [Fact]
    public async Task Edit_rifiuta_un_file_non_utf8_senza_toccarne_i_byte()
    {
        var full = Path.Combine(_root, "legacy.txt");
        byte[] original = [0x63, 0x61, 0x66, 0x66, 0xE8, 0x20, 0x3D, 0x20, 0x54, 0x4F, 0x44, 0x4F, 0x0A]; // "caff" + Latin-1 e-grave + " = TODO\n"
        await File.WriteAllBytesAsync(full, original);

        var (ok, detail) = await MissionFileTools.EditAsync(_resolve, "legacy.txt", "TODO", "DONE", false, default);

        Assert.False(ok);
        Assert.Contains("UTF-8", detail, StringComparison.Ordinal);
        Assert.Equal(original, await File.ReadAllBytesAsync(full));
    }

    [Fact]
    public async Task Read_a_intervallo_su_una_riga_piu_lunga_del_limite_mostra_l_inizio_della_riga()
    {
        Put("min.js", new string('x', MissionFileTools.MaxRangeChars + 5000));

        var (ok, detail) = await MissionFileTools.ReadAsync(_resolve, "min.js", 1, 1, default);

        Assert.True(ok, detail);
        Assert.Contains("xxxxxxxx", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("continua con start_line=1", detail, StringComparison.Ordinal);
    }
}
