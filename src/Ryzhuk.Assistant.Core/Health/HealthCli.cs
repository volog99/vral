using System.Globalization;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Health;

/// <summary>
/// <c>Ryzhuk.Assistant.Host doctor [--json]</c>: runs <see cref="HealthDoctor"/> and prints an Italian table (or the JSON
/// report). It never starts the HTTP service and never creates the owner token. Exit code: 0 ok, 1 warn, 2 fail,
/// <see cref="UsageExitCode"/> for a bad command line.
/// </summary>
public static class HealthCli
{
    public const int UsageExitCode = 64;

    private static readonly JsonSerializerOptions IndentedJson = new(RyzhukJson.Options) { WriteIndented = true };

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, HealthDoctorOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(options);

        var json = false;
        foreach (var arg in args)
        {
            if (string.Equals(arg, "--json", StringComparison.OrdinalIgnoreCase))
            {
                json = true;
                continue;
            }

            await error.WriteLineAsync("Uso: Ryzhuk.Assistant.Host doctor [--json]").ConfigureAwait(false);
            return UsageExitCode;
        }

        var report = await new HealthDoctor(options).RunAsync(cancellationToken).ConfigureAwait(false);
        await output.WriteAsync(json ? JsonSerializer.Serialize(report, IndentedJson) + Environment.NewLine : Render(report)).ConfigureAwait(false);
        return ExitCodeFor(report.Overall);
    }

    public static int ExitCodeFor(HealthStatus overall) => overall switch
    {
        HealthStatus.Ok => 0,
        HealthStatus.Fail => 2,
        _ => 1,
    };

    /// <summary>Plain-text table: one line per check, the action to take indented below it.</summary>
    public static string Render(HealthReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Ryzhuk Assistant - controllo di salute ({report.CheckedAtUtc.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC)");
        text.AppendLine(CultureInfo.InvariantCulture, $"Esito complessivo: {Label(report.Overall)}");
        text.AppendLine();
        var titleWidth = report.Checks.Count == 0 ? 0 : report.Checks.Max(c => c.TitleIt.Length);
        foreach (var check in report.Checks)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{Label(check.Status),-11} {check.TitleIt.PadRight(titleWidth)}  {check.DetailIt}");
            if (!string.IsNullOrEmpty(check.ActionIt))
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"{string.Empty,-11} {string.Empty.PadRight(titleWidth)}  -> Cosa fare: {check.ActionIt}");
            }
        }

        return text.ToString();
    }

    private static string Label(HealthStatus status) => status switch
    {
        HealthStatus.Ok => "OK",
        HealthStatus.Warn => "ATTENZIONE",
        HealthStatus.Fail => "PROBLEMA",
        _ => "SCONOSCIUTO",
    };
}
