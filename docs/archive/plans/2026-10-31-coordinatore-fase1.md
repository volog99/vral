# Coordinator F1 + F2 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A deterministic, journaled coordinator that runs a goal's activities as a DAG one node at a time (F1) and measures every paid step with owner-set optional limits shown in the panel (F2).

**Architecture:** Approach C of the spec: a code-only reconciler over a hash-chained append-only journal in the existing SQLite database. Every state change goes through one pure function (`CoordinatorTransitions`); effects are write-ahead journaled (`step_started` / `step_finished`) so a crash never pays twice. Executors are reached only through the existing `Orchestrator.DelegateActivityAsync`; cards go through `OwnerRequestService` (which `DecisionQueue` already reads); money settings extend `UsageGuard`.

**Tech Stack:** .NET 10 / C#, Microsoft.Data.Sqlite (`SqliteConnectionFactory`), ASP.NET Core minimal APIs, xUnit (`tests/Ryzhuk.Assistant.Tests`), panel HTML/JS embedded in `src/Ryzhuk.Assistant.Api/Panels/*Panel.cs`.

**Spec:** `docs/superpowers/specs/2026-10-31-coordinatore-design.md` (approved by the owner 2026-10-31). This plan covers §5 F1 and F2 only.

## Global Constraints

- Namespace `Ryzhuk.Assistant.Core.Orchestration.Coordinator` for all new core types, folder `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/`; "Carlo" never appears in code (owner 2026-10-31). Tests in `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/`, namespace `Ryzhuk.Assistant.Tests.Orchestration.Coordinator`.
- All tables live in `AssistantDataPaths.DatabasePath` (the `GoalStore` database), WAL mode, parameterised statements only, opened with `SqliteConnectionFactory.Open` like `GoalStore`/`UsageGuard`.
- `data_json` in the journal is a closed schema of ids, codes and numbers only: no free text, no provider text, no paths, no tokens.
- Every limit defaults to null = no limit (measure only). Unreadable or corrupt settings = no assignment. No automatic default spending cap anywhere (spec §6).
- There is never a second automatic paid call: a step that started and has no recorded end becomes `unknown_state` + card, safe default "non ripagare".
- The emergency stop (`CapabilityEmergencyStop.IsActive`) is read on every forward transition and again right before every effect; pause and cancel are always allowed.
- Routes: owner bearer, origin `owner_command` (`ChatTurnOrigin.IsOwner`), ids validated before any echo, strict JSON (unknown members rejected), body cap 64 KiB → 413, codes 400/401/403/404/409/413; no token, path or provider text in any response. Each new route gets the 5-case hostile pass of `.claude/rules/security.md` by test name.
- Owner-facing text is Italian with exact copy from spec §4.12: "Approva piano", "Nodo parcheggiato", "Stato ignoto: non ripagare?", "Limite raggiunto: alzare?", "nessun limite — solo misura", "Il merge in main richiede la mia carta", "non disponibile". Identifiers, comments, commits: English.
- Each task is one cloud run of about 1 h, at most ~450 diff lines including tests (spec §5 aims at 300: split by acceptance criterion if a task grows past it). Red-first evidence: for new types, first add the test plus signature stubs that return defaults or throw `NotImplementedException`, run, and quote one red assertion line per criterion.
- Verify only through the gate: `powershell -NoProfile -File scripts/verify.ps1 -Stage build` then `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~<Class>"` (Linux cloud: `~/.dotnet/tools/pwsh -NoProfile -File scripts/verify.ps1 ...`). Never raw `dotnet`. Kestrel test classes carry `[Trait("Category","Slow")]`.
- Locate symbols with `powershell -NoProfile -File scripts/ref.ps1 <Symbol>`; area rules in `.claude/rules/` (csharp, security, endpoint, tests). Never run the host against the real data dir; never trigger GitHub Actions.

## Review Focus

1. **Truncated journal tail.** Deleting the last journal rows of a run breaks no `prev_hash` link; the owner expects it to count as tampering. Pinned in COORD3 (`Deleting_the_tail_rows_breaks_the_chain_through_the_head_table`, `Deleting_every_row_and_the_head_of_an_existing_run_fails_verify`).
2. **Double POST of the same goal.** An owner double-click on "Avvia" must not create two runs that both pay for the same activity. Pinned in COORD1 by a partial unique index (`Parallel_CreateRun_for_one_goal_creates_exactly_one_run`) and in COORD6A (`A_second_run_for_a_goal_with_a_live_run_is_a_conflict`, `Parallel_creates_for_one_goal_yield_one_ok_and_the_rest_conflict`).
3. **Autonomous delegation without a recorded approval.** The coordinator acts with an owner origin; a run that reached `active` by any path other than a journaled `plan_approved` must never delegate. Pinned in COORD5A (`A_run_without_a_plan_approved_row_never_delegates`).
4. **Stop switched on between the `step_started` write and the call.** The stop check at tick start is not enough; the call must not happen. Pinned in COORD5A (`Stop_raised_after_step_started_prevents_the_call_and_returns_the_node_to_ready`, via the `AfterStepStarted` seam).
5. **Same card raised twice after a restart.** Recovery running twice must not flood the owner's decision queue with duplicate "Stato ignoto" cards. Pinned in COORD4 (`Raising_the_same_card_twice_opens_one_request`).

## DAG

| ID | Task | Phase | Tipo | DependsOn | Starts now |
|---|---|---|---|---|---|
| COORD1 | Store: runs, nodes, slots, ids, live-run unique index | F1 | code | none | yes |
| COORD2 | Pure transitions + plan validator | F1 | sicurezza | COORD1 | no |
| COORD3 | Hash-chained append-only journal | F1 | sicurezza | none | yes |
| COORD4 | Cards + step runner adapter | F1 | sicurezza | none | yes |
| COORD5A | Reconciler: write-ahead tick | F1 | sicurezza | COORD1, COORD2, COORD3, COORD4 | no |
| COORD5B | Reconciler: crash recovery + settle of pending (`awaiting_owner`) nodes | F1 | sicurezza | COORD5A | no |
| COORD6A | Run service + plan approval | F1 | sicurezza | COORD1, COORD2, COORD3, COORD4 | no |
| COORD6B | Hosted loop + DI | F1 | sicurezza | COORD5B, COORD6A | no |
| COORD7A | Shared route helpers + create/list/get routes | F1 | sicurezza | COORD6A, TASK046D | no |
| COORD7B | Decision/pause/resume/cancel/journal routes | F1 | sicurezza | COORD7A | no |
| COORD8 | Verification bridge to TASK046D verdict | F1 | sicurezza | COORD6B, COORD7A, TASK046D | no |
| COORD9 | Cost ledger, aggregates, overrun notice | F2 | sicurezza | COORD6B | no |
| COORD10 | Coordinator settings in `UsageGuard` (null vs corrupt) | F2 | sicurezza | none | yes |
| COORD11 | Escrow, limit reached, concurrency | F2 | sicurezza | COORD9, COORD10 | no |
| COORD12A | Route: costs | F2 | sicurezza | COORD7A, COORD9 | no |
| COORD12B | Routes: settings GET/PUT | F2 | sicurezza | COORD7A, COORD10 | no |
| COORD13 | Panel "Impostazioni coordinatore" | F2 | sicurezza | COORD12A, COORD12B | no |

Start now: COORD1, COORD3, COORD4, COORD10. COORD2 starts when COORD1 merges (it consumes `CoordinatorNodeInput`, `NodeKinds`, `NodeRisks`, `NodeStates`, `RunStates` from `CoordinatorModels.cs`; no duplicate constants anywhere). TASK046D (`Orchestrator.RecordActivityVerdictAsync`, edits `GoalsEndpoints.cs`) is merging to main from `batch/BATCH3-1031`.

Shared files and their order: `ExecutorServiceCollectionExtensions.cs` (COORD6A → COORD6B → COORD9 → COORD11), `OrchestratorEndpoints.Map` gets one line each from COORD7A, COORD8, COORD12A, COORD12B (route bodies live in separate files), `CoordinatorReconciler.cs` (COORD5A → COORD5B → COORD8, COORD9 → COORD11; COORD8 and COORD9 touch different tick steps, merge whichever is green first and rebase the other), `OwnerJsonBody.cs` (COORD7A creates it; COORD7B, COORD8, COORD12A, COORD12B only call it).

---

### Task 1: Coordinator store (COORD1)

**Cloud:** ID=COORD1, Tipo=code, DependsOn=none

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorModels.cs`
- Create: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorStore.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorStoreTests.cs`

**Interfaces:**
- Consumes: `AssistantDataPaths` (`src/Ryzhuk.Assistant.Core/Storage/AssistantDataPaths.cs`), `SqliteConnectionFactory.Open`.
- Produces:
  ```csharp
  public static class RunStates { Proposed="proposed", AwaitingPlan="awaiting_plan", Active="active", Paused="paused", Completed="completed", Cancelled="cancelled", Failed="failed"; IReadOnlyList<string> All; bool IsTerminal(string) }
  public static class NodeStates { Proposed="proposed", Ready="ready", Running="running", ToVerify="to_verify", Verifying="verifying", Verified="verified", NeedsFix="needs_fix", Integrated="integrated", Closed="closed", AwaitingOwner="awaiting_owner", AwaitingCredential="awaiting_credential", Rejected="rejected", Failed="failed", Parked="parked", Cancelled="cancelled", Stalled="stalled", UnknownState="unknown_state"; All; bool IsTerminal(string) /* closed, rejected, failed, cancelled */ }
  public static class NodeKinds { research, writing, code, verify, fix, integrate; All }
  public static class NodeRisks { low, medium, high, security; All }
  public static class CoordinatorIds { string NewRunId(); string NodeId(string runId, string activityId); bool IsRunId(string?); bool IsNodeId(string?) }
  public sealed record CoordinatorRun(string Id, string GoalId, string State, string Classification, int PlanVersion, long SpentCents, long ReservedCents, DateTimeOffset CreatedAt);
  public sealed record CoordinatorNode(string Id, string RunId, string ActivityId, string Kind, IReadOnlyList<string> DependsOn, string Area, string Risk, string State, int Attempt, int FixRound, string? IdemKey);
  public sealed record CoordinatorNodeInput(string ActivityId, string Kind, IReadOnlyList<string> DependsOnActivityIds, string Area, string Risk);
  public sealed class CoordinatorStore(AssistantDataPaths paths)
  {
      CoordinatorRun? CreateRun(string goalId, string classification, IReadOnlyList<CoordinatorNodeInput> nodes, DateTimeOffset now);   // null = the goal already has a non-terminal run (unique index), nothing written
      CoordinatorRun? GetRun(string runId);
      IReadOnlyList<CoordinatorRun> ListRuns(string? state, int limit);
      IReadOnlyList<CoordinatorNode> Nodes(string runId);          // plan order (insertion order)
      CoordinatorNode? GetNode(string nodeId);
      bool TrySetRunState(string runId, string expected, string next);
      bool TrySetNodeState(string nodeId, string expected, string next, string? idemKey = null, bool incrementAttempt = false);
      bool TryClaimSlot(string nodeId, string executor, DateTimeOffset expiresAt, DateTimeOffset now);
      void ReleaseSlot(string nodeId);
  }
  ```
  Ids: run `r-` + 16 lowercase hex from `RandomNumberGenerator`; node `n-` + first 16 hex of SHA-256 of `runId + "|" + activityId` (stable). Regexes `^r-[0-9a-f]{16}$`, `^n-[0-9a-f]{16}$`. `DependsOn` on the node holds node ids (mapped from activity ids at create).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void CreateRun_persists_run_and_nodes_in_plan_order_with_node_ids_mapped_from_activity_ids()
{   // two inputs: a1, a2 depends on a1
    var run = _store.CreateRun("g-1", "internal", [new("a1","research",[],"a1","medium"), new("a2","writing",["a1"],"a2","medium")], Now);
    Assert.Equal(RunStates.Proposed, run.State); Assert.Equal(1, run.PlanVersion); Assert.Equal(0, run.SpentCents);
    var nodes = _store.Nodes(run.Id);
    Assert.Equal(["a1","a2"], nodes.Select(n => n.ActivityId));
    Assert.Equal([CoordinatorIds.NodeId(run.Id,"a1")], nodes[1].DependsOn);
    Assert.All(nodes, n => { Assert.Equal(NodeStates.Proposed, n.State); Assert.True(CoordinatorIds.IsNodeId(n.Id)); });
}
[Fact] public void NodeId_is_stable_for_the_same_run_and_activity() => Assert.Equal(CoordinatorIds.NodeId("r-0123456789abcdef","a1"), CoordinatorIds.NodeId("r-0123456789abcdef","a1"));
[Theory, InlineData(null), InlineData(""), InlineData("r-0123"), InlineData("r-0123456789ABCDEF"), InlineData("r-0123456789abcdef\0"), InlineData("n-0123456789abcdef")]
public void IsRunId_rejects_malformed(string? id) => Assert.False(CoordinatorIds.IsRunId(id));
[Fact] public void TrySetRunState_is_compare_and_set() { /* expected=proposed → true; second call with expected=proposed → false; GetRun shows the first target */ }
[Fact] public void TrySetNodeState_records_idem_key_and_increments_attempt_only_when_asked() { /* attempt 0 → 1 with incrementAttempt; IdemKey stored */ }
[Fact] public void A_second_slot_claim_on_a_live_lease_fails_and_succeeds_after_expiry_or_release() { /* claim(now+5m) true; claim again false; claim at now+6m true; release then claim true */ }
[Fact] public void Schema_creates_all_spec_columns_of_coord_node() { /* PRAGMA table_info(coord_node) contains brief_sha256, author_executor, author_family, limits_json, idem_key, lease_until, heartbeat_at */ }
[Fact] public void CreateRun_for_a_goal_with_a_live_run_returns_null_and_writes_nothing()
{ Assert.NotNull(_store.CreateRun("g-1","internal",[In("a1")],Now)); Assert.Null(_store.CreateRun("g-1","internal",[In("a1")],Now));
  Assert.Single(_store.ListRuns(null, 10)); Assert.Equal(1, Count("coord_node")); }
