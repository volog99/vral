namespace Ryzhuk.Assistant.Core.Backup;

/// <summary>Argon2id cost parameters, stored in the header of every backup so that a file stays readable when the defaults change.</summary>
internal readonly record struct BackupKdfParameters(uint MemoryKiB, uint Passes)
{
    /// <summary>64 MiB, 3 passes: interactive-grade cost for a passphrase typed by the owner.</summary>
    public static readonly BackupKdfParameters Default = new(64 * 1024, 3);

    /// <summary>Upper bounds accepted when READING a header, so that a hostile file cannot make the machine allocate gigabytes or spin for minutes.</summary>
    public const uint MaxMemoryKiB = 1024 * 1024;

    public const uint MaxPasses = 16;

    public bool IsValid => MemoryKiB is >= 8 and <= MaxMemoryKiB && Passes is >= 1 and <= MaxPasses;
}

/// <summary>Tunables of <see cref="BackupService"/>. The production defaults are the safe ones; the internal members are test seams.</summary>
public sealed class BackupOptions
{
    /// <summary>Default cap of the total uncompressed size accepted by verify/restore (disk-exhaustion and zip-bomb guard).</summary>
    public const long DefaultMaxUncompressedBytes = 64L * 1024 * 1024 * 1024;

    /// <summary>Default cap of the number of files in one archive.</summary>
    public const int DefaultMaxEntries = 500_000;

    /// <summary>Total uncompressed bytes verify/restore will process; the manifest sizes and the bytes really read are both held to it.</summary>
    public long MaxUncompressedBytes { get; init; } = DefaultMaxUncompressedBytes;

    /// <summary>Maximum number of files in an archive.</summary>
    public int MaxEntries { get; init; } = DefaultMaxEntries;

    public TimeProvider Clock { get; init; } = TimeProvider.System;

    internal BackupKdfParameters Kdf { get; init; } = BackupKdfParameters.Default;

    internal int ChunkSize { get; init; } = BackupFormat.DefaultChunkSize;
}
