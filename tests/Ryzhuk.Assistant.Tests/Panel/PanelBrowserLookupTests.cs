using Xunit;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>
/// PANEL-P1a: the shared browser lookup used by the panel browser tests (no browser, no host).
/// </summary>
public sealed class PanelBrowserLookupTests
{
    // Fully qualified on the OS running the test (a POSIX path is not fully qualified on Windows).
    private static readonly string EnvBrowser = OperatingSystem.IsWindows() ? @"D:\browsers\custom-chrome.exe" : "/srv/browsers/custom-chrome";

    [Fact]
    public void Env_browser_wins_when_the_file_exists()
    {
        var existing = new HashSet<string>(StringComparer.Ordinal) { EnvBrowser, PanelBrowser.CloudChromium };

        var found = PanelBrowser.FindExecutable(Env(EnvBrowser), existing.Contains);

        Assert.Equal(EnvBrowser, found);
    }

    [Fact]
    public void Missing_env_browser_falls_back_to_the_next_candidate()
    {
        var existing = new HashSet<string>(StringComparer.Ordinal) { PanelBrowser.CloudChromium };
        var probed = new List<string>();

        var found = PanelBrowser.FindExecutable(Env(EnvBrowser), p => { probed.Add(p); return existing.Contains(p); });

        Assert.Equal(PanelBrowser.CloudChromium, found);
        Assert.Equal([EnvBrowser, PanelBrowser.CloudChromium], probed);
    }

    [Fact]
    public void Relative_env_browser_is_ignored()
    {
        var found = PanelBrowser.FindExecutable(Env("chrome"), _ => true);

        Assert.Equal(PanelBrowser.CloudChromium, found);
    }

    [Fact]
    public void Env_unset_uses_the_first_existing_installed_browser()
    {
        var found = PanelBrowser.FindExecutable(Env(null), p => p == "/usr/bin/chromium");

        Assert.Equal("/usr/bin/chromium", found);
    }

    [Fact]
    public void No_candidate_returns_null()
    {
        var probed = new List<string>();

        var found = PanelBrowser.FindExecutable(Env(EnvBrowser), p => { probed.Add(p); return false; });

        Assert.Null(found);
        Assert.Contains(EnvBrowser, probed);
        Assert.Contains(PanelBrowser.CloudChromium, probed);
    }

    [Fact]
    public void Linux_lookup_never_probes_windows_paths()
    {
        var probed = new List<string>();

        PanelBrowser.FindExecutable(Env(null), p => { probed.Add(p); return false; }, linux: true);

        Assert.DoesNotContain(probed, p => p.StartsWith("C:", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("/usr/bin/chromium", probed);
    }

    [Fact]
    public void Non_linux_lookup_never_probes_root_relative_posix_paths()
    {
        // On Windows "/opt/..." resolves to the current drive root, where any local user can plant a file.
        var probed = new List<string>();

        PanelBrowser.FindExecutable(Env(null), p => { probed.Add(p); return false; }, linux: false);

        Assert.DoesNotContain(probed, p => p.StartsWith('/'));
        Assert.Contains("C:/Program Files/Google/Chrome/Application/chrome.exe", probed);
    }

    [Theory]
    [InlineData("chrome")]
    [InlineData("browsers/chrome")]
    [InlineData(@"\browsers\chrome.exe")]
    [InlineData("C:chrome.exe")]
    public void Not_fully_qualified_env_browser_is_ignored(string env)
    {
        var found = PanelBrowser.FindExecutable(Env(env), p => p == env || p == PanelBrowser.CloudChromium);

        Assert.Equal(PanelBrowser.CloudChromium, found);
    }

    [Fact]
    public void Default_lookup_matches_the_real_environment()
    {
        var found = PanelBrowser.FindExecutable();

        // The explicit-OS overload defaults to linux=true: pass the real OS or Windows compares Linux paths against Windows paths.
        Assert.Equal(PanelBrowser.FindExecutable(Environment.GetEnvironmentVariable, File.Exists, OperatingSystem.IsLinux()), found);
        if (found is not null)
        {
            Assert.True(File.Exists(found), found);
        }
    }

    private static Func<string, string?> Env(string? browser) =>
        name => name == PanelBrowser.EnvVariable ? browser : null;
}
