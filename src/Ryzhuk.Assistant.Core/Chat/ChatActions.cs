using System.Text;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Chat;

public enum ChatActionKind
{
    Created,

    /// <summary>The policy refused (safe mode, emergency stop, locked, not the owner). Nothing was created.</summary>
    Denied,

    /// <summary>Allowed, but it could not be done right now. Nothing was created.</summary>
    Rejected,
}

/// <summary>Result of an action the chat asked the assistant to take. <see cref="Message"/> is a plain Italian sentence.</summary>
public sealed record ChatActionResult(ChatActionKind Kind, string? Id, string? ApprovalId, string Message)
{
    public static ChatActionResult Created(string id, string message, string? approvalId = null) => new(ChatActionKind.Created, id, approvalId, message);

    public static ChatActionResult Denied(string message) => new(ChatActionKind.Denied, null, null, message);

    public static ChatActionResult Rejected(string message) => new(ChatActionKind.Rejected, null, null, message);
}

/// <summary>What the chat can DO, behind one seam: both actions go through the existing services and their policy checks.</summary>
public interface IChatActions
{
    /// <summary>An owner order becomes a coding task, which always waits for the owner's approval before it runs.</summary>
    ChatActionResult SubmitOrder(string ownerText, ActionOrigin origin);

    /// <summary>
    /// The repository a mission from a new proposal will work in: <c>Chat:MissionRepositoryId</c>, else the only allowlisted
    /// repository. Null when it cannot be told (none, or several without a configured one): never "the first of many".
    /// </summary>
    string? ResolveMissionRepositoryId();

    /// <summary>A confirmed proposal becomes a mission in the repository stored with it.</summary>
    Task<ChatActionResult> CreateMissionAsync(ChatProposal proposal, ActionOrigin origin, string correlationId, CancellationToken ct);
}

/// <summary>
/// <see cref="IChatActions"/> over <see cref="CodingTaskService"/> and <see cref="MissionService"/>. The policy engine is asked
/// first (capability <c>missions</c>, G2), so safe mode, locked and emergency stop refuse with their own reason before anything
/// is created; the services then apply their own gates (coding-task gate, repository allowlist, worktree isolation).
/// </summary>
public sealed class ChatActions : IChatActions
{
    private const string Capability = "missions";

    private readonly AssistantService _assistant;
    private readonly ControlPlaneGate _gate;
    private readonly CodingTaskService _codingTasks;
    private readonly MissionService _missions;
    private readonly CommandAllowlistProvider _allowlist;
    private readonly ChatSettings _settings;

    public ChatActions(
        AssistantService assistant,
        ControlPlaneGate gate,
        CodingTaskService codingTasks,
        MissionService missions,
        CommandAllowlistProvider allowlist,
        ChatSettings settings)
    {
        _assistant = assistant;
        _gate = gate;
        _codingTasks = codingTasks;
        _missions = missions;
        _allowlist = allowlist;
        _settings = settings;
    }

    public ChatActionResult SubmitOrder(string ownerText, ActionOrigin origin)
    {
        if (Refusal(origin, requireAllow: false) is { } refusal)
        {
            return refusal;
        }

        var submitted = _codingTasks.Submit(ownerText, allowBuildTest: false, requestedBy: $"owner ({origin.Channel})");
        if (submitted.Task is { } task)
        {
            return ChatActionResult.Created(
                task.Id,
                $"Ho creato il lavoro di programmazione {task.Id}. Parte solo dopo la tua approvazione.",
                submitted.Approval?.Id);
        }

        return submitted.ErrorCode switch
        {
            CodingTaskErrors.EmergencyStopActive => ChatActionResult.Denied("Arresto di emergenza attivo: non posso creare nessun lavoro."),
            CodingTaskErrors.AssistantPaused => ChatActionResult.Rejected("L'assistente è in pausa: riprendilo prima di impartire un ordine."),
            CodingTaskErrors.AssistantNotRunning => ChatActionResult.Rejected("L'assistente non è in esecuzione: avvialo prima di impartire un ordine."),
            CodingTaskErrors.QueueFull => ChatActionResult.Rejected("Ci sono già troppi lavori in attesa: chiudine qualcuno e riprova."),
            var code => ChatActionResult.Rejected($"Non posso creare il lavoro in questo momento (motivo: {code})."),
        };
    }

    public string? ResolveMissionRepositoryId()
    {
        if (!string.IsNullOrWhiteSpace(_settings.MissionRepositoryId))
        {
            return _settings.MissionRepositoryId.Trim();
        }

        var repositories = _allowlist.Repositories;
        return repositories.Count == 1 ? repositories[0].RepositoryId : null;
    }

