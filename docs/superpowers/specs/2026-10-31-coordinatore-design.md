# TASK-046 — Coordinator cycle inside the product (design spec)

Status: approved by the owner 2026-10-31 (was: written spec, awaiting owner review). No code yet. Date: 2026-10-31. Author: Carlo (coordinator).
Source: design draft v2 (approach C, "deterministic journaled core, models as proposers", phases F1-F7), approved in
direction by the owner on 2026-10-31 with the decisions in section 2. Requirements covered: R09-1, R09-2, R09-3, R13-1,
R13-4, R13-5 (`docs/REQUISITI_MATRICE.md`).
Base: `main` after BATCH3-1031 (it brings TASK046D, `POST /goals/{goalId}/activities/{activityId}/verdict`, not yet in
`main` when this spec was written).

---

## 1. Goal

Today the real development cycle runs outside the product, in the coordinator persona plus scripts
(`docs/process/PROCESSO.md` §3, §4, §5, §15). That cycle covers:
- briefs with acceptance criteria and red-first proof;
- an independent reviewer and at most 2 fix rounds;
- RAM and budget slots;
- batch integration with one gate, and bisect on a red gate;
- agent liveness;
- a lessons log.

This spec moves that cycle **into the product** as a verifiable engine, not as a prompt. The rule that drives every
choice: **code decides the control flow; models only produce typed proposals.**

Success means:
1. One goal runs from plan to `main` without the owner in the loop. The owner approves the plan and can always pause,
   resume, cancel or veto.
2. No node can become "verified" without a code-computed proof receipt and a reviewer who is not its author.
3. A crash never causes a second paid call. A tampered journal stops the run.
4. Real costs per run, node, executor and day are measured from F1. Limits come later, only when the owner sets them in
   the panel.

## 2. Owner decisions (2026-10-31)

| # | Decision (owner, 2026-10-31) | Effect on this spec |
|---|---|---|
| D2 | "Si": the coordinator starts nodes on its own inside the approved plan. | No per-node confirmation. The only owner card on the happy path is "Approve plan" (§4.5). |
| D3 | "Voglio avere uno spazio nel pannello di controllo per poter impostare. Inizialmente nessun tetto di spesa perché voglio che calcoli effettivamente i costi prima di apportare regole restrittive." | **No default spending cap.** F2 is cost telemetry plus a panel settings section where every limit defaults to *empty = no limit, measure and notify only* (§4.7, §4.12). |
| D4 | "Ok va bene": the reviewer comes from a different model family from medium risk up; a local reviewer is enough for confidential data. | `VerifierPolicy` (§4.8). |
| D5 | "Lo decide Carlo": the merge into `main` is the coordinator's decision. | No "merge into main" owner card. Merge is automatic once the receipt is complete, the independent review approves (DEC-005) and the gate is green on the exact tree; it fails closed (§4.10). |

Earlier decisions that still bind:
- DEC-005: the author never approves its own work.
- DEC-033: never trigger GitHub Actions.
- DEC-040: confidential data stays on local executors.
- PROCESSO §15: at most 2 fix rounds; scripts before AI.

## 3. Approaches considered

- **A. External workflow engine** (Microsoft Agent Framework Workflows, DBOS .NET on SQLite). Rejected for now:
  - the packages are prerelease or alpha;
  - it would be a second set of gates next to `ExecutionService`, `CodingTaskGate` and `UsageGuard`;
  - checkpoint identity is fragile.

  It stays a candidate for an F8 facade towards external agents.
- **B. LLM-centric lead agent** (Magentic-One style). Rejected:
  - the control flow would depend on model text, which breaks CaMeL and the "agent output = data" rule;
  - it costs about 15× the tokens;
  - it is non-deterministic and cannot be resumed after a crash.
- **C. Chosen: a deterministic reconciler over a hash-chained journal, with models as proposers.**
  - A C# control loop compares the desired state with the observed state and computes the next step.
  - Every effect is a journaled step with an idempotency key, written before and after (DBOS model).
  - Models emit validated typed objects only.

  It reuses every existing gate.

