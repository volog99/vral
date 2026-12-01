# TASK-026 report — no code change (already implemented)

Verdict: TASK-026 is already delivered on origin/main (a46d0c3); ROADMAP.json says "assorbito in TASK-045" but still lists it as `todo`.

Evidence (read-only inspection):
- Endpoint: `POST /v1/assistant/research` (+ GET run, report, cancel, SSE events) in `src/Ryzhuk.Assistant.Api/Endpoints/ResearchEndpoints.cs`; owner-only (`RequireOwner`), 64 KB body cap, fail-closed.
- Run kind: `ResearchRun.Kind = "research"` (`Core/Research/ResearchModels.cs:85`), started `running`, SSE `research.phase_changed` (`ResearchRunner.cs:558`, `:365`).
- Archive: `Core/Research/ResearchStore.cs`; retention category `research.days` (default 90, `RetentionSettings.cs`) — earlier finding A-C07 already covered by AUDITFIX2.
- Capability `research.web` off by default (`CapabilityCatalog.cs:17`); test `PostRefusedWhenCapabilityOff` (409 `capability_disabled`, 0 runs stored).
- Audit with ids only; URL query never persisted (AUDITFIX2).

Gate:
- `verify.ps1 -Stage build`: BUILD PASS, 0 errors, 0 warnings.
- `verify.ps1 -Stage test -NoRestore -Filter Ryzhuk.Assistant.Tests.Research`: Passed 403, Failed 0.
- Red lines: not produced — nothing was implemented, so no new test was written (honest: no red-first possible).

Reviews: not run (empty diff).

Open points for the owner:
1. Plan text says capability-off must answer "RFC 9457"; the repo has no `application/problem+json` anywhere, all endpoints use `{error,message}`. Current behaviour kept; switching is a cross-cutting decision, not a TASK-026 change.
2. "Mission `kind: research`" is implemented as a separate research run (`ResearchRun`, kind `research`), not a `MissionRecord`; unifying with missions would be a design change.
3. ROADMAP.json TASK-026/027 status could be set to done by the coordinator.
