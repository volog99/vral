# Instructions for AI coding agents

These rules apply to every AI provider and coding tool working in this repository.

## Start here — do not scan the whole repository

1. Read `AGENTS.md`.
2. Read `NEXT.md`: only the active task section (required).
3. Read `docs/AI-HANDOFF.md`: only the latest section (required).
4. Read `CHANGELOG-DECISIONS.md` and `docs/DEVELOPMENT-PROTOCOL.md` only when the task touches a decision, change-intake or completion rules (grep the DEC id; do not read whole).
5. Inspect only the active task's referenced code/tests and files affected by a new request.

Status has a single source: `docs/ROADMAP.json`; `scripts/status.ps1` renders it into `NEXT.md` and `docs/PROJECT_STATUS.md`. Docs hygiene: `scripts/check-docs.ps1`.

## Mandatory rules

- Work in the worktree and branch named in your brief (one `task/<id>` per task, `docs/process/PROCESSO.md` §3); never edit `main` directly.
- Before editing, inspect git status, current changes, active task, and relevant tests. Never overwrite or discard unrelated work.
- Make the smallest coherent change. Reuse existing functionality; don't create duplicate systems without evidence.
- Never claim builds, tests, or runtime behavior were verified unless you actually ran the command and observed its result.
- Never commit secrets, tokens, passwords, private keys, payment data, or credential values to Git, prompts, fixtures, logs, screenshots, issues, or reports; token handling and rotation: `docs/process/PROCESSO.md` §14.
- Keep security controls fail-closed. Never weaken capability gates, approvals, audit, or emergency stop just to make a test pass.
- No real spending, customer messaging, public posting, DNS mutation, production deployment, server restart, or destructive action without required owner approval.
- Prefer deterministic tests with fakes/mocks. Normal tests must not require paid APIs or live production credentials.
- Flaky tests: policy in `docs/process/PROCESSO.md` §5 (one registered retry, a security-area test is never registered in `docs/process/FLAKY.txt`); fix the cause with explicit gates, never sleeps or bigger timeouts.
- Minimize dependencies, context reads, and token costs. Preserve existing work.
- Every new rule added here or in `CLAUDE.md` must declare how it is verified and when it is removed; line count is checked (warn mode, trial) by `scripts/lint-docs-size.ps1`; making it blocking is an owner decision (`docs/process/COMUNICAZIONE.md`, header "Stati"); removed if that lint is retired.

## Owner-request/change intake — required whenever requirements change

When the owner requests an addition, removal, modification, or change of direction mid-development:

1. Pause the previous task at a safe boundary. Preserve in-progress work and current diffs.
2. Treat the latest owner request as the active input; do not continue the old plan unchanged.
3. Classify it as clarification, additive change, modification, replacement, or conflict/decision needed.
4. Inspect only affected requirements, active task, relevant code/tests, interfaces, dependencies, security boundaries, deployment risks, and costs.
5. If intent is clear and safe, update the project control documents first, then implement the affected source/spec/tests before resuming the roadmap.
6. Synchronize `AGENTS.md`, `NEXT.md`, `docs/AI-HANDOFF.md`, and `docs/DEVELOPMENT-PROTOCOL.md` as applicable. Record accepted product/scope/architecture decisions in `CHANGELOG-DECISIONS.md`.
7. If ambiguous, contradictory, costly, destructive, or security-sensitive, ask one concise clarification before irreversible work. Do not silently decide a material conflict.
8. Check that code, tests, requirements, decisions, and handoff agree. Resume the previous task only if it remains valid and is still the next priority.

Updating documents is not a substitute for implementing requested behavior. Never claim implementation until code and tests support it.

## Task completion contract

A task is complete only when acceptance criteria are met or gaps listed; relevant tests and exact results are recorded; security/cost/compatibility impacts are noted; code, tests, and docs agree; and the final report states what was and wasn't verified.

**Docs process (DEC-024, 2026-10-15).** There is no per-task docs-sync step. The implementer updates its own task's section (and its `docs/ROADMAP.json` entry) in its branch; the coordinator runs `scripts/status.ps1` after merge and `scripts/check-docs.ps1` before closing. `docs/AI-HANDOFF.md` gets a new section only when context is needed beyond `NEXT.md`/ROADMAP; meaningful accepted decisions are logged in `CHANGELOG-DECISIONS.md`.