    public async Task<ChatActionResult> CreateMissionAsync(ChatProposal proposal, ActionOrigin origin, string correlationId, CancellationToken ct)
    {
        // A mission is only created when the policy allows it outright: a require_approval outcome would enqueue an approval
        // that nothing could execute for a chat proposal, so it is refused up front instead.
        if (Refusal(origin, requireAllow: true) is { } refusal)
        {
            return refusal;
        }

        // The repository was fixed, and shown to the owner, when the proposal was made: it is never picked again here.
        var repositoryId = proposal.RepositoryId;
        if (string.IsNullOrWhiteSpace(repositoryId))
        {
            return _allowlist.Repositories.Count == 0
                ? ChatActionResult.Rejected("Nessun repository è configurato per le missioni (command-allowlist.json): non posso creare la missione.")
                : ChatActionResult.Rejected("Specifica il repository (Chat:MissionRepositoryId)");
        }

        if (!_allowlist.TryGetRepository(repositoryId, out _))
        {
            return ChatActionResult.Rejected($"Il repository «{repositoryId}» non è più nella allowlist (command-allowlist.json): non creo la missione.");
        }

        var request = new MissionCreateRequest
        {
            Goal = BuildGoal(proposal),
            TaskContract = "chat-proposal:" + proposal.Id,
            Branch = "chat-" + proposal.Id,
            BudgetCapEur = _settings.MissionBudgetCapEur,
            RepositoryId = repositoryId,
        };
        var validation = _missions.Validate(request);
        if (!validation.Ok)
        {
            return ChatActionResult.Rejected("Non posso creare la missione: " + validation.Error);
        }

        MissionRecord? created = null;
        GateResult result;
        try
        {
            result = await _gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = Capability,
                RiskClass = RiskClass.G2ReversibleExperiment,
                ActionName = "mission.create",
                CorrelationId = correlationId,
                ResourceRef = "mission:new",
                PendingActionKind = "mission.create",
                PayloadJson = System.Text.Json.JsonSerializer.Serialize(request, RyzhukJson.Options),
            }, async () =>
            {
                created = await _missions.CreateAsync(request, validation.ResolvedWorkingFolder, ct).ConfigureAwait(false);
                return created;
            }).ConfigureAwait(false);
        }
        catch (CapabilityEmergencyStopException)
        {
            // SECFIX1: the stop engaged after the gate's decision; the service refused before cloning or storing anything, and the gate wrote no allow audit.
            return ChatActionResult.Rejected("Emergency stop attivo: nessuna missione creata.");
        }

        return result.Status switch
        {
            GateStatus.Executed when created is { Status: MissionStatus.Failed } failed =>
                ChatActionResult.Rejected("La missione non è partita: " + (failed.Summary ?? "creazione non riuscita") + "."),
            GateStatus.Executed when created is not null =>
                ChatActionResult.Created(created.Id, $"Piano confermato: ho creato la missione {created.Id}."),
            GateStatus.Pending => ChatActionResult.Rejected("La modalità attuale richiede un'approvazione separata: nessuna missione creata."),
            _ => ChatActionResult.Denied("Creazione della missione negata: " + result.Decision.Reason),
        };
    }

    /// <summary>
    /// Null when the action may go on. The owner is the only origin that gives orders here; the policy engine then decides.
    /// <paramref name="requireAllow"/> false lets a require_approval through (a coding task is itself an approval request).
    /// </summary>
    private ChatActionResult? Refusal(ActionOrigin origin, bool requireAllow)
    {
        if (origin.Type != ActionOriginType.OwnerCommand)
        {
            return ChatActionResult.Denied("Solo il titolare può impartire ordini e confermare piani.");
        }

        var decision = _assistant.EvaluateForGate(origin, Capability, RiskClass.G2ReversibleExperiment, inScope: true);
        return decision.Decision switch
        {
            PolicyOutcome.Allow => null,
            PolicyOutcome.RequireApproval when !requireAllow => null,
            PolicyOutcome.RequireApproval => ChatActionResult.Rejected("La modalità attuale richiede un'approvazione separata per le missioni: nessuna missione creata."),
            _ => ChatActionResult.Denied("Azione negata: " + decision.Reason),
        };
    }

    private static string BuildGoal(ChatProposal proposal)
    {
        var builder = new StringBuilder(proposal.Summary);
        builder.Append("\n\nPassi del piano confermato dal titolare:");
        for (var i = 0; i < proposal.Steps.Count; i++)
        {
            builder.Append('\n').Append(i + 1).Append(". ").Append(proposal.Steps[i]);
        }

        return builder.ToString();
    }
}
