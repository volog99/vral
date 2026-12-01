namespace Ryzhuk.Assistant.Core.Backup;

/// <summary>A precondition of the command is not met (short passphrase, unsafe target, non-empty restore folder, bad file name). CLI exit code 64; nothing was read or written.</summary>
public sealed class BackupPreconditionException : Exception
{
    public BackupPreconditionException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// The backup file cannot be trusted: wrong passphrase, tampered or truncated file, reordered chunks, a manifest that does not match the
/// content, or an archive that tries to escape the restore folder or exceeds the size cap. CLI exit code 1. The message never says which
/// of "wrong passphrase" and "corrupted" applies (the cipher cannot tell them apart and the answer would help a guesser).
/// </summary>
public sealed class BackupIntegrityException : Exception
{
    public BackupIntegrityException(string message)
        : base(message)
    {
    }

    public BackupIntegrityException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
