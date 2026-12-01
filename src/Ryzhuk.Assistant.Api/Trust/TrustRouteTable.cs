using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Api.Trust;

/// <summary>
/// The explicit rule of every route of the <c>/v1/assistant</c> group (TRUST11A), written by name: <c>"METHOD /pattern"</c> relative to the group prefix.
/// A route that is not here resolves to the strongest cell in <see cref="TrustRouteMap.For"/>. The lists are data only: the closed lists
/// (<c>Exempt</c>, <c>SelfAuthorized</c>, the status reads of <c>chat</c>, the streams) are pinned by tests, and a route that widens what the
/// assistant can do or loosens a rule is never weaker than <c>control</c> Write.
/// </summary>
internal static class TrustRouteTable
{
    public const string Prefix = "/v1/assistant";

    /// <summary>The only routes the filter lets through without a decision.</summary>
    public static readonly (string Route, string Reason)[] Exempt =
    [
        ("POST /emergency-stop", "stopping is always possible, even with the engine down"),
        ("GET /health", "carries no data"),
        ("POST /trust/challenges", "issues a proof challenge"),
        ("POST /trust/challenges/{id}/proofs", "verifies a proof"),
        ("GET /trust/status", "shows which proof to ask for, never data"),
        ("POST /trust/suspect", "only lowers trust")
    ];

    /// <summary>The route decides by itself with <c>IZoneAuthorizer</c> or <c>RuleChangeService</c> (TRUST10).</summary>
    public static readonly (string Route, string Reason)[] SelfAuthorized =
    [
        ("POST /approvals/{id}/approve", "approval route decides with IZoneAuthorizer"),
        ("POST /missions/{id}/approve", "approval route decides with IZoneAuthorizer"),
        ("POST /opportunity-experiments/actions/{actionId}/approve", "approval route decides with IZoneAuthorizer"),
        ("POST /opportunity-experiments/{id}/approve", "approval route decides with IZoneAuthorizer"),
        ("POST /trust/duress-phrase", "the route authorizes itself"),
        ("POST /trust/factors/{id}/revoke", "the route authorizes itself"),
        ("POST /trust/pending/{id}/cancel", "RuleChangeService decides"),
        ("POST /trust/rules/changes", "RuleChangeService decides")
    ];

    /// <summary>
    /// Routes that also pass through <c>ControlPlaneGate</c> whose gate text (action, resource, payload) is built only from the route values, the
    /// query and the request body, never from server state (stored records, proposals, snapshots). The filter asks a request-wide proof for
    /// these, so one proof serves the filter and the gate. A closed set: a route is added only after reading where its handler builds the
    /// <c>GateRequest</c>; <c>POST /chat/proposals/{proposalId}/confirm</c> is excluded by construction (its gate text carries the stored goal and repository).
    /// </summary>
    public static readonly (string Route, string Reason)[] GateCovered =
    [
        ("GET /memory", "MemoryEndpoints.cs:47: payload is q, levels, status and limit of the query"),
        ("PATCH /models/{id}", "ModelsEndpoints.cs:101: model id of the route and the patch body"),
        ("PATCH /tools/{id}", "ToolsEndpoints.cs:97: tool id of the route and the patch body"),
        ("POST /mcp/servers", "McpEndpoints.cs:48: the create body (the stored hash stays out of the text)"),
        ("POST /memory/propose", "MemoryEndpoints.cs:104: the proposal body"),
        ("POST /rollback/{id}", "SnapshotsEndpoints.cs:79: snapshot id of the route (the stored hash stays out of the text)"),
        ("POST /tools/import", "ToolsEndpoints.cs:168: the imported list of the body")
    ];

    /// <summary>The status reads of the panel and the tray: chat Read is open at every place.</summary>
    public static readonly string[] ChatRead =
    [
        "GET /capabilities",
        "GET /config",
        "GET /emergency-stop",
        "GET /permissions",
        "GET /status"
    ];

