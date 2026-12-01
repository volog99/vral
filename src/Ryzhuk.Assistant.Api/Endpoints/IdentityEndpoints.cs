using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Identity.Import;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// IDENT1B2A: the read routes of the identity under <c>/v1/assistant/identity</c> (active version, versions, diff, proposals). Every route takes an
/// <c>owner_command</c> origin only: 403 for every other origin, audited as <c>identity.denied</c> with the route pattern, before any input is read.
/// Input is validated before any lookup (lowercase hex ids, a decimal cursor, a closed status list); an unavailable store gives 503 and an unverifiable
/// identity 409. An answer never echoes a rejected value; the routes are thin: parse, service or store, JSON.
/// </summary>
public static partial class IdentityEndpoints
{
    private const string Denied = "identity.denied";
    private const string Root = "/identity";
    private const int ProposalIdLength = 32;
    private const int VersionIdLength = 64;
    private const int PageSize = 50;
    private const string FallbackMessage = "Richiesta rifiutata.";

    private static readonly Dictionary<string, string> Messages = new(StringComparer.Ordinal)
    {
        [IdentityCodes.MissingWhy] = "Manca la motivazione della voce.",
        [IdentityCodes.TextTooLong] = "Il testo della voce è troppo lungo.",
        [IdentityCodes.WhyTooLong] = "La motivazione della voce è troppo lunga.",
        [IdentityCodes.InvalidText] = "Il testo contiene caratteri non ammessi: usa testo semplice.",
        [IdentityCodes.Secret] = "Il testo sembra contenere un segreto: toglilo e riprova.",
        [IdentityCodes.ConsciousnessClaim] = "Il testo afferma una coscienza o un sentire: riscrivilo come comportamento.",
        [IdentityCodes.InvalidLayer] = "Strato dell'identità non valido.",
        [IdentityCodes.InvalidLevel] = "Livello di conferma non valido.",
        [IdentityCodes.InvalidScope] = "Ambito non valido.",
        [IdentityCodes.InvalidEvidence] = "Prova non valida o non verificata.",
        [IdentityCodes.TooManyEntries] = "Troppe voci attive nell'identità.",
        [IdentityCodes.LayerFull] = "Lo strato è pieno: ritira una voce prima di aggiungerne.",
        [IdentityCodes.TooManyOps] = "Troppe operazioni in una sola proposta.",
        [IdentityCodes.InvalidOp] = "Richiesta non valida: controlla identificativi, cursore o stato.",
        [IdentityCodes.MissingMotivation] = "Manca la motivazione della proposta.",
        [IdentityCodes.EmergencyStop] = "Arresto di emergenza attivo: l'identità non si può cambiare.",
        [IdentityCodes.ProposalChanged] = "L'identità è cambiata: ricarica e controlla prima di decidere.",
        [IdentityCodes.ProposalClosed] = "La proposta è già stata decisa.",
        [IdentityCodes.NotFound] = "Non trovato: controlla l'identificativo.",
        [IdentityCodes.Forbidden] = "Operazione riservata al proprietario.",
        [IdentityCodes.Unavailable] = "L'identità non è disponibile: riprova più tardi o controlla il diagnostico.",
        [IdentityCodes.IntegrityFailed] = "L'identità non supera il controllo di integrità: nessuna modifica è stata fatta.",
        [IdentityCodes.AuditFailed] = "Registro non disponibile: operazione non eseguita.",
        [IdentityBundleCodes.BadPath] = "Percorso del pacchetto non valido.",
        [IdentityBundleCodes.NotFound] = "Pacchetto non trovato.",
        [IdentityBundleCodes.TooLarge] = "Il pacchetto è troppo grande.",
        [IdentityBundleCodes.Symlink] = "Il pacchetto contiene un collegamento simbolico: non ammesso.",
        [IdentityBundleCodes.ManifestInvalid] = "L'elenco dei file del pacchetto non è valido.",
        [IdentityBundleCodes.HashMismatch] = "Un file del pacchetto non corrisponde all'impronta dichiarata.",
        [IdentityBundleCodes.InboxMismatch] = "La copia di questo pacchetto nella cartella inbox non corrisponde piu' ai file verificati: svuota la cartella inbox/<hash> e importa di nuovo.",
        [IdentityBundleCodes.UnlistedFile] = "Il pacchetto contiene un file non dichiarato.",
        [IdentityBundleCodes.DeniedFile] = "Il pacchetto contiene un file non ammesso.",
        [IdentityBundleCodes.Secret] = "Il pacchetto sembra contenere un segreto: toglilo e riprova.",
        [IdentityBundleCodes.ImportPending] = "Questo pacchetto e' gia' in attesa di decisione: decidi la proposta aperta prima di importarlo di nuovo.",
    };