Research behind the choice is in the v2 draft, §1:
- Claude Agent SDK runtime caps;
- agent-team completion gates;
- MAF checkpoints as a trust boundary;
- LangGraph durable interrupts;
- DBOS step checkpoints;
- A2A `TaskState`;
- LLMCompiler DAG;
- Magentic-One stall counter;
- Huang et al. 2310.01798 (no intrinsic self-correction);
- family bias of judges (2609.17857, 2502.01534);
- MAST 2503.13657;
- Budget Tracker 2511.17006;
- HAL Pareto fronts;
- CaMeL 2503.18813.

## 4. Design

### 4.1 Cycle

```
Active goal ─► [Plan] ProposedPlan (DAG) ─► owner card "Approve plan" (estimated cost shown, no cap required)
  ─► [Brief] per node ─► [Slot scheduler] RAM / area / optional limits ─► executors in parallel (lease + heartbeat)
  ─► [Proof receipt] code checks ─► [Independent verification] reviewer ≠ author
       ├─ APPROVE ─► [Integrate] wave batch + one gate (+ bisect if red) ─► merge to main (coordinator) ─► owner report
       └─ CHANGES ─► [Fix] round 1..2 (fresh executor, enriched brief) ─► after 2: park + lesson + owner card
```

The reconciler runs on every event (run end, verdict, owner decision) and on a 15 s timer that checks expired leases.

The emergency stop (`CapabilityEmergencyStop`, `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityEmergencyStop.cs`) is read
on every forward transition, as `CodingTaskGate` does (`src/Ryzhuk.Assistant.Core/CodingAgents/Tasks/CodingTaskGate.cs:80`).
While the stop is active there is no forward transition; only `paused` is allowed. The stop also wins over owner
decisions that are already queued.

### 4.2 Data model

All new tables live in the existing SQLite database (`AssistantDataPaths.DatabasePath`, the same one `GoalStore` uses),
in WAL mode, with parameterised statements only.

- **`coord_run`**: `id`, `goal_id`, `state` (`proposed|awaiting_plan|active|paused|completed|cancelled|failed`),
  `classification` (`public|internal|confidential`), `plan_version`, `spent_cents`, `reserved_cents`, `created_at`.
  There is no cap column: limits live in the settings (§4.7).
- **`coord_node`**:
  - `id`: stable, `n-<hash>`.
  - `run_id`, and `activity_id` (the bridge to `Goals`).
  - `kind`: `research|writing|code|verify|fix|integrate`.
  - `depends_on_json`, and `area`: a set of paths or modules, used to detect conflicts.
  - `risk`: `low|medium|high|security`.
  - `state` (see §4.3), `attempt`, and `fix_round` (0..2).
  - `brief_sha256`, `author_executor`, `author_family`.
  - `limits_json`: turns and duration are always set; EUR only when configured.
  - `idem_key`, `lease_until`, `heartbeat_at`.
- **`coord_journal`**: `seq`, `run_id`, `node_id`, `event`, `data_json`, `prev_hash`, `hash`.
  - `data_json` is a closed schema of ids, codes and numbers only.
  - The table is append-only: triggers reject UPDATE and DELETE.
  - The chain is re-verified at startup. A broken chain sets the run to `paused` and raises an owner card.
- **`coord_evidence`**: `node_id`, `kind`, `outcome`, `ref` (run, gate or file id), `sha256`, `head_sha`. It never holds
  content. The `kind` is one of:
  - `red_on_base`, `green_on_head`, `gate`;
  - `weak_test_guard`, `mutation`, `diff_in_scope`;
  - `review`, `owner`.
- **`coord_review`**: `node_id`, `verifier`, `verifier_family`, `verdict`, `head_sha`, `finding_count`.
  - `CHECK (verifier <> author)` enforces DEC-005.
  - A trigger enforces the family rule of §4.8.
- **`coord_slot`**: active leases (`node_id`, `executor`, `ram_mb`, `reserved_cents`, `expires_at`). This makes the
  in-memory claim of `Orchestrator` durable.
- **`coord_cost`** (new in F2): one row per paid step. Columns:
  - `run_id`, `node_id`, `executor`, `family`, `model_id`;
  - `input_tokens`, `output_tokens`, `cents`, `estimated_cents`;
  - `source` (`provider_reported|estimated`), `day`.

  It is also fed into the existing `UsageGuard.Record` (`src/Ryzhuk.Assistant.Core/Budget/UsageGuard.cs:257`), with
  `missionId = run id`, so `/budget/usage` keeps one truth.