    public static readonly string[] ChatWrite =
    [
        "POST /chat"
    ];

    /// <summary>
    /// Widens what the assistant can do, or loosens a rule: the strongest cell of the place. Includes the aliases that reach the same state change
    /// through a generic route (node actions and config, tool / model / owner-rule patch, tool import, MCP server create, snapshot rollback);
    /// <c>Widening_Routes_AreControlWrite</c> pins the list: every new widening route must be added there too.
    /// </summary>
    public static readonly string[] ControlWrite =
    [
        "PUT /autonomy/limits",
        "PUT /budget/model-caps",
        "PUT /budget/settings",
        "PUT /budget/usage-caps",
        "PUT /capabilities/research-web",
        "PUT /capabilities/voice-microphone",
        "PATCH /config",
        "DELETE /emergency-stop",
        "PUT /executors/rules",
        "POST /mcp/servers",
        "PUT /mcp/servers/{id}/allowlist",
        "PUT /missions/{id}/limits",
        "PATCH /models/{id}",
        "POST /nodes/{id}/actions/{action}",
        "PATCH /nodes/{id}/config",
        "PUT /opportunities/analysis-switch",
        "PUT /orchestrator/settings",
        "PATCH /owner-rules/{id}",
        "POST /owner-rules/{id}/activate",
        "POST /owner-rules/{id}/revoke",
        "PUT /perception/capabilities/{kind}",
        "PATCH /permissions",
        "POST /policies/versions/{version:int}/rollback",
        "PATCH /policies/{id}",
        "POST /resume",
        "POST /rollback/{id}",
        "POST /start",
        "POST /tools/import",
        "PATCH /tools/{id}"
    ];

    public static readonly string[] MemoryRead =
    [
        "GET /chat/{conversationId}",
        "GET /decisions",
        "GET /memory/hygiene",
        "GET /memory/rest-proposal",
        "GET /graph",
        "GET /graph/events",
        "GET /memories",
        "GET /memories/archive",
        "GET /memories/galaxy",
        "GET /memories/search",
        "GET /memories/status",
        "GET /memories/{id}",
        "GET /memories/{id}/versions",
        "GET /memory",
        "GET /observations",
        "GET /snapshots",
        "GET /working-memory",
        "GET /working-memory/search",
        "GET /working-memory/snapshots",
        "GET /working-memory/{id}/history",
        "GET /working-memory/usage"
    ];

    public static readonly string[] MemoryWrite =
    [
        "POST /memories/{id}/archive",
        "POST /memories/{id}/restore",
        "POST /memory/propose",
        "DELETE /memory/{id}",
        "PATCH /memory/{id}",
        "POST /working-memory",
        "POST /working-memory/snapshots/{snapshotId}/restore",
        "POST /working-memory/summaries",
        "DELETE /working-memory/{id}",
        "PATCH /working-memory/{id}",
        "POST /working-memory/{id}/invalidate",
        "POST /working-memory/{id}/promote"
    ];

