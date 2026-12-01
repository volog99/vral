using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>QUALFIX1 S6 (audit R12): page parameter parsing and cursor encoding are total, and the internal ListAll still returns every row.</summary>
public sealed class PageRequestTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-pagereq-" + Guid.NewGuid().ToString("n"));

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    [Fact]
    public void Production_defaults_are_200_and_1000()
    {
        Assert.Equal(200, PageRequest.DefaultLimit);
        Assert.Equal(1000, PageRequest.MaxLimit);
        Assert.True(PageRequest.TryParse(null, null, out var page, out _));
        Assert.Equal(200, page.Limit);
        Assert.Null(page.Before);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("1000", 1000)]
    [InlineData(" 50 ", 50)]
    public void Limit_boundaries_inside_the_range_are_accepted(string raw, int expected)
    {
        Assert.True(PageRequest.TryParse(raw, null, out var page, out _));
        Assert.Equal(expected, page.Limit);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1001")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("1e3")]
    [InlineData("١٢")]
    [InlineData("99999999999999999999")]
    public void Limit_outside_the_range_or_not_a_plain_integer_is_refused(string raw)
    {
        Assert.False(PageRequest.TryParse(raw, null, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData("2026-10-01T08:00:00.0000000+00:00", "mission-0123456789ab")]
    [InlineData("2026-10-01T08:00:00.0000000+00:00", "id-con-accenti-èò ✓")]
    [InlineData("2026-10-01T08:00:00.0000000+00:00", "a|b|c")]
    public void A_cursor_round_trips_including_non_ascii_and_bars_in_the_id(string createdAt, string id)
    {
        var encoded = new PageCursor(createdAt, id).Encode();
        Assert.DoesNotContain('+', encoded);
        Assert.DoesNotContain('/', encoded);
        Assert.DoesNotContain('=', encoded);
        Assert.True(PageCursor.TryDecode(encoded, out var decoded));
        Assert.Equal(new PageCursor(createdAt, id), decoded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("!!!!")]
    [InlineData("AAAA")]
    [InlineData("YQ")]
    public void Garbage_cursors_are_refused_without_throwing(string raw)
    {
        Assert.False(PageCursor.TryDecode(raw, out _));
    }

    [Fact]
    public void A_cursor_with_control_chars_invalid_utf8_or_over_the_cap_is_refused()
    {
        var withNul = Convert.ToBase64String("2026-10-01\0|id"u8.ToArray());
        Assert.False(PageCursor.TryDecode(withNul, out _));
        var invalidUtf8 = Convert.ToBase64String([0xFF, 0xFE, 0x7C, 0x41]);
        Assert.False(PageCursor.TryDecode(invalidUtf8, out _));
        Assert.False(PageCursor.TryDecode(new string('A', 401), out _));
        Assert.False(PageRequest.TryParse(null, new string('A', 10_000), out _, out _));
    }

    [Fact]
    public void Internal_ListAll_still_returns_every_row_while_ListPage_is_bounded()
    {
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        var missions = new MissionStore(paths);
        var approvals = new ApprovalStore(paths);
        var stamp = new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero).ToString("O");
        // TESTSPEED2: one transaction per table instead of 2000 single-row commits.
        BulkSeed.Missions(paths.DatabasePath, Enumerable.Range(0, 1000).Select(i => new MissionRecord
        {
            Id = $"m-{i:D4}",
            Goal = "g",
            WorkingFolder = _dataRoot,
            Branch = "b",
            BudgetCapEur = 1m,
            AcceptanceCriteria = [],
            Status = MissionStatus.Paused,
            TranscriptJson = "[]",
            CreatedAt = stamp,
            UpdatedAt = stamp,
        }));
        BulkSeed.Approvals(paths.DatabasePath, Enumerable.Range(0, 1000).Select(i => new ApprovalRecord
        {
            Id = $"a-{i:D4}",
            Kind = ApprovalKind.Approval,
            ResourceRef = "r",
            State = ApprovalState.Pending,
            RequestedBy = "t",
            Reason = "r",
            CreatedAt = stamp,
            ExpiresAt = stamp,
            ActionKind = "k",
            PayloadJson = "{}",
        }));

        Assert.Equal(1000, missions.ListAll().Count);
        Assert.Equal(1000, approvals.ListAll().Count);
        Assert.True(PageRequest.TryParse(null, null, out var page, out _));
        Assert.Equal(200, missions.ListPage(page).Items.Count);
        Assert.Equal(200, approvals.ListPage(page, ApprovalState.Pending).Items.Count);
        Assert.Empty(approvals.ListPage(page, ApprovalState.Approved).Items);
    }
}
