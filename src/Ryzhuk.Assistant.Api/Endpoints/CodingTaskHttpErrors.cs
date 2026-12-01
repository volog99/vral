using Microsoft.AspNetCore.Http;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>HTTP status and top-level <c>error</c> name for one coding-task error code.</summary>
internal readonly record struct CodingTaskHttpError(int StatusCode, string Error);

/// <summary>
/// The ONE place where coding-task error codes become HTTP outcomes (TASK-003c spec §6). The response body is always
/// <c>{ error, code, message }</c>: <c>error</c> is the coarse class a client switches on, <c>code</c> is the specific
/// code (kept even when several codes share a class, e.g. every wrong-state code is <c>invalid_state</c>), and
/// <c>message</c> is a fixed, owner-readable sentence that never echoes the prompt, the patch or a path.
/// <para>
/// Fail closed: a code that is not in the table is a server-side defect (<c>500 internal_error</c>), never a silent 4xx or 2xx.
/// The codes are literals because the Core error class is internal; <c>CodingTasksEndpointTests</c> reflects over it so a
/// new Core code that is neither mapped here nor a task-outcome-only code fails the build of the tests.
/// </para>
/// </summary>
internal static class CodingTaskHttpErrors
{
    // Raised by this layer, not by the service.
    public const string InvalidJson = "invalid_json";
    public const string PayloadTooLarge = "payload_too_large";
    public const string NotCancellable = "not_cancellable";

    private const string BadRequest = "bad_request";
    private const string InvalidState = "invalid_state";

    private static readonly Dictionary<string, CodingTaskHttpError> Table = Build();

    /// <summary>True when <paramref name="code"/> has an explicit HTTP outcome.</summary>
    public static bool TryGet(string? code, out CodingTaskHttpError error)
    {
        if (code is not null && Table.TryGetValue(code, out error))
        {
            return true;
        }

        error = default;
        return false;
    }

    /// <summary>The mapping for <paramref name="code"/>; an unknown or missing code is a <c>500 internal_error</c>.</summary>
    public static CodingTaskHttpError Resolve(string? code) =>
        TryGet(code, out var error) ? error : new CodingTaskHttpError(StatusCodes.Status500InternalServerError, "internal_error");

    public static IResult ToResult(string? code)
    {
        var error = Resolve(code);
        var known = TryGet(code, out _);
        return Results.Json(
            new { error = error.Error, code = known ? code : "unmapped_error", message = Message(error) },
            statusCode: error.StatusCode);
    }

    private static string Message(CodingTaskHttpError error) => error.Error switch
    {
        BadRequest => "Richiesta non valida.",
        "payload_too_large" => "Richiesta troppo grande.",
        "queue_full" => "Troppi compiti aperti: attendi che finiscano o annullane uno.",
        "emergency_stop_active" => "Arresto di emergenza attivo: nessun compito di programmazione puo' partire.",
        "assistant_not_running" => "L'assistente non e' in esecuzione.",
        "assistant_paused" => "L'assistente e' in pausa: riprendi l'esecuzione per usare i compiti di programmazione.",
        "safe_mode_active" => "L'assistente e' in modalita' sicura: i compiti di programmazione e le unioni sono sospesi finche' non esci dalla modalita' sicura.",
        "platform_unsupported" => "I compiti di programmazione sono supportati solo su Windows.",
        "repository_not_self" => "Il repository non e' quello dell'assistente.",
        "source_repository_invalid" => "Il repository sorgente non e' utilizzabile.",
        "not_found" => "Compito non trovato.",
        InvalidState => "Il compito non e' nello stato richiesto per questa operazione.",
        // TASK-011b. The checked-out refusal says WHY: moving the ref of a branch that is checked out would leave that
        // working tree and index out of step with it, and the assistant never touches the owner's working tree.
        "merge_target_invalid" => "Il nome del ramo di destinazione non e' valido o il ramo non esiste.",
        "merge_target_checked_out" => "Il ramo di destinazione e' attivo in una cartella di lavoro: spostare il suo riferimento lascerebbe quella cartella e il suo indice fuori sincrono. Passa a un altro ramo oppure esegui l'unione a mano.",
        "merge_source_moved" => "Il ramo del compito e' cambiato dopo l'adozione: l'unione non e' piu' possibile.",
        "merge_conflict" => "L'unione ha dei conflitti: nessun ramo e' stato modificato.",
        "merge_driver_configured" => "Il repository definisce un driver di unione personalizzato (merge.<nome>.driver): l'assistente non lo esegue mai. Esegui l'unione a mano.",
        _ => "Errore interno.",
    };

    private static Dictionary<string, CodingTaskHttpError> Build()
    {
        var table = new Dictionary<string, CodingTaskHttpError>(StringComparer.Ordinal);

        // The caller's input is wrong: every CodingAgentTaskRequestValidator code, plus body parsing.
        foreach (var code in new[]
        {
            "request_missing", "task_id_invalid", "working_directory_must_be_absolute", "prompt_length_out_of_range",
            "prompt_invalid_text", "timeout_out_of_range", "output_limit_out_of_range", "task_mode_unsupported", InvalidJson,
            "paths_invalid", "required_checks_invalid", "work_order_id_invalid", "check_unknown", "check_not_sandboxed", "check_not_literal",
        })
        {
            table[code] = new CodingTaskHttpError(StatusCodes.Status400BadRequest, BadRequest);
        }

        table[PayloadTooLarge] = new CodingTaskHttpError(StatusCodes.Status413PayloadTooLarge, "payload_too_large");
        table["queue_full"] = new CodingTaskHttpError(StatusCodes.Status429TooManyRequests, "queue_full");

        // The host cannot take or advance work right now; the code is its own class.
        foreach (var code in new[]
        {
            "emergency_stop_active", "assistant_not_running", "assistant_paused", "safe_mode_active", "platform_unsupported", "repository_not_self", "source_repository_invalid",
        })
        {
            table[code] = new CodingTaskHttpError(StatusCodes.Status409Conflict, code);
        }

        // The task is in the wrong state (or its patch is unusable) for the operation.
        foreach (var code in new[]
        {
            "not_quarantined", "promotion_blocked", "patch_empty", "patch_missing", "patch_tampered", "patch_not_ready", NotCancellable,
            InvalidState, "not_adopted", "merge_not_allowed",
        })
        {
            table[code] = new CodingTaskHttpError(StatusCodes.Status409Conflict, InvalidState);
        }

        // TASK-011b: the local merge. Each refusal is its own class so the owner (and the panel) can tell them apart.
        table["merge_target_invalid"] = new CodingTaskHttpError(StatusCodes.Status400BadRequest, "merge_target_invalid");
        foreach (var code in new[] { "merge_target_checked_out", "merge_source_moved", "merge_conflict", "merge_driver_configured" })
        {
            table[code] = new CodingTaskHttpError(StatusCodes.Status409Conflict, code);
        }

        // The repository could not be read or written: a host-side failure, not the caller's fault.
        table["merge_failed"] = new CodingTaskHttpError(StatusCodes.Status500InternalServerError, "internal_error");

        table["task_not_found"] = new CodingTaskHttpError(StatusCodes.Status404NotFound, "not_found");
        return table;
    }
}