    public static readonly string[] JobsRead =
    [
        "GET /agent-activity/models",
        "GET /agent-activity/scan",
        "GET /agent-activity/tasks",
        "GET /agent-messages",
        "GET /approvals",
        "GET /autonomy",
        "GET /autonomy/history",
        "GET /autonomy/limits",
        "GET /budget",
        "GET /budget/model-caps",
        "GET /budget/usage",
        "GET /capabilities/research-web",
        "GET /capabilities/voice-microphone",
        "GET /coding-agents",
        "GET /coding-tasks",
        "GET /coding-tasks/dataset/export",
        "GET /coding-tasks/{id}",
        "GET /coding-tasks/{id}/patch",
        "GET /environment-inventory",
        "GET /events",
        "GET /events/history",
        "GET /executors",
        "GET /experiments",
        "GET /experiments/{id}",
        "GET /failures",
        "GET /failures/review",
        "GET /goals",
        "GET /goals/next-actions",
        "GET /goals/{id}",
        "GET /goals/{id}/activities",
        "GET /hardware-profile",
        "GET /identity",
        "GET /identity/diff",
        "GET /identity/proposals",
        "GET /identity/proposals/{id}",
        "GET /identity/versions",
        "GET /identity/versions/{id}",
        "GET /mcp/servers",
        "GET /mcp/servers/{id}",
        "GET /missions",
        "GET /missions/{id}",
        "GET /model-proposals",
        "GET /models",
        "GET /models/local-profiles",
        "GET /models/local-profiles/{id}",
        "GET /models/{id}",
        "GET /nodes/{id}",
        "GET /opportunities",
        "GET /opportunities/analysis-switch",
        "GET /opportunities/scout/status",
        "GET /opportunities/{id}",
        "GET /opportunities/{id}/analyses",
        "GET /opportunities/{id}/history",
        "GET /opportunity-experiments",
        "GET /opportunity-experiments/actions/pending",
        "GET /opportunity-experiments/{experimentId}/commercial",
        "GET /opportunity-experiments/{id}",
        "GET /opportunity-experiments/{id}/actions",
        "GET /opportunity-experiments/{id}/history",
        "GET /opportunity-experiments/{id}/run",
        "GET /orchestrator/costs",
        "GET /orchestrator/overview",
        "GET /orchestrator/runs",
        "GET /orchestrator/runs/{id}",
        "GET /orchestrator/settings",
        "GET /owner-requests",
        "GET /owner-requests/{id}",
        "GET /owner-requests/{id}/history",
        "GET /owner-rules",
        "GET /owner-rules/{id}",
        "GET /owner-rules/{id}/history",
        "GET /peer/identity",
        "GET /perception/capabilities",
        "GET /perception/processes",
        "GET /perception/windows",
        "GET /policies",
        "GET /policies/simulate",
        "GET /explain/{kind}/{id}",
        "GET /audit",
        "GET /policies/versions",
        "GET /policies/versions/{version:int}",
        "GET /profile",
        "GET /quality",
        "GET /research/{id}",
        "GET /research/{id}/events",
        "GET /research/{id}/report",
        "GET /retention",
        "GET /roadmap",
        "GET /self-assessment",
        "GET /self-inspection",
        "GET /services",
        "GET /summary/cards/preferences",
        "GET /summary/morning",
        "GET /summary/week",
        "GET /tools",
        "GET /tools/export",
        "GET /tools/{id}",
        "GET /traces",
        "GET /traces/{id}",
        "GET /trust/pending",
        "GET /trust/rules",
        "GET /voice/events",
        "GET /voice/state"
    ];

