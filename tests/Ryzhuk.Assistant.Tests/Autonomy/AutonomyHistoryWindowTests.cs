using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>
/// QUALFIX1-S7 (audit R11): <see cref="AutonomyHistoryService"/> reads a bounded recent window of the ledger that grows (x4) only while
/// it has too few matches, so the answer equals the old full newest-first scan while the common case never reads the whole file.
/// </summary>
public sealed class AutonomyHistoryWindowTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-autonomy-window-" + Guid.NewGuid().ToString("n"));
    private AssistantDataPaths? _paths;

    private AssistantDataPaths Paths => _paths ??= new AssistantDataPaths(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private static string Line(long seq, string action, string detail) => JsonSerializer.Serialize(new AuditRecord
    {
        Seq = seq,
        At = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(seq).ToString("O"),
        Actor = "owner",
        Action = action,
        Outcome = AutonomyHistoryService.OutcomeApplied,
        Detail = detail,
        Prev = new string('0', 64),
        Mac = "m",
    });

    private void WriteRaw(IEnumerable<string> lines) =>
        File.WriteAllBytes(Paths.AuditLogPath, new UTF8Encoding(false).GetBytes(string.Concat(lines.Select(l => l + "\n"))));

    [Fact]
    public void Recent_WithMatchesOnlyAtTheOldEndOfALargeLedger_EqualsTheFullScanAnswer()
    {
        // 6000 unrelated lines after the only 3 mode changes: the first window finds nothing, so the window must grow to reach them.
        var lines = new List<string>
        {
            Line(1, AutonomyHistoryService.ModeChangeAction, "from=locked to=sandbox"),
            Line(2, AutonomyHistoryService.ModeChangeAction, "from=sandbox to=locked"),
            Line(3, AutonomyHistoryService.ModeChangeAction, "from=locked to=sandbox"),
        };
        lines.AddRange(Enumerable.Range(4, AutonomyHistoryService.InitialWindow * 12).Select(i => Line(i, "chat.message", "noise")));
        WriteRaw(lines);

        var ledger = new AuditLedger(Paths);
        var history = new AutonomyHistoryService(ledger);
        var viaService = history.Recent(100);

        Assert.Equal(3, viaService.Count);
        Assert.Equal(3, ledger.ReadAll().Count(r => r.Action == AutonomyHistoryService.ModeChangeAction));
        Assert.Equal(AutonomyMode.Sandbox, viaService[0].ToMode); // newest first: seq 3
        Assert.Equal(AutonomyMode.Locked, viaService[1].ToMode);
    }

    [Fact]
    public void Recent_WhenTheNewestWindowHasEnoughMatches_NeverReadsTheCorruptHistoryBehindIt()
    {
        // The bounded window is the observable difference: a corrupt line far in the past made the old full scan return an empty history.
        var lines = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            lines.Add("{corrupt " + i);
        }

        lines.AddRange(Enumerable.Range(10, AutonomyHistoryService.InitialWindow + 100).Select(i => Line(i, AutonomyHistoryService.ModeChangeAction, i % 2 == 0 ? "from=locked to=sandbox" : "from=sandbox to=locked")));
        WriteRaw(lines);

        var ledger = new AuditLedger(Paths);
        Assert.Throws<JsonException>(() => ledger.ReadAll());

        var history = new AutonomyHistoryService(ledger);
        Assert.Equal(100, history.Recent(100).Count);
    }

    [Fact]
    public void Recent_WithAFewerMatchesThanTheLimitAndNoCorruption_ReturnsEveryMatchNewestFirst_LikeBefore()
    {
        var lines = Enumerable.Range(1, 2000)
            .Select(i => i % 500 == 0
                ? Line(i, AutonomyHistoryService.ModeChangeAction, "from=locked to=sandbox")
                : Line(i, "chat.message", "noise"))
            .ToList();
        WriteRaw(lines);

        var history = new AutonomyHistoryService(new AuditLedger(Paths));
        var entries = history.Recent(100);

        Assert.Equal(4, entries.Count);
        Assert.True(string.CompareOrdinal(entries[0].At, entries[^1].At) > 0);
    }

    [Fact]
    public void Recent_OnACorruptLineInsideTheScannedWindow_StillFailsClosedWithAnEmptyHistory()
    {
        WriteRaw([Line(1, AutonomyHistoryService.ModeChangeAction, "from=locked to=sandbox"), "{corrupt", Line(3, "chat.message", "noise")]);

        var history = new AutonomyHistoryService(new AuditLedger(Paths));
        Assert.Empty(history.Recent(10));
    }
}
