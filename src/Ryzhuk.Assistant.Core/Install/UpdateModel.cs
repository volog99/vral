using System.Globalization;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Install;

/// <summary>Strict MAJOR.MINOR.PATCH version (no pre-release, no whitespace); the stamp of a build and of a package file name.</summary>
public readonly record struct AppVersion(int Major, int Minor, int Patch) : IComparable<AppVersion>
{
    private static readonly Regex Shape = new(@"^(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static bool TryParse(string? text, out AppVersion version)
    {
        version = default;
        if (text is null)
        {
            return false;
        }

        var m = Shape.Match(text);
        if (!m.Success)
        {
            return false;
        }

        version = new AppVersion(
            int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
            int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture));
        return true;
    }

    public int CompareTo(AppVersion other)
    {
        var c = Major.CompareTo(other.Major);
        if (c != 0)
        {
            return c;
        }

        c = Minor.CompareTo(other.Minor);
        return c != 0 ? c : Patch.CompareTo(other.Patch);
    }

    public static bool operator >(AppVersion a, AppVersion b) => a.CompareTo(b) > 0;

    public static bool operator <(AppVersion a, AppVersion b) => a.CompareTo(b) < 0;

    public static bool operator >=(AppVersion a, AppVersion b) => a.CompareTo(b) >= 0;

    public static bool operator <=(AppVersion a, AppVersion b) => a.CompareTo(b) <= 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");
}

/// <summary>A package offered by an update source: the version, the plain file name (the id used in audit) and where to read it.</summary>
public sealed record UpdatePackage(AppVersion Version, string FileName, string FullPath);

/// <summary>Where updates come from. The only production source is the owner-configured local folder; tests use fakes.</summary>
public interface IUpdateSource
{
    IReadOnlyList<UpdatePackage> List();
}

public sealed record UpdateApplyResult(bool Applied, string Reason);

/// <summary>Applies a staged package that <see cref="UpdateService.VerifyStaged"/> has just accepted. The Velopack applier is TASK033FIXB.</summary>
public interface IUpdateApplier
{
    UpdateApplyResult Apply(string verifiedStagedPath, string version);
}

/// <summary>Until the real applier exists: applies nothing and says so.</summary>
public sealed class NotInstalledUpdateApplier : IUpdateApplier
{
    public UpdateApplyResult Apply(string verifiedStagedPath, string version) => new(false, "applier-not-installed");
}

/// <summary>The one strict shape of a package file name (<c>RyzhukAssistant-MAJOR.MINOR.PATCH-full.nupkg</c>); every consumer of a name from any source uses it.</summary>
public static class PackageName
{
    private static readonly Regex Shape = new(@"^RyzhukAssistant-([0-9.]+)-full\.nupkg\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static bool TryParse(string? fileName, out AppVersion version)
    {
        version = default;
        if (fileName is null || fileName.Length > 128)
        {
            return false;
        }

        var m = Shape.Match(fileName);
        return m.Success && AppVersion.TryParse(m.Groups[1].Value, out version);
    }
}

/// <summary>Per-user install/update locations: never machine-wide, never admin.</summary>
public static class InstallLocation
{
    /// <summary>True when <paramref name="path"/> is absolute and strictly inside <paramref name="perUserRoot"/> (e.g. %LOCALAPPDATA%) after normalisation.</summary>
    public static bool IsPerUser(string path, string perUserRoot)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(perUserRoot) || !Path.IsPathFullyQualified(path) || !Path.IsPathFullyQualified(perUserRoot))
        {
            return false;
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(perUserRoot)) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(path);
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return full.Length > root.Length && full.StartsWith(root, cmp) && !HasReparsePoint(full, root);
    }

    /// <summary>True when <paramref name="path"/> or an existing ancestor below <paramref name="root"/> is a symlink/junction (the lexical check alone is escaped by one).</summary>
    private static bool HasReparsePoint(string full, string root)
    {
        var current = Path.TrimEndingDirectorySeparator(full);
        var stop = Path.TrimEndingDirectorySeparator(root);
        while (current.Length > stop.Length)
        {
            var info = new DirectoryInfo(current);
            if (info.Exists && (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            {
                return true;
            }

            current = Path.GetDirectoryName(current) ?? stop;
        }

        return false;
    }
}
