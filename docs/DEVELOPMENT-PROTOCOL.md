> Superseded: its full-read rule conflicts with CLAUDE.md orientation; current rules: docs/process/PROCESSO.md
# Development protocol for interchangeable AI providers

## Objective

Allow any model/provider/editor/session to continue with minimal repeated analysis. Owner-requested changes must update the project coherently before implementation resumes.

## Source-of-truth hierarchy

1. `AGENTS.md` — universal agent rules.
2. `CHANGELOG-DECISIONS.md` — accepted product, scope, architecture, and workflow decisions.
3. Current requirements/specifications plus source code/tests/CI — define intended behavior and evidence of implementation.
4. `NEXT.md` — one canonical next task.
5. `docs/AI-HANDOFF.md` — verified state, test evidence, blockers, and minimum context for continuation.
6. Historical chats and unrelated docs — consult only if directly relevant.

If sources conflict, don't guess. A clear, newer owner instruction supersedes an older one. Ask if a material ambiguity remains. Existing code proves what is implemented, not whether an obsolete requirement should still apply.

## Mandatory owner change-intake protocol

When the owner adds, removes, changes, or reprioritizes a requirement during development:

1. **Pause safely.** Stop at a safe boundary and preserve work, diffs, and user changes.
2. **Capture the change.** Identify requested outcome and explicit constraints.
3. **Classify it.** Clarification, additive, modification, replacement, or conflict needing a decision.
4. **Assess impact narrowly.** Inspect the active task and directly affected requirements, code, tests, interfaces, dependencies, security controls, cost, and deployment effects. Do not scan every file.
5. **Resolve ambiguity.** For a small, clear, low-risk request, proceed without needless questions. For materially ambiguous, conflicting, expensive, destructive, or security-sensitive choices, ask one concise question before irreversible work.
6. **Update control documents first.** Update relevant portions of `AGENTS.md`, `NEXT.md`, `docs/AI-HANDOFF.md`, and this protocol. Add meaningful accepted decisions to `CHANGELOG-DECISIONS.md`. Do not create duplicate competing specs.
7. **Implement the change.** Update the relevant detailed specification, source code, configuration, and tests. Documentation-only work does not satisfy a request for working functionality.
8. **Verify and reconcile.** Run targeted tests; review diffs; check for stale/conflicting instructions; record exact evidence and limitations.
   - Gate note: `scripts/verify.ps1` passes `-nodeReuse:false` to restore/build/test so MSBuild worker nodes do not linger after a gate (shared compilation stays on).
   - Gate tooling (`scripts/`, self-test `scripts/tests/gate-selftest.ps1`):
     - A second full gate on a clean tree that already passed one is refused (exit 2, shows the per-branch count `FULL GATE #n on branch B`); `-Force` overrides.
     - `-Stage fast -Changed` runs only the test classes that mention the types of the changed files (`select-tests.ps1`; textual mapping, FULL when unsure; iteration only, never a merge gate).
     - `scripts/summarize-failure.ps1 -Log <log>` shrinks a failing log to <= 20 lines (local model via `ask.py` is a candidate only; fallback is the tail of the log).
     - `-Stage fast -NoRestore -Coverage` measures the whole fast tier and `coverage-gate.ps1` requires the added `src/` lines vs `main` to reach `scripts/coverage-threshold.txt` (a ratchet: it may be raised, never lowered; the Tray UI shell is excluded and covered by `smoke-panel.ps1`).
     - `scripts/mutation-report.ps1` (weekly, report-only, Stryker pinned in `dotnet-tools.json`) lists surviving mutants of Policy/Approvals/Security/Capabilities; it is never a gate.
     - `scripts/task-retro.ps1` prints/appends the 3-line task retro (tokens, gates, review) before the ledger entry's `- next:` line.
     - Build runs `AnalysisModeSecurity=All` (CA2100/CA5392/CA5394/CA5399 ...) as errors: fix, or justify a `SuppressMessage` with the reason; never weaken the rule.
     - `Architecture/ArchitectureTests.cs` pins the allowed project/namespace dependencies; a new cross-module dependency must be added to its table with a comment.