[Fact] public void A_terminal_run_frees_the_goal_for_a_new_run()
{ var r = _store.CreateRun("g-1","internal",[In("a1")],Now)!; Assert.True(_store.TrySetRunState(r.Id, RunStates.Proposed, RunStates.Cancelled));
  Assert.NotNull(_store.CreateRun("g-1","internal",[In("a1")],Now)); }
[Fact] public async Task Parallel_CreateRun_for_one_goal_creates_exactly_one_run()   // Review Focus 2
{ var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => _store.CreateRun("g-1","internal",[In("a1")],Now))));
  Assert.Single(results, r => r is not null); Assert.Single(_store.ListRuns(null, 10)); }
```
Fixture: temp `AssistantDataPaths` like other store tests (grep `new AssistantDataPaths(` in `tests/Ryzhuk.Assistant.Tests/Goals`), deleted in `Dispose` via `TestDirectories.DeleteRecursive`; helpers `In(id) = new CoordinatorNodeInput(id, NodeKinds.Research, [], id, NodeRisks.Medium)` and `Count(table)`.

- [ ] **Step 2: Run to verify red**

Run: `powershell -NoProfile -File scripts/verify.ps1 -Stage build` then `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~CoordinatorStoreTests"`
Expected: FAIL on the assertions (stubs return defaults).

- [ ] **Step 3: Implement `CoordinatorModels.cs` and `CoordinatorStore`**

Tables `coord_run`, `coord_node`, `coord_slot` exactly as spec §4.2 (no cap column on `coord_run`), plus `CREATE UNIQUE INDEX IF NOT EXISTS coord_run_live_goal ON coord_run(goal_id) WHERE state NOT IN ('completed','cancelled','failed')` (the literal list must equal `RunStates` terminal states; a test pins it via `IsTerminal`); `CreateRun` inserts run and nodes in one `BEGIN IMMEDIATE` transaction and maps `SqliteException` with `SqliteErrorCode == 19` (constraint) on the run insert to `null` after rollback; state changes are `UPDATE ... WHERE id=$id AND state=$expected` and return `rows == 1`. `coord_slot(node_id PK, executor, ram_mb, reserved_cents, expires_at)`; a claim replaces only an expired row (`INSERT ... ON CONFLICT(node_id) DO UPDATE ... WHERE expires_at <= $now`).

- [ ] **Step 4: Run to verify green**

Run: `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~CoordinatorStoreTests"`
Expected: PASS, 0 failed.

- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Core/Orchestration/Coordinator tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Add coordinator store for runs, nodes and slots"
```

---

### Task 2: Pure transitions and plan validator (COORD2)

**Cloud:** ID=COORD2, Tipo=sicurezza, DependsOn=COORD1

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorTransitions.cs`
- Create: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/PlanValidator.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorTransitionsTests.cs`, `.../PlanValidatorTests.cs`

**Interfaces:**
- Consumes: `NodeStates`, `RunStates`, `NodeKinds`, `NodeRisks`, `CoordinatorNodeInput` from `CoordinatorModels.cs` (COORD1, merged first). No constant is duplicated.
- Produces:
  ```csharp
  public static class NodeEvents { PlanApproved="plan_approved", Assign="assign", NotStarted="not_started", StepSucceeded="step_succeeded", StepFailed="step_failed", StatusUnknown="status_unknown", NeedsOwner="needs_owner", VerdictPass="verdict_pass", VerdictFail="verdict_fail", Close="close", Cancel="cancel" }
  public static class RunEvents { PlanRequested="plan_requested", PlanApproved="plan_approved", PlanRejected="plan_rejected", Pause="pause", Resume="resume", Cancel="cancel", AllClosed="all_closed", NodeBlocked="node_blocked", LimitReached="limit_reached", JournalBroken="journal_broken" }
  public static class CoordinatorSteps { Delegate="delegate", RequestVerification="request_verification", CardApprovePlan="card_approve_plan", CardUnknownState="card_unknown_state", CardParked="card_parked", CardLimitReached="card_limit_reached", CardJournalBroken="card_journal_broken" }
  public static class TransitionRefusals { EmergencyStop="emergency_stop", Invalid="invalid_transition", JournalBroken="journal_broken" }
  public sealed record TransitionPolicy(bool EmergencyStopActive, bool JournalOk = true, int FixRound = 0, int MaxFixRounds = 2);
  public sealed record Transition(string State, IReadOnlyList<string> Steps, string? Refusal);
  public static class CoordinatorTransitions
  {
      public static Transition Node(string state, string evt, TransitionPolicy policy);
      public static Transition Run(string state, string evt, TransitionPolicy policy);
  }
  public sealed record PlanCheck(bool Ok, string? Code);   // codes: empty, duplicate, invalid_kind, invalid_risk, orphan_dependency, cycle
  public static class PlanValidator { public static PlanCheck Validate(IReadOnlyList<CoordinatorNodeInput> nodes); }
  ```

Node table (anything else → state unchanged, no steps, refusal `invalid_transition`):

| from | event | to | steps | forward |
|---|---|---|---|---|
| proposed | plan_approved | ready | – | yes |
| ready, needs_fix | assign | running | delegate | yes |
| running | not_started | ready | – | no |
| running, awaiting_owner | step_succeeded | to_verify | request_verification | no |
| running | needs_owner | awaiting_owner | – | no |
| running, awaiting_owner | step_failed | parked | card_parked | no |
| running, awaiting_owner | status_unknown | unknown_state | card_unknown_state | no |
| to_verify | verdict_pass | verified | – | yes |
| to_verify | verdict_fail | needs_fix if FixRound < MaxFixRounds, else parked | – / card_parked | no |
| verified | close | closed | – | yes |
| any non-terminal | cancel | cancelled | – | no |

With `EmergencyStopActive`: forward events are refused with `emergency_stop` (state unchanged); non-forward events apply but `delegate` and `request_verification` are removed from the steps (cards stay).

Run table: proposed+plan_requested→awaiting_plan [card_approve_plan]; awaiting_plan+plan_approved→active (forward); awaiting_plan+plan_rejected→cancelled; active+pause→paused; paused+pause→paused (no refusal); other non-terminal+pause→unchanged, no refusal; paused+resume→active (refused `emergency_stop` under stop, `journal_broken` when `!JournalOk`); active+all_closed→completed (forward); active+node_blocked→paused; active+limit_reached→paused [card_limit_reached]; non-terminal+journal_broken→paused [card_journal_broken]; non-terminal+cancel→cancelled.

- [ ] **Step 1: Write the failing table tests**

```csharp
public static TheoryData<string,string,string,string[]> NodeRows => new() {
    { NodeStates.Proposed, NodeEvents.PlanApproved, NodeStates.Ready, [] },
    { NodeStates.Ready, NodeEvents.Assign, NodeStates.Running, [CoordinatorSteps.Delegate] },
    { NodeStates.Running, NodeEvents.StatusUnknown, NodeStates.UnknownState, [CoordinatorSteps.CardUnknownState] },
    /* ... one row per line of the node table above ... */ };
[Theory, MemberData(nameof(NodeRows))] public void Node_table(string from, string evt, string to, string[] steps)
{ var t = CoordinatorTransitions.Node(from, evt, new(false)); Assert.Null(t.Refusal); Assert.Equal(to, t.State); Assert.Equal(steps, t.Steps); }

[Theory, InlineData(NodeStates.Proposed, NodeEvents.PlanApproved), InlineData(NodeStates.Ready, NodeEvents.Assign), InlineData(NodeStates.NeedsFix, NodeEvents.Assign), InlineData(NodeStates.ToVerify, NodeEvents.VerdictPass), InlineData(NodeStates.Verified, NodeEvents.Close)]
public void Emergency_stop_refuses_every_forward_node_event(string from, string evt)
{ var t = CoordinatorTransitions.Node(from, evt, new(true)); Assert.Equal(TransitionRefusals.EmergencyStop, t.Refusal); Assert.Equal(from, t.State); Assert.Empty(t.Steps); }

[Fact] public void Under_stop_a_finished_step_is_recorded_but_verification_is_not_requested()
{ var t = CoordinatorTransitions.Node(NodeStates.Running, NodeEvents.StepSucceeded, new(true)); Assert.Equal(NodeStates.ToVerify, t.State); Assert.Empty(t.Steps); }
[Fact] public void Under_stop_pause_and_cancel_still_apply_to_a_run()
{ Assert.Equal(RunStates.Paused, CoordinatorTransitions.Run(RunStates.Active, RunEvents.Pause, new(true)).State);
  Assert.Equal(RunStates.Cancelled, CoordinatorTransitions.Run(RunStates.Paused, RunEvents.Cancel, new(true)).State); }
[Fact] public void Resume_is_refused_under_stop_and_with_a_broken_journal() { /* paused+resume: (true) → emergency_stop; (false, JournalOk:false) → journal_broken; (false) → active */ }
[Fact] public void Third_failed_verdict_parks() { /* FixRound 2 → parked + card_parked; FixRound 1 → needs_fix */ }
[Fact] public void Unknown_state_accepts_only_cancel() { /* every NodeEvents value except cancel → invalid_transition */ }
[Fact] public void Unknown_event_or_state_is_invalid_not_an_exception() { /* ("bogus","assign") and ("ready","bogus") → invalid_transition */ }

// PlanValidatorTests
[Fact] public void A_two_node_cycle_is_rejected_with_code_cycle() { /* a1→a2, a2→a1 → (false,"cycle") */ }
[Fact] public void A_dependency_on_an_activity_outside_the_plan_is_orphan_dependency() { }
[Fact] public void Empty_duplicate_bad_kind_bad_risk_have_their_codes() { }
[Fact] public void A_valid_diamond_passes() { /* a1; a2,a3→a1; a4→a2,a3 → (true,null) */ }
```

- [ ] **Step 2: Run to verify red**

Run: `powershell -NoProfile -File scripts/verify.ps1 -Stage build` then `... -Stage test -NoRestore -Filter "FullyQualifiedName~CoordinatorTransitionsTests|FullyQualifiedName~PlanValidatorTests"`
Expected: FAIL on the assertions.

- [ ] **Step 3: Implement both classes**

Transitions as a static lookup table (dictionary keyed by `(state, event)`) plus the stop filter; no I/O, no clock. Validator: Kahn's algorithm over activity ids; check order empty → duplicate → kind/risk → orphan → cycle.

- [ ] **Step 4: Run to verify green**

Same filter. Expected: PASS, 0 failed.

- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Core/Orchestration/Coordinator tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Add coordinator transition table and plan validator"
```

---

### Task 3: Hash-chained append-only journal (COORD3)

**Cloud:** ID=COORD3, Tipo=sicurezza, DependsOn=none

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorJournal.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorJournalTests.cs`

**Interfaces:**
- Consumes: `AssistantDataPaths`, `TimeProvider`.
- Produces:
  ```csharp
  public static class JournalEvents { RunCreated="run_created", PlanProposed="plan_proposed", PlanApproved="plan_approved", PlanRejected="plan_rejected", StepStarted="step_started", StepFinished="step_finished", NodeState="node_state", RunState="run_state", Notice="notice", SettingsUnreadable="settings_unreadable"; IReadOnlyList<string> All }
  public sealed record JournalData(string? Code = null, string? Ref = null, long? Cents = null, int? Attempt = null, int? PlanVersion = null);
  public sealed record JournalEntry(long Seq, string RunId, string? NodeId, string Event, JournalData Data, DateTimeOffset At);
  public sealed record ChainCheck(bool Ok, long? BrokenAtSeq);
  public sealed class CoordinatorJournal(AssistantDataPaths paths, TimeProvider time)
  {
      JournalEntry Append(string runId, string? nodeId, string evt, JournalData data);   // throws ArgumentException on a value outside the closed schema
      IReadOnlyList<JournalEntry> Read(string runId, long afterSeq, int limit);
      IReadOnlyList<JournalEntry> All(string runId);
      ChainCheck Verify(string runId);
  }
  ```
  Closed schema: `evt` ∈ `JournalEvents.All`; `Code` `^[a-z0-9_]{1,40}$`; `Ref` `^[A-Za-z0-9:_.-]{1,80}$`; `Cents` 0..`BudgetMoney.MaxCents`; `Attempt` 0..100; `PlanVersion` 1..10000; `runId`/`nodeId` must pass `^r-[0-9a-f]{16}$` / `^n-[0-9a-f]{16}$` (local regexes, COORD1 owns `CoordinatorIds`; whichever merges second switches to it).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Appended_rows_read_back_in_order_and_the_chain_verifies() { /* 3 appends → Read(run,0,50) seqs ascending; Verify → (true,null) */ }
[Fact] public void Update_is_rejected_by_the_trigger()
{ _journal.Append(Run, null, JournalEvents.RunCreated, new());
  var ex = Assert.Throws<SqliteException>(() => Exec("UPDATE coord_journal SET event='notice'"));
  Assert.Contains("append-only", ex.Message, StringComparison.Ordinal); }
[Fact] public void Delete_is_rejected_by_the_trigger() { /* same with DELETE FROM coord_journal */ }
[Fact] public void A_row_edited_with_triggers_dropped_breaks_the_chain_at_that_seq()
{ /* append 3; DROP TRIGGER both; UPDATE data_json of seq 2; Verify → (false, 2) */ }
[Fact] public void Deleting_the_tail_rows_breaks_the_chain_through_the_head_table()   // Review Focus 1
{ /* append 3; drop triggers; DELETE the last row; Verify → Ok false */ }
[Fact] public void Deleting_every_row_and_the_head_of_an_existing_run_fails_verify()   // Review Focus 1
{ /* append 3; drop triggers; DELETE FROM coord_journal WHERE run_id=$run; DELETE FROM coord_journal_head WHERE run_id=$run;
     Assert.False(_journal.Verify(Run).Ok) — an empty chain is never valid: every run starts with run_created */ }
[Fact] public void Chains_are_per_run() { /* rows of run B do not affect Verify(run A) */ }
[Theory, InlineData("Code","has space"), InlineData("Code","UPPER"), InlineData("Ref","a/b\\c"), InlineData("Ref","x\0")]
public void Free_text_is_refused_by_the_closed_schema(string field, string value) { /* Append throws ArgumentException; nothing written */ }
[Fact] public void Unknown_event_and_malformed_run_id_are_refused() { }
```

- [ ] **Step 2: Run to verify red**

Run: build, then `... -Stage test -NoRestore -Filter "FullyQualifiedName~CoordinatorJournalTests"`. Expected: FAIL.

- [ ] **Step 3: Implement `CoordinatorJournal`**

Table `coord_journal(seq INTEGER PRIMARY KEY, run_id, node_id, event, data_json, at, prev_hash, hash)` with triggers `BEFORE UPDATE` / `BEFORE DELETE` doing `SELECT RAISE(ABORT, 'coord_journal is append-only')`; table `coord_journal_head(run_id PRIMARY KEY, head_hash, row_count)` updated in the same `BEGIN IMMEDIATE` transaction as the insert. `seq = COALESCE(MAX(seq),0)+1` inside that transaction. `data_json` is serialized with fixed property order, snake_case, nulls omitted. Genesis `prev_hash` = 64 × `'0'`.

```text
hash = lowercase hex SHA-256( UTF8( prev_hash \n seq \n run_id \n (node_id ?? "") \n event \n data_json \n at:O ) )
Verify: zero rows (with or without a head row) → Ok false, BrokenAtSeq null; walk rows of run_id by seq; each prev_hash == previous hash and hash recomputes; finally a head row must exist, head_hash == last hash and row_count == rows.
```
Callers call `Verify` only for runs that exist in `coord_run`, so "no rows" always means tampering (or a crash between `CreateRun` and the `run_created` append, which also pauses the run: fail-closed).

- [ ] **Step 4: Run to verify green** — same filter, PASS, 0 failed.

- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorJournal.cs tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorJournalTests.cs
git commit -m "Add hash-chained append-only coordinator journal"
```

---

### Task 4: Cards and step runner adapter (COORD4)

**Cloud:** ID=COORD4, Tipo=sicurezza, DependsOn=none

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorCards.cs`
- Create: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/OrchestratorStepRunner.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorCardsTests.cs`, `.../OrchestratorStepRunnerTests.cs`

**Interfaces:**
- Consumes: `OwnerRequestService.Open(OwnerRequestInput, string actor, CancellationToken)` and `List(string? status, int limit)` (`src/Ryzhuk.Assistant.Core/OwnerRequests/OwnerRequestService.cs:43,130`); `OwnerRequestInput(Kind, What, Why, Steps, CostEur, ExpectedBenefit, Deadline, Fallback, Blocker, MissionId, SubjectId, Evidence)`; `OwnerRequestKinds.Other`; `Orchestrator.DelegateActivityAsync(goalId, activityId, origin, ct)` → `DelegationResult(ExecutionResult? Run, string Outcome, string? Certainty)`; `ActionOrigin.OwnerCommandFrom(OriginChannel channel, string? commandId)` (the id lands in `ActionOrigin.InheritedFrom`); `OwnerRequestService.Get(string id)` (:124); `OwnerRequestService.MarkDone(string id, string? note, string actor, CancellationToken)` (:100); `OwnerRequestActors.Assistant` (:321; `Open` accepts only `owner`/`assistant`, :46); `ExecutionService.GetResult(string? runId)` (`src/Ryzhuk.Assistant.Core/Executors/ExecutionService.cs:363`); `AssistantEventBus` (the event `UsageGuard` publishes for its 80% alert — grep `_bus` in `UsageGuard.cs`).
- Produces:
  ```csharp
  public static class CoordinatorCardCodes { ApprovePlan="approve_plan", UnknownState="unknown_state", Parked="parked", JournalBroken="journal_broken", LimitReached="limit_reached" }
  public static class CoordinatorNoticeCodes { SpendOverEstimate="spend_over_estimate" }
  public interface ICoordinatorCards
  {
      string Raise(string cardCode, string runId, string? nodeId);
      bool Resolve(string cardCode, string runId, string? nodeId, string note);   // MarkDone of the open card; false when none is open
      void Notify(string noticeCode, string runId);
  }
  public sealed class CoordinatorCards(OwnerRequestService requests, AssistantEventBus? bus) : ICoordinatorCards;
  public sealed record CoordinatorStepRequest(string RunId, string NodeId, string GoalId, string ActivityId, string IdemKey, int PlanVersion, OriginChannel ApprovedChannel);
  public sealed record StepOutcome(string Event, string? RunRef, string? ExecutorId, string Family, string ModelId, long? ReportedCents, long InputTokens, long OutputTokens, string ReasonCode);
  public interface ICoordinatorStepRunner
  {
      Task<StepOutcome> RunAsync(CoordinatorStepRequest request, CancellationToken ct);
      Task<StepOutcome?> QueryAsync(string idemKey, CancellationToken ct);   // null = status unknown
      Task<StepOutcome?> ResultAsync(string runRef, CancellationToken ct);  // settle of a pending executor run; null = still pending
  }
  public sealed class OrchestratorStepRunner(Orchestrator orchestrator, ExecutionService executions) : ICoordinatorStepRunner;
  public static class CoordinatorOrigin { public static ActionOrigin ForPlan(OriginChannel channel, string runId, int planVersion); }  // commandId "plan:<runId>:v<planVersion>"
  ```

Card copy (closed): approve_plan → What "Approva piano", Fallback "rifiuta"; unknown_state → "Stato ignoto: non ripagare?", Fallback "non ripagare"; parked → "Nodo parcheggiato"; journal_broken → "Registro del coordinatore alterato: run in pausa"; limit_reached → "Limite raggiunto: alzare?". `SubjectId = nodeId ?? runId`; `MissionId` stays null (a mission id would trigger `IMissionPauser`); `Why`/`Steps`/`Evidence` hold only the ids and the code. Actor `OwnerRequestActors.Assistant` (`Open` rejects any other actor, `OwnerRequestService.cs:46`); `Resolve` calls `MarkDone(id, note, OwnerRequestActors.Assistant)`. The approve_plan card is resolved by `DecidePlan` (COORD6A) on an API decision, so the queue never keeps a decided plan card.

F1 deviation from spec §4.5 (stated, not hidden): the approve_plan card carries the node ids, the worst risk code and the plan version only. It does not show an estimated cost (p90 from measured data; F2 data exists only after COORD9 and the card is not refreshed), has no expiry (`Deadline` null), and the plan validator does not check "every node has verifiable criteria" (activities carry no criteria field in F1). These arrive with the planner (F6).

Outcome mapping in `OrchestratorStepRunner.RunAsync`: only `Outcome == EmergencyStop` → `not_started` (nothing reached the executor). `Conflict` → `step_failed` with `ReasonCode = "conflict"` (the node parks and the run pauses once; it must not loop back to `ready`, which would write a new `step_started`/`step_finished` pair every 5 s tick). `Ran` with `ReasonCode == "state_not_updated"` → `status_unknown`; `Ran` + `Completed` → `step_succeeded`; `Ran` + `Submitted`, or `ApprovalRequired` (not `owner_request`) → `needs_owner` with `RunRef` set (node `awaiting_owner`; COORD5B settles it); anything else → `step_failed`. `ResultAsync(runRef)`: `executions.GetResult(runRef)`; null (unknown run) → `status_unknown`; status still `Submitted`/`ApprovalRequired` → null; `Completed` → `step_succeeded`; any other terminal status → `step_failed`; cents as below.

Known F1/F2 gap (stated): a deferred (`Submitted`) executor books its spend later through `ExecutionService.BookDeferredSpend` → `RecordModelSpend` (`ExecutionService.Deferred.cs:243`), outside any `UsageScope`, so that `budget_usage` row is not keyed by the run id. The coordinator still writes its own `coord_cost` row at settle time (COORD9) from the final `ExecutionResult`; booking under the run id is guaranteed only for synchronous executors. `ReportedCents = Run.SpendUnknown ? null : round-half-up((Run.ChainCostEur > 0 ? ChainCostEur : CostEur) × 100)`. `Family`/`ModelId` = `"unknown"` (ExecutionResult does not carry them; F3 fills them). Tokens 0. `QueryAsync` returns null in F1 (no executor offers lookup by key yet) — documented on the method.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Unknown_state_card_has_the_spec_copy_and_safe_default()
{ var id = _cards.Raise(CoordinatorCardCodes.UnknownState, Run, Node);
  var r = _requests.Get(id)!; Assert.Equal("Stato ignoto: non ripagare?", r.What); Assert.Equal("non ripagare", r.Fallback); Assert.Equal(Node, r.SubjectId); Assert.Null(r.MissionId); }
[Fact] public void Raising_the_same_card_twice_opens_one_request()   // Review Focus 5
{ var a = _cards.Raise(CoordinatorCardCodes.UnknownState, Run, Node); var b = _cards.Raise(CoordinatorCardCodes.UnknownState, Run, Node);
  Assert.Equal(a, b); Assert.Single(_requests.List(OwnerRequestStatuses.Open, 50), r => r.SubjectId == Node); }
[Fact] public void Unknown_card_code_throws_ArgumentException() { }
[Fact] public void Cards_are_opened_with_the_assistant_actor() { /* audit/request row actor == OwnerRequestActors.Assistant; no InvalidOperation from Open */ }
[Fact] public void Resolve_marks_the_open_card_done_and_a_second_resolve_is_false()
{ var id = _cards.Raise(CoordinatorCardCodes.ApprovePlan, Run, null); Assert.True(_cards.Resolve(CoordinatorCardCodes.ApprovePlan, Run, null, "approve"));
  Assert.NotEqual(OwnerRequestStatuses.Open, _requests.Get(id)!.Status); Assert.False(_cards.Resolve(CoordinatorCardCodes.ApprovePlan, Run, null, "approve")); }
[Fact] public void The_card_appears_in_the_decision_queue() { /* new DecisionQueue(approvals, requests, time).Read() contains the request id */ }

// OrchestratorStepRunnerTests (real Orchestrator over ExecutorRig, as in tests/Ryzhuk.Assistant.Tests/Orchestration/OrchestratorTests.cs)
[Fact] public async Task A_completed_run_maps_to_step_succeeded_with_reported_cents() { }
[Fact] public async Task Emergency_stop_maps_to_not_started_and_nothing_is_paid() { }
[Fact] public async Task A_state_not_updated_run_maps_to_status_unknown() { /* make UpdateActivity throw as OrchestratorTests does for state_not_updated */ }
[Fact] public async Task Spend_unknown_maps_to_null_reported_cents() { }
[Fact] public async Task Conflict_maps_to_step_failed_with_reason_conflict_not_to_not_started()
{ /* delegate an activity that already has a live run → Outcome Conflict; Assert.Equal(NodeEvents.StepFailed, o.Event); Assert.Equal("conflict", o.ReasonCode) */ }
[Fact] public async Task A_submitted_run_maps_to_needs_owner_with_its_run_ref() { /* deferred fake executor → Event needs_owner, RunRef == Run.Id */ }
[Fact] public async Task ResultAsync_is_null_while_pending_and_step_succeeded_once_completed() { /* GetResult Submitted → null; complete the deferred run → step_succeeded with cents */ }
[Fact] public async Task ResultAsync_of_an_unknown_run_ref_is_status_unknown() { }
[Fact] public void ForPlan_builds_an_owner_origin_carrying_the_plan_command_id()
{ var o = CoordinatorOrigin.ForPlan(OriginChannel.LocalCli, Run, 3); Assert.True(ChatTurnOrigin.IsOwner(o)); Assert.Equal("plan:" + Run + ":v3", o.InheritedFrom); }   // OwnerCommandFrom stores commandId in InheritedFrom (Contracts/ActionOrigin.cs:28-32)
[Fact] public async Task QueryAsync_returns_null_in_F1() { }
```

- [ ] **Step 2: Run to verify red** — build, then filter `FullyQualifiedName~CoordinatorCardsTests|FullyQualifiedName~OrchestratorStepRunnerTests`. Expected: FAIL.
- [ ] **Step 3: Implement both files** — dedupe in `Raise` by scanning `List(Open, 200)` for the same `SubjectId` and `What` under a private lock.
- [ ] **Step 4: Run to verify green** — same filter, PASS.
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Core/Orchestration/Coordinator tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Add coordinator cards and orchestrator step runner"
```

---

### Task 5A: Reconciler — write-ahead tick (COORD5A)

**Cloud:** ID=COORD5A, Tipo=sicurezza, DependsOn=COORD1, COORD2, COORD3, COORD4

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorReconciler.cs`
- Modify: `CoordinatorJournal.cs` (replace the local run/node id regexes of COORD3 with `CoordinatorIds.IsRunId`/`IsNodeId`)
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorReconcilerTests.cs`, `.../CountingStepRunner.cs` (test fake), `.../ReconcilerRig.cs` (store + journal + fake cards + `CapabilityEmergencyStop` over a temp data dir; `ApprovedRun(...)` writes `plan_approved` through the journal)

**Interfaces:**
- Consumes: `CoordinatorStore`, `CoordinatorJournal`, `CoordinatorTransitions`, `ICoordinatorStepRunner`, `ICoordinatorCards`, `CoordinatorStepRequest`, `CapabilityEmergencyStop.IsActive` (`src/Ryzhuk.Assistant.Core/Capabilities/CapabilityEmergencyStop.cs:7`; the class is sealed, `IsActive` is not virtual, `Engage()`/`Reset()` are `internal` at :20/:26 and visible to the test project through `InternalsVisibleTo` in `Ryzhuk.Assistant.Core.csproj:8`), `TimeProvider`.
- Produces:
  ```csharp
  public static class TickCodes { Idle="idle", Ran="ran", Stopped="stopped", NotActive="not_active", NoApproval="no_approval", Blocked="blocked", Completed="completed" }
  public sealed record TickResult(string Code, string? NodeId);
  public sealed class CoordinatorReconciler(CoordinatorStore store, CoordinatorJournal journal, ICoordinatorStepRunner runner, ICoordinatorCards cards, CapabilityEmergencyStop stop, TimeProvider time)
  {
      Task<TickResult> TickAsync(string runId, CancellationToken ct);
      internal Action? AfterStepStarted { get; set; }   // test seam: invoked after step 5b (node running), before the step 6 stop re-read; null in production
  }
  ```

Tick, in order (each state change = `CoordinatorTransitions` → store CAS → journal `node_state`/`run_state` row; a refused transition changes nothing):
1. Run not `active` → `not_active`. Stop active → `stopped` (no journal row).
2. Latest `plan_approved` journal row for the run with `PlanVersion == run.PlanVersion` missing → `no_approval` (its `Code` holds the approving `OriginChannel` in snake case).
3. Pick the first node in plan order in `ready|needs_fix` whose `DependsOn` are all `closed`. None: all nodes `closed` → run `all_closed` → `completed`; else `blocked`.
4. `TryClaimSlot(node, "coordinator", now+30 min)`; failure → `idle`.
5. Write-ahead first (spec §4.4): (a) journal `step_started {ref: idemKey, attempt: attempt+1}` with `idemKey = nodeId + ":" + (attempt+1)`; (b) then node `assign` → `running` with that `idemKey`, attempt+1. A CAS failure in (b) → journal `step_finished {code: not_started, ref: idemKey}`, release slot, `idle`. Then invoke `AfterStepStarted?.Invoke()`.
6. Re-read stop. Active → journal `step_finished {code: not_started, ref: idemKey}`, node `not_started` → `ready`, release slot, `stopped`.
7. `runner.RunAsync(...)` with `CoordinatorOrigin` data from step 2. A non-cancellation exception counts as `status_unknown` (the call may have been paid). `OperationCanceledException` propagates with the step left open (COORD5B recovery handles it).
8. Journal `step_finished {code: outcome.Event, ref: idemKey, cents: outcome.ReportedCents}` plus, when `outcome.RunRef` is set, a `node_state {code: run_ref_recorded, ref: RunRef}` row (the executor run id that COORD5B and COORD8 read); apply the node event; for each card step call `cards.Raise` (codes `unknown_state`/`parked`) and then run `node_blocked`; release slot; `ran`.

A `step_failed` (including `ReasonCode = "conflict"`, COORD4) parks the node and pauses the run once; later ticks return `not_active` and write no journal row.

- [ ] **Step 1: Write the failing tests** (`CountingStepRunner` counts `RunAsync` calls, returns a scripted `StepOutcome`, can throw or block on a `TaskCompletionSource`)

```csharp
[Fact] public async Task An_approved_run_delegates_the_first_ready_node_once_and_moves_it_to_to_verify()
{ var run = ApprovedRun("a1","a2>a1"); var r = await _rec.TickAsync(run.Id, default);
  Assert.Equal(TickCodes.Ran, r.Code); Assert.Equal(1, _runner.Calls); Assert.Equal(NodeStates.ToVerify, Node("a1").State);
  Assert.Equal(TickCodes.Blocked, (await _rec.TickAsync(run.Id, default)).Code); Assert.Equal(1, _runner.Calls); }  // a2 waits for a1 closed
[Fact] public async Task Step_started_is_journaled_before_the_node_becomes_running()
{ /* AfterStepStarted captures journal.All(run) and node state: last row step_started precedes the node_state row for running */ }
[Fact] public async Task A_runner_exception_is_status_unknown_not_a_retry() { /* Calls 1; node unknown_state; card unknown_state; second Tick not_active; Calls 1 */ }
[Fact] public async Task With_the_stop_active_tick_does_nothing() { /* _stop.Engage(); Tick → stopped; Calls 0; no step_started row */ }
[Fact] public async Task Stop_raised_after_step_started_prevents_the_call_and_returns_the_node_to_ready()   // Review Focus 4
{ _rec.AfterStepStarted = () => _stop.Engage(); var r = await _rec.TickAsync(run.Id, default);
  Assert.Equal(TickCodes.Stopped, r.Code); Assert.Equal(0, _runner.Calls); Assert.Equal(NodeStates.Ready, Node("a1").State);
  Assert.Equal("not_started", LastStepFinished(run.Id).Data.Code); }
[Fact] public async Task A_run_without_a_plan_approved_row_never_delegates()   // Review Focus 3
{ /* CreateRun + store.TrySetRunState(proposed→active) directly, no journal row → no_approval, Calls 0 */ }
[Fact] public async Task Step_failed_parks_the_node_pauses_the_run_and_raises_the_parked_card() { }
[Fact] public async Task A_conflict_parks_the_node_once_and_the_journal_does_not_grow_across_ticks()
{ /* runner returns step_failed/"conflict"; Tick; var n = _journal.All(run.Id).Count; 3 more Ticks → each not_active;
     Assert.Equal(n, _journal.All(run.Id).Count); Assert.Equal(1, _runner.Calls); Assert.Single(_cards.Raised, c => c == CoordinatorCardCodes.Parked) */ }
[Fact] public async Task A_live_slot_lease_blocks_a_second_concurrent_tick() { /* two TickAsync in parallel with a blocking runner → Calls 1 */ }
[Fact] public async Task A_needs_owner_outcome_records_the_run_ref_and_leaves_the_node_awaiting_owner() { }
```

- [ ] **Step 2: Run to verify red** — build, filter `FullyQualifiedName~CoordinatorReconcilerTests`. Expected: FAIL.
- [ ] **Step 3: Implement `TickAsync`** as described above; no `Task.Delay`, no retries.
- [ ] **Step 4: Run to verify green** — same filter, PASS, 0 failed; then `... -Filter "FullyQualifiedName~Orchestration.Coordinator"` PASS.
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Core/Orchestration/Coordinator tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Add write-ahead coordinator reconciler tick"
```

---

### Task 5B: Reconciler — crash recovery and pending settle (COORD5B)

**Cloud:** ID=COORD5B, Tipo=sicurezza, DependsOn=COORD5A

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorReconciler.cs` (add `RecoverAsync` and tick step 0)
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorRecoveryTests.cs` (reuses `ReconcilerRig`, `CountingStepRunner`)

**Interfaces:**
- Consumes: COORD5A; `ICoordinatorStepRunner.QueryAsync`/`ResultAsync` (COORD4); `CoordinatorJournal.Verify`.
- Produces: `public Task RecoverAsync(CancellationToken ct);` on `CoordinatorReconciler`.

Recover (spec §4.4), for each run not terminal:
1. `journal.Verify` fails → run `journal_broken` → `paused` + `cards.Raise(journal_broken)`, skip the run.
2. For each node, take its latest `step_started` (by `ref` = idemKey) and the matching `step_finished` if any:
   - **started, not finished, node not `running`** (crash between step 5a and 5b: the call is made only after the node update, so it never happened) → journal `step_finished {code: not_started}`; node unchanged (`ready|needs_fix`); no card; release slot.
   - **started, not finished, node `running`** → `QueryAsync(ref)`; non-null → finish as tick step 8; null → journal `step_finished {code: status_unknown}`, node → `unknown_state`, `cards.Raise(unknown_state)`, run `node_blocked`; release slot.
   - **finished, node still `running`** (crash between `step_finished` and the node event) → re-apply the stored outcome: node event = `step_finished.Code`, raise the cards the transition returns, run `node_blocked` when a card was raised; no runner call; release slot.
3. Recovery is idempotent: running it twice writes no new rows and raises no new card (cards dedupe, COORD4).

Tick step 0 (before tick step 3, after steps 1–2): for each node of the run in `awaiting_owner`, read its latest `node_state {code: run_ref_recorded}` `Ref` and call `runner.ResultAsync(ref)`; null → stay (no journal row); non-null → journal `node_state {code: outcome.Event, ref: RunRef, cents: outcome.ReportedCents}` (never a second `step_finished` for the same idemKey) and apply the node event as in step 8 (COORD9 writes the cost row at this point too). Under the stop, step 0 does not run (tick step 1 returns first).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task Simulated_crash_between_step_started_and_step_finished_never_pays_twice()
{ /* runner throws OperationCanceledException after counting → Tick throws; new reconciler on same data dir; RecoverAsync;
     Assert.Equal(1, _runner.Calls); node unknown_state; _cards raised unknown_state once; another Tick → not_active (run paused); Calls still 1 */ }
[Fact] public async Task Crash_between_step_started_and_the_node_update_closes_the_step_as_not_started_and_never_calls()
{ /* write step_started via journal, leave node ready (as a crash after 5a leaves it); RecoverAsync;
     LastStepFinished.Code == "not_started"; node ready; no card; Calls 0; next Tick delegates with attempt 2, Calls 1 */ }
[Fact] public async Task Crash_between_step_finished_and_the_node_event_reapplies_the_stored_outcome()
{ /* node running + step_started + step_finished{code: step_succeeded}; RecoverAsync → node to_verify; Calls 0; QueryAsync not called */ }
[Fact] public async Task Crash_after_a_stored_step_failed_reapplies_it_parks_and_raises_one_card() { }
[Fact] public async Task Running_recovery_twice_adds_no_rows_and_no_cards() { }
[Fact] public async Task A_tampered_chain_at_startup_pauses_the_run_and_raises_one_card() { /* drop triggers, edit a row, RecoverAsync → run paused, card journal_broken; Tick → not_active */ }
[Fact] public async Task An_awaiting_owner_node_settles_when_its_executor_run_completes()
{ /* ResultAsync scripted null, then step_succeeded: Tick → node awaiting_owner, no new journal row; Tick → node to_verify; RunAsync Calls stays 1 */ }
[Fact] public async Task An_awaiting_owner_node_whose_run_is_unknown_becomes_unknown_state_with_a_card() { }
```

- [ ] **Step 2: Run to verify red** — build, filter `FullyQualifiedName~CoordinatorRecoveryTests`. Expected: FAIL.
- [ ] **Step 3: Implement `RecoverAsync` and tick step 0.**
- [ ] **Step 4: Run to verify green** — same filter PASS; `... -Filter "FullyQualifiedName~Orchestration.Coordinator"` PASS.
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Core/Orchestration/Coordinator tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Add coordinator crash recovery and pending node settle"
```

---

### Task 6A: Run service and plan approval (COORD6A)

**Cloud:** ID=COORD6A, Tipo=sicurezza, DependsOn=COORD1, COORD2, COORD3, COORD4

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorRunService.cs`
- Modify: `src/Ryzhuk.Assistant.Core/Executors/ExecutorServiceCollectionExtensions.cs:34` (`TryAddSingleton` store, journal, `ICoordinatorCards→CoordinatorCards`, run service, after `OrchestratorOverview`)
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorRunServiceTests.cs`

**Interfaces:**
- Consumes: COORD1–COORD4 (not the reconciler); `GoalService.GetGoal(id)`, `ListActivities(goalId)`; `ActivityStatuses`; `TaskPackageValidator.IsGoalId`; `ChatTurnOrigin.IsOwner`; `AuditLedger.Write(actor, action, outcome, reason, ...)`.
- Produces:
  ```csharp
  public static class RunOutcomes { Ok="ok", NotOwner="not_owner", InvalidId="invalid_id", NotFound="not_found", Conflict="conflict", EmergencyStop="emergency_stop", PlanInvalid="plan_invalid", StalePlan="stale_plan" }
  public sealed record RunCommandResult(string Outcome, CoordinatorRun? Run, string? Code);
  public sealed record JournalPage(IReadOnlyList<JournalEntry> Entries, bool ChainOk);
  public sealed class CoordinatorRunService(CoordinatorStore store, CoordinatorJournal journal, GoalService goals, ICoordinatorCards cards, CapabilityEmergencyStop stop, AuditLedger audit, TimeProvider time)
  {
      RunCommandResult Create(string goalId, ActionOrigin origin);
      RunCommandResult DecidePlan(string runId, string decision, int planVersion, ActionOrigin origin);   // decision: approve|reject
      RunCommandResult Pause(string runId, ActionOrigin origin);
      RunCommandResult Resume(string runId, ActionOrigin origin);
      RunCommandResult Cancel(string runId, ActionOrigin origin);
      CoordinatorRun? Get(string runId); IReadOnlyList<CoordinatorRun> List(int limit); IReadOnlyList<CoordinatorNode> Nodes(string runId);
      JournalPage Journal(string runId, long afterSeq, int limit);   // limit clamped 1..200; ChainOk = journal.Verify(runId).Ok
  }
  ```

Create: owner check → id check → goal exists and `active` → nodes from activities in `todo|blocked` (kind `research`, risk `medium`, area = activity id; dependencies on `done` activities dropped) → `PlanValidator` (fail → `PlanInvalid` + code) → `CreateRun(goalId, "internal", ...)`; `null` (the COORD1 partial unique index on live runs per goal) → `Conflict` — there is no separate read-then-insert check, so two parallel creates cannot both succeed → journal `run_created`, run `plan_requested` → `awaiting_plan`, journal `plan_proposed {plan_version}`, `cards.Raise(approve_plan, runId, null)`. DecidePlan approve: stop active → `EmergencyStop`; `planVersion != run.PlanVersion` → `StalePlan`; run `plan_approved` → `active`, every node `plan_approved` → `ready`, journal `plan_approved {code: <origin channel snake_case>, plan_version}`, then `cards.Resolve(approve_plan, runId, null, "approve")`. DecidePlan reject: run `plan_rejected` → `cancelled`, journal `plan_rejected`, `cards.Resolve(approve_plan, runId, null, "reject")`. Resume: `TransitionPolicy(stop.IsActive, JournalOk: journal.Verify(runId).Ok)` — a broken chain refuses resume with `journal_broken`. Cancel resolves any open card of the run. Every deny writes an audit row with action prefix `coordinator.`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Create_from_a_goal_builds_an_awaiting_plan_run_and_one_approve_card() { }
[Fact] public void A_dependency_cycle_written_straight_into_goal_activities_is_plan_invalid_cycle()
{ /* two activities; raw UPDATE goal_activities SET depends_on_json so a1↔a2 (GoalService itself refuses cycles); Create → (plan_invalid, "cycle"); no coord_run row */ }
[Fact] public void A_second_run_for_a_goal_with_a_live_run_is_a_conflict()   // Review Focus 2
{ Assert.Equal(RunOutcomes.Ok, _svc.Create(G, Owner).Outcome); Assert.Equal(RunOutcomes.Conflict, _svc.Create(G, Owner).Outcome); Assert.Single(_store.ListRuns(null, 10)); }
[Fact] public async Task Parallel_creates_for_one_goal_yield_one_ok_and_the_rest_conflict()   // Review Focus 2
{ var r = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => _svc.Create(G, Owner))));
  Assert.Single(r, x => x.Outcome == RunOutcomes.Ok); Assert.All(r.Where(x => x.Outcome != RunOutcomes.Ok), x => Assert.Equal(RunOutcomes.Conflict, x.Outcome));
  Assert.Single(_requests.List(OwnerRequestStatuses.Open, 50), q => q.What == "Approva piano"); }