    /// <summary>The HTTP status of a refusal code (the single map for every identity route).</summary>
    internal static int StatusFor(string code) => code switch
    {
        IdentityCodes.Forbidden => StatusCodes.Status403Forbidden,
        IdentityCodes.EmergencyStop or IdentityCodes.ProposalChanged or IdentityCodes.ProposalClosed or IdentityCodes.IntegrityFailed or IdentityBundleCodes.ImportPending or IdentityBundleCodes.InboxMismatch => StatusCodes.Status409Conflict,
        IdentityCodes.Unavailable or IdentityCodes.AuditFailed => StatusCodes.Status503ServiceUnavailable,
        IdentityCodes.NotFound or IdentityBundleCodes.NotFound => StatusCodes.Status404NotFound,
        _ => StatusCodes.Status400BadRequest,
    };

    internal static string MessageFor(string code) => Messages.GetValueOrDefault(code, FallbackMessage);

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet(Root, (HttpRequest request, AssistantService assistant, AuditLedger audit, IdentityStore store) =>
            Run(request, assistant, audit, "GET /identity", () =>
            {
                Ready(store);
                if (!store.TryGetActive(out var active) || active is null)
                {
                    // No version at all is a fresh install, not tampering; versions that exist but none verifies is.
                    return store.HasVersions()
                        ? throw new IdentityException(IdentityCodes.IntegrityFailed, "no verified identity")
                        : Results.Json(new ActiveJson("empty", null, [], store.ErrorCount(), null));
                }

                return Results.Json(new ActiveJson(active.FellBack ? "fallback" : "active", active.Version.VersionId, active.Entries.Select(Entry).ToList(), store.ErrorCount(), null));
            }));

        group.MapGet(Root + "/versions", (HttpRequest request, AssistantService assistant, AuditLedger audit, IdentityStore store) =>
            Run(request, assistant, audit, "GET /identity/versions", () =>
            {
                var cursor = ParseCursor(request);
                Ready(store);
                var page = store.ListVersions(cursor, PageSize);
                return Results.Json(new VersionsJson(page.Select(v => Version(store, v, withEntries: false)).ToList(), page.Count == PageSize ? page[^1].Seq : null));
            }));

