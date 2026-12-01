using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Owner-only, read-only search of the failure memory (TASK-016): <c>GET /failures</c> under <c>/v1/assistant</c>, so the owner can
/// look at what already failed before retrying. Query: <c>q</c> (case-insensitive substring of the code or the message, wildcards
/// are literal), <c>repository_id</c>, <c>code</c>, <c>status</c> (open, solved, recurring, deprecated) and <c>limit</c> (1-200,
/// default 50); newest first. The origin is checked FIRST (anything but <c>owner_command</c> is a 403). A malformed or repeated
/// parameter is a 400 that names the parameter and never echoes its value. Entries carry ids, the code, the redacted message and
/// counters only: never a prompt, patch, output or path.
/// </summary>
public static class FailuresEndpoints
{
    private const string Root = "/failures";
    private const int DefaultLimit = 50;
    private const int MaxTextLength = 200;
    private const int MaxIdLength = 128;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet(Root, (HttpRequest request, AssistantService assistant, IFailureMemoryStore store, ILoggerFactory loggers) =>
        {
            if (RequireOwner(request, assistant) is { } rejected)
            {
                return rejected;
            }

            if (!TryParse(request, out var query, out var badParameter))
            {
                return Results.Json(new { error = "invalid_parameter", parameter = badParameter }, statusCode: StatusCodes.Status400BadRequest);
            }

            try
            {
                return Results.Ok(new { failures = store.Search(query) });
            }
            catch (Exception ex) when (ex is SqliteException or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                // The exception text can carry a path: it goes to the local log only.
                loggers.CreateLogger("Ryzhuk.Assistant.Api.Failures").LogError(ex, "The failure memory could not be read.");
                return Results.Json(new { error = "failure_memory_unavailable" }, statusCode: StatusCodes.Status500InternalServerError);
            }
        });
    }

    private static IResult? RequireOwner(HttpRequest request, AssistantService assistant)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
        {
            return error!;
        }

        return origin.Type == ActionOriginType.OwnerCommand
            ? null
            : Results.Json(
                new { error = "forbidden", message = "solo il proprietario puo' consultare la memoria dei fallimenti (owner_command)" },
                statusCode: StatusCodes.Status403Forbidden);
    }

    /// <summary>Reads the parameters in a fixed order; on the first invalid one reports its NAME (never its value).</summary>
    private static bool TryParse(HttpRequest request, out FailureMemoryQuery query, out string? badParameter)
    {
        query = new FailureMemoryQuery(null, null, null, null, DefaultLimit);
        badParameter = null;

        if (!TryOptional(request, "q", MaxTextLength, NoControlCharacters, out var q))
        {
            badParameter = "q";
            return false;
        }

        if (!TryOptional(request, "repository_id", MaxIdLength, NoControlCharacters, out var repositoryId))
        {
            badParameter = "repository_id";
            return false;
        }

        if (!TryOptional(request, "code", MaxIdLength, DevelopmentContractValidator.IsFailureCode, out var code))
        {
            badParameter = "code";
            return false;
        }

        if (!TryOptional(request, "status", MaxIdLength, IsContractStatus, out var status))
        {
            badParameter = "status";
            return false;
        }

        var limit = DefaultLimit;
        if (!TryOptional(request, "limit", MaxIdLength, _ => true, out var limitText)
            || (limitText is not null
                && (!int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out limit)
                    || limit is < 1 or > FailureMemoryStore.MaxLimit)))
        {
            badParameter = "limit";
            return false;
        }

        query = new FailureMemoryQuery(q, repositoryId, code, status, limit);
        return true;
    }

    /// <summary>
    /// Null when the parameter is absent; a present one must be given once, non-empty, within <paramref name="maxLength"/> and valid.
    /// </summary>
    private static bool TryOptional(HttpRequest request, string name, int maxLength, Func<string, bool> isValid, out string? value)
    {
        value = null;
        if (!request.Query.TryGetValue(name, out var values))
        {
            return true;
        }

        if (values.Count != 1 || values[0] is not { Length: > 0 } single || single.Length > maxLength || !isValid(single))
        {
            return false;
        }

        value = single;
        return true;
    }

    private static bool IsContractStatus(string value) =>
        value is "open" or "solved" or "recurring" or "deprecated";

    private static bool NoControlCharacters(string value) => !value.Any(char.IsControl);
}