[Fact] public void Approve_with_a_stale_plan_version_is_stale_plan() { }
[Fact] public void Approve_under_the_stop_is_refused_but_pause_and_cancel_work() { }
[Fact] public void Resume_under_the_stop_is_emergency_stop() { }
[Fact] public void Resume_with_a_broken_chain_is_refused_journal_broken() { /* drop triggers, edit a row of the run; Resume → Code "journal_broken"; run stays paused */ }
[Theory, MemberData(nameof(NonOwnerOrigins))] public void Every_command_refuses_a_non_owner_and_audits(ActionOrigin origin) { /* Create, DecidePlan, Pause, Resume, Cancel → not_owner; audit rows with prefix "coordinator." */ }
[Fact] public void Approve_writes_plan_approved_with_the_origin_channel_and_nodes_become_ready() { }
[Fact] public void Approve_and_reject_mark_the_approve_plan_card_done()
{ /* Create; DecidePlan approve → _requests.Get(cardId).Status != open; same for reject on a second goal */ }
```

- [ ] **Step 2: Run to verify red** — build, filter `FullyQualifiedName~CoordinatorRunServiceTests`. Expected: FAIL.
- [ ] **Step 3: Implement the service.**
- [ ] **Step 4: Run to verify green** — same filter PASS.
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Core/Orchestration/Coordinator src/Ryzhuk.Assistant.Core/Executors/ExecutorServiceCollectionExtensions.cs tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Add coordinator run service and plan approval"
```