- **`coord_lesson`**: `failure_class`, `signature` (a hash of the symptom), `countermeasure` (closed vocabulary or an
  owner note), `count`. It is linked to the existing `FailureMemoryStore`.
- **`executor_scorecard`** (F8): a view over `coord_cost`, `ExecutionStore` and `coord_review`. For each category ×
  executor it holds:
  - n;
  - first-pass verification rate;
  - cost p50/p90 and duration p50/p90;
  - calibration.

### 4.3 Node states

The state machine (A2A `TaskState` in brackets):

```
proposed → ready (SUBMITTED) → running (WORKING) → to_verify → verifying (WORKING)
         → verified | needs_fix → running … → integrated → closed (COMPLETED)
```

Side states:
- `awaiting_owner` (INPUT_REQUIRED) and `awaiting_credential` (AUTH_REQUIRED);
- `rejected` (REJECTED), `failed` (FAILED), `parked` (FAILED + card), `cancelled` (CANCELED);
- `stalled`;
- `unknown_state`: blocks and never re-pays. It comes from the `state_not_updated` case already handled in
  `Orchestrator.DelegateActivityAsync` (`src/Ryzhuk.Assistant.Core/Orchestration/Orchestrator.cs:56`).

Every transition is a pure function, `Next(nodeState, event, policy) → (newState, steps[])`. It is table-tested, and no
model ever calls it.

### 4.4 Durable state and crash recovery

- **Write-ahead.** Before an effect, the reconciler writes `step_started(idem_key)` synchronously; after it, it writes
  `step_finished(outcome, ref)`. On restart it replays the journal:
  - finished step: use the stored outcome;
  - started but not finished: ask the executor for the status by `idem_key`;
  - status still unknown: mark the node `unknown_state` and raise the card "Unknown state: do not re-pay?", with the safe
    default "do not re-pay".

  There is never a second automatic paid call.
- **One instance per key.** A `coord_slot` lease plus a heartbeat. An expired lease with no heartbeat feeds the stall
  counter (§4.9).
- **Waves.** Ready nodes run in waves. A `wave_closed` journal row is the logical checkpoint that bisect and resume use.
- **Plan versions.** A DAG change creates `plan_version + 1`. Closed nodes keep their stable ids.

### 4.5 Plan approval and autonomy (D2)

The planner proposes a `ProposedPlan`. In F1 the plan is the goal's existing activities with `DependsOn`; an LLM planner
arrives in F6. Code validates it before the owner sees it:
- schema;
- acyclic DAG, no orphan nodes;
- every node has verifiable criteria;
- risk and area are set.

The owner gets one `DecisionQueue` card, "Approve plan" (`src/Ryzhuk.Assistant.Core/Decisions/DecisionQueue.cs`). The card
shows:
- the nodes;
- the worst risk;
- the **estimated** cost (p90 from measured data, or "no data yet");
- the safe default "reject";
- an expiry.

The decision carries `plan_version`; a stale version gets 409.

**After approval the coordinator starts every node of that plan version on its own** (D2). Only these events go back to
the owner:
- a plan change (a `ChangeProposal`);
- a parked node;
- an unknown state;
- a broken journal;
- a configured limit being reached (§4.7).

### 4.6 Brief as a typed record

A `Brief` holds:
- a goal (1 sentence);
- 3 to 9 acceptance criteria, each with an expected proof: `red_first_test | gate | file | owner`;
- the allowed files or area;
- limits: turns, duration and lines, plus EUR only when configured;
- known errors (lessons with the same signature);
- the report format (`DONE|BLOCKED|TEST_DEFECT`);
- prohibitions.

The prompt is rendered from the record, the way `Orchestrator.BuildPackage`
(`src/Ryzhuk.Assistant.Core/Orchestration/Orchestrator.cs:171`) does it, and it is hashed. A code lint (a port of
`scripts/lint-brief.ps1`) rejects briefs without verifiable criteria. Each brief states the remaining measured spend and
the turn and duration budget (Budget Tracker, arXiv 2511.17006). The runtime enforces turns and duration, not the
prompt.

### 4.7 Cost telemetry and limits (D3)

