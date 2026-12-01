# GAP1 — what is left to finish Ryzhuk Assistant (read-only analysis, main dc28d6e, 2026-10-24)
Method: ROADMAP/NEXT read, then src/ + tests/ checked per item. Unmerged work lives on origin branches (listed), not on main.

| ID | Real state | Missing pieces (slices) | Size | Sec | Cloud parallel |
|---|---|---|---|---|---|
| TASK-046 | partial | (a) chat-initiated delegation (no `Delegate` in Core/Chat: chat cannot call `Orchestrator.DelegateActivityAsync`); (b) Ryzhuk OS / models as delegate targets beyond RunBestAsync chain; 046a registry + 046b delegate endpoint/panel done on main | M | yes | yes |
| TASK-047 | partial | 047b2 exists on origin/task/047B2 (CommercialPanel, CommercialDrafter, +1971 lines) NOT merged: needs review + gate + merge; then 047a follow-ups: action-budget exhaustion by assistant, duplicate-request requester check, `sk-` pattern false positive (`kiosk-bar`); metrics-to-revenue view | M | yes | yes (review/merge) |
| TASK-048 | mostly done | profile core+API+panel on main; missing follow-up O3: `POST /profile/accept` must carry proposal updated_at/hash, 409 if changed; independent review still "pending" | S | yes | yes |
| USE1 | mostly done | USE1a/b + SECFIX-USE1 on main (PanelSession*, tests). Left: streams opened with bearer survive `token rotate`; owner-side manual check of start script on Windows | S | yes | partial (Windows script untestable in cloud) |
| TASK-033 | missing | no Velopack/installer code in repo (only install-sync-task.ps1). Per-user install, auto-update, autostart. Owner decisions needed | L | yes | no (owner + Windows) |
| TASK-027 | done (absorbed) | SsrfGuard/SafeWebFetcher in Core/Research with tests; ROADMAP stale | - | - | - |
| TASK-026 | done (absorbed) | ResearchEndpoints (POST /research, SSE, report, cancel) on main; origin/task/TASK-026 is old. Real search provider still owner decision (needs `urls`) | S (provider) | yes | no (owner) |
| TASK-025 | done | Core/Perception + PerceptionEndpoints + tests merged (PR #27); only fake/system providers. ROADMAP stale | - | - | - |
| TASK-023 | missing | Voice only fake engines (`Voice:Engine=fake` only); real ASR/TTS (sherpa-onnx/Kokoro) with cancel-stops-playback test; spike needs owner PC | L | yes | no |
| TASK-045 | done in code | 045a-e done; remaining: LLM opportunity analysis (owner decision), real search provider wiring (045d SearxNG done), independent security reviews pending | S | yes | no (owner decision) |
| EXEC2 | partial | `RunBestAsync` fallback chain on main (EXEC2a). Missing: quality/cost comparison per task type updated from results (no "quality" code in Core/Executors); follow-up: stop between claim and delivery leaves queued sub-task. origin/task/EXEC2* hold only a report | M | yes | yes |
| MCP1 | partial | main has only McpGatewayClient/McpServerRegistry (no allowlist/pin). origin/review/MCP1 has McpServerPin, McpLaunchDirectory, allowlist tests (+3687 lines) UNMERGED: review+gate+merge; follow-up: child env allowlist | M | yes | yes (review/merge) |
| Follow-ups | open | FLAKE-LOAD (4 timing tests), close-task gitleaks `-m`, TOOLS1 lows, SECFIX stream-on-rotate | S-M | some | yes |

## Recommended parallel slices (disjoint files)
1. MCP1-merge: review/gate origin/review/MCP1. Files: Core/Mcp/*, Storage/McpServerStore.cs, ToolStore.cs, Registries/ToolRegistry.cs, NodesEndpoints/ToolsEndpoints.
2. 047B2-merge: review/gate origin/task/047B2. Files: Api/CommercialPanel.cs, DashboardEndpoints.cs, Endpoints/CommercialEndpoints.cs, Core/Commercial/*.
3. 047a-follow-ups (after 2): action budget + requester merge + `sk-` pattern. Files: Core/OpportunityExperiments/*, Core/Security/SecretRedactor patterns (conflicts with 2 on none if after merge).
4. 046c chat delegation. Files: Core/Chat/* (new delegation intent), Core/Orchestration/Orchestrator.cs, ChatEndpoints.cs, ChatPanel.
5. 048-O3 accept-hash. Files: Core/Profile/*, Endpoints/ProfileEndpoints.cs, tests/Profile.
6. EXEC2b quality/cost stats. Files: Core/Executors/ExecutorRegistry.cs, new ExecutionStats*.cs, ExecutorsEndpoints.cs.
7. FLAKE-LOAD. Files: tests only (EgressSanitizerTests, MissionAuditRegressionTests, HealthDoctorTests, RepositorySelfInspectionTests); root cause first.
8. USE1 stream-on-rotate. Files: Core/Security/OwnerTokenStore*, Api event/SSE endpoints (EventsSse*), OwnerBearerAuthMiddleware.
Owner-only afterwards: 023 voice spike, 033 installer, search provider/LLM opportunity choice.

## Stale ROADMAP statuses (done in code, todo/in_progress in ROADMAP)
- TASK-025 todo -> done (merged PR #27).
- TASK-026, TASK-027 todo -> done via TASK-045 (note says "assorbito").
- TASK-045 in_progress: all 5 steps done; only owner decisions remain.
- TASK-048 in_progress: implemented on main (review pending).
- USE1 in_progress: 1a/1b/SECFIX on main.
- TASK-046 in_progress: 046a/b on main; chat delegation open.
- NEXT.md heading/list still lists 029/031/024/032 as active (superseded; ROADMAP says done).
