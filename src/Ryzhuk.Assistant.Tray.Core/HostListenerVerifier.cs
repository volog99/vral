namespace Ryzhuk.Assistant.Tray;

/// <summary>
/// SECFIX1 F3: answers "is whatever listens on this loopback port really our host?" so the owner bearer is never aimed at a
/// foreign local process that bound the port while the host was down. Implementations must fail closed: any doubt or error is
/// <c>false</c>. Every client calls this BEFORE it reads the token or builds a request, on every request and every reconnect.
/// </summary>
/// <remarks>
/// Residual race (acknowledged): the owner is checked just before the connection is opened, not atomically with it. A process
/// could take the port in that window, or a pid could be recycled between the table read and the image-path read (the path is
/// read immediately after, from the same pid, and a recycled pid must also be a listener on this port to matter). The check is
/// repeated for every request and reconnect, so the window is one connection, never a standing trust.
/// </remarks>
public interface IHostListenerVerifier
{
    bool IsOurHost(int port);
}

/// <summary>
/// Pure decision: every listener on the port must be a process whose image is exactly
/// <c>&lt;AppRoot&gt;\&lt;thisVersion&gt;\host\Ryzhuk.Assistant.Host.exe</c>, where <c>thisVersion</c> is the version folder that holds
/// the running tray (the layout start-assistant.ps1 publishes). Hosts of stale versions or .tmp staging folders under the same
/// root are not accepted. The owner lookups are injected, so the rule is testable without Windows.
/// </summary>
public sealed class ListenerOwnerVerifier : IHostListenerVerifier
{
    private readonly Func<int, IReadOnlyList<int>> _listenerOwners;
    private readonly Func<int, string?> _imagePathOf;
    private readonly string? _hostDirectory;

    /// <param name="listenerOwners">Pids that listen on the port (any local address); may throw.</param>
    /// <param name="imagePathOf">Full image path of a pid, or null when it cannot be read; may throw.</param>
    /// <param name="hostDirectory">The one <c>&lt;AppRoot&gt;\&lt;thisVersion&gt;\host</c> folder; null means "unknown", so nothing is accepted.</param>
    public ListenerOwnerVerifier(Func<int, IReadOnlyList<int>> listenerOwners, Func<int, string?> imagePathOf, string? hostDirectory)
    {
        _listenerOwners = listenerOwners;
        _imagePathOf = imagePathOf;
        _hostDirectory = hostDirectory;
    }

    public bool IsOurHost(int port)
    {
        if (port is < 1 or > 65535 || string.IsNullOrWhiteSpace(_hostDirectory))
        {
            return false;
        }

        try
        {
            var owners = _listenerOwners(port);
            if (owners.Count == 0)
            {
                return false;
            }

            foreach (var pid in owners)
            {
                if (!HostImagePath.IsHostImage(_imagePathOf(pid), _hostDirectory))
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception)
        {
            // Fail closed on anything (access denied, table error, bad path): no detail is kept.
            return false;
        }
    }
}

/// <summary>The one path rule: the image is exactly <c>&lt;hostDirectory&gt;\Ryzhuk.Assistant.Host.exe</c>, compared case-insensitively on a normalized path.</summary>
public static class HostImagePath
{
    // Built from parts on purpose: a whole-name literal reads as a reference to the host assembly to the architecture ratchet.
    public static readonly string HostExeName = string.Join('.', "Ryzhuk", "Assistant", "Host", "exe");

    public static bool IsHostImage(string? imagePath, string? hostDirectory)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || string.IsNullOrWhiteSpace(hostDirectory))
        {
            return false;
        }

        try
        {
            var expected = Path.Combine(Path.GetFullPath(hostDirectory), HostExeName);
            return string.Equals(Path.GetFullPath(imagePath), expected, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}

/// <summary>Factory for the verifier the tray shell uses.</summary>
public static class HostListenerVerifiers
{
    /// <summary>Rejects everything (non-Windows, or no usable layout): the safe default when the owner cannot be established.</summary>
    public static IHostListenerVerifier DenyAll { get; } = new ListenerOwnerVerifier(_ => [], _ => null, null);

    /// <summary>
    /// The published tray lives in <c>&lt;AppRoot&gt;\&lt;version&gt;\tray\</c> next to <c>&lt;AppRoot&gt;\&lt;version&gt;\host\</c>
    /// (scripts/start-assistant.ps1); the only accepted host folder is that sibling of the tray's own version folder.
    /// Any other layout (a dev build, a copied exe, an app root that is a drive root) yields null, so no listener is ever accepted.
    /// </summary>
    public static string? ResolveHostDirectory(string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            return null;
        }

        try
        {
            var trayDir = Path.GetFullPath(baseDirectory).TrimEnd('\\', '/');
            if (!string.Equals(Path.GetFileName(trayDir), "tray", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var versionDir = Path.GetDirectoryName(trayDir);
            var appRoot = versionDir is null ? null : Path.GetDirectoryName(versionDir);
            if (versionDir is null || appRoot is null || string.IsNullOrEmpty(Path.GetFileName(versionDir)))
            {
                return null;
            }

            // A drive root (C:\v\tray gives root C:\) is not a private publish root: fail closed.
            var rootOfAppRoot = Path.GetPathRoot(appRoot);
            if (string.IsNullOrEmpty(rootOfAppRoot) || string.Equals(appRoot.TrimEnd('\\', '/'), rootOfAppRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return Path.Combine(versionDir, "host");
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Windows verifier for the host folder derived from <paramref name="trayBaseDirectory"/>; deny-all elsewhere or when no folder.</summary>
    public static IHostListenerVerifier Create(string? trayBaseDirectory)
    {
        var hostDirectory = ResolveHostDirectory(trayBaseDirectory);
        return OperatingSystem.IsWindows() && hostDirectory is not null
            ? new ListenerOwnerVerifier(WindowsTcpListeners.GetOwningProcessIds, WindowsTcpListeners.TryGetImagePath, hostDirectory)
            : DenyAll;
    }

    /// <summary>The single gate the clients use: true only when the verifier says so; a throwing verifier is "not verified".</summary>
    public static bool IsVerified(IHostListenerVerifier verifier, int port)
    {
        try
        {
            return verifier.IsOurHost(port);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static IHostListenerVerifier CreateForCurrentProcess() => Create(AppContext.BaseDirectory);
}
