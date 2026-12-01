using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Ryzhuk.Assistant.Api.Endpoints;
using Ryzhuk.Assistant.Core.Memory;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>MEMLOCAL1B1: the pure validation of the <c>GET /memories</c> query string and of the keyset cursor.</summary>
public sealed class MemoryQueryParserTests
{
    private const string SampleUpdatedAt = "2026-11-20T10:15:30.1234567+00:00";
    private const string SampleId = "mem-0123456789ab";

    public static TheoryData<string, string?> InvalidQueries()
    {
        var traversal = MemoryCursor.Encode(SampleUpdatedAt, "../../etc");
        return new TheoryData<string, string?>
        {
            { "state=archived", "archived" },
            { "state=deleted", "deleted" },
            { "state=in_conflict", "in_conflict" },
            { "area=nope", "nope" },
            { "kind=session_summary", "session_summary" },
            { "kind=fact", "fact" },
            { "limit=0", null },
            { "limit=201", "201" },
            { "limit=-5", "-5" },
            { "limit=abc", "abc" },
            { "limit=99999999999999999999", "99999999999999999999" },
            { "limit=1&limit=2", null },
            { "area=owner&area=projects", null },
            { "cursor=%%%", "%%%" },
            { "cursor=" + new string('A', 201), new string('A', 201) },
            { "cursor=" + traversal, traversal },
            { "cursor=" + MemoryCursor.Encode("not-a-date", SampleId), "not-a-date" },
            { "cursor=" + MemoryCursor.Encode("2026-11-20", SampleId), "2026-11-20" },
            { "cursor=YWJj", "YWJj" },
        };
    }

    [Fact]
    public void TryParse_Empty_DefaultsActiveLimit50NoCursor()
    {
        var ok = MemoryQueryParser.TryParse(new QueryCollection(), out var parsed, out var invalid);

        Assert.True(ok, invalid);
        Assert.Null(invalid);
        Assert.Equal("active", parsed.State);
        Assert.Equal(50, parsed.Limit);
        Assert.Null(parsed.Area);
        Assert.Null(parsed.Form);
        Assert.Null(parsed.Cursor);
    }

    [Fact]
    public void TryParse_ValidFilters_AreCarriedAndUnknownParametersIgnored()
    {
        var cursor = MemoryCursor.Encode(SampleUpdatedAt, SampleId);

        var ok = MemoryQueryParser.TryParse(Query($"area=owner&kind=summary&state=dormant&limit=200&cursor={cursor}&zzz=1&zzz=2"), out var parsed, out var invalid);

        Assert.True(ok, invalid);
        Assert.Equal(new MemoryQuery("owner", "summary", "dormant", 200, cursor), parsed);
    }

    [Theory]
    [InlineData("area=")]
    [InlineData("kind=")]
    [InlineData("state=")]
    [InlineData("limit=")]
    [InlineData("cursor=")]
    public void TryParse_EmptyOptionalValue_TakesTheDefault(string raw)
    {
        var ok = MemoryQueryParser.TryParse(Query(raw), out var parsed, out var invalid);

        Assert.True(ok, invalid);
        Assert.Equal(new MemoryQuery(null, null, "active", 50, null), parsed);
    }

    [Theory]
    [MemberData(nameof(InvalidQueries))]
    public void TryParse_Invalid_ReturnsFalse(string raw, string? rawValue)
    {
        var ok = MemoryQueryParser.TryParse(Query(raw), out _, out var invalid);

        Assert.False(ok, raw);
        Assert.False(string.IsNullOrWhiteSpace(invalid), raw);
        if (rawValue is not null)
        {
            Assert.DoesNotContain(rawValue, invalid, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TryParse_StateArchived_PointsToTheArchiveRoute()
    {
        Assert.False(MemoryQueryParser.TryParse(Query("state=archived"), out _, out var invalid));

        Assert.Equal("use /memories/archive", invalid);
    }

    [Fact]
    public void MemoryCursor_RoundTrip_AndRejectsTampered()
    {
        var cursor = MemoryCursor.Encode(SampleUpdatedAt, SampleId);

        Assert.True(MemoryCursor.TryDecode(cursor, out var updatedAt, out var id));
        Assert.Equal(SampleUpdatedAt, updatedAt);
        Assert.Equal(SampleId, id);

        // One character swapped for one outside the base64url alphabet, at every position.
        for (var i = 0; i < cursor.Length; i++)
        {
            var tampered = cursor[..i] + '*' + cursor[(i + 1)..];
            Assert.False(MemoryCursor.TryDecode(tampered, out _, out _), $"position {i}");
        }

        Assert.False(MemoryCursor.TryDecode(cursor + "=", out _, out _));
        Assert.False(MemoryCursor.TryDecode(cursor[..^1], out _, out _));
        Assert.False(MemoryCursor.TryDecode(null, out _, out _));
        Assert.False(MemoryCursor.TryDecode("", out _, out _));
        Assert.False(MemoryCursor.TryDecode(MemoryCursor.Encode(SampleUpdatedAt, "mem-0123456789ab\u0000"), out _, out _));
        Assert.False(MemoryCursor.TryDecode(MemoryCursor.Encode(SampleUpdatedAt, "MEM-0123456789AB"), out _, out _));
    }

    private static QueryCollection Query(string raw) => new(QueryHelpers.ParseQuery(raw));
}
