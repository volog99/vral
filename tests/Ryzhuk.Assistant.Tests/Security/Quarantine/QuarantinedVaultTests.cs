using Ryzhuk.Assistant.Core.Security.Quarantine;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>Manually advanced clock for SEC1 tests (no sleeps).</summary>
internal sealed class QuarantineTestClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 10, 17, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

public sealed class QuarantinedVaultTests
{
    [Fact]
    public void Handle_shape_and_uniqueness()
    {
        var vault = new QuarantinedVault(new QuarantineTestClock());

        var handles = Enumerable.Range(0, 100).Select(_ => vault.Put("note", "same text", "mail:1")).ToList();

        Assert.All(handles, h => Assert.Matches("^q_[0-9a-f]{16}$", h));
        Assert.All(handles, h => Assert.True(QuarantinedVault.IsHandle(h)));
        Assert.Equal(100, handles.Distinct().Count());
        Assert.All(handles, h => Assert.True(vault.Contains(h)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("q_")]
    [InlineData("q_0123456789abcde")]
    [InlineData("q_0123456789abcdef0")]
    [InlineData("q_0123456789ABCDEF")]
    [InlineData("Q_0123456789abcdef")]
    [InlineData("q_0123456789abcdeg")]
    [InlineData(" q_0123456789abcdef")]
    [InlineData("q_0123456789abcdef\n")]
    public void IsHandle_is_strict(string candidate)
    {
        Assert.False(QuarantinedVault.IsHandle(candidate));
        Assert.True(QuarantinedVault.IsHandle("q_0123456789abcdef"));
    }

    [Fact]
    public void Ttl_expiry()
    {
        var clock = new QuarantineTestClock();
        var vault = new QuarantinedVault(clock, maxEntries: 4, ttl: TimeSpan.FromMinutes(1));
        var handle = vault.Put("note", "secret text", "web:x");

        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.True(vault.TryReveal(handle, out var text, out var source));
        Assert.Equal("secret text", text);
        Assert.Equal("web:x", source);

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(vault.TryReveal(handle, out text, out source));
        Assert.Equal(string.Empty, text);
        Assert.False(vault.Contains(handle));
        Assert.Empty(vault.LiveTexts());
    }

    [Fact]
    public void Full_vault_refuses_without_evicting_live_entries()
    {
        var clock = new QuarantineTestClock();
        var vault = new QuarantinedVault(clock, maxEntries: 3, ttl: TimeSpan.FromMinutes(1));
        var live = Enumerable.Range(0, 3).Select(i => vault.Put("note", $"text {i}", "s")).ToList();

        Assert.Throws<InvalidOperationException>(() => vault.Put("note", "overflow", "s"));

        Assert.All(live, h => Assert.True(vault.Contains(h)));
        Assert.DoesNotContain("overflow", vault.LiveTexts());

        // Expired entries are evicted first, so room appears only once they expire.
        clock.Advance(TimeSpan.FromMinutes(1));
        var fresh = vault.Put("note", "after expiry", "s");
        Assert.True(vault.Contains(fresh));
        Assert.All(live, h => Assert.False(vault.Contains(h)));
    }

    [Fact]
    public void Concurrent_puts_respect_cap()
    {
        var vault = new QuarantinedVault(new QuarantineTestClock(), maxEntries: 8);
        var ok = 0;
        var refused = 0;

        Parallel.For(0, 32, new ParallelOptions { MaxDegreeOfParallelism = 32 }, i =>
        {
            try
            {
                vault.Put("note", $"text {i}", "s");
                Interlocked.Increment(ref ok);
            }
            catch (InvalidOperationException)
            {
                Interlocked.Increment(ref refused);
            }
        });

        Assert.Equal(8, ok);
        Assert.Equal(24, refused);
        Assert.Equal(8, vault.LiveTexts().Count);
    }

    [Fact]
    public void Production_defaults()
    {
        var clock = new QuarantineTestClock();
        var vault = new QuarantinedVault(clock);
        var first = vault.Put("note", "first", "s");
        for (var i = 1; i < 256; i++)
        {
            vault.Put("note", $"text {i}", "s");
        }

        Assert.Throws<InvalidOperationException>(() => vault.Put("note", "257th", "s"));

        clock.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromMilliseconds(1));
        Assert.True(vault.Contains(first));
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.False(vault.Contains(first));
        Assert.Empty(vault.LiveTexts());
    }

    [Fact]
    public void Unknown_and_hostile_handles_are_not_revealed()
    {
        var vault = new QuarantinedVault(new QuarantineTestClock());
        vault.Put("note", "text", "s");

        Assert.False(vault.TryReveal("q_0000000000000000", out _, out _));
        Assert.False(vault.TryReveal(null!, out _, out _));
        Assert.False(vault.Contains("q_0000000000000000"));
        Assert.False(vault.Contains("../../etc"));
    }
}