**Scripts before AI (process v2, PROCESSO.md sec. 15).** A deterministic, repeatable operation is done by a script inside `rz`, never by a model; AI is for judgment only. Whoever proposes a script outside `rz`, or a repetitive step done by a model, states "why not in the bot" in the brief/report. Each automation has an entry in `scripts/rz/automazioni.toml` (checked by `scripts/lint-automazioni.ps1`); external tools are listed in `docs/process/STRUMENTI.md` (`scripts/lint-strumenti.ps1`).

**Telegram reports.** Every message to the owner via `scripts/cloud-notify.sh` is Italian and uses the fixed sections of `docs/process/RAPPORTO-SCHEMA.md` ("Telegram message v2"): `ESITO` and `SERVE DA TE` first, short lines, emoji scale ✅/🟡/🔴/ℹ️.

**Owner roadmap.** `docs/ROADMAP.json` is the owner's roadmap (Italian, plain language), shown in "A che punto siamo" on `/assistant`. Whoever closes a step or a task updates it in the same branch: status, steps, `work` (role → what was done), `issues` for every unplanned deviation (1–2 sentences: what happened, how it was handled), `result`. Never delete history: a finished task keeps its `work` and `issues`. No secrets, tokens, absolute paths or jargon. Schema: `docs/superpowers/specs/2026-10-13-agent-activity-design.md` §13.1. It must parse with zero warnings (`RepositoryRoadmapFileTests`).

## Evals

The golden-case bench lives in `evals/cases/*.json` (versioned), `evals/cassettes/` (recorded model answers) and `src/Ryzhuk.Assistant.Core/Evals/`. Run it with `powershell -NoProfile -File scripts/eval.ps1` (`-Publish` makes the panel "Qualità" show the run). It is deterministic, replays cassettes, makes zero real API calls and is excluded from `scripts/verify.ps1` (`Category=Eval`); `-Live`/`-Record` talk only to a local Ollama.

- **Every fixed bug adds a case** in the category it belongs to (router, intent, policy, structured, memory, approvals, injection, italian), in the same branch as the fix. A case must be able to fail: add its wrong-expectation proof when you add a domain.
- A case expectation reflects behaviour that exists today and is never invented; a test double must not re-implement the production gate it claims to prove.
- A model, prompt or schema change that invalidates a cassette is regenerated with `scripts/eval.ps1 -Record` (local Ollama), not edited by hand; record the new baseline with `-SetBaseline`.
- A step or result counts as done/accepted only with a passing check (`CompletionVerifier`); manual owner steps are the only exception.
- The cases measure regressions of the deterministic layers and the parse/grade of recorded answers; they are not a measure of live model quality until `-Live` is run.

## Provider/model independence

Project state must live in repository files, not a provider's hidden memory or private chat. Provider-specific API formats, SDKs, model IDs, authentication lookup, retries, and usage/cost metadata belong behind stable project-owned interfaces and adapters. Switching providers must not erase task state, permissions, results, cost records, or approvals.

## Safe evolution

Keep one canonical current requirement and one canonical next task. Update authoritative files in place; do not create conflicting parallel specs or leave obsolete directions presented as current. New owner instructions supersede earlier ones when intent is clear.


## Environment inventory and self-development

- Hardware/software/runtime discovery must be read-only, bounded, and report its coverage and timestamp. Never collect secret-bearing environment values, browser profiles/cookies, credential files, or full command output into inventory artifacts.
- Distinguish observed values from unavailable/unsupported values; use `UNKNOWN` or an explicit blocked/unsupported state rather than inference. A changed snapshot is evidence to investigate, not permission to install, modify, or restart anything.
- Benchmark current values, targets, previous baselines, deltas, and evidence separately. A model must not author and solely approve its own change; permission, emergency-stop, data-loss, and security gates cannot be traded against average scores.


## Owner panel and observability UX

- The owner-facing panel must be Italian wherever practical. Every field, toggle, metric, event category, permission, and action must have a short plain-language explanation nearby; technical names may appear under expandable technical details.
- Clearly separate measured facts, inferred summaries, unavailable/unsupported sources, and features not enabled. Never imply microphone, camera, screen, browser, or window observation is active unless a real module is connected, explicitly authorized, and visibly indicated.
- Surface available observations and event streams in an orderly, searchable/inspectable panel; do not hide agent-to-agent traffic that the runtime actually emits. State the scope and retention limits of event history.
- The dashboard must never persist the owner token in browser storage. Keep sensitive content out of logs and render event payloads as text, not executable HTML.
