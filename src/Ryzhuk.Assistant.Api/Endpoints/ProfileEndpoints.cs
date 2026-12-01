using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Profile;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Task 048: the assistant profile under <c>/v1/assistant/profile</c>. <c>GET</c>, <c>PUT</c> (full object; the owner's edit writes the active slot) and <c>POST .../accept</c> (moves the proposal into the active slot) take an <c>owner_command</c> origin only: 403 for every other
/// origin, audited as <c>profile.denied</c> with the route pattern. A refused change (invalid field 400, emergency stop 409, nothing to
/// accept 409) is audited as <c>profile.refused</c> by the service with the code only; an audit that cannot be written gives 503 and
/// the file is left as it was. The answer never echoes a rejected value.
/// </summary>
public static class ProfileEndpoints
{
    private const string Denied = "profile.denied";
    private const string Root = "/profile";

    private static readonly Dictionary<string, string> Messages = new(StringComparer.Ordinal)
    {
        [ProfileCodes.InvalidName] = "Nome non valido (1..40 caratteri di testo semplice, senza segreti).",
        [ProfileCodes.InvalidAddress] = "Forma di rivolgersi non valida (tu oppure lei).",
        [ProfileCodes.InvalidTone] = "Tono non valido (cordiale, formale o diretto).",
        [ProfileCodes.InvalidStyle] = "Stile non valido (breve, equilibrato o dettagliato).",
        [ProfileCodes.InvalidTraits] = "Tratti non validi (al massimo 5, ciascuno di 1..60 caratteri di testo semplice, senza segreti).",
        [ProfileCodes.InvalidStatus] = "Stato del profilo non valido.",
        [ProfileCodes.EmergencyStop] = "Arresto di emergenza attivo: il profilo non si può cambiare.",
        [ProfileCodes.NoProposal] = "Non c'è nessuna proposta da accettare.",
        [ProfileCodes.ProposalChanged] = "La proposta è cambiata: ricarica il profilo e controlla prima di accettare.",
        [ProfileCodes.FileInvalid] = "Il file del profilo non è leggibile: salva un nuovo profilo per ripararlo.",
        [ProfileCodes.Forbidden] = "Operazione riservata al proprietario.",
    };

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet(Root, (HttpRequest request, AssistantService assistant, AuditLedger audit, ProfileService service) =>
            Run(request, assistant, audit, "GET /profile", _ => Results.Json(ToJson(service.Get()))));

        group.MapPut(Root, async (HttpRequest request, AssistantService assistant, AuditLedger audit, ProfileService service, CancellationToken ct) =>
            await RunBody(request, assistant, audit, "PUT /profile", ct, body =>
            {
                service.Update(new ProfileInput(body.Name, body.Address, body.Tone, body.Style, body.Traits), ProfileActors.Owner);
                return Results.Json(ToJson(service.Get()));
            }));

        group.MapPost(Root + "/accept", async (HttpRequest request, AssistantService assistant, AuditLedger audit, ProfileService service, CancellationToken ct) =>
            OwnerRouteKit.Authorize(request, assistant, audit, Denied, "POST /profile/accept", allowSelfInitiative: false, out _) is { } refused
                ? refused
                : await OwnerRouteKit.ReadAsync<AcceptRequest>(request, ct, body =>
                {
                    service.Accept(ProfileActors.Owner, body.ProposalHash);
                    return Results.Json(ToJson(service.Get()));
                }, () => new AcceptRequest(null), Map));
    }

    private static IResult Run(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, Func<string, IResult> action) =>
        OwnerRouteKit.Authorize(request, assistant, audit, Denied, route, allowSelfInitiative: false, out var actor) is { } refused
            ? refused
            : OwnerRouteKit.Guard(() => action(actor), Map);

    private static async Task<IResult> RunBody(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, CancellationToken ct, Func<ProfileRequest, IResult> action) =>
        OwnerRouteKit.Authorize(request, assistant, audit, Denied, route, allowSelfInitiative: false, out _) is { } refused
            ? refused
            : await OwnerRouteKit.ReadAsync<ProfileRequest>(request, ct, action, null, Map);

    private static IResult? Map(Exception ex)
    {
        if (ex is not ProfileException e)
        {
            return null;
        }

        var status = e.Code switch
        {
            ProfileCodes.Forbidden => StatusCodes.Status403Forbidden,
            ProfileCodes.EmergencyStop or ProfileCodes.NoProposal or ProfileCodes.ProposalChanged or ProfileCodes.FileInvalid => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };
        return OwnerRouteKit.Error(status, e.Code, Messages.GetValueOrDefault(e.Code, "Richiesta rifiutata."));
    }

    private static ViewJson ToJson(ProfileView view) => new(Slot(view.Active), Slot(view.Proposal), view.Status, view.Error, view.Proposal is null ? null : ProfileService.ProposalHash(view.Proposal));

    private static ProfileJson? Slot(AssistantProfile? p) =>
        p is null ? null : new ProfileJson(p.Name, p.Address, p.Tone, p.Style, p.Traits, p.Status, p.UpdatedAt.ToString("O"), p.UpdatedBy);

    private sealed record ProfileRequest(
        [property: JsonRequired] string? Name,
        [property: JsonRequired] string? Address,
        [property: JsonRequired] string? Tone,
        [property: JsonRequired] string? Style,
        [property: JsonRequired] List<string?>? Traits);

    private sealed record AcceptRequest([property: JsonPropertyName("proposal_hash")] string? ProposalHash);

    private sealed record ProfileJson(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("address")] string Address,
        [property: JsonPropertyName("tone")] string Tone,
        [property: JsonPropertyName("style")] string Style,
        [property: JsonPropertyName("traits")] IReadOnlyList<string> Traits,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("updated_at")] string UpdatedAt,
        [property: JsonPropertyName("updated_by")] string UpdatedBy);

    /// <summary>The host omits null properties globally; an empty slot and "no error" stay explicit nulls here.</summary>
    private sealed record ViewJson(
        [property: JsonPropertyName("active"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] ProfileJson? Active,
        [property: JsonPropertyName("proposal"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] ProfileJson? Proposal,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("error"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Error,
        [property: JsonPropertyName("proposal_hash"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ProposalHash);
}
