# src/

.NET 10 / C# product code. Rules for the area: `.claude/rules/csharp.md`. Tests: `tests/README.md`. Function-to-folder map: `docs/COMPONENT-MAP.md`.
Folder names only (no individual root files), so the layout can change inside a project without breaking this page.

| project (csproj) | role (from the folder content) | subfolders |
|---|---|---|
| `src/Ryzhuk.Assistant.Contracts/Ryzhuk.Assistant.Contracts.csproj` | DTOs, enums and wire models shared by the other projects (e.g. peer envelope, adapter models, contract version) | none |
| `src/Ryzhuk.Assistant.Core/Ryzhuk.Assistant.Core.csproj` | Domain logic: policy, approvals, audit, broker/sandbox, executors, memory, missions, opportunities, infrastructure adapters, MCP, fabric (peer protocol) and more | one folder per domain under `src/Ryzhuk.Assistant.Core/` (e.g. `src/Ryzhuk.Assistant.Core/Policy/`, `src/Ryzhuk.Assistant.Core/Broker/`) |
| `src/Ryzhuk.Assistant.Api/Ryzhuk.Assistant.Api.csproj` | HTTP host surface: endpoints, auth middleware, the web panel served at /assistant | `src/Ryzhuk.Assistant.Api/Endpoints/` (other subfolders may be added by parallel work) |
| `src/Ryzhuk.Assistant.Host/Ryzhuk.Assistant.Host.csproj` | Executable host of the assistant (`serve`, `token`, `infra` commands per CLAUDE.md) | none |
| `src/Ryzhuk.Assistant.Tray/Ryzhuk.Assistant.Tray.csproj` | Windows tray application | none |
| `src/Ryzhuk.Assistant.Tray.Core/Ryzhuk.Assistant.Tray.Core.csproj` | Logic of the tray app, separated from the UI | none |

Core domain folders present: AgentActivity, Approvals, Audit, Autonomy, Backup, Benchmarks, Broker, Budget, Cache, Capabilities, Chat, CodingAgents, Commercial, Evals, Executors, Fabric, FailureMemory, Goals, Graph, Health, Infrastructure, Install, Mcp, Memory, Missions, ModelProposals, Nodes, Observability, Observations, Opportunities, OpportunityExperiments, Orchestration, OwnerRequests, OwnerRules, Perception, Policy, Profile, Quarantine, Recovery, Registries, Research, Retention, Roadmap, Runtime, RyzhukOs, Safety, Security, SelfImprovement, Snapshots, Storage, Summary, Voice, Worktree (all under `src/Ryzhuk.Assistant.Core/`).