**Telemetry (F2, always on).** Each paid step writes one `coord_cost` row and calls `UsageGuard.Record`. It uses the cost
the provider reports when there is one, for example `EstimatedCostUsd` on coding tasks
(`src/Ryzhuk.Assistant.Core/CodingAgents/Tasks/CodingTaskModels.cs:112`). Otherwise it uses the estimate, and stores the
source. From these rows the coordinator computes:
- the totals per run, per node, per executor × category and per day;
- the error between estimate and actual;
- the waste: spend on work later rejected or parked.

**Limits.** The settings are stored with the existing `UsageGuard` caps (`UsageCaps` nullable fields, `/budget/usage-caps`,
`/budget/model-caps`) and extended with the coordinator scope:
- per run (`coord_run_eur`);
- per node (`coord_node_eur`);
- per day (`coord_day_eur`);
- an exploration share (`coord_explore_pct`).

The rules:
- **Every limit defaults to null, which means no limit.** With no limit the scheduler never refuses on money. It only
  measures, and posts a notice when a run's spend passes its plan estimate by more than 50%.
- A set limit is enforced with escrow: `reserved += estimate` on assignment, settled on step end.
- Reaching a set limit pauses the run (`paused`) and raises the card "Raise limit?".
- **Fail-closed, but different from "no limit".** A settings value that is unreadable or corrupt means no assignment.
  An explicit null means unlimited. The two are distinguished in code and tested.
- Changing a limit needs the owner (bearer, origin `owner_command`), is audited, and takes effect from the next
  assignment.

### 4.8 Proof receipt and independent verification (D4, DEC-005)

A node becomes `verified` only with a **complete receipt computed by code**:
1. **Red first.** The new test fails on `base_sha` and passes on `head_sha`. The runner executes both in the isolated
   clone; the agent does not get to declare them.
2. **Targeted gate green** on the exact tree hash.
3. **Weak-test guard.** No existing test is edited or skipped, and the count of `[Fact]` and `Assert` does not drop.
4. **Mutation probe.** A free local model produces 3 to 5 mutants of the changed code. If they all survive the new
   tests, the evidence is `mutation=weak` and the node gets a "strengthen tests" fix round.
5. **Diff in scope:** within the line limit and only inside the granted area (`CodingTaskPathScope`,
   `SensitivePathClassifier`).
6. **Independent review**, bound to `head_sha`, returning a typed `Verdict`.