---

### Task 6B: Hosted loop and DI (COORD6B)

**Cloud:** ID=COORD6B, Tipo=sicurezza, DependsOn=COORD5B, COORD6A

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorHostedService.cs`
- Modify: `src/Ryzhuk.Assistant.Core/Executors/ExecutorServiceCollectionExtensions.cs:34` (registrations after `OrchestratorOverview`)
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorHostedServiceTests.cs`, `.../CoordinatorClock.cs`

**Interfaces:**
- Consumes: `CoordinatorReconciler` (COORD5A/5B), `CoordinatorStore`, `CoordinatorRunService` (COORD6A).
- Produces:
  ```csharp
  public sealed class CoordinatorHostedService(CoordinatorReconciler reconciler, CoordinatorStore store, TimeProvider time, ILogger<CoordinatorHostedService> log) : BackgroundService;
  ```

Hosted service: `RecoverAsync` once, then a `PeriodicTimer(TimeSpan.FromSeconds(5), time)` loop over `ListRuns(RunStates.Active, 50)` calling `TickAsync`; a tick exception is logged with the run id and the exception type name only. DI (the COORD6A registrations stay): `TryAddSingleton` `ICoordinatorStepRunner→OrchestratorStepRunner`, reconciler; `AddHostedService<CoordinatorHostedService>()`. Test clock: the project has no `FakeTimeProvider` package; `ManualTimeProvider` exists only as a private nested class (`tests/Ryzhuk.Assistant.Tests/Recovery/RecoveryHostedServiceTests.cs:76`) — copy that pattern as `internal sealed class CoordinatorClock : TimeProvider` in the coordinator test folder (no new package).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task The_hosted_service_recovers_then_ticks_active_runs() { /* CoordinatorClock advance 5 s; CountingStepRunner Calls 1; recovery ran first (an open step became unknown_state before the tick) */ }
[Fact] public async Task A_tick_exception_is_logged_with_run_id_and_type_name_only_and_the_loop_continues() { }
[Fact] public void The_container_resolves_the_coordinator_services_and_one_hosted_service() { /* ServiceCollection + AddRyzhukExecutors(configuration) (ExecutorServiceCollectionExtensions.cs:25) → resolve CoordinatorRunService, CoordinatorReconciler; exactly one CoordinatorHostedService */ }
```

- [ ] **Step 2: Run to verify red** — build, filter `FullyQualifiedName~CoordinatorHostedServiceTests`. Expected: FAIL.
- [ ] **Step 3: Implement hosted service and DI.**
- [ ] **Step 4: Run to verify green** — same filter PASS; then `... -Filter "FullyQualifiedName~Orchestration"` PASS (existing orchestrator tests unaffected by the hosted service).
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Core/Orchestration/Coordinator src/Ryzhuk.Assistant.Core/Executors/ExecutorServiceCollectionExtensions.cs tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Add coordinator hosted loop and service registrations"
```

