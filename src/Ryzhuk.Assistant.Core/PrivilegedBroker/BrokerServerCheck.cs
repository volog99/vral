using Microsoft.Win32.SafeHandles;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.PrivilegedBroker;

/// <summary>
/// Decision on the pipe server (spec §4, "Autenticazione del server della pipe"): trusted only when it runs as LocalSystem from an
/// image inside the install folder. The facts come from an <see cref="IPipePeerIdentity"/> (the real one is B2); anything missing,
/// unreadable or odd refuses.
/// </summary>
public static class BrokerServerPolicy
{
    public const string LocalSystemSid = "S-1-5-18";

    public static BrokerPeerCheck Decide(string? sid, string? imagePath, bool exited, string? installDir)
    {
        if (exited || string.IsNullOrEmpty(sid) || string.IsNullOrEmpty(imagePath) || string.IsNullOrEmpty(installDir))
            return BrokerPeerCheck.Reject(BrokerPeerCheck.Gone);
        if (!string.Equals(sid, LocalSystemSid, StringComparison.Ordinal))
            return BrokerPeerCheck.Reject(BrokerPeerCheck.NotSystem);
        return IsInside(imagePath, installDir) ? BrokerPeerCheck.Accepted : BrokerPeerCheck.Reject(BrokerPeerCheck.WrongImage);
    }

    // Full normalized paths and a root that ends with the separator, so "..", a sibling with the same prefix or the folder itself never match.
    private static bool IsInside(string imagePath, string installDir)
    {
        if (!IsPlainAbsolute(imagePath) || !IsPlainAbsolute(installDir))
            return false;
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDir)) + Path.DirectorySeparatorChar;
            var image = Path.GetFullPath(imagePath);
            return image.Length > root.Length && image.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    // Only drive-letter (or "/") absolute paths: no device prefixes (\\?\, \\.\), no UNC, no stream syntax, no 8.3 short names, no NUL.
    private static bool IsPlainAbsolute(string path) =>
        Path.IsPathFullyQualified(path)
        && !path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith("//", StringComparison.Ordinal)
        && path.IndexOf('\0') < 0 && path.IndexOf('~') < 0 && path.AsSpan(Math.Min(2, path.Length)).IndexOf(':') < 0;
}

/// <summary>Sends a request only after the pipe server passed <see cref="IPipePeerIdentity.CheckServer"/>; a failing or null check refuses.</summary>
public static class BrokerServerGate
{
    public static BrokerPeerCheck SendIfTrusted(IPipePeerIdentity identity, SafePipeHandle pipe, Action send)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(pipe);
        ArgumentNullException.ThrowIfNull(send);
        BrokerPeerCheck? check;
        try
        {
            check = identity.CheckServer(pipe);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            check = null; // fail closed: an identity that cannot be read is a server we cannot trust
        }
        check ??= BrokerPeerCheck.Reject(BrokerPeerCheck.Gone);
        if (check.Ok)
            send();
        return check;
    }
}