    public static readonly string[] JobsWrite =
    [
        "POST /agent-activity/scan",
        "POST /approvals/{id}/deny",
        "POST /autonomy/plans/{id}/steps/{step}/undo",
        "POST /budget/entries",
        "DELETE /budget/entries/{id}",
        "POST /budget/spend-check",
        "POST /capabilities/execute",
        "POST /chat/proposals/{proposalId}/confirm",
        "POST /coding-tasks",
        "POST /coding-tasks/{id}/cancel",
        "POST /coding-tasks/{id}/discard",
        "POST /coding-tasks/{id}/merge",
        "POST /coding-tasks/{id}/promote",
        "POST /context/build",
        "POST /experiments",
        "POST /experiments/{id}/measure",
        "POST /experiments/{id}/promote",
        "POST /experiments/{id}/rollback",
        "POST /failures/review",
        "POST /failures/review/{id}/drafts/{draftId}/accept",
        "POST /failures/review/{id}/drafts/{draftId}/reject",
        "POST /goals",
        "PATCH /goals/activities/{activityId}",
        "POST /goals/{goalId}/activities/{activityId}/delegate",
        "POST /goals/{goalId}/activities/{activityId}/verdict",
        "DELETE /goals/{id}",
        "PATCH /goals/{id}",
        "POST /goals/{id}/activities",
        "POST /identity/import",
        "POST /identity/proposals",
        "POST /identity/proposals/{id}/decide",
        "POST /identity/rollback",
        "POST /install/update/check",
        "DELETE /mcp/servers/{id}",
        "POST /mcp/servers/{id}/refresh",
        "POST /missions",
        "POST /missions/{id}/cancel",
        "POST /missions/{id}/pause",
        "POST /missions/{id}/reject",
        "POST /missions/{id}/resume",
        "POST /model-proposals/{role}/apply",
        "POST /models",
        "POST /models/discover",
        "PUT /models/local-profiles/{id}",
        "POST /models/route",
        "DELETE /models/{id}",
        "POST /models/{id}/test",
        "POST /opportunities",
        "POST /opportunities/scout",
        "PATCH /opportunities/{id}",
        "POST /opportunities/{id}/analysis",
        "POST /opportunities/{id}/analysis/{approvalId}/collect",
        "POST /opportunities/{id}/reject",
        "POST /opportunities/{id}/status",
        "POST /opportunity-experiments",
        "POST /opportunity-experiments/actions/{actionId}/deny",
        "POST /opportunity-experiments/{experimentId}/commercial/drafts",
        "POST /opportunity-experiments/{experimentId}/commercial/drafts/proposals/{approvalId}/collect",
        "POST /opportunity-experiments/{experimentId}/commercial/drafts/propose",
        "POST /opportunity-experiments/{experimentId}/commercial/drafts/{draftId}/request-approval",
        "POST /opportunity-experiments/{experimentId}/commercial/drafts/{draftId}/sent",
        "POST /opportunity-experiments/{experimentId}/commercial/offers",
        "POST /opportunity-experiments/{experimentId}/commercial/prospects",
        "POST /opportunity-experiments/{experimentId}/commercial/prospects/{prospectId}/converted",
        "POST /opportunity-experiments/{experimentId}/commercial/prospects/{prospectId}/lost",
        "POST /opportunity-experiments/{experimentId}/commercial/prospects/{prospectId}/replied",
        "POST /opportunity-experiments/{id}/actions",
        "POST /opportunity-experiments/{id}/close",
        "POST /opportunity-experiments/{id}/reject",
        "POST /opportunity-experiments/{id}/result",
        "POST /opportunity-experiments/{id}/run",
        "POST /opportunity-experiments/{id}/steps/{index:int}/resolve",
        "POST /orchestrator/nodes/{id}/verdict",
        "POST /orchestrator/runs",
        "POST /owner-requests",
        "POST /owner-requests/{id}/answer",
        "POST /owner-requests/{id}/done",
        "POST /owner-rules",
        "POST /owner-rules/proposals",
        "POST /pause",
        "POST /policy/evaluate",
        "PUT /profile",
        "POST /profile/accept",
        "POST /research",
        "POST /research/{id}/cancel",
        "PUT /retention",
        "POST /retention/{category}/purge",
        "POST /runtime/tasks",
        "POST /runtime/tasks/{id}/cancel",
        "POST /snapshots",
        "POST /stop",
        "POST /summary/cards/feedback",
        "POST /summary/cards/preferences/reset",
        "POST /summary/morning",
        "POST /tool-calls",
        "POST /tool-calls/approve",
        "POST /tool-calls/preview",
        "POST /tools",
        "DELETE /tools/{id}",
        "POST /voice/cancel",
        "POST /voice/press",
        "POST /voice/release"
    ];

    /// <summary>Endpoints mapped on the app, not on the group: the panel pages, the login hand-over and the logout (every method).</summary>
    public static readonly string[] OutsideGroup =
    [
        "GET /assistant",
        "GET /assistant/login",
        "POST /v1/assistant/panel/login-code",
        "POST /v1/assistant/panel/logout"
    ];

    /// <summary>The server-sent event streams (slice C keeps them open only while the grant holds).</summary>
    public static readonly string[] Streams =
    [
        "GET /events",
        "GET /graph/events",
        "GET /research/{id}/events",
        "GET /voice/events"
    ];
}