---

### Task 7A: Shared route helpers and create/list/get routes (COORD7A)

**Cloud:** ID=COORD7A, Tipo=sicurezza, DependsOn=COORD6A, TASK046D

**Files:**
- Create: `src/Ryzhuk.Assistant.Api/Endpoints/OwnerJsonBody.cs`
- Create: `src/Ryzhuk.Assistant.Api/Endpoints/CoordinatorRunEndpoints.cs`
- Modify: `src/Ryzhuk.Assistant.Api/Endpoints/GoalsEndpoints.cs` (calls `OwnerJsonBody` instead of its private body reader; TASK046D edited this file, hence the dependency), `src/Ryzhuk.Assistant.Api/Endpoints/OrchestratorEndpoints.cs:15-25` (`Map` becomes a block body that keeps `/orchestrator/overview` and calls `CoordinatorRunEndpoints.Map(group)`)
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorRunEndpointTests.cs` (`[Trait("Category","Slow")]`, host pattern of `tests/Ryzhuk.Assistant.Tests/Orchestration/OrchestratorEndpointTests.cs:37`)

**Interfaces:**
- Consumes: `CoordinatorRunService` from DI (registered by COORD6A); the owner check `ResearchEndpoints.RequireOwner(HttpRequest, AssistantService, out ActionOrigin)` (`src/Ryzhuk.Assistant.Api/Endpoints/ResearchEndpoints.cs:244`, already reused by `OrchestratorEndpoints.cs:19`) — reuse it, do not move it; the body reader `RunWithBodyAsync<T>` and `MaxBodyBytes = 64 * 1024` of `GoalsEndpoints` (`GoalsEndpoints.cs:23`, re-locate the method with `scripts/ref.ps1 RunWithBodyAsync` after TASK046D) — move it to `internal static` in `OwnerJsonBody.cs` and call it from both files; do not copy. The route writes the deny audit row (`coordinator.` prefix) because `RequireOwner` does not audit.
- Produces (routes under `/v1/assistant`):
  - `POST /orchestrator/runs` `{goal_id}` → 201 `{run}`; 400 invalid id; 404; 409 `{error:"plan_invalid", code}` or `{error:"conflict"}`.
  - `GET /orchestrator/runs?limit=` → `{runs:[...]}`; `GET /orchestrator/runs/{id}` → `{run, nodes:[{id, activity_id, kind, state, attempt, fix_round}]}`, `spent_eur = spent_cents/100`.
  - Body record `CreateRunBody(string? GoalId)` with `[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]`.
  - Test support for COORD7B/COORD8/COORD12A/COORD12B: `CoordinatorHost` (temp data dir, port, missions dir, owner token) in the test folder.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory, MemberData(nameof(AllRoutes))] public async Task Every_route_is_401_without_a_token_and_with_a_wrong_one(string method, string path) { }
[Theory, MemberData(nameof(AllRoutes))] public async Task Every_route_is_403_for_a_non_owner_origin(string method, string path) { /* origin header untrusted_content */ }
[Fact] public async Task Create_then_get_returns_the_run_and_its_nodes() { }
[Fact] public async Task Hostile_malformed_json_is_400() { }
[Fact] public async Task Hostile_oversize_body_is_413() { /* 65 KiB */ }
[Fact] public async Task Hostile_unknown_member_is_400() { /* {"goal_id":"..","x":1} */ }
[Fact] public async Task Hostile_duplicate_create_is_409() { }
[Theory, InlineData("r-%00aaaaaaaaaaaaaa"), InlineData("r-AAAAAAAAAAAAAAAA"), InlineData("..%2F..%2Fetc")]
public async Task Hostile_malformed_ids_are_400_and_not_echoed(string id) { /* response text does not contain the raw id */ }
[Fact] public async Task Hostile_very_long_id_is_400_and_not_echoed() { /* 5 000 chars */ }
[Fact] public async Task A_cycle_is_409_plan_invalid_cycle() { /* raw SQL cycle as in COORD6A */ }
[Fact] public async Task Overview_route_still_answers() { }
```
`AllRoutes` here = the three routes of this task; COORD7B extends the same member data.

