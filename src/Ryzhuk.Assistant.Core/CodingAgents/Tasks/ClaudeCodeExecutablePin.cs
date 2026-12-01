using System.Security.Cryptography;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// The owner-configured Claude Code executable and its pinned SHA-256 (the only trust anchor; no version banner is consulted).
/// Unset values leave the runner fail-closed.
/// </summary>
public sealed record ClaudeCodeExecutableOptions(string? ExecutablePath, string? ExpectedSha256)
{
    public const string PathEnvVar = "RYZHUK_ASSISTANT_CLAUDE_CODE_PATH";
    public const string Sha256EnvVar = "RYZHUK_ASSISTANT_CLAUDE_CODE_SHA256";

    /// <summary>Reads the two owner-set environment variables; an absent value stays null (verification then fails closed).</summary>
    public static ClaudeCodeExecutableOptions FromEnvironment() =>
        new(Environment.GetEnvironmentVariable(PathEnvVar), Environment.GetEnvironmentVariable(Sha256EnvVar));
}

/// <summary>Outcome of <see cref="ClaudeCodeExecutablePin.Verify"/>; <see cref="ErrorCode"/> is null on success.</summary>
public sealed record PinCheckResult(bool Ok, string? ErrorCode, string? ExecutablePath)
{
    public const string ExecutableNotFound = "executable_not_found";
    public const string CliBinaryUntrusted = "cli_binary_untrusted";

    public static PinCheckResult Pass(string path) => new(true, null, path);

    public static PinCheckResult Fail(string errorCode) => new(false, errorCode, null);
}

/// <summary>
/// Pins the Claude Code executable (spec §4.2): a drive-rooted <c>.exe</c> (never a <c>.cmd</c>/<c>.ps1</c> shim, never
/// resolved through PATH or <c>cmd.exe</c>), no link on the file or any ancestor directory, and a SHA-256 equal to the
/// owner-configured value. The verified file handle is returned open with <see cref="FileShare.Read"/> and must be kept
/// until the process has started, so the bytes that were hashed are the bytes that run.
/// </summary>
public static class ClaudeCodeExecutablePin
{
    private const int Sha256HexLength = 64;

    /// <param name="heldHandle">Non-null only on success; the caller disposes it after the process has started.</param>
    public static PinCheckResult Verify(ClaudeCodeExecutableOptions options, out FileStream? heldHandle)
    {
        ArgumentNullException.ThrowIfNull(options);
        heldHandle = null;

        if (string.IsNullOrWhiteSpace(options.ExecutablePath))
            return PinCheckResult.Fail(PinCheckResult.ExecutableNotFound);

        // Shape checks are pure string work, done before any filesystem probe (UNC/device paths would start SMB traffic).
        var path = options.ExecutablePath;
        if (!IsCanonicalLocalExePath(path) || !TryParseSha256(options.ExpectedSha256, out var expected))
            return PinCheckResult.Fail(PinCheckResult.CliBinaryUntrusted);

        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return PinCheckResult.Fail(PinCheckResult.ExecutableNotFound);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return PinCheckResult.Fail(PinCheckResult.CliBinaryUntrusted);
        }

        // Links are checked after the handle is open: while it is held the file and its ancestors cannot be renamed or swapped.
        if (HasLinkOnPath(path) || !HashMatches(stream, expected))
        {
            stream.Dispose();
            return PinCheckResult.Fail(PinCheckResult.CliBinaryUntrusted);
        }

        heldHandle = stream;
        return PinCheckResult.Pass(path);
    }

    private static bool IsCanonicalLocalExePath(string path)
    {
        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !Path.IsPathFullyQualified(path))
            return false;

        // Windows: the only colon allowed is the drive prefix; any other would name an NTFS alternate data stream.
        if (OperatingSystem.IsWindows() && path.IndexOf(':', 2) >= 0)
            return false;

        // Equality with the normalized form rejects "..", "." segments, mixed separators and any other non-canonical spelling.
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return LocalPathGuard.TryGetLocalFullPath(path) is { } full && string.Equals(full, path, comparison);
    }

    private static bool HasLinkOnPath(string path)
    {
        // The file itself and every ancestor below the filesystem root (the root has no parent and is never a link).
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if (Path.GetDirectoryName(current) is null)
                break;
            if (LocalPathGuard.IsReparsePoint(current) || new FileInfo(current).LinkTarget is not null)
                return true;
        }

        return false;
    }

    private static bool HashMatches(FileStream stream, byte[] expected)
    {
        try
        {
            stream.Position = 0;
            var actual = SHA256.HashData(stream);
            stream.Position = 0;
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool TryParseSha256(string? hex, out byte[] bytes)
    {
        bytes = [];
        if (hex is not { Length: Sha256HexLength })
            return false;

        try
        {
            bytes = Convert.FromHexString(hex);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
