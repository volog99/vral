using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Backup;

/// <summary>
/// <c>Ryzhuk.Assistant.Host backup create --to &lt;folder&gt;</c>, <c>backup verify &lt;file&gt;</c>, <c>backup restore &lt;file&gt; --into &lt;dir&gt;</c>, each with
/// <c>--json</c>. Exit code: 0 done, 1 the operation failed (wrong passphrase, damaged or tampered file, I/O error), 64 bad command line or
/// precondition (short passphrase, target inside the data directory, restore folder not empty). The passphrase comes ONLY from the environment
/// variable <see cref="PassphraseVariable"/> or, when the console is interactive, from a masked prompt; it is never an argument and is never
/// written to the output, the error stream or the JSON.
/// </summary>
public static class BackupCli
{
    public const string PassphraseVariable = "RYZHUK_ASSISTANT_BACKUP_PASSPHRASE";
    public const int UsageExitCode = 64;
    public const int FailureExitCode = 1;

    private const string Usage = "Uso: Ryzhuk.Assistant.Host backup create --to <cartella> | backup verify <file> | backup restore <file> --into <cartella>  [--json]  (passphrase: variabile " + PassphraseVariable + " o richiesta interattiva)";

    private static readonly JsonSerializerOptions IndentedJson = new(RyzhukJson.Options) { WriteIndented = true };

    /// <param name="args">The arguments after <c>backup</c>.</param>
    /// <param name="promptPassphrase">Interactive masked prompt (argument: ask twice to confirm); null or returning null when there is no interactive console.</param>
    public static int Run(
        string[] args,
        TextWriter output,
        TextWriter error,
        string dataRoot,
        Func<string, string?> getEnvironmentVariable,
        Func<bool, string?>? promptPassphrase = null,
        BackupService? service = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);

        var json = args.Any(arg => string.Equals(arg, "--json", StringComparison.OrdinalIgnoreCase));
        if (!TryParse(args, out var command, out var target, out var folder))
        {
            return Fail(UsageExitCode, Usage, json, output, error);
        }

        var passphrase = getEnvironmentVariable(PassphraseVariable);
        if (string.IsNullOrEmpty(passphrase))
        {
            passphrase = promptPassphrase?.Invoke(command == "create");
        }

        if (string.IsNullOrEmpty(passphrase))
        {
            return Fail(UsageExitCode, $"Passphrase mancante: imposta {PassphraseVariable} oppure usa un terminale interattivo.", json, output, error);
        }

        service ??= new BackupService();
        try
        {
            switch (command)
            {
                case "create":
                    var created = service.Create(dataRoot, folder!, passphrase, cancellationToken);
                    return Succeed(
                        json,
                        output,
                        new { ok = true, command, path = created.Path, size_bytes = created.SizeBytes, files = created.FileCount, created_utc = created.CreatedUtc },
                        FormattableString.Invariant($"Backup creato: {created.Path} ({created.SizeBytes} byte, {created.FileCount} file)"));
                case "verify":
                    var verified = service.Verify(target!, passphrase, cancellationToken);
                    return Succeed(
                        json,
                        output,
                        new { ok = true, command, files = verified.FileCount, total_bytes = verified.TotalBytes, created_utc = verified.CreatedUtc },
                        FormattableString.Invariant($"Backup valido: {verified.FileCount} file, {verified.TotalBytes} byte, creato il {verified.CreatedUtc.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC"));
                default:
                    var restored = service.Restore(target!, folder!, passphrase, cancellationToken);
                    return Succeed(
                        json,
                        output,
                        new { ok = true, command, directory = restored.Directory, files = restored.FileCount, total_bytes = restored.TotalBytes, created_utc = restored.CreatedUtc },
                        FormattableString.Invariant($"Backup ripristinato in {restored.Directory} ({restored.FileCount} file, {restored.TotalBytes} byte)"));
            }
        }
        catch (BackupPreconditionException ex)
        {
            return Fail(UsageExitCode, ex.Message, json, output, error);
        }
        catch (OperationCanceledException)
        {
            return Fail(FailureExitCode, "Operazione annullata.", json, output, error);
        }
        catch (Exception ex) when (ex is BackupIntegrityException or IOException or UnauthorizedAccessException or CryptographicException or InvalidDataException or SqliteException)
        {
            return Fail(FailureExitCode, ex.Message, json, output, error);
        }
        catch (Exception)
        {
            // Anything unexpected: a generic message only (no stack trace, never the passphrase or the exception text).
            return Fail(FailureExitCode, "Operazione non riuscita per un errore imprevisto.", json, output, error);
        }
    }

    /// <summary>Reads a passphrase from an interactive console without echo; null when the input is redirected or the confirmation differs.</summary>
    public static string? PromptOnConsole(bool confirm)
    {
        if (Console.IsInputRedirected)
        {
            return null;
        }

        var first = ReadMasked("Passphrase del backup: ");
        if (!confirm)
        {
            return first;
        }

        return string.Equals(first, ReadMasked("Ripeti la passphrase: "), StringComparison.Ordinal) ? first : null;
    }

    private static string ReadMasked(string prompt)
    {
        Console.Error.Write(prompt);
        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.Error.WriteLine();
                return text.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (text.Length > 0)
                {
                    text.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                text.Append(key.KeyChar);
            }
        }
    }

    private static bool TryParse(string[] args, out string command, out string? target, out string? folder)
    {
        command = string.Empty;
        target = null;
        folder = null;
        var positional = new List<string>();
        string? to = null;
        string? into = null;
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.Equals(arg, "--json", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(arg, "--to", StringComparison.OrdinalIgnoreCase) || string.Equals(arg, "--into", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    return false;
                }

                if (string.Equals(arg, "--to", StringComparison.OrdinalIgnoreCase) ? to is not null : into is not null)
                {
                    return false;
                }

                if (string.Equals(arg, "--to", StringComparison.OrdinalIgnoreCase))
                {
                    to = args[++i];
                }
                else
                {
                    into = args[++i];
                }

                continue;
            }

            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                return false;
            }

            positional.Add(arg);
        }

        if (positional.Count == 0)
        {
            return false;
        }

        command = positional[0].ToLowerInvariant();
        switch (command)
        {
            case "create" when positional.Count == 1 && to is not null && into is null:
                folder = to;
                return true;
            case "verify" when positional.Count == 2 && to is null && into is null:
                target = positional[1];
                return true;
            case "restore" when positional.Count == 2 && to is null && into is not null:
                target = positional[1];
                folder = into;
                return true;
            default:
                return false;
        }
    }

    private static int Succeed(bool json, TextWriter output, object payload, string text)
    {
        output.WriteLine(json ? JsonSerializer.Serialize(payload, IndentedJson) : text);
        return 0;
    }

    private static int Fail(int exitCode, string message, bool json, TextWriter output, TextWriter error)
    {
        if (json)
        {
            output.WriteLine(JsonSerializer.Serialize(new { ok = false, exit_code = exitCode, error = message }, IndentedJson));
        }
        else
        {
            error.WriteLine(message);
        }

        return exitCode;
    }
}