- [ ] **Step 2: Run to verify red** — build, filter `FullyQualifiedName~CoordinatorRunEndpointTests`. Expected: FAIL (404s).
- [ ] **Step 3: Implement routes + `OwnerJsonBody`**; `GoalsEndpoints` now calls `OwnerJsonBody`.
- [ ] **Step 4: Run to verify green** — same filter PASS; then `... -Filter "FullyQualifiedName~GoalDelegateEndpointTests|FullyQualifiedName~GoalVerdictEndpointTests|FullyQualifiedName~OrchestratorEndpointTests"` PASS (moved helper unchanged in behavior).
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Api/Endpoints tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Add owner-only coordinator create, list and get routes"
```

---

### Task 7B: Decision, pause/resume/cancel and journal routes (COORD7B)

**Cloud:** ID=COORD7B, Tipo=sicurezza, DependsOn=COORD7A

**Files:**
- Modify: `src/Ryzhuk.Assistant.Api/Endpoints/CoordinatorRunEndpoints.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorRunCommandEndpointTests.cs` (`[Trait("Category","Slow")]`, `CoordinatorHost` from COORD7A)

**Interfaces:**
- Consumes: `CoordinatorRunService.DecidePlan/Pause/Resume/Cancel/Journal` (COORD6A), `OwnerJsonBody`, `ResearchEndpoints.RequireOwner`.
- Produces (routes under `/v1/assistant`):
  - `POST /orchestrator/runs/{id}/plan/decision` `{decision, plan_version}` → 200 / 409 `stale_plan` / 409 `emergency_stop_active`.
  - `POST /orchestrator/runs/{id}/pause|resume|cancel` → 200 `{run}` / 409 (`journal_broken` on resume with a broken chain).
  - `GET /orchestrator/runs/{id}/journal?after=&limit=` → `{entries:[{seq, node_id, event, data}], chain_ok}`.
  - Body record `PlanDecisionBody(string? Decision, int? PlanVersion)` with `[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory, MemberData(nameof(CommandRoutes))] public async Task Every_command_route_is_401_without_a_token_and_with_a_wrong_one(string method, string path) { }
[Theory, MemberData(nameof(CommandRoutes))] public async Task Every_command_route_is_403_for_a_non_owner_origin(string method, string path) { }
[Fact] public async Task Create_then_approve_then_journal_shows_codes_only_and_chain_ok() { /* body contains "chain_ok":true; no goal title text in journal JSON */ }
[Fact] public async Task Approve_with_a_stale_plan_version_is_409_stale_plan() { }
[Fact] public async Task Pause_resume_cancel_round_trip() { }
[Fact] public async Task Hostile_malformed_decision_json_is_400() { }
[Fact] public async Task Hostile_oversize_decision_is_413() { }
[Fact] public async Task Hostile_unknown_member_and_bad_decision_value_are_400() { /* {"decision":"approve","plan_version":1,"x":1}; {"decision":"maybe",...} */ }
[Fact] public async Task Hostile_repeated_approve_is_409_and_writes_one_plan_approved_row() { }
[Theory, InlineData("r-%00aaaaaaaaaaaaaa"), InlineData("..%2F..%2Fetc")] public async Task Hostile_malformed_ids_on_commands_and_journal_are_400_and_not_echoed(string id) { }
[Fact] public async Task Hostile_journal_limit_and_after_out_of_range_are_clamped_or_400() { /* limit=0 → 1, limit=999 → 200, after=-1 → 400 */ }
```

- [ ] **Step 2: Run to verify red** — build, filter `FullyQualifiedName~CoordinatorRunCommandEndpointTests`. Expected: FAIL (404s).
- [ ] **Step 3: Implement the routes.**
- [ ] **Step 4: Run to verify green** — same filter PASS; `... -Filter "FullyQualifiedName~CoordinatorRunEndpointTests"` PASS.
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Api/Endpoints tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Add owner-only coordinator plan decision, run control and journal routes"
```

---

### Task 8: Verification bridge to the TASK046D verdict (COORD8)

**Cloud:** ID=COORD8, Tipo=sicurezza, DependsOn=COORD6B, COORD7A, TASK046D

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorVerification.cs`
- Create: `src/Ryzhuk.Assistant.Api/Endpoints/CoordinatorVerdictEndpoints.cs`
- Modify: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorReconciler.cs` (tick step 0: settle `to_verify` nodes), `OrchestratorEndpoints.Map` (one line)
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorVerificationTests.cs`, `.../CoordinatorVerdictEndpointTests.cs` (Slow)

**Interfaces:**
- Consumes: TASK046D `Orchestrator.RecordActivityVerdictAsync(string goalId, string activityId, string? runId, string? verdict, ActionOrigin origin, CancellationToken ct)` → `ActivityVerdictResult(string Outcome, string? ActivityStatus)` (`Orchestrator.cs:188` and `:34` in the TASK046D commit; re-locate with `scripts/ref.ps1 RecordActivityVerdictAsync` after merge); verdict values `"accepted"|"rejected"`; success outcome `DelegationOutcomes.Recorded`. Its contract is not changed (spec §6). `CompletionVerifier.Verify(IReadOnlyList<CompletionEvidence>? evidence, IReadOnlySet<string>? acceptedKinds) → CompletionDecision` (`src/Ryzhuk.Assistant.Core/Evals/CompletionVerifier.cs:30`); `OwnerJsonBody`, `ResearchEndpoints.RequireOwner` (COORD7A).
- Produces:
  ```csharp
  public static class CoordinatorVerdicts { Pass="pass", Fail="fail"; static string ToActivityVerdict(string v) /* pass→"accepted", fail→"rejected", else ArgumentException */ }
  public sealed record NodeVerdict(string Event, string Code);   // Event: verdict_pass|verdict_fail|"" (none yet)
  public sealed class CoordinatorVerification(Orchestrator orchestrator, CoordinatorStore store, CoordinatorJournal journal, GoalService goals)
  {
      Task<NodeVerdict> SubmitAsync(string nodeId, string verdict, ActionOrigin origin, CancellationToken ct);
      NodeVerdict Read(CoordinatorNode node, string goalId);   // pass only when the recorded owner verdict is accepted AND CompletionVerifier accepts the evidence
  }
  ```
  Route `POST /orchestrator/nodes/{id}/verdict` `{verdict: pass|fail}`: resolves node → run → goal/activity; maps `pass|fail` to `accepted|rejected`; `runId` = the node's executor run id, i.e. the `Ref` of its latest `node_state {code: run_ref_recorded}` row written at tick step 8 (equivalently the `RunRef` of the outcome its last `step_finished` recorded); no such row → 409 `no_run` and TASK046D is not called. Calls `RecordActivityVerdictAsync(goalId, activityId, runId, mapped, origin, ct)` unchanged; outcome other than `Recorded` → 409 with that outcome code; then runs one `TickAsync` for the node's run. A `verdict_pass` node goes `verified` → `close` → `closed`, which unblocks dependants. Reconciler settle step (tick, after step 0): for each `to_verify` node, `Read` → `verdict_pass` / `verdict_fail` / nothing.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task An_owner_pass_verdict_closes_the_node_and_the_next_node_runs() { /* a1→a2: tick, verdict pass, tick → runner Calls 2 */ }
[Fact] public async Task A_pass_verdict_without_accepted_completion_evidence_stays_to_verify() { }
[Fact] public async Task A_fail_verdict_moves_to_needs_fix_then_the_third_parks() { }
[Theory, InlineData("pass","accepted"), InlineData("fail","rejected")]
public async Task The_verdict_is_forwarded_as_accepted_or_rejected_with_the_node_run_ref(string v, string expected)
{ /* spy on the activity after SubmitAsync: TASK046D recorded verdict == expected for runId == the node's run_ref_recorded Ref */ }
[Fact] public async Task A_node_without_a_recorded_run_ref_is_409_no_run_and_TASK046D_is_not_called() { }
[Fact] public async Task Verdict_route_is_401_without_or_with_a_wrong_token() { }
[Fact] public async Task Hostile_verdict_non_owner_origin_is_403() { }
[Fact] public async Task Hostile_verdict_malformed_json_unknown_member_and_bad_value_are_400() { }
[Fact] public async Task Hostile_verdict_oversize_is_413() { }
[Fact] public async Task Hostile_verdict_duplicate_is_409_and_changes_nothing() { /* second pass after closed → TASK046D non-Recorded outcome → 409 */ }
[Theory, InlineData("n-%00aaaaaaaaaaaaaa"), InlineData("..%2F..%2Fetc")] public async Task Hostile_verdict_malformed_node_id_is_400_and_not_echoed(string id) { }
[Fact] public async Task The_TASK046D_route_still_answers_as_before() { }
```

- [ ] **Step 2: Run to verify red** — build, filter `FullyQualifiedName~CoordinatorVerification|FullyQualifiedName~CoordinatorVerdictEndpointTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the reader, the reconciler settle step (stop active → no `verdict_pass`, per the transition table) and the route.
- [ ] **Step 4: Run to verify green** — same filter PASS; then `... -Filter "FullyQualifiedName~GoalVerdictEndpointTests|FullyQualifiedName~OrchestratorVerdictTests"` (the TASK046D classes) PASS.
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Core/Orchestration/Coordinator src/Ryzhuk.Assistant.Api/Endpoints tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Bridge coordinator verification to the owner verdict"
```

---

### Task 9: Cost ledger, aggregates, overrun notice (COORD9)

**Cloud:** ID=COORD9, Tipo=sicurezza, DependsOn=COORD6B

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorCostLedger.cs`
- Modify: `CoordinatorReconciler.cs` (step 7 inside `UsageScope.Enter(runId)`; step 8 writes the cost row and checks the notice), `ExecutorServiceCollectionExtensions.cs` (one registration)
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorCostLedgerTests.cs`

**Interfaces:**
- Consumes: `StepOutcome` (Task 4); `UsageScope.Enter(string subjectId)` (`UsageGuard.cs:27`); table `budget_usage(day, mission_id, source, tokens_in, tokens_out, cents, created_at)`; `ICoordinatorCards.Notify`.
- Produces:
  ```csharp
  public static class CostSources { ProviderReported="provider_reported", Estimated="estimated" }
  public static class CostGroups { Run="run", Executor="executor", Category="category", Node="node", Day="day" }
  public sealed record CoordinatorCostRow(string RunId, string NodeId, string Executor, string Family, string ModelId, string Kind, long InputTokens, long OutputTokens, long Cents, long? EstimatedCents, string Source, DateOnly Day);
  public sealed record CostQuery(string? RunId, DateOnly? Day, string Group, int Days);   // Days 7 or 30 for the panel, 1..90
  public sealed record CostAggregate(string Key, long Cents, int Steps, long P50Cents, long P90Cents, long EstimateErrorCents, long WasteCents);
  public sealed class CoordinatorCostLedger(AssistantDataPaths paths, TimeProvider time)
  {
      void Record(CoordinatorCostRow row);
      IReadOnlyList<CostAggregate> Aggregate(CostQuery query);   // empty list = no data
      long RunCents(string runId);
      long? RunEstimateCents(string runId);                      // sum of EstimatedCents, null when none
  }
  ```