9. **Resume only the valid plan.** Reorder, defer, or supersede the previous task if the new requirement changes priorities. Update `NEXT.md` and the handoff before ending.

## Task lifecycle

### Before work
- Read `AGENTS.md`, `CHANGELOG-DECISIONS.md`, `NEXT.md`, and `docs/AI-HANDOFF.md`.
- Check branch, worktree, latest commit, and relevant CI/test status.
- Inspect only the active task's files and nearest tests.
- Identify acceptance criteria, risks, and dependencies.

### During work
- Work on one coherent task at a time; keep diffs reviewable.
- Keep provider-specific details behind stable project-owned interfaces.
- Store secrets only in the protected local credential store, never in repository configuration.
- Add/update tests with behavior changes.
- Never weaken security, budget, or approval rules silently.

### Before completion
- Review all changed files for unrelated or sensitive content.
- Run relevant tests and the broadest feasible verification; record exact commands/results.
- Explicitly state what was not run or remains unverified.
- Update `NEXT.md`, `docs/AI-HANDOFF.md`, and meaningful decision records.
- Update `docs/ROADMAP.json` at every closed step, per the "Owner roadmap" rule in `AGENTS.md` (Task completion contract).
- Ensure requirements, code, tests, and handoff agree.

## Definition of done

Acceptance criteria are verified or gaps clearly listed; tests are run or blocked with reasons; security boundaries remain intact; and another provider can continue without private chat context.

## Minimal continuation prompt

> Continue RyzhukAssistant. Read `AGENTS.md`, `CHANGELOG-DECISIONS.md`, `NEXT.md`, and `docs/AI-HANDOFF.md`. Check git status and the active task. If a new owner request exists, pause the previous task, assess impact, update control documents first, implement affected requirements/code/tests, verify, then resume only the still-valid roadmap. Inspect only relevant files and record evidence. Do not claim unrun tests passed.


## Environment inventory and benchmark implementation protocol

- Reuse the existing benchmark and API authentication abstractions; inspect contracts and endpoint mapping before adding new ones.
- Separate an inventory observation from a claim that the whole machine was scanned. Every report records collection time, source, status/coverage, and unavailable fields. Inventory defaults to read-only and bounded collection.
- Do not store raw environment variables, credentials, browser session data, unrestricted process command lines, or raw authentication output. Probe known tools by executable and argument arrays only, with timeouts and output caps.
- Snapshot diffs must be deterministic and independently unit-tested for additions, removals, version changes, and missing/unknown values. First run establishes a baseline; do not fabricate a previous value or delta.
- Owner-PC Windows smoke tests, local model tests, and subscription CLI authentication remain BLOCKED/NOT TESTED until actually run. Never mark them PASS based on mocked tests.


## Current implementation evidence checkpoint — 2026-10-13
The read-only environment inventory endpoint and deterministic diff tests have been committed, and benchmark result contracts now carry explicit target, previous baseline, and delta fields. This is source-level status only: do not claim compilation or test success. The `quality` workflow runs associated with recent pushes fail before the first step with `runner_id=0`, no runner name, and no steps, so no compiler diagnostics are available. Resolve a functioning .NET 10 runner before owner-machine acceptance. The owner's Windows PC is required for physical RAM/GPU/driver discovery and real Claude/Codex CLI/authentication smoke tests; these remain unverified.


## Owner-facing observability panel acceptance
- The main panel is Italian wherever practical; each field/action has a nearby plain-language description, with technical identifiers in optional detail areas.
- Displayed values must state their source and whether they are measured, unknown, unsupported, unavailable, or not enabled. Never infer that a camera, microphone, screen, browser, or window is being observed without a connected authorized module.
- The owner token must not be persisted to localStorage/sessionStorage. Treat event payloads as untrusted data and render them as text. Do not put credentials or secrets in logs.
- The panel must distinguish the live events currently emitted by the service from a future persistent full agent-message history. State the current session/history scope visibly.
- Acceptance requires .NET build/test plus a browser smoke test for authentication, status, inventory, coding-agent status, benchmark display, event start/stop, Italian labels, and narrow-screen layout. Until these are run, status remains unverified.
