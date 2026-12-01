using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;

namespace Ryzhuk.Assistant.Core.Backup;

/// <summary>
/// The on-disk format of an encrypted backup (<c>.rzb</c>): a fixed 52-byte header followed by the payload (a zip) sealed in fixed-size chunks.
/// <code>
/// magic "RZBK" | version u8 | aead id u8 | kdf id u8 | reserved u8 (0) | kdf memory KiB u32 | kdf passes u32 | chunk size u32 | salt[16] | nonce prefix[16]
/// </code>
/// The key is Argon2id(passphrase, salt) (256 bit). Every chunk is sealed with XChaCha20-Poly1305: the 24-byte nonce is the random prefix
/// plus the chunk index, and the associated data is SHA-256(header) + chunk index + a final-chunk flag. A flipped header byte, a swapped,
/// dropped or duplicated chunk, a truncated file, bytes appended after the final chunk and a wrong passphrase therefore all fail the
/// authentication of a chunk. The plaintext is only handed to the caller chunk by chunk AFTER that chunk authenticated, and the callers write it
/// to a scratch file that is discarded on any failure; nothing reaches the final location before the whole stream and the manifest verified.
/// XChaCha20-Poly1305 is used on every machine (no AES-GCM hardware dependence, safe random nonces).
/// </summary>
internal static class BackupFormat
{
    public const int DefaultChunkSize = 64 * 1024;
    public const int MinChunkSize = 16;
    public const int MaxChunkSize = 16 * 1024 * 1024;
    public const int HeaderSize = 52;
    public const int SaltSize = 16;
    public const int NoncePrefixSize = 16;
    public const int TagSize = 16;
    public const byte Version = 1;
    public const string FileExtension = ".rzb";
    public const string FileNamePrefix = "ryzhuk-backup-";

    private const byte AeadXChaCha20Poly1305 = 1;
    private const byte KdfArgon2id = 1;
    private static readonly byte[] Magic = "RZBK"u8.ToArray();

    /// <summary>The parsed header and the exact bytes it was read from (they are what the chunks are bound to).</summary>
    public sealed class Header
    {
        public Header(BackupKdfParameters kdf, int chunkSize, byte[] salt, byte[] noncePrefix)
        {
            Kdf = kdf;
            ChunkSize = chunkSize;
            Salt = salt;
            NoncePrefix = noncePrefix;
            Raw = Serialize();
            Hash = SHA256.HashData(Raw);
        }

        public BackupKdfParameters Kdf { get; }

        public int ChunkSize { get; }

        public byte[] Salt { get; }

        public byte[] NoncePrefix { get; }

        public byte[] Raw { get; }

        public byte[] Hash { get; }