Decision recorded here: booking into `/budget/usage` already happens in `BudgetService.RecordUsage` (`src/Ryzhuk.Assistant.Core/Budget/BudgetService.cs:295`, `missionId ?? UsageScope.Current`). The coordinator therefore enters `UsageScope.Enter(runId)` around `runner.RunAsync` and never calls `UsageGuard.Record` itself (calling it would book the spend twice). Cost row rules: one row when the step reached the executor (`Event` ≠ `not_started`), written at tick step 8 or, for a pending (`needs_owner`) step, at the COORD5B settle (one row per idemKey, never both); `Source = provider_reported` with `Cents = ReportedCents` when non-null, else `estimated` with `Cents = EstimatedCents ?? 0` (COORD9 only — COORD11 replaces this with the node's escrow reservation, so unknown spend is never booked as 0 once a limit is set). Gap (COORD4): a deferred executor's own `budget_usage` row is booked outside `UsageScope` (`ExecutionService.Deferred.cs:243`) and therefore not under the run id; the booking test below covers synchronous executors. `Kind` = node kind (the "category"). Waste = cents of nodes now in `parked|rejected|failed|cancelled`. Notice: after each row, when `RunEstimateCents` is set and `RunCents > 1.5 × estimate` and no `notice {code: spend_over_estimate}` row exists for the run, journal it and `cards.Notify(spend_over_estimate, runId)`; the run keeps going (no limit).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task A_paid_step_writes_one_coord_cost_row_with_its_source() { }
[Fact] public async Task The_spend_is_booked_once_in_budget_usage_under_the_run_id()
{ /* real Orchestrator over `new ExecutorRig(withUsage: true)` (tests/Ryzhuk.Assistant.Tests/Executors/ExecutorTestSupport.cs:180) with a paid synchronous fake executor; after Tick: SELECT COUNT(*), SUM(cents) FROM budget_usage WHERE mission_id=$run → (1, row.Cents) */ }
[Fact] public async Task A_settled_pending_step_writes_exactly_one_cost_row() { /* needs_owner at step 8 → no row; COORD5B settle step_succeeded → one row */ }
[Fact] public async Task A_null_reported_cost_is_stored_as_estimated() { }
[Fact] public async Task Not_started_writes_no_cost_row() { }
[Fact] public void Aggregate_by_executor_and_day_returns_cents_p50_p90_and_waste() { /* fixed rows: 10,20,30,40,100 → P50 30, P90 100 (nearest-rank) */ }
[Fact] public void Aggregate_with_no_rows_is_empty() { }
[Fact] public async Task With_no_limit_a_run_far_above_its_estimate_keeps_running_and_posts_one_notice()
{ /* estimate 100, steps of 120 each, two nodes: both delegated (Calls 2), Notify called once, journal notice spend_over_estimate once */ }
```

- [ ] **Step 2: Run to verify red** — build, filter `FullyQualifiedName~CoordinatorCostLedgerTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the ledger (`coord_cost` columns as spec §4.2 plus `kind`), the reconciler changes and the registration. Percentiles: nearest-rank on sorted cents.
- [ ] **Step 4: Run to verify green** — same filter PASS; `... -Filter "FullyQualifiedName~CoordinatorReconcilerTests"` PASS.
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Core/Orchestration/Coordinator src/Ryzhuk.Assistant.Core/Executors/ExecutorServiceCollectionExtensions.cs tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Measure coordinator step costs and flag estimate overruns"
```

---

### Task 10: Coordinator settings in UsageGuard (COORD10)

**Cloud:** ID=COORD10, Tipo=sicurezza, DependsOn=none

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Budget/UsageGuard.cs` (new records near `UsageCaps` at :15, methods after `SetCaps` at :91, table in `EnsureSchema` at :433)
- Test: `tests/Ryzhuk.Assistant.Tests/Budget/UsageGuardCoordinatorLimitsTests.cs`

**Interfaces:**
- Consumes: the `SetCaps` pattern (owner check → `BudgetForbiddenException` + audit deny; range check → `BudgetValidationException`; upsert under `lock (_gate)`; audit allow), `BudgetMoney.MaxCents`.
- Produces:
  ```csharp
  public sealed record CoordinatorLimits(long? RunCents, long? NodeCents, long? DayCents, int ExplorePercent, bool MergeRequiresOwner)
  { public static readonly CoordinatorLimits Default = new(null, null, null, 10, false); }
  public sealed record CoordinatorLimitsRead(CoordinatorLimits? Limits, bool Readable);   // Readable=false → Limits null → no assignment
  // in UsageGuard:
  public CoordinatorLimitsRead GetCoordinatorLimits();
  public void SetCoordinatorLimits(CoordinatorLimits limits, ActionOrigin origin, string correlationId);   // audit action "budget.coordinator_limits"
  ```
  Table `budget_coord_limits(id INTEGER PRIMARY KEY CHECK (id = 1), run_cents INTEGER, node_cents INTEGER, day_cents INTEGER, explore_pct INTEGER NOT NULL, merge_requires_owner INTEGER NOT NULL)`. No row → `Default`, readable. A row whose value has the wrong storage type (`typeof()` not `integer`/`null`), is negative, above `BudgetMoney.MaxCents`, `explore_pct` outside 0..100 or `merge_requires_owner` not 0/1 → `Readable=false`; a read exception → `Readable=false`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void With_no_row_the_limits_are_null_explore_10_merge_off_and_readable()
{ var r = _guard.GetCoordinatorLimits(); Assert.True(r.Readable); Assert.Equal(CoordinatorLimits.Default, r.Limits); }
[Fact] public void An_explicit_null_limit_reads_back_as_unlimited_and_readable() { /* Set(new(null,null,null,10,false)) → Readable true, RunCents null */ }
[Fact] public void A_corrupt_row_reads_as_unreadable_not_as_unlimited()
{ Exec("INSERT INTO budget_coord_limits VALUES (1, 'abc', NULL, NULL, 10, 0)"); var r = _guard.GetCoordinatorLimits(); Assert.False(r.Readable); Assert.Null(r.Limits); }
[Theory, InlineData(-1), InlineData(101)] public void Explore_percent_outside_0_100_is_a_validation_error(int pct) { }
[Fact] public void A_negative_or_too_large_cent_value_is_a_validation_error() { }
[Theory, MemberData(nameof(NonOwnerOrigins))] public void A_non_owner_cannot_set_and_the_deny_is_audited(ActionOrigin o) { /* BudgetForbiddenException; audit action prefix "budget.coordinator_limits" outcome deny */ }
[Fact] public void Setting_does_not_touch_usage_caps_or_model_caps() { /* GetCaps and GetModelCaps unchanged */ }
```

- [ ] **Step 2: Run to verify red** — build, filter `FullyQualifiedName~UsageGuardCoordinatorLimitsTests`. Expected: FAIL.
- [ ] **Step 3: Implement** in `UsageGuard`.
- [ ] **Step 4: Run to verify green** — same filter PASS; then `... -Filter "FullyQualifiedName~UsageGuardTests"` PASS.
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Core/Budget/UsageGuard.cs tests/Ryzhuk.Assistant.Tests/Budget/UsageGuardCoordinatorLimitsTests.cs
git commit -m "Add owner-set coordinator limits with fail-closed reads"
```

---

### Task 11: Escrow, limit reached, concurrency (COORD11)

**Cloud:** ID=COORD11, Tipo=sicurezza, DependsOn=COORD9, COORD10

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Orchestration/Coordinator/CoordinatorEscrow.cs`
- Modify: `CoordinatorReconciler.cs` (reserve between tick steps 4 and 5; settle in step 8 and in the COORD5B pending settle; the cost row for a null `ReportedCents` takes the cents `Settle` returned), `ExecutorServiceCollectionExtensions.cs` (one registration)
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorEscrowTests.cs`

**Interfaces:**
- Consumes: `UsageGuard.GetCoordinatorLimits()` (Task 10), `CoordinatorCostLedger` (Task 9), `coord_run.spent_cents/reserved_cents`, `coord_slot.reserved_cents`.
- Produces:
  ```csharp
  public static class EscrowCodes { Allowed="allowed", LimitReached="limit_reached", SettingsUnreadable="settings_unreadable" }
  public sealed record EscrowDecision(string Code, long ReservedCents, string? Limit);   // Limit: run|node|day when reached
  public sealed class CoordinatorEscrow(AssistantDataPaths paths, UsageGuard usage, TimeProvider time)
  {
      EscrowDecision TryReserve(string runId, string nodeId, long? estimateCents);
      long Settle(string runId, string nodeId, long? actualCents);  // reserved -= reservation; spent += actualCents ?? reservation; returns the booked cents
  }
  ```
  Rules (spec §4.7): unreadable settings → `settings_unreadable`, nothing reserved. All limits null → `allowed`, reservation `estimateCents ?? 0` (measure only, never refuses). A set limit: first compute `headroom = limit − spent − reserved` for each set limit (run, node = node's settled cents, day = sum over `coord_cost` of the day + all reservations); **any `headroom <= 0` → `limit_reached`**, whatever the estimate (a null estimate never turns a zero headroom into a zero reservation that passes). Then reservation = `estimateCents` when known, else the smallest headroom (worst-case escrow, so concurrent assignments cannot overshoot); refuse when `reservation > headroom` for any set limit. Check and write in one `BEGIN IMMEDIATE` transaction. `Settle` with `actualCents == null` (spend unknown) books the full reservation as spent — never `EstimatedCents ?? 0` — and the COORD9 cost row for that step uses the same booked cents with `Source = estimated`.
  Reconciler: `settings_unreadable` → journal `settings_unreadable` once per run, no assignment, run stays `active` (tick code `blocked`); `limit_reached` → run `limit_reached` → `paused` + card "Limite raggiunto: alzare?". A new limit applies from the next `TryReserve` (spec §4.7).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task Concurrent_reservations_never_exceed_a_set_run_limit()
{ /* run limit 100 cents; 16 parallel Task.Run(() => TryReserve(run, node_i, 30)) → Allowed count 3, sum of ReservedCents <= 100 */ }
[Fact] public async Task Concurrent_reservations_with_no_estimate_serialize_through_worst_case_escrow() { /* estimate null, limit 100 → exactly 1 allowed until Settle */ }
[Fact] public void With_all_limits_null_reserve_always_allows() { }
[Fact] public void Corrupt_settings_mean_no_assignment() { /* raw corrupt row → settings_unreadable; reconciler Tick → Calls 0, journal settings_unreadable */ }
[Fact] public void Explicit_null_settings_mean_unlimited() { /* Set(null...) → Tick delegates */ }
[Fact] public async Task Reaching_the_limit_pauses_the_run_and_raises_the_limit_card() { /* limit 50, step costs 60 → second Tick: run paused, card limit_reached, Calls 1 */ }
[Fact] public void Settle_releases_the_reservation_and_adds_the_actual_spend() { }
[Fact] public void Zero_headroom_with_a_set_limit_refuses_even_without_an_estimate()
{ /* run limit 100; reserve 100 (estimate 100) and Settle(100); TryReserve(run, n2, null) → Code limit_reached, ReservedCents 0, Limit "run"; same with estimate 0 */ }
[Fact] public void Settle_with_unknown_spend_books_the_reservation_not_zero()
{ /* run limit 100, estimate null → reservation 100; Assert.Equal(100, Settle(run, n1, null)); coord_run.spent_cents == 100; cost row Cents 100 Source estimated; next TryReserve → limit_reached */ }
[Fact] public void A_raised_limit_takes_effect_on_the_next_reservation() { }
```

- [ ] **Step 2: Run to verify red** — build, filter `FullyQualifiedName~CoordinatorEscrowTests`. Expected: FAIL.
- [ ] **Step 3: Implement** escrow and the reconciler wiring.
- [ ] **Step 4: Run to verify green** — same filter PASS; `... -Filter "FullyQualifiedName~Orchestration.Coordinator"` PASS.
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Core/Orchestration/Coordinator src/Ryzhuk.Assistant.Core/Executors/ExecutorServiceCollectionExtensions.cs tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Enforce optional coordinator limits with escrow"
```

---

### Task 12A: Route — costs (COORD12A)

**Cloud:** ID=COORD12A, Tipo=sicurezza, DependsOn=COORD7A, COORD9

**Files:**
- Create: `src/Ryzhuk.Assistant.Api/Endpoints/CoordinatorCostEndpoints.cs`
- Modify: `OrchestratorEndpoints.Map` (one line)
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorCostEndpointTests.cs` (Slow, `CoordinatorHost` from COORD7A)

**Interfaces:**
- Consumes: `ResearchEndpoints.RequireOwner` (COORD7A), `CoordinatorCostLedger.Aggregate` (COORD9).
- Produces:
  - `GET /orchestrator/costs?run=&day=&group=run|executor|category|node|day&days=7|30` → `{status:"ok", rows:[{key, eur, steps, p50_eur, p90_eur, estimate_error_eur, waste_eur}]}`, or `{status:"non disponibile", rows:[]}` with no data. Bad `group`/`days`/`run`/`day` → 400 without echo.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task Costs_with_no_data_say_non_disponibile() { }
[Fact] public async Task Costs_by_executor_return_eur_aggregates() { }
[Fact] public async Task Costs_route_is_401_without_or_with_a_wrong_token() { }
[Fact] public async Task Hostile_costs_non_owner_origin_is_403() { }
[Fact] public async Task Hostile_bad_group_and_days_are_400() { /* group=bogus; days=8; days=abc */ }
[Fact] public async Task Hostile_control_chars_and_very_long_run_are_400_and_not_echoed() { /* run=r-%00...; 5 000 chars */ }
[Fact] public async Task Hostile_repeated_get_returns_the_same_rows() { }
```

- [ ] **Step 2: Run to verify red** — build, filter `FullyQualifiedName~CoordinatorCostEndpointTests`. Expected: FAIL.
- [ ] **Step 3: Implement the route.**
- [ ] **Step 4: Run to verify green** — same filter PASS; `... -Filter "FullyQualifiedName~CoordinatorRunEndpointTests"` PASS.
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Api/Endpoints tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Add coordinator costs route"
```

---

### Task 12B: Routes — settings (COORD12B)

**Cloud:** ID=COORD12B, Tipo=sicurezza, DependsOn=COORD7A, COORD10

**Files:**
- Create: `src/Ryzhuk.Assistant.Api/Endpoints/CoordinatorSettingsEndpoints.cs`
- Modify: `OrchestratorEndpoints.Map` (one line)
- Test: `tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator/CoordinatorSettingsEndpointTests.cs` (Slow, `CoordinatorHost` from COORD7A)

**Interfaces:**
- Consumes: `OwnerJsonBody`, `ResearchEndpoints.RequireOwner` (COORD7A), `UsageGuard.Get/SetCoordinatorLimits` (COORD10).
- Produces:
  - `GET /orchestrator/settings` → `{readable, coord_run_eur, coord_node_eur, coord_day_eur, coord_explore_pct, coord_merge_requires_owner}` (EUR = cents/100, null = no limit); unreadable → 200 `{readable:false}` and the fields null.
  - `PUT /orchestrator/settings` with all five fields **required** (strict JSON; a missing member → 400 and nothing changes; an explicit `null` money field clears that limit; each money field ≥ 0, ≤ `BudgetMoney.MaxCents`/100, at most 2 decimals; `coord_explore_pct` and `coord_merge_requires_owner` non-null) → 200 with the effective values read back; `BudgetValidationException` → 400; `BudgetForbiddenException` → 403. Required, not "missing = keep", because `decimal?` cannot tell a missing member from an explicit null, and the panel always sends all five.
  - Body record `CoordinatorSettingsBody([property: JsonRequired] decimal? CoordRunEur, [property: JsonRequired] decimal? CoordNodeEur, [property: JsonRequired] decimal? CoordDayEur, [property: JsonRequired] int? CoordExplorePct, [property: JsonRequired] bool? CoordMergeRequiresOwner)`, unmapped members disallowed.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task Settings_default_are_null_limits_explore_10_merge_off() { }
[Fact] public async Task Put_then_get_returns_the_effective_values_and_null_clears_a_limit() { }
[Fact] public async Task Hostile_put_missing_a_money_field_is_400_and_changes_nothing()
{ /* PUT all five with run 5.00; PUT without coord_node_eur → 400; GET → coord_run_eur 5.00 unchanged */ }
[Fact] public async Task Put_does_not_change_budget_usage_caps() { /* GET /budget/usage caps unchanged */ }
[Fact] public async Task Corrupt_settings_read_as_readable_false() { }
[Theory, MemberData(nameof(Routes))] public async Task Routes_are_401_without_or_with_a_wrong_token(string m, string p) { }
[Fact] public async Task Hostile_non_owner_origin_put_is_403() { }
[Fact] public async Task Hostile_malformed_and_unknown_member_are_400() { }
[Fact] public async Task Hostile_oversize_is_413() { }
[Fact] public async Task Hostile_negative_three_decimals_and_huge_values_are_400() { }
[Fact] public async Task Hostile_repeated_put_is_idempotent() { }
[Fact] public async Task Hostile_control_chars_in_a_string_field_are_400_and_not_echoed() { /* "coord_run_eur":"1\u0000" */ }
```

- [ ] **Step 2: Run to verify red** — build, filter `FullyQualifiedName~CoordinatorSettingsEndpointTests`. Expected: FAIL.
- [ ] **Step 3: Implement the routes.**
- [ ] **Step 4: Run to verify green** — same filter PASS; `... -Filter "FullyQualifiedName~CoordinatorRunEndpointTests"` PASS.
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Api/Endpoints tests/Ryzhuk.Assistant.Tests/Orchestration/Coordinator
git commit -m "Add coordinator settings routes"
```

---

### Task 13: Panel "Impostazioni coordinatore" (COORD13)

**Cloud:** ID=COORD13, Tipo=sicurezza, DependsOn=COORD12A, COORD12B

`Tipo=sicurezza`: `BudgetPanel.cs` matches the `Budget` token of `security-dirs` in `docs/process/SECURITY-PATHS.txt:15`, so `scripts/pick-reviewer.ps1` routes it to the security reviewer anyway.

**Files:**
- Modify: `src/Ryzhuk.Assistant.Api/Panels/BudgetPanel.cs` (new section after the usage/model caps form, `budCall` at :139 and the caps save at :198 as pattern)
- Modify: `src/Ryzhuk.Assistant.Api/Panels/OrchestratorPanel.cs` (one link "Impostazioni coordinatore" to the budget section)
- Test: `tests/Ryzhuk.Assistant.Tests/Panel/BudgetPanelCoordinatorTests.cs`

**Interfaces:**
- Consumes: `GET`/`PUT /orchestrator/settings` (COORD12B; the PUT always sends all five fields), `GET /orchestrator/costs?group=...&days=7|30` (COORD12A).
- Produces: section `#budget .bud-coord` with:
  1. Numeric inputs `coord_run_eur`, `coord_node_eur`, `coord_day_eur` (empty by default, placeholder and hint "nessun limite — solo misura") and `coord_explore_pct` (shows 10).
  2. Checkbox "Il merge in main richiede la mia carta", unchecked by default.
  3. Measured-costs table with a 7/30 days switch and group per run, executor × category and node: EUR, p50, p90, estimate error, waste; "non disponibile" when the route says so.
  4. "Salva" → `PUT /orchestrator/settings`, then renders the values the response returns; `readable:false` shows "Impostazioni illeggibili: nessuna assegnazione finché non le salvi di nuovo."
  All server text through `createElement`/`textContent` only, no inline handler, no browser dialog, CSS scoped under `#budget` (rules in the `BudgetPanel` summary at :3-10).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Script_reads_and_saves_coordinator_settings()
{ Assert.Contains("\"/orchestrator/settings\"", BudgetPanel.Script, StringComparison.Ordinal);
  Assert.Contains("bud-coord", BudgetPanel.Script, StringComparison.Ordinal);          // tokens that exist only in the new section
  Assert.Contains("coord_merge_requires_owner", BudgetPanel.Script, StringComparison.Ordinal); }   // ("PUT" alone already exists in the caps save)
[Fact] public void Save_sends_all_five_fields() { foreach (var f in new[]{"coord_run_eur","coord_node_eur","coord_day_eur","coord_explore_pct","coord_merge_requires_owner"}) Assert.Contains(f, BudgetPanel.Script, StringComparison.Ordinal); }
[Fact] public void Empty_limits_say_nessun_limite_solo_misura() => Assert.Contains("nessun limite — solo misura", BudgetPanel.Script, StringComparison.Ordinal);
[Fact] public void Merge_toggle_has_the_spec_label() => Assert.Contains("Il merge in main richiede la mia carta", BudgetPanel.Script, StringComparison.Ordinal);
[Fact] public void Costs_table_asks_for_7_and_30_days() { }
[Theory, InlineData("innerHTML"), InlineData("outerHTML"), InlineData("insertAdjacentHTML"), InlineData("onclick="), InlineData("confirm("), InlineData("alert(")]
public void Section_uses_no_markup_sinks_or_dialogs(string forbidden) => Assert.DoesNotContain(forbidden, BudgetPanel.Script, StringComparison.Ordinal);
[Fact] public void Orchestrator_panel_links_to_the_settings() { }
```

- [ ] **Step 2: Run to verify red** — build, filter `FullyQualifiedName~BudgetPanelCoordinatorTests`. Expected: FAIL.
- [ ] **Step 3: Implement the section.**
- [ ] **Step 4: Run to verify green** — same filter PASS; `... -Filter "FullyQualifiedName~DashboardEndpointsTests|FullyQualifiedName~OrchestratorPanelTests"` PASS. **Local-only (not in the cloud run):** `powershell -NoProfile -File scripts/smoke-panel.ps1` prints PASS — it drives a real browser and host on Windows; the coordinator runs it after merge with temp `RYZHUK_ASSISTANT_DATA`/`_PORT`/`_MISSIONS_DIR`, unless the script is shown to run headless on Linux, in which case the cloud run executes it.
- [ ] **Step 5: Commit**

```bash
git add src/Ryzhuk.Assistant.Api/Panels tests/Ryzhuk.Assistant.Tests/Panel/BudgetPanelCoordinatorTests.cs
git commit -m "Add coordinator settings and measured costs to the budget panel"
```

---

## Coverage map (spec §5)

| Spec criterion | Task |
|---|---|
| F1.1 `POST /orchestrator/runs` builds run + nodes; cycle → 409 | COORD1, COORD2, COORD6A, COORD7A |
| F1.2 append-only journal; tampered chain at startup pauses the run | COORD3, COORD5B |
| F1.3 crash between `step_started` and `step_finished`: no second call, `unknown_state` + card | COORD4, COORD5A, COORD5B |
| F1.4 stop: no forward transition, pause works (table test on `Next`) | COORD2, COORD5A, COORD6A |
| F1.5 pause/resume/cancel/journal owner-only, malformed ids not echoed | COORD7A, COORD7B |
| F1 verification = TASK046D verdict + `CompletionVerifier` | COORD8 |
| F2.1 `coord_cost` + booking under the run id, source stored | COORD9 (synchronous executors; deferred-spend gap stated in COORD4) |
| F2.2 `GET /orchestrator/costs` aggregates / "non disponibile" | COORD9, COORD12A |
| F2.3 null limits: run continues, notice | COORD9 |
| F2.4 escrow, concurrency, limit → pause + card | COORD11 |
| F2.5 corrupt ≠ null (two tests) | COORD10, COORD11, COORD12B |
| F2.6 panel section + tests + smoke | COORD13 (smoke local-only) |

Out of this plan (later phases): `coord_evidence`, `coord_review`, `coord_lesson`, scorecard, `GET /orchestrator/nodes/{id}/evidence`, proposals, slots/scorecard routes, the Orchestratore run cards with wave bar (F3–F8). Also out of F1/F2, stated so nobody assumes them: the DEC-040 confidential-local check (a confidential goal is not kept off non-local executors by the coordinator; F1 classification is always `internal`); lease heartbeat and the stall counter (spec §4.4/§4.9: the slot lease only expires, `heartbeat_at` stays unwritten); waves and `wave_closed` checkpoints (F1 runs one node at a time); `plan_version > 1` (no `ChangeProposal`, the version stays 1 and `StalePlan` only guards a client sending another number); the §4.5 approve-plan card content beyond ids/worst risk/version (see COORD4).

## Review fixes 2026-10-31

Independent review APPROVE_WITH_FIXES (no HIGH); every finding applied:
- M1: cards open with `OwnerRequestActors.Assistant` (COORD4 card copy; test `Cards_are_opened_with_the_assistant_actor`).
- M2: escrow refuses any `headroom <= 0` with a set limit; `Settle(long? actualCents)` books unknown spend at the reservation; COORD9 rule points to it (COORD11 rules, COORD9 cost rules; tests `Zero_headroom_with_a_set_limit_refuses_even_without_an_estimate`, `Settle_with_unknown_spend_books_the_reservation_not_zero`).
- M3: only `EmergencyStop` → `not_started`; `Conflict` → `step_failed`/`conflict`, parks once (COORD4 mapping; COORD5A test `A_conflict_parks_the_node_once_and_the_journal_does_not_grow_across_ticks`).
- M4: `Submitted` → `needs_owner` with `RunRef`; `ICoordinatorStepRunner.ResultAsync` over `ExecutionService.GetResult`; tick step 0 settles `awaiting_owner` nodes (COORD4, COORD5B); deferred-spend booking gap stated (COORD4, COORD9, coverage map).
- M5: seam `internal Action? AfterStepStarted` on the reconciler; tests call internal `CapabilityEmergencyStop.Engage()` via `InternalsVisibleTo` (COORD5A Interfaces and Review Focus 4 test).
- M6: partial unique index `coord_run_live_goal`, `CreateRun` returns null; parallel tests in COORD1 and COORD6A; `Create` has no read-then-insert check.
- M7: `step_started` is written before the node update; recovery closes an open step on a non-running node as `not_started` and re-applies a stored outcome for a running node (COORD5A step 5, COORD5B rules and two crash-window tests).
- M8: COORD2 DependsOn=COORD1, no duplicated constants; start-now set COORD1, COORD3, COORD4, COORD10 (DAG, COORD2 Interfaces).
- M9: COORD13 Tipo=sicurezza (Budget token in SECURITY-PATHS.txt:15).
- M10: COORD8 maps pass|fail → accepted|rejected and passes the node's recorded executor run ref as `runId` to `RecordActivityVerdictAsync`; `no_run` 409 when absent.
- M11: COORD6 → COORD6A (service, base DI) | COORD6B (hosted + DI); COORD7 → COORD7A (helpers + create/list/get) | COORD7B (decision/pause/resume/cancel/journal); COORD12 checked and split → COORD12A (costs) | COORD12B (settings); COORD5 also split → COORD5A (tick) | COORD5B (recovery + pending settle) to stay under ~450 lines after M3/M4/M5/M7; DAG, shared-file order, dependencies and coverage map updated.
- L1: COORD7A reuses `ResearchEndpoints.RequireOwner` (ResearchEndpoints.cs:244) and DependsOn TASK046D (it moves the body reader out of `GoalsEndpoints.cs`, which TASK046D edits).
- L2: COORD3 `Verify` fails on zero rows; test `Deleting_every_row_and_the_head_of_an_existing_run_fails_verify`; COORD6A Resume uses `journal.Verify(runId).Ok` (test `Resume_with_a_broken_chain_is_refused_journal_broken`).
- L3: COORD6B uses a copy of the private `ManualTimeProvider` pattern (RecoveryHostedServiceTests.cs:76) as `CoordinatorClock`; COORD9 uses `new ExecutorRig(withUsage: true)` (ExecutorTestSupport.cs:180).
- L4: panel tests assert `bud-coord` and the five field names; smoke-panel marked local-only (COORD13).
- L5: approve_plan card resolved via `MarkDone` on API approve/reject (`ICoordinatorCards.Resolve`, COORD4/COORD6A); missing §4.5 content listed as an F1 deviation (COORD4).
- L6: PUT settings requires all five fields (`JsonRequired`); missing → 400, nothing changes (COORD12B test `Hostile_put_missing_a_money_field_is_400_and_changes_nothing`).
- L7: out-of-scope list extended with DEC-040 confidential-local check, lease heartbeat/stall, waves, `plan_version > 1`.