        group.MapGet(Root + "/versions/{id}", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, IdentityStore store) =>
            Run(request, assistant, audit, "GET /identity/versions/{id}", () =>
            {
                RequireHex(id, VersionIdLength);
                Ready(store);
                return Results.Json(Version(store, store.GetVersion(id) ?? throw new IdentityException(IdentityCodes.NotFound, "no such version"), withEntries: true));
            }));

        group.MapGet(Root + "/diff", (HttpRequest request, AssistantService assistant, AuditLedger audit, IdentityStore store, IdentityProposalService service) =>
            Run(request, assistant, audit, "GET /identity/diff", () =>
            {
                var from = Single(request, "from");
                var to = Single(request, "to");
                RequireHex(from, VersionIdLength);
                RequireHex(to, VersionIdLength);
                Ready(store);
                return Results.Json(Intact(() => new DiffJson(service.Diff(from!, to!).Select(Item).ToList())));
            }));

        group.MapGet(Root + "/proposals", (HttpRequest request, AssistantService assistant, AuditLedger audit, IdentityStore store, IdentityProposalService service) =>
            Run(request, assistant, audit, "GET /identity/proposals", () =>
            {
                var status = ParseStatus(request);
                Ready(store);
                return Results.Json(new ProposalsJson(store.ListProposals(status, PageSize).Select(p => ListItem(service, p)).OfType<object>().ToList()));
            }));

        group.MapGet(Root + "/proposals/{id}", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, IdentityStore store, IdentityProposalService service) =>
            Run(request, assistant, audit, "GET /identity/proposals/{id}", () =>
            {
                RequireHex(id, ProposalIdLength);
                Ready(store);
                return Results.Json(Intact(() => Proposal(service.View(id))));
            }));

        MapWrite(group);
        MapImport(group);
    }

    private static IResult Run(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, Func<IResult> action) =>
        OwnerRouteKit.Authorize(request, assistant, audit, Denied, route, allowSelfInitiative: false, out _) is { } refused
            ? refused
            : OwnerRouteKit.Guard(action, Map);

    private static IResult? Map(Exception ex) => ex switch
    {
        IdentityException e => OwnerRouteKit.Error(StatusFor(e.Code), e.Code, MessageFor(e.Code)),
        IdentityBundleException b => BundleRefusal(b),
        _ => null,
    };

    /// <summary>
    /// Rows come from lenient deserialisation: any non-fatal fault while projecting them (null members, a duplicated id) is a tampered row, answered 409
    /// <c>integrity_failed</c> with a fixed message, never a 500. Storage faults keep their own 503 mapping.
    /// </summary>
    private static T Intact<T>(Func<T> build)
    {
        try
        {
            return build();
        }
        catch (Exception ex) when (ex is not (IdentityException or OutOfMemoryException or Microsoft.Data.Sqlite.SqliteException or IOException))
        {
            throw new IdentityException(IdentityCodes.IntegrityFailed, "a stored row cannot be read");
        }
    }

    /// <summary>
    /// One proposal of the list: a tampered or unreadable one (or one without an id) is marked unviewable, so it never hides the good ones. A store outage is not
    /// tampering: it stays <c>unavailable</c> (503 for the list). A row that vanished since the list was read is simply left out.
    /// </summary>
    private static object? ListItem(IdentityProposalService service, IdentityProposal stored)
    {
        var id = stored.ProposalId ?? string.Empty;
        if (id.Length == 0)
        {
            return new UnviewableProposalJson(id, Snake(stored.Status), false, IdentityCodes.IntegrityFailed);
        }

        try
        {
            return Intact(() => Proposal(service.View(id)));
        }
        catch (IdentityException e) when (e.Code == IdentityCodes.IntegrityFailed)
        {
            return new UnviewableProposalJson(id, Snake(stored.Status), false, IdentityCodes.IntegrityFailed);
        }
        catch (IdentityException e) when (e.Code == IdentityCodes.NotFound)
        {
            return null;
        }
    }

    /// <summary>Fail closed: an unreadable store is 503 for every read, never an empty answer or a 404.</summary>
    private static void Ready(IdentityStore store)
    {
        if (store.Availability != IdentityAvailability.Available)
        {
            throw new IdentityException(IdentityCodes.Unavailable, "the identity store is unavailable");
        }
    }

    private static IdentityException Invalid() => new(IdentityCodes.InvalidOp, "invalid request parameter");

    /// <summary>Null when the key is absent; a repeated key is invalid (two readers could see two values).</summary>
    private static string? Single(HttpRequest request, string key)
    {
        var values = request.Query[key];
        return values.Count > 1 ? throw Invalid() : values.Count == 1 ? values[0] ?? string.Empty : null;
    }

    private static void RequireHex(string? value, int length)
    {
        if (value is null || value.Length != length || !value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
        {
            throw Invalid();
        }
    }

    private static long? ParseCursor(HttpRequest request)
    {
        var text = Single(request, "cursor");
        if (text is null)
        {
            return null;
        }

        var digits = text.Length is >= 1 and <= 19 && text.All(char.IsAsciiDigit);
        return digits && long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var seq) && seq > 0 ? seq : throw Invalid();
    }

    private static ProposalStatus? ParseStatus(HttpRequest request)
    {
        var text = Single(request, "status");
        if (text is null)
        {
            return null;
        }

        foreach (var status in Enum.GetValues<ProposalStatus>())
        {
            if (string.Equals(Snake(status), text, StringComparison.Ordinal))
            {
                return status;
            }
        }

        throw Invalid();
    }

    private static string Snake<T>(T value) where T : struct, Enum => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    private static string Iso(DateTimeOffset at) => at.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    // Rows come from lenient deserialisation: the projections tolerate null members (an unverifiable version is shown as such, never a 500).
    private static EntryJson Entry(IdentityEntry e) => new(e.EntryId, Snake(e.Layer), e.Text, e.Why, Snake(e.Level), e.Scope ?? [],
        (e.Evidence ?? []).Where(x => x is not null).Select(x => new EvidenceJson(x.Kind, x.Id, x.Verified)).ToList(),
        e.Provenance is null ? null : new ProvenanceJson(Snake(e.Provenance.Kind), e.Provenance.Untrusted), e.Supersedes);

    private static VersionJson Version(IdentityStore store, IdentityVersion v, bool withEntries)
    {
        var entries = store.GetEntries(v);
        return new VersionJson(v.VersionId, v.ParentId, v.Seq, v.Motivation, v.Author, Iso(v.CreatedAt), v.ProposalId, Verified(v, entries),
            withEntries ? entries.Select(Entry).ToList() : null);
    }

    private static bool Verified(IdentityVersion v, IReadOnlyList<IdentityEntry> entries)
    {
        try
        {
            return IdentityHashing.Verify(v, entries);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static DiffItemJson Item(DiffItem i) => new(Snake(i.Kind), i.EntryId, Snake(i.Layer), i.From is null ? null : Entry(i.From), i.To is null ? null : Entry(i.To));

    private static ProposalJson Proposal(ProposalView view)
    {
        var p = view.Proposal;
        var ops = p.Ops.Select((o, i) => new OpJson(Snake(o.Op), o.EntryId ?? o.NewEntry?.EntryId, o.NewEntry is null ? null : Entry(o.NewEntry), o.Reason, o.Group,
            o.Record is null ? null : o.Record.Growth is not null ? "growth" : o.Record.Error is not null ? "error" : "budget", view.OpRisks[i])).ToList();
        return new ProposalJson(p.ProposalId, p.BaseVersionId, Snake(p.Status), p.Motivation, p.Author, (p.Evidence ?? []).Where(x => x is not null).Select(x => new EvidenceJson(x.Kind, x.Id, x.Verified)).ToList(),
            p.Risk, p.IsImport, Iso(p.CreatedAt), p.DecidedAt is { } at ? Iso(at) : null, p.OwnerNote, ops, view.Diff.Select(Item).ToList(), true);
    }

    private sealed record EvidenceJson(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("verified")] bool Verified);

    private sealed record ProvenanceJson(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("untrusted")] bool Untrusted);

    private sealed record EntryJson(
        [property: JsonPropertyName("entry_id")] string EntryId,
        [property: JsonPropertyName("layer")] string Layer,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("why")] string Why,
        [property: JsonPropertyName("level")] string Level,
        [property: JsonPropertyName("scope")] IReadOnlyList<string> Scope,
        [property: JsonPropertyName("evidence")] IReadOnlyList<EvidenceJson> Evidence,
        [property: JsonPropertyName("provenance")] ProvenanceJson? Provenance,
        [property: JsonPropertyName("supersedes")] string? Supersedes);

    /// <summary>The host omits null properties globally; the explicit nulls below (drift, cursor, from/to, parent) are part of the contract.</summary>
    private sealed record ActiveJson(
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("active_version_id"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ActiveVersionId,
        [property: JsonPropertyName("entries")] IReadOnlyList<EntryJson> Entries,
        [property: JsonPropertyName("error_count")] int ErrorCount,
        [property: JsonPropertyName("drift"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] object? Drift);

    private sealed record VersionJson(
        [property: JsonPropertyName("version_id")] string VersionId,
        [property: JsonPropertyName("parent_id"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ParentId,
        [property: JsonPropertyName("seq")] long Seq,
        [property: JsonPropertyName("motivation")] string Motivation,
        [property: JsonPropertyName("author")] string Author,
        [property: JsonPropertyName("created_at")] string CreatedAt,
        [property: JsonPropertyName("proposal_id"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ProposalId,
        [property: JsonPropertyName("verified")] bool Verified,
        [property: JsonPropertyName("entries")] IReadOnlyList<EntryJson>? Entries);

    private sealed record VersionsJson(
        [property: JsonPropertyName("versions")] IReadOnlyList<VersionJson> Versions,
        [property: JsonPropertyName("next_cursor"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? NextCursor);

    private sealed record DiffItemJson(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("entry_id")] string EntryId,
        [property: JsonPropertyName("layer")] string Layer,
        [property: JsonPropertyName("from"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] EntryJson? From,
        [property: JsonPropertyName("to"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] EntryJson? To);

    private sealed record DiffJson([property: JsonPropertyName("items")] IReadOnlyList<DiffItemJson> Items);

    private sealed record OpJson(
        [property: JsonPropertyName("op")] string Op,
        [property: JsonPropertyName("entry_id")] string? EntryId,
        [property: JsonPropertyName("new_entry")] EntryJson? NewEntry,
        [property: JsonPropertyName("reason")] string Reason,
        [property: JsonPropertyName("group")] string? Group,
        [property: JsonPropertyName("record_kind")] string? RecordKind,
        [property: JsonPropertyName("risk")] IReadOnlyList<string> Risk);

    private sealed record ProposalJson(
        [property: JsonPropertyName("proposal_id")] string ProposalId,
        [property: JsonPropertyName("base_version_id")] string BaseVersionId,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("motivation")] string Motivation,
        [property: JsonPropertyName("author")] string Author,
        [property: JsonPropertyName("evidence")] IReadOnlyList<EvidenceJson> Evidence,
        [property: JsonPropertyName("risk")] IReadOnlyList<string> Risk,
        [property: JsonPropertyName("is_import")] bool IsImport,
        [property: JsonPropertyName("created_at")] string CreatedAt,
        [property: JsonPropertyName("decided_at")] string? DecidedAt,
        [property: JsonPropertyName("owner_note")] string? OwnerNote,
        [property: JsonPropertyName("ops")] IReadOnlyList<OpJson> Ops,
        [property: JsonPropertyName("diff")] IReadOnlyList<DiffItemJson> Diff,
        [property: JsonPropertyName("verified")] bool Verified);

    /// <summary>A list item for a stored proposal that cannot be projected: only what the row columns safely say.</summary>
    private sealed record UnviewableProposalJson(
        [property: JsonPropertyName("proposal_id")] string ProposalId,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("verified")] bool Verified,
        [property: JsonPropertyName("error")] string Error);

    private sealed record ProposalsJson([property: JsonPropertyName("proposals")] IReadOnlyList<object> Proposals);
}
