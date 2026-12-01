using Microsoft.Playwright;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>
/// PANEL-P1a: the browser lookup and token login shared by the panel browser tests.
/// Lookup order: <see cref="EnvVariable"/> when that file exists, then on Linux <see cref="CloudChromium"/> (the cloud
/// image's Playwright Chromium) and the /usr/bin browsers, elsewhere the installed Chrome/Edge paths. Exact paths only:
/// no globbing, no PATH search.
/// </summary>
internal static class PanelBrowser
{
    public const string EnvVariable = "RYZHUK_TEST_BROWSER";

    public const string CloudChromium = "/opt/pw-browsers/chromium";

    public static string? FindExecutable() => FindExecutable(Environment.GetEnvironmentVariable, File.Exists, OperatingSystem.IsLinux());

    public static string? FindExecutable(Func<string, string?> getEnv, Func<string, bool> fileExists, bool linux = true) =>
        Candidates(getEnv, linux).FirstOrDefault(fileExists);

    /// <summary>
    /// Every non-empty candidate in lookup order (also used in the skip message). POSIX paths are probed only on Linux
    /// (on Windows "/opt/..." is the current drive root, where any local user can plant a file) and the Windows paths
    /// only elsewhere (on Linux "C:/..." is a relative path).
    /// </summary>
    public static IReadOnlyList<string> Candidates(Func<string, string?> getEnv, bool linux)
    {
        var env = getEnv(EnvVariable);
        var localAppData = getEnv("LOCALAPPDATA");
        string[] platform = linux
            ?
            [
                CloudChromium,
                "/usr/bin/google-chrome",
                "/usr/bin/google-chrome-stable",
                "/usr/bin/chromium",
                "/usr/bin/chromium-browser",
                "/usr/bin/microsoft-edge",
            ]
            :
            [
                "C:/Program Files/Google/Chrome/Application/chrome.exe",
                "C:/Program Files (x86)/Google/Chrome/Application/chrome.exe",
                // Without a fully qualified LOCALAPPDATA this entry would be probed against the working directory: skip it.
                string.IsNullOrEmpty(localAppData) || !Path.IsPathFullyQualified(localAppData) ? string.Empty : Path.Combine(localAppData, "Google/Chrome/Application/chrome.exe"),
                "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe",
                "C:/Program Files/Microsoft/Edge/Application/msedge.exe",
            ];

        // A bare or drive-relative name would be checked against the working directory but launched elsewhere: fully qualified only.
        return [.. new[] { !string.IsNullOrEmpty(env) && Path.IsPathFullyQualified(env) ? env : string.Empty }.Concat(platform).Where(p => !string.IsNullOrEmpty(p))];
    }

    /// <summary>Types the owner token into the login form and connects (the token never goes to the URL).</summary>
    public static async Task LoginWithTokenAsync(IPage page, string token)
    {
        await page.Locator("#token").FillAsync(token);
        await page.Locator("#connect").ClickAsync();
    }
}
