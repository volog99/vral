# Component map: function -> source folders -> test folders -> key doc

Status: proposed (folder names taken from `docs/REQUISITI_MATRICE.md` and from the directory listings; no test was run for this map). Requirement-level detail and gaps: `docs/REQUISITI_MATRICE.md`. Only project folders and existing subfolders are named; the Api root is `src/Ryzhuk.Assistant.Api/`.
Test folders sit under `tests/Ryzhuk.Assistant.Tests/`; where a function has no dedicated test folder, its tests are files at that project's root (see the matrix).

| function | source folders | test folders | key doc |
|---|---|---|---|
| Owner auth (bearer token, owner session, grants) | `src/Ryzhuk.Assistant.Core/Security/`, `src/Ryzhuk.Assistant.Api/` | `tests/Ryzhuk.Assistant.Tests/Security/` | `docs/architecture/CAPABILITY-SECURITY.md` |
| Policy / approvals | `src/Ryzhuk.Assistant.Core/Policy/`, `src/Ryzhuk.Assistant.Core/Approvals/`, `src/Ryzhuk.Assistant.Core/OwnerRules/`, `src/Ryzhuk.Assistant.Core/Capabilities/` | `tests/Ryzhuk.Assistant.Tests/Policy/`, `tests/Ryzhuk.Assistant.Tests/Approvals/`, `tests/Ryzhuk.Assistant.Tests/OwnerRules/`, `tests/Ryzhuk.Assistant.Tests/Capabilities/` | `docs/architecture/CAPABILITY-SECURITY.md` |
| Command broker / sandbox | `src/Ryzhuk.Assistant.Core/Broker/`, `src/Ryzhuk.Assistant.Core/Worktree/` | `tests/Ryzhuk.Assistant.Tests/Broker/`, `tests/Ryzhuk.Assistant.Tests/Worktree/` | `docs/architecture/CAPABILITY-SECURITY.md` |
| Executors / missions | `src/Ryzhuk.Assistant.Core/Executors/`, `src/Ryzhuk.Assistant.Core/Missions/`, `src/Ryzhuk.Assistant.Core/Orchestration/` | `tests/Ryzhuk.Assistant.Tests/Executors/`, `tests/Ryzhuk.Assistant.Tests/Missions/`, `tests/Ryzhuk.Assistant.Tests/Orchestration/` | `docs/architecture/ASSISTANT-ARCHITECTURE.md` |
| Opportunities | `src/Ryzhuk.Assistant.Core/Opportunities/`, `src/Ryzhuk.Assistant.Core/OpportunityExperiments/`, `src/Ryzhuk.Assistant.Core/Research/` | `tests/Ryzhuk.Assistant.Tests/Opportunities/`, `tests/Ryzhuk.Assistant.Tests/OpportunityExperiments/`, `tests/Ryzhuk.Assistant.Tests/Research/` | `docs/vision/OPPORTUNITA-ED-ESPERIMENTI.md` |
| Memory | `src/Ryzhuk.Assistant.Core/Memory/`, `src/Ryzhuk.Assistant.Core/FailureMemory/`, `src/Ryzhuk.Assistant.Core/Profile/` | `tests/Ryzhuk.Assistant.Tests/Memory/`, `tests/Ryzhuk.Assistant.Tests/FailureMemory/`, `tests/Ryzhuk.Assistant.Tests/Profile/` | `docs/REQUISITI_MATRICE.md` |
| Panel (web panel at /assistant) | `src/Ryzhuk.Assistant.Api/`, `src/Ryzhuk.Assistant.Api/Endpoints/` | `tests/Ryzhuk.Assistant.Tests/Panel/` (browser smoke: `scripts/smoke-panel.ps1`) | `.claude/rules/panel-js.md` |
| Telegram (owner notifications from cloud/rz; not a src/ component) | `scripts/rz/modules/` | `scripts/rz/tests/` | `docs/operations/CLOUD-RUNBOOK.md` |
| Infrastructure adapters | `src/Ryzhuk.Assistant.Core/Infrastructure/` | tests are files at `tests/Ryzhuk.Assistant.Tests/` (Infrastructure*Tests, see matrix) | `docs/architecture/infrastructure-control-plane.md` |
| Audit | `src/Ryzhuk.Assistant.Core/Audit/` | `tests/Ryzhuk.Assistant.Tests/Audit/` | `docs/architecture/AUDIT-STORAGE-GROWTH-DESIGN.md` |
| Emergency stop | `src/Ryzhuk.Assistant.Api/Endpoints/`, `src/Ryzhuk.Assistant.Core/Runtime/`, `src/Ryzhuk.Assistant.Core/Capabilities/` | tests are files at `tests/Ryzhuk.Assistant.Tests/` (EmergencyStop*Tests) | `docs/REQUISITI_MATRICE.md` |
| Coding tasks / coding agents | `src/Ryzhuk.Assistant.Core/CodingAgents/` | `tests/Ryzhuk.Assistant.Tests/CodingTasks/` | `docs/architecture/AI-CODING-AGENT-INTEGRATION.md` |
| MCP | `src/Ryzhuk.Assistant.Core/Mcp/`, `tests/Ryzhuk.Assistant.FakeMcpServer/` | `tests/Ryzhuk.Assistant.Tests/Mcp/` | `docs/REQUISITI_MATRICE.md` |
| Peer protocol (signed envelopes, peer identity) | `src/Ryzhuk.Assistant.Core/Fabric/`, `src/Ryzhuk.Assistant.Contracts/` | `tests/Ryzhuk.Assistant.Tests/Fabric/` | `docs/REQUISITI_MATRICE.md` |
| Android companion | `android/localpersonalai/` | not in this repo's .NET tests | `android/README.md` |
