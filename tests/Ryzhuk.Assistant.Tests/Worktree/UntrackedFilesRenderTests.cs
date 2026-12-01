using Ryzhuk.Assistant.Core.Worktree;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Worktree;

/// <summary>
/// QUALFIX1 S6 (audit R10): the untracked-files section of the sandbox diff must not read whole files nor list unbounded files. Tests the pure
/// filesystem helper (no Docker); the scope and regular-file guards of the original loop stay in force.
/// </summary>
public sealed class UntrackedFilesRenderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-untracked-" + Guid.NewGuid().ToString("n"));

    public UntrackedFilesRenderTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public void Production_caps_are_200_files_and_1_MB_unread_threshold()
    {
        Assert.Equal(200, IsolatedCloneManager.MaxUntrackedFiles);
        Assert.Equal(1_000_000, IsolatedCloneManager.MaxUntrackedReadBytes);
    }

    [Fact]
    public async Task A_50_MB_untracked_file_is_never_opened_and_gets_a_too_large_placeholder()
    {
        var big = Path.Combine(_root, "big.bin");
        await using (var create = new FileStream(big, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            create.SetLength(50L * 1024 * 1024);
        }

        // Held open with no sharing: any attempt to open it for reading throws IOException ("non leggibile"). The placeholder proves it was not opened.
        await using var lockHandle = new FileStream(big, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var text = await IsolatedCloneManager.RenderUntrackedFilesAsync(_root, ["big.bin"], CancellationToken.None);

        Assert.Contains("big.bin:", text, StringComparison.Ordinal);
        Assert.Contains("troppo grande", text, StringComparison.Ordinal);
        Assert.DoesNotContain("non leggibile", text, StringComparison.Ordinal);
        Assert.True(text.Length < 500, text.Length.ToString());
    }

    [Fact]
    public async Task A_file_just_over_the_char_cap_but_under_the_size_cap_is_cut_to_its_head_with_an_ellipsis()
    {
        File.WriteAllText(Path.Combine(_root, "a.txt"), new string('x', 4000) + "TAIL-MARKER" + new string('y', 500_000));
        var text = await IsolatedCloneManager.RenderUntrackedFilesAsync(_root, ["a.txt"], CancellationToken.None);

        Assert.Contains(new string('x', 4000) + "…", text, StringComparison.Ordinal);
        Assert.DoesNotContain("TAIL-MARKER", text, StringComparison.Ordinal);
        Assert.DoesNotContain("troppo grande", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_small_file_with_non_ascii_bom_and_crlf_is_shown_whole()
    {
        File.WriteAllText(Path.Combine(_root, "u.txt"), "\uFEFFcaffè \u2713\r\nriga due\0fine", new System.Text.UTF8Encoding(true));
        var text = await IsolatedCloneManager.RenderUntrackedFilesAsync(_root, ["u.txt"], CancellationToken.None);

        Assert.Contains("caffè \u2713\r\nriga due\0fine", text, StringComparison.Ordinal);
        Assert.DoesNotContain("…", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Exactly_200_files_are_all_listed_and_201_adds_a_more_files_line()
    {
        var paths = Enumerable.Range(0, 201).Select(i => $"f{i:D3}.txt").ToList();
        foreach (var p in paths)
        {
            File.WriteAllText(Path.Combine(_root, p), "c");
        }

        var exactly = await IsolatedCloneManager.RenderUntrackedFilesAsync(_root, paths.Take(200).ToList(), CancellationToken.None);
        Assert.Contains("f199.txt:", exactly, StringComparison.Ordinal);
        Assert.DoesNotContain("non mostrati", exactly, StringComparison.Ordinal);

        var over = await IsolatedCloneManager.RenderUntrackedFilesAsync(_root, paths, CancellationToken.None);
        Assert.Contains("f199.txt:", over, StringComparison.Ordinal);
        Assert.DoesNotContain("f200.txt:", over, StringComparison.Ordinal);
        Assert.Contains("... 1 file in piu' non mostrati", over, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Many_files_report_the_hidden_count()
    {
        var paths = Enumerable.Range(0, 450).Select(i => $"g{i:D3}.txt").ToList();
        foreach (var p in paths)
        {
            File.WriteAllText(Path.Combine(_root, p), "c");
        }

        var text = await IsolatedCloneManager.RenderUntrackedFilesAsync(_root, paths, CancellationToken.None);
        Assert.Contains("... 250 file in piu' non mostrati", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Paths_escaping_the_clone_and_directories_keep_their_old_handling()
    {
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        var outside = Path.Combine(Path.GetTempPath(), "rz-untracked-outside-" + Guid.NewGuid().ToString("n") + ".txt");
        File.WriteAllText(outside, "SECRET-OUTSIDE");
        try
        {
            var text = await IsolatedCloneManager.RenderUntrackedFilesAsync(_root, ["sub", "../" + Path.GetFileName(outside)], CancellationToken.None);
            Assert.Contains("sub:\n(directory)", text, StringComparison.Ordinal);
            Assert.DoesNotContain("SECRET-OUTSIDE", text, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Fact]
    public async Task Cancellation_is_honoured_while_reading()
    {
        File.WriteAllText(Path.Combine(_root, "c.txt"), "x");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => IsolatedCloneManager.RenderUntrackedFilesAsync(_root, ["c.txt"], cts.Token));
    }
}
