using Ryzhuk.Assistant.Core.Benchmarks;

namespace Ryzhuk.Assistant.Tests;

/// <summary>Pure parsing of the display-class registry values the Windows probe reads for adapter memory (no registry access).</summary>
public sealed class RegistryValueParsingTests
{
    [Fact]
    public void A_qword_is_the_memory_size()
    {
        Assert.Equal(12884901888UL, RegistryValueParsing.ParseVramBytes(12884901888L));
        Assert.Equal(17179869184UL, RegistryValueParsing.ParseVramBytes(17179869184L));
    }

    [Fact]
    public void A_dword_is_read_as_unsigned()
    {
        Assert.Equal(268435456UL, RegistryValueParsing.ParseVramBytes(268435456));
        Assert.Equal(3221225472UL, RegistryValueParsing.ParseVramBytes(unchecked((int)3221225472U)));
    }

    [Theory]
    [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x40 }, 1073741824UL)]
    [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x03, 0x00, 0x00, 0x00 }, 12884901888UL)]
    [InlineData(new byte[] { 0x01 }, 1UL)]
    public void Little_endian_binary_values_are_decoded(byte[] bytes, ulong expected) =>
        Assert.Equal(expected, RegistryValueParsing.ParseVramBytes(bytes));

    [Fact]
    public void The_qword_wins_over_the_legacy_value()
    {
        Assert.Equal((12884901888UL, (string?)null), RegistryValueParsing.ResolveVram(12884901888L, 268435456));
    }

    [Fact]
    public void A_legacy_value_is_used_only_when_below_the_32_bit_cap()
    {
        Assert.Equal((268435456UL, (string?)null), RegistryValueParsing.ResolveVram(null, 268435456));
        Assert.Equal((4294967294UL, (string?)null), RegistryValueParsing.ResolveVram(null, unchecked((int)4294967294U)));
    }

    [Theory]
    [InlineData(-1)] // DWORD 0xFFFFFFFF
    public void A_saturated_legacy_dword_is_unknown_with_a_capped_reason(int dword)
    {
        Assert.Equal(((ulong?)null, "vram_value_capped"), RegistryValueParsing.ResolveVram(null, dword));
        Assert.Equal(((ulong?)null, "vram_value_capped"), RegistryValueParsing.ResolveVram(null, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }));
        Assert.Equal(((ulong?)null, "vram_value_capped"), RegistryValueParsing.ResolveVram(null, new byte[] { 0, 0, 0, 0, 1, 0, 0, 0 }));
    }

    [Fact]
    public void Nothing_usable_resolves_to_unknown_without_a_reason()
    {
        Assert.Equal(((ulong?)null, (string?)null), RegistryValueParsing.ResolveVram(null, null));
        Assert.Equal(((ulong?)null, (string?)null), RegistryValueParsing.ResolveVram(0L, "text"));
    }

    [Fact]
    public void Missing_zero_oversized_or_foreign_values_are_unknown()
    {
        Assert.Null(RegistryValueParsing.ParseVramBytes(null));
        Assert.Null(RegistryValueParsing.ParseVramBytes(0L));
        Assert.Null(RegistryValueParsing.ParseVramBytes(0));
        Assert.Null(RegistryValueParsing.ParseVramBytes(Array.Empty<byte>()));
        Assert.Null(RegistryValueParsing.ParseVramBytes(new byte[9]));
        Assert.Null(RegistryValueParsing.ParseVramBytes(new byte[4]));
        Assert.Null(RegistryValueParsing.ParseVramBytes("12884901888"));
    }
}
