using Microsoft.Extensions.AI;
using OllamaSharp;
using Ryzhuk.Assistant.Core.Chat;

namespace Ryzhuk.Assistant.Core.Evals;

public enum EvalRunMode
{
    /// <summary>Default: every model answer comes from a cassette; no client is created, no network.</summary>
    Replay = 0,

    /// <summary>The model-backed domains call the local Ollama and refresh their cassettes (only when the whole run passes).</summary>
    Live = 1,

    /// <summary>Like <see cref="Live"/> but only the model-backed categories run.</summary>
    Record = 2,
}

/// <summary>Run mode and the local-Ollama-only rule of the Live and Record paths (QA1b2). Env vars are read by the callers, never here.</summary>
public static class EvalLive
{
    public const string ModeVariable = "RYZHUK_EVAL_MODE";
    public const string OllamaUrlVariable = "RYZHUK_EVAL_OLLAMA_URL";

    /// <summary>Null, empty or "replay" is Replay; "live" and "record" are explicit; anything else is refused (fail closed).</summary>
    public static EvalRunMode ParseMode(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        null or "" or "replay" => EvalRunMode.Replay,
        "live" => EvalRunMode.Live,
        "record" => EvalRunMode.Record,
        _ => throw new EvalLoadException("unknown eval mode"),
    };

    /// <summary>The Ollama base URL, only if it is http(s) on localhost, 127.0.0.1 or [::1] with no credentials; else <see cref="EvalLoadException"/>.</summary>
    public static Uri RequireLocalUrl(string? text)
    {
        if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var url)
            || url.Scheme is not ("http" or "https")
            || url.UserInfo.Length > 0
            || !(url.HostNameType == UriHostNameType.Dns ? string.Equals(url.IdnHost, "localhost", StringComparison.OrdinalIgnoreCase)
                : System.Net.IPAddress.TryParse(url.IdnHost, out var ip) && System.Net.IPAddress.IsLoopback(ip)))
        {
            throw new EvalLoadException("Live and Record only talk to a local Ollama (localhost, 127.0.0.1 or [::1])");
        }

        return url;
    }

    /// <summary>The handler of the local Ollama client: redirects are never followed, so a local server cannot bounce a request to a remote host.</summary>
    public static SocketsHttpHandler CreateLocalHandler() => new() { AllowAutoRedirect = false };

    public static IChatClient CreateOllamaClient(Uri localUrl) =>
        new OllamaApiClient(new HttpClient(CreateLocalHandler(), disposeHandler: true) { BaseAddress = localUrl }, ChatSettings.DefaultModel);

    /// <summary>
    /// Moves recorded cassettes over the repo ones, all or nothing. A source that does not exist is skipped (that cassette was not recorded);
    /// every other source must be a valid version-1 cassette with at least one entry and no unredacted marker. Validate everything, stage every
    /// new file beside its target, then swap with a backup of the old file; any failure restores the old files and removes the staged ones.
    /// </summary>
    public static void PromoteCassettes(IReadOnlyList<(string From, string To)> moves) =>
        PromoteCassettes(moves, static (from, to, overwrite) => File.Move(from, to, overwrite));

    /// <summary>Test seam: <paramref name="restoreMove"/> performs the rollback restore (backup over target) so a failing undo can be simulated deterministically.</summary>
    internal static void PromoteCassettes(IReadOnlyList<(string From, string To)> moves, Action<string, string, bool> restoreMove)
    {
        var plan = moves.Where(m => File.Exists(m.From)).ToList();
        foreach (var (from, _) in plan)
        {
            ValidateCassette(from);
        }

        var suffix = Guid.NewGuid().ToString("n");
        var staged = new List<(string Staged, string To)>();
        var swapped = new List<(string To, string? Backup)>();
        try
        {
            foreach (var (from, to) in plan)
            {
                var stagedPath = to + "." + suffix + ".new";
                File.Copy(from, stagedPath, overwrite: false);
                staged.Add((stagedPath, to));
            }

            foreach (var (stagedPath, to) in staged)
            {
                string? backup = null;
                if (File.Exists(to))
                {
                    backup = to + "." + suffix + ".bak";
                    File.Move(to, backup);
                }

                swapped.Add((to, backup));
                File.Move(stagedPath, to);
            }
        }
        catch (Exception original)
        {
            // Every undo step is isolated: one failed restore must neither skip the others nor hide the original error.
            List<Exception>? restoreFailures = null;
            foreach (var (to, backup) in Enumerable.Reverse(swapped))
            {
                try
                {
                    TryDelete(to);
                    if (backup is not null && File.Exists(backup))
                    {
                        restoreMove(backup, to, true);
                    }
                }
                catch (Exception restoreFailure)
                {
                    (restoreFailures ??= []).Add(restoreFailure);
                }
            }

            foreach (var (stagedPath, _) in staged)
            {
                TryDelete(stagedPath);
            }

            if (restoreFailures is { Count: > 0 })
            {
                throw new AggregateException("Cassette promotion failed and the rollback was incomplete.", [original, .. restoreFailures]);
            }

            throw;
        }

        foreach (var (_, backup) in swapped)
        {
            if (backup is not null)
            {
                TryDelete(backup);
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void ValidateCassette(string path)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object
                || !root.TryGetProperty("version", out var version) || !version.TryGetInt32(out var number) || number != EvalCaseLoader.SupportedVersion
                || !root.TryGetProperty("entries", out var entries) || entries.ValueKind != System.Text.Json.JsonValueKind.Array || entries.GetArrayLength() == 0)
            {
                throw new EvalLoadException("recorded cassette is not a valid non-empty version-1 cassette");
            }

            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind != System.Text.Json.JsonValueKind.Object
                    || !entry.TryGetProperty("requestHash", out var hash) || hash.ValueKind != System.Text.Json.JsonValueKind.String || hash.GetString()?.Length != 64
                    || !entry.TryGetProperty("text", out var text) || text.ValueKind != System.Text.Json.JsonValueKind.String
                    || string.Equals(text.GetString(), CassetteChatClient.UnredactedMarker, StringComparison.Ordinal))
                {
                    throw new EvalLoadException("recorded cassette has an invalid or unredacted entry");
                }
            }
        }
        catch (System.Text.Json.JsonException)
        {
            throw new EvalLoadException("recorded cassette is malformed");
        }
    }
}
