using System.Buffers.Binary;
using System.Security.Cryptography;
using Ryzhuk.Assistant.Core.Backup;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-032a: the sealed format detects a wrong passphrase and every kind of tampering, and never hands out unauthenticated bytes silently.</summary>
public sealed class BackupFormatTests
{
    private const string Passphrase = "correct horse battery staple";
    private const int Chunk = 1024;
    private const int Sealed = Chunk + BackupFormat.TagSize;
    private static readonly BackupKdfParameters Cheap = new(1024, 1);

    private static byte[] Seal(byte[] plaintext)
    {
        using var output = new MemoryStream();
        BackupFormat.Seal(new MemoryStream(plaintext), output, Passphrase, Cheap, Chunk);
        return output.ToArray();
    }

    private static byte[] Open(byte[] file, string passphrase = Passphrase)
    {
        using var output = new MemoryStream();
        BackupFormat.Open(new MemoryStream(file), output, passphrase);
        return output.ToArray();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(Chunk - 1)]
    [InlineData(Chunk)]
    [InlineData(Chunk + 1)]
    [InlineData(2 * Chunk)]
    [InlineData(5 * Chunk + 17)]
    public void Payloads_of_any_length_round_trip_including_the_chunk_boundaries(int length)
    {
        var plaintext = RandomNumberGenerator.GetBytes(length);

        var file = Seal(plaintext);

        Assert.Equal(plaintext, Open(file));
        var chunks = Math.Max(1, (length + Chunk - 1) / Chunk);
        Assert.Equal(BackupFormat.HeaderSize + length + (chunks * BackupFormat.TagSize), file.Length);
    }

    [Fact]
    public void Two_seals_of_the_same_payload_differ_and_the_file_holds_no_plaintext()
    {
        var plaintext = System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("PLAINTEXT-MARKER-", 200)));

        var first = Seal(plaintext);
        var second = Seal(plaintext);

        Assert.NotEqual(first, second);
        Assert.DoesNotContain("PLAINTEXT-MARKER", System.Text.Encoding.Latin1.GetString(first), StringComparison.Ordinal);
    }

    [Fact]
    public void A_wrong_passphrase_fails_with_a_clean_error()
    {
        var file = Seal(RandomNumberGenerator.GetBytes(3000));

        var ex = Assert.Throws<BackupIntegrityException>(() => Open(file, "another passphrase entirely"));

        Assert.DoesNotContain(Passphrase, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(12)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(20)]
    [InlineData(35)]
    [InlineData(36)]
    [InlineData(51)]
    public void A_flipped_header_byte_fails(int offset)
    {
        var file = Seal(RandomNumberGenerator.GetBytes(3000));
        file[offset] ^= 0x01;

        Assert.Throws<BackupIntegrityException>(() => Open(file));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(500)]
    [InlineData(Sealed - 1)]
    [InlineData(Sealed)]
    [InlineData(2 * Sealed + 3)]
    public void A_flipped_byte_in_any_chunk_fails(int offsetInBody)
    {
        var file = Seal(RandomNumberGenerator.GetBytes(3000));
        file[BackupFormat.HeaderSize + offsetInBody] ^= 0x80;

        Assert.Throws<BackupIntegrityException>(() => Open(file));
    }

    [Fact]
    public void A_flipped_byte_in_the_last_chunk_fails()
    {
        var file = Seal(RandomNumberGenerator.GetBytes(3000));
        file[^1] ^= 0x01;

        Assert.Throws<BackupIntegrityException>(() => Open(file));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(100)]
    public void A_file_cut_short_fails(int removedBytes)
    {
        var file = Seal(RandomNumberGenerator.GetBytes(3000));

        Assert.Throws<BackupIntegrityException>(() => Open(file[..^removedBytes]));
    }

    [Fact]
    public void Cutting_exactly_at_a_chunk_boundary_fails_because_the_final_flag_is_missing()
    {
        var file = Seal(RandomNumberGenerator.GetBytes((3 * Chunk) + 10));

        Assert.Throws<BackupIntegrityException>(() => Open(file[..(BackupFormat.HeaderSize + (3 * Sealed))]));
        Assert.Throws<BackupIntegrityException>(() => Open(file[..(BackupFormat.HeaderSize + Sealed)]));
        Assert.Throws<BackupIntegrityException>(() => Open(file[..BackupFormat.HeaderSize]));
        Assert.Throws<BackupIntegrityException>(() => Open(file[..10]));
        Assert.Throws<BackupIntegrityException>(() => Open([]));
    }

    [Fact]
    public void Bytes_appended_after_the_final_chunk_fail()
    {
        var file = Seal(RandomNumberGenerator.GetBytes(3000));

        Assert.Throws<BackupIntegrityException>(() => Open([.. file, .. new byte[5]]));
        Assert.Throws<BackupIntegrityException>(() => Open([.. file, .. new byte[Sealed]]));
    }

    [Fact]
    public void Swapped_duplicated_and_dropped_chunks_fail()
    {
        var file = Seal(RandomNumberGenerator.GetBytes((4 * Chunk) + 10));
        byte[] Chunks(params int[] order) =>
        [
            .. file[..BackupFormat.HeaderSize],
            .. order.SelectMany(i => file.AsSpan(BackupFormat.HeaderSize + (i * Sealed), i == 4 ? 10 + BackupFormat.TagSize : Sealed).ToArray()),
        ];

        Assert.Equal(file, Chunks(0, 1, 2, 3, 4));
        Assert.Throws<BackupIntegrityException>(() => Open(Chunks(1, 0, 2, 3, 4)));
        Assert.Throws<BackupIntegrityException>(() => Open(Chunks(0, 2, 1, 3, 4)));
        Assert.Throws<BackupIntegrityException>(() => Open(Chunks(0, 1, 1, 2, 3, 4)));
        Assert.Throws<BackupIntegrityException>(() => Open(Chunks(0, 1, 3, 4)));
        Assert.Throws<BackupIntegrityException>(() => Open(Chunks(0, 1, 2, 4, 3)));
    }

    [Theory]
    [InlineData(uint.MaxValue, 3u)]
    [InlineData(64u * 1024, 0u)]
    [InlineData(64u * 1024, 1000u)]
    [InlineData(4u, 1u)]
    [InlineData(1024u * 1024u + 1u, 1u)]
    public void Hostile_kdf_parameters_are_refused_before_any_key_derivation(uint memoryKiB, uint passes)
    {
        var file = Seal(RandomNumberGenerator.GetBytes(100));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), memoryKiB);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12), passes);

        Assert.Throws<BackupIntegrityException>(() => Open(file));
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(8u)]
    [InlineData(uint.MaxValue)]
    public void A_hostile_chunk_size_is_refused(uint chunkSize)
    {
        var file = Seal(RandomNumberGenerator.GetBytes(100));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(16), chunkSize);

        Assert.Throws<BackupIntegrityException>(() => Open(file));
    }
}