        private byte[] Serialize()
        {
            var buffer = new byte[HeaderSize];
            Magic.CopyTo(buffer, 0);
            buffer[4] = Version;
            buffer[5] = AeadXChaCha20Poly1305;
            buffer[6] = KdfArgon2id;
            buffer[7] = 0;
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(8), Kdf.MemoryKiB);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(12), Kdf.Passes);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(16), (uint)ChunkSize);
            Salt.CopyTo(buffer, 20);
            NoncePrefix.CopyTo(buffer, 36);
            return buffer;
        }
    }

    /// <summary>Reads and validates a header; any deviation (magic, version, algorithm ids, bounds) is an integrity failure.</summary>
    public static Header ReadHeader(Stream input)
    {
        var buffer = new byte[HeaderSize];
        if (ReadFully(input, buffer) != HeaderSize
            || !buffer.AsSpan(0, 4).SequenceEqual(Magic)
            || buffer[4] != Version
            || buffer[5] != AeadXChaCha20Poly1305
            || buffer[6] != KdfArgon2id
            || buffer[7] != 0)
        {
            throw new BackupIntegrityException("Not a valid Ryzhuk backup file.");
        }

        var kdf = new BackupKdfParameters(
            BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(8)),
            BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(12)));
        var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(16));
        if (!kdf.IsValid || chunkSize is < MinChunkSize or > MaxChunkSize)
        {
            throw new BackupIntegrityException("Not a valid Ryzhuk backup file.");
        }

        return new Header(kdf, (int)chunkSize, buffer[20..36], buffer[36..52]);
    }

    /// <summary>Encrypts <paramref name="plaintext"/> (read to its end) into <paramref name="output"/>: header, then the sealed chunks.</summary>
    public static void Seal(Stream plaintext, Stream output, string passphrase, BackupKdfParameters kdf, int chunkSize = DefaultChunkSize, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentException.ThrowIfNullOrEmpty(passphrase);
        ArgumentOutOfRangeException.ThrowIfLessThan(chunkSize, MinChunkSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(chunkSize, MaxChunkSize);
        if (!kdf.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(kdf));
        }

        var header = new Header(kdf, chunkSize, RandomNumberGenerator.GetBytes(SaltSize), RandomNumberGenerator.GetBytes(NoncePrefixSize));
        using var key = DeriveKey(passphrase, header);
        output.Write(header.Raw);

        var current = new byte[chunkSize];
        var next = new byte[chunkSize];
        var sealedChunk = new byte[chunkSize + TagSize];
        var currentLength = ReadFully(plaintext, current);
        ulong index = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A chunk is final when nothing follows it; look one chunk ahead to know. An empty payload is one empty final chunk.
            var nextLength = currentLength == chunkSize ? ReadFully(plaintext, next) : 0;
            var final = nextLength == 0;
            var cipher = sealedChunk.AsSpan(0, currentLength + TagSize);
            Aead.Encrypt(key, MakeNonce(header, index), AssociatedData(header, index, final), current.AsSpan(0, currentLength), cipher);
            output.Write(cipher);
            if (final)
            {
                return;
            }

            (current, next) = (next, current);
            currentLength = nextLength;
            index++;
        }
    }

    /// <summary>
    /// Decrypts a whole backup into <paramref name="plaintextOutput"/>. Throws <see cref="BackupIntegrityException"/> on any authentication
    /// failure; whatever was already written to the output is then garbage the caller must discard.
    /// </summary>
    public static void Open(Stream input, Stream plaintextOutput, string passphrase, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(plaintextOutput);
        ArgumentException.ThrowIfNullOrEmpty(passphrase);

        var header = ReadHeader(input);
        using var key = DeriveKey(passphrase, header);

        var sealedLength = header.ChunkSize + TagSize;
        var current = new byte[sealedLength];
        var next = new byte[sealedLength];
        var plain = new byte[header.ChunkSize];
        var currentLength = ReadFully(input, current);
        if (currentLength == 0)
        {
            throw Failure();
        }

        ulong index = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var nextLength = currentLength == sealedLength ? ReadFully(input, next) : 0;
            var final = nextLength == 0;
            if (currentLength < TagSize
                || !Aead.Decrypt(key, MakeNonce(header, index), AssociatedData(header, index, final), current.AsSpan(0, currentLength), plain.AsSpan(0, currentLength - TagSize)))
            {
                throw Failure();
            }

            plaintextOutput.Write(plain, 0, currentLength - TagSize);
            if (final)
            {
                return;
            }

            (current, next) = (next, current);
            currentLength = nextLength;
            index++;
        }
    }

    private static BackupIntegrityException Failure() =>
        new("The backup cannot be read: wrong passphrase, or the file is damaged or has been modified.");

    private static AeadAlgorithm Aead => AeadAlgorithm.XChaCha20Poly1305;

    private static Key DeriveKey(string passphrase, Header header)
    {
        var algorithm = PasswordBasedKeyDerivationAlgorithm.Argon2id(new Argon2Parameters
        {
            DegreeOfParallelism = 1,
            MemorySize = header.Kdf.MemoryKiB, // NSec expresses the Argon2 memory cost in KiB, like the header does.
            NumberOfPasses = header.Kdf.Passes,
        });
        var password = Encoding.UTF8.GetBytes(passphrase);
        byte[]? material = null;
        try
        {
            material = algorithm.DeriveBytes(password, header.Salt, Aead.KeySize);
            return Key.Import(Aead, material, KeyBlobFormat.RawSymmetricKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
            if (material is not null)
            {
                CryptographicOperations.ZeroMemory(material);
            }
        }
    }

    private static byte[] MakeNonce(Header header, ulong index)
    {
        var nonce = new byte[NoncePrefixSize + 8];
        header.NoncePrefix.CopyTo(nonce, 0);
        BinaryPrimitives.WriteUInt64LittleEndian(nonce.AsSpan(NoncePrefixSize), index);
        return nonce;
    }

    private static byte[] AssociatedData(Header header, ulong index, bool final)
    {
        var data = new byte[header.Hash.Length + 9];
        header.Hash.CopyTo(data, 0);
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(header.Hash.Length), index);
        data[^1] = final ? (byte)1 : (byte)0;
        return data;
    }

    private static int ReadFully(Stream stream, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer[total..]);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }
}