`VerifierPolicy.Assign(node)`, a port of `scripts/pick-reviewer.ps1`:
- It always excludes the author executor and its session.
- From `risk ≥ medium` it requires a **different model family** (D4).
- For `risk = security` it requires the designated security reviewer, which also has to be from another family.
- **Confidential runs:** only local reviewers. If no local reviewer from another family exists, a different local model
  of the same family is allowed. The evidence then records `family_rule=waived_confidential` (D4: "a local reviewer is
  enough"). The `verifier ≠ author` rule is never waived.

The rule holds at three layers:
- types;
- the DB (CHECK plus trigger);
- the API: a verdict whose actor is the author gets 409.

The owner *accepts or rejects* an outcome (TASK046D verdict); the owner does not *verify*. No path marks a node verified
without a receipt.

Each executor needs a family. A new `ExecutorFamily` descriptor is added next to `ExecutorRegistry`
(`src/Ryzhuk.Assistant.Core/Executors/ExecutorRegistry.cs`). The families are `anthropic|openai|deepseek|local-<vendor>|…`,
and each executor also carries an `is_local` flag. An unknown family counts as "same family as everyone": it fails closed
for the cross-family rule.

### 4.9 Bounded fixes, liveness, stall

- `needs_fix` starts a round with a **new executor**: fresh context, different from the previous round's author. The
  brief is enriched only with typed findings (file:line and the violated criterion), never with the reviewer's free text.
- At most 2 rounds. On the third rejection the node is `parked`, a lesson is recorded, and the owner gets a card with 3
  choices: retry with a new brief, change executor, or cancel.
- Failures are classified deterministically:
  `transient | environment | budget | context | code | weak_test | dependency | requirement | security | stall`.

  Each class maps to a fixed strategy:
  - transient: 1 retry;
  - non-security flaky test: 1 retry, then FLAKY;
  - security: never retried, owner card.

  A retry that repeats the same failure signature counts as a round.
- **Stall counter** (Magentic-One, leaky variant): +1 for each cycle with no new evidence or heartbeat, −1 on progress.
  Above 2 the reconciler cancels cooperatively through `CodingTaskCancellationRegistry` and marks the node `stalled`.
- The product never kills a process it did not start.

### 4.10 Integration and merge into `main` (D5)

1. Verified code nodes of a wave are merged in topological order on an integration branch in the isolated clone.
2. **One gate** runs on the merged tree.
3. A red gate triggers a deterministic bisect over the wave's merges. Exit 125 marks a merge that does not build, as in
   the `gate-rosso` skill. After at most 2 rounds the culprit is parked and the others are re-integrated.
4. **Merge into `main` is decided by the coordinator** (D5), with no owner card, only when all of these hold:
   - every node in the wave has a complete receipt;
   - every node has an APPROVE from an independent reviewer bound to its `head_sha` (DEC-005);
   - the gate is green on the exact tree hash that will be merged;
   - the emergency stop is off;
   - the journal chain is intact;
   - `main` has not moved since the gate. If it moved: rebase, then gate again.

   Any check that is missing or unreadable means no merge. The process fails closed.
5. The merge is fast-forward only and never forced. The publish path is the same as today's (`publish-main-pr`), and
   there are no GitHub Actions (DEC-033).
6. Each merge writes a `merged_to_main` journal row and sends an owner notification: what was merged, the receipt
   codes, the spend.
7. Every merge is reversible by an owner `revert` command (a new revert commit, never a force-push).
8. Optional setting `coord_merge_requires_owner` (default **off**): when on, the owner gets an "Integrate into main" card
   before the merge.

The owner's final package lists each node with its receipt, the measured spend, the calibrated certainty, and a summary
built from a data template, not written by a model.

### 4.11 API

All routes use the owner bearer and origin `owner_command`. Ids are validated before any echo. Bodies are size-limited
and parsed as strict JSON. The status codes follow the existing endpoints: 401, 403, 409 and 413. No token, path or
provider text appears in output.

- `POST /orchestrator/runs` `{goal_id}`: creates a `proposed` run and requests the plan.
- `GET /orchestrator/runs` and `GET /orchestrator/runs/{id}`: DAG, states, slots, measured spend and receipt codes.
- `POST /orchestrator/runs/{id}/plan/decision` `{decision: approve|reject, plan_version}`.
- `POST /orchestrator/runs/{id}/pause`, `/resume` and `/cancel`. Pause is always allowed; resume is refused while the
  emergency stop is active.
- `GET /orchestrator/runs/{id}/journal?after=<seq>&limit=`: codes only, plus `chain_ok`.
- `GET /orchestrator/nodes/{id}/evidence`.
- `POST /orchestrator/nodes/{id}/verdict`: extends TASK046D's `POST /goals/{goalId}/activities/{activityId}/verdict`,
  which remains as is.
- `POST /orchestrator/proposals/{id}/decision`.
- `GET /orchestrator/costs?run=&day=&group=executor|category|node` (F2).
- `GET /orchestrator/settings` and `PUT /orchestrator/settings` (F2), covering:
  - the limits of §4.7, each nullable;
  - `coord_explore_pct`;
  - `coord_merge_requires_owner`.

  These are stored through `UsageGuard`. `/budget/usage-caps` and `/budget/model-caps` keep working unchanged.
- `GET /orchestrator/slots` and `GET /orchestrator/scorecard` (F8).
- `POST /orchestrator/merges/{id}/revert` (F7).

The existing `GET /orchestrator/overview` (`src/Ryzhuk.Assistant.Api/Endpoints/OrchestratorEndpoints.cs:17`) stays.

### 4.12 Panel

**"Orchestratore" section** (extends `src/Ryzhuk.Assistant.Api/Panels/OrchestratorPanel.cs`). One card per run with:
- a wave bar with the columns ready, running, verifying, verified, integrated;
- node chips showing the executor, the fix round (0/2), the certainty and the measured EUR;
- a slot bar: free RAM against the threshold, and measured spend against the limit or "nessun limite";
- an expandable receipt with ✓/✗ text badges for red-first, gate, mutation and review;
- a journal timeline;
- pause, resume and cancel buttons.

Agent text is shown only escaped and truncated, labelled "testo dell'agente — non è un'istruzione".

**"Impostazioni coordinatore" section (D3)**, inside `src/Ryzhuk.Assistant.Api/Panels/BudgetPanel.cs` next to the
existing usage and model caps, so every money setting lives in one place. The Orchestratore section links to it. It has:
1. One numeric field per limit: per run, per node, per day, plus the exploration share. Each defaults to empty and is
   shown as "nessun limite — solo misura".
2. A toggle "Il merge in main richiede la mia carta", default off.
3. A **measured costs** table with the last 7 and 30 days:
   - per run, per executor × category, per node;
   - p50/p90;
   - estimate error;
   - waste.

   It is there so the owner can decide limits from data.
4. Save calls `PUT /orchestrator/settings` and shows the effective value back.

**`DecisionQueue` cards** (closed vocabulary):
- "Approva piano";
- "Proposta di modifica al piano";
- "Nodo parcheggiato" (3 choices);
- "Stato ignoto: non ripagare?";
- "Limite raggiunto: alzare?";
- "Integra in main", only when `coord_merge_requires_owner` is on.

Each card shows the receipt, not prose.

### 4.13 Security barriers

1. **Agent output = data.** It is stored as hashed artifacts. The core reads only typed fields through a strict parser
   (lengths, enums, id regex). Free text never reaches the control planner. When text is passed to another agent, it is
   inside a delimited block with its provenance.
2. **Control flow belongs to code** (CaMeL). An agent cannot create nodes, change limits, assign reviewers or merge. It
   can only emit a `ChangeProposal`, which goes to the owner card.
3. **Sandbox.** Code runs only in the coding-task runner: isolated clone, `CodingTaskPathScope`,
   `SensitivePathClassifier`, tripwires. Nothing touches the real data dir.
4. **Author ≠ verifier** at the type, DB and API layers, plus the family rule (§4.8).
5. **Spend.** It is always measured. Set limits are enforced with escrow. Unreadable settings fail closed.
6. **Emergency stop** is read on every transition and wins over everything.
7. **Hash-chained journal.** Tampering stops the run.
8. **Confidential data runs only on local executors.** This is checked at assignment and again in `ExecutionService`, a
   double barrier (DEC-040).
9. **Autonomous merge (D5)** never weakens a gate: no receipt, review or green gate means no merge. Security-risk nodes
   always need the designated security reviewer.

### 4.14 Failure modes

| Failure | Response |
|---|---|
| Crash during a paid call | write-ahead journal → query by key; unknown → `unknown_state` + card, never re-pay |
| Hung executor | lease + stall counter → cooperative cancel, `stalled` |
| Plan with a cycle or orphan node | DAG validator rejects it before the card |
| Fix loop | at most 2 rounds; same signature = a round; then park + lesson |
| Red integration gate | bisect over the wave, park the culprit |
| Configured limit reached | no new assignment, run `paused`, card "Limite raggiunto" |
| Settings unreadable | no assignment (fail-closed), panel shows the error |
| `main` moved after the gate | rebase + gate again before the merge; the receipt is valid only for `head_sha` |
| Injection in output | the typed parser discards it; failure class `context` |
| Complacent reviewer | a different family from medium risk; calibration score (§4.15) |
| Journal broken | run `paused`, no progress, card |
| No cross-family reviewer available | node waits in `to_verify` with reason `no_eligible_verifier`; never falls back to the author's family (except the confidential waiver, §4.8) |

### 4.15 Metrics

- **Per run:** total time, total EUR, EUR per verified node, average fix rounds, % verified first time, owner
  interventions, waste.
- **Per executor × category:** a quality/EUR Pareto front (HAL), cost and duration p50/p90, stalls.
- **Certainty calibration:** the declared certainty is scored against the receipt and the owner verdict (Brier score).
  A poorly calibrated executor loses weight in selection.
- **OTel spans** `invoke_agent`, `execute_tool` and `plan`, without content, through
  `src/Ryzhuk.Assistant.Core/Observability/SpanRecorder.cs`.

## 5. Phases

Each slice is at most 300 diff lines including tests, and has a red-first proof.

**F1 — sequential journaled run (declared simple phase 1).** The goal's activities form the DAG. One node runs at a
time, through `DelegateActivityAsync`. Verification is the TASK046D verdict plus `CompletionVerifier`. There is no LLM
planner.
1. `POST /orchestrator/runs` builds `coord_run` and `coord_node`; a dependency cycle gets 409.
2. The journal is append-only: UPDATE and DELETE are rejected, and a tampered chain at startup pauses the run.
3. A simulated crash between `step_started` and `step_finished` causes no second paid call (a fake executor counts the
   calls), and leaves `unknown_state` plus a card.
4. With the emergency stop active there is no forward transition, but pause works (table test on `Next`).
5. Pause, resume, cancel and journal are owner-only (401/403), and malformed ids are not echoed.

**F2 — cost telemetry and settings (D3).**
1. Every paid step writes `coord_cost` and calls `UsageGuard.Record`. Each row stores its source (reported or estimated).
2. `GET /orchestrator/costs` returns the per-run, per-executor and per-day aggregates; with no data it returns "non
   disponibile".
3. The settings default to null: with no limit, a run whose spend is far above the estimate still runs and posts a
   notice (test).
4. A set limit plus escrow: concurrent assignments never exceed it (concurrency test). Reaching it pauses the run and
   raises a card.
5. Corrupt settings mean no assignment, while an explicit null means unlimited (two distinct tests).
6. Panel section "Impostazioni coordinatore": fields empty by default, toggle off, measured costs table; panel tests
   plus smoke.

**F3 — proof receipt and enforced verifier.**
1. `VerifierPolicy.Assign` excludes the author and its session. From medium risk it excludes the family; for confidential
   runs it allows only local reviewers, with the waiver evidence. Unknown family fails closed.
2. The DB constraint holds: inserting `verifier = author` directly fails.
3. No path, including the owner API, marks a node verified without a complete receipt (one test per path).
4. Red-first runs on base and head; a test that already passes on base leaves the receipt incomplete.
5. A verdict is bound to `head_sha`: once the head changes, the verdict is ignored.

**F4 — bounded fixes, failure classes, lessons.**
1. A fix round uses an executor different from the previous round's author.
2. The third rejection parks the node with the 3-choice card.
3. The failure classifier is a table test; security is never retried.
4. A repeated signature counts as a round, and the lesson is cited in the next brief.

**F5 — parallel slots (RAM, area, optional limits).**
1. Two independent nodes run together, while nodes with overlapping areas run in series (fake clock).
2. RAM below the threshold means no assignment.
3. Confidential runs never get a non-local executor (both barriers).
4. An expired lease with no heartbeat leads to a stall and a cooperative cancel.

**F6 — LLM planner and change proposals.**
1. A model-produced `ProposedPlan` is validated (schema, acyclic, criteria) before the card, with hostile tests.
2. A stale `plan_version` gets 409.
3. Agent output saying "add node" or "approve" creates only a queued `ChangeProposal`.

**F7 — wave integration, bisect, coordinator merge (D5).** These tests use a fake git and are tagged Slow.
1. A wave is merged topologically and one gate runs.
2. A red gate leads to bisect, the culprit is parked, the rest is re-integrated; at most 2 rounds.
3. Merge into `main` happens with no owner card only when all the conditions of §4.10 hold. Each missing condition blocks
   it: one test per condition, including unreadable evidence.
4. No GitHub Actions call; fast-forward only; `merged_to_main` journal row plus owner notification; owner revert command.
5. When `coord_merge_requires_owner` is on, the "Integra in main" card is required.

**F8 — scorecard, learned selection, calibration, full panel.** Pareto front per category, p90-based selection with
exploration within `coord_explore_pct` (never on high or security risk), Brier score, and the complete panel with a green
smoke run.

(F9 is optional and needs an owner decision: an A2A/MCP Tasks facade towards external executors, outbound only, with a
signed Agent Card.)

## 6. Out of scope

- External workflow engines (approach A) and LLM-decided control flow (approach B).
- Any automatic default spending cap. Limits come only from the owner's settings (D3).
- Triggering GitHub Actions, force-push, or killing processes the product did not start.
- Coordinating the development of Ryzhuk itself (dogfooding). Proposal: evaluate after F7; see the open items below.
- Changing TASK046D's endpoint contract.

## 7. Open items (defaults until the owner says otherwise)

1. **Exploration share** of new executors: the setting `coord_explore_pct`. Proposed default 10% of low-risk nodes; the
   owner can change it in the panel.
2. **Dogfooding.** Once F7 is green, the product could coordinate Ryzhuk's own development: the persona becomes the
   proposer and the product the core. Not before F7.

## History

- 2026-10-31 14:40 · Carlo · created · commit 5ace8f39
- 2026-10-31 · owner · approval · no separate commit
