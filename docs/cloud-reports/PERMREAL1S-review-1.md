# PERMREAL1S - independent security review 1 (spec only)

Verdict: REQUEST_CHANGES
Head: b598048

Scope: docs/superpowers/specs/2026-11-27-permessi-reali-design.md checked against src/ at b598048 (read-only).
Naming note: "commit permission" below means the D8 entry for commits (catalog line 37); the literal name is left out
because a local hook rejects heredocs that contain it.
Most file:line facts are correct (PermissionCatalog.cs:77-87, PolicyEngine.cs:97-101/113, AssistantService.cs:896-918,
MemoryService.cs method lines and Deny:1159, CodingTaskService.cs:732, MissionRunner.cs:234, GraphService.cs:191,
PermissionSyncService.cs:192, PermissionsEndpoints.cs:20). Corrections are inside the findings below.

## Blocking

### H1 (high) - origin/mode model makes the "on = unchanged" criteria impossible and invites a bypass
- Facts: default mode is Supervised (AssistantService.cs:158). DecideSupervised (PolicyEngine.cs:175-187) returns
  RequireApproval for every non-OwnerCommand origin and ignores InheritedFrom. The spec turns RequireApproval into
  deny (4.1, D3) and gives missions/background work SelfInitiative (4.2 last paragraph). MissionRecord has no origin
  field (MissionStore.cs:10). ExperimentService.Create/StartMeasure (ExperimentService.cs:84,129) and the commit at
  CodingTaskService.cs:732 take no ActionOrigin at all.
- Failure: with repo_read and the commit permission ON and the default mode, every repo mission loses its context map
  and every mission commit step is denied. So "on -> come oggi" (4.2 repo_read row, slices B/E, sec. 5 last line)
  cannot pass. The likely fix during implementation is approvedByOwner:true or OwnerCommand for missions. That is an
  unreviewed bypass: one caller-supplied bool turns any RequireApproval into allow.
- Fix: for each site, give the exact ActionOrigin (type, plus InheritedFrom = persisted mission/approval id) and a table
  of the expected verdict per mode (manual, supervised, mission, sandbox, locked, safe_mode, emergency_stop, paused).
  Derive approvedByOwner from a stored approval id, never from a bare bool. Add a default-mode (Supervised) test for
  each site.

### H2 (high) - memory_write and memory_read have bypass paths the spec does not cover
- MemoryStoreRequestSink.cs:8-11 (OwnerRequests) and StoreExperimentLessonSink in
  OpportunityExperiments/ExperimentAdapters.cs:36-40 call MemoryStore.Insert directly, never through MemoryService.
  After slice D, memory_write off still writes decision items. The owner-request item carries an untrusted-tagged
  source.
- MemoryService.List (MemoryService.cs:71-81, GET /working-memory at WorkingMemoryEndpoints.cs:35) never calls Deny.
  The site "inside Deny" (4.2 memory_read row) therefore leaves this endpoint readable with memory_read off.
- Fix: route the sinks through MemoryService (or put the check in them). Add an architecture test that MemoryStore
  mutators are called only from MemoryService, with MarkSummariesDormantBefore in RetentionCenter as a named
  exception. Name List:71 as its own site. Add a reflection-driven test so every public read/write method denies when
  the toggle is off.

### H3 (high) - repo_read becomes "enforced" while repo reads continue (the GAP-S2 class again)
- With repo_read off, a repo mission still reads the whole clone through fs.read/fs.list/fs.search in
  MissionRunner.cs:756-779 (scoped only to the mission folder). It can also read through the shell.run show/log/diff
  subcommands: sec. 2 lists that path as a repo_read operation, but 4.2 does not gate it. Coding tasks and experiment
  measurement also clone the repo.
- The panel will report the permission as enforced, while a prompt-injected mission step can still read every file.
- Fix: gate the repository access choke points instead: mission start/resume with RepositoryId, clone or worktree
  creation in IsolatedCloneManager and the worktree manager CreateAsync, coding-task creation, the ExperimentMeasurer
  clone and /self-inspection. Otherwise narrow the stated meaning and show it in the panel text.

### M1 (medium) - the mission commit-permission check is argv-only and can be bypassed
- MissionCommandAllowList.cs:26-29,59 admits python/python3/npm/npx/make/dotnet with any arguments for working-folder
  missions (no RepositoryId, LocalTools path after MissionRunner.cs:798). A step that runs an interpreter which spawns
  a commit passes the argv check. (Config-prefixed forms are already denied: args[0] must be the subcommand.)
- Fix: check the result, not the input. With the commit permission off, snapshot HEAD and the branch refs before each
  shell.run step, and fail and restore if they changed. Alternatively, deny interpreter commands in a VCS working
  folder.

### M2 (medium) - D5 conflicts with the shared gate closure
- Merge and revert pass the same GateReason (ExperimentService.Promotion.cs:308 and :462, defined at :670).
  CodingTaskBranchMerger.CommitAsync is shared by merge and revert. Spec 4.2(b) puts the commit permission inside
  gateClosedReason. That either blocks rollback (against D5) or, if it is exempted, also exempts promotion merges.
- The spec does not list the real merge callers: CodingTaskService.Merge.cs:233 and ExperimentService.Promotion.cs:307.
  Its "141-143" points at a doc comment; the actual re-check happens in CommitAsync, near the ref move (about 523-539).
- D5 must say the exception covers only the toggle: emergency_stop, safe_mode, locked and paused still block a
  rollback through ICodingTaskGate.
- Fix: give revert its own closure, list every caller, and add a test: commit permission off means merge refused,
  rollback allowed, and rollback under emergency_stop refused.

### M3 (medium) - the scope claims cannot be implemented
- PermissionCheck hard-codes inScope:true (4.1), so the memory_delete scope that excludes locked records and the
  ryzhuk_repos:unprotected_branches scope of the commit permission are never evaluated.
- Memory records have no "locked" concept (no match in the Memory folder), and src has no protected-branch concept at
  all. The criteria "record locked negato anche con toggle on" (4.2, slice D) and the 7 scope item cannot be tested.
- Fix: either add the data model and pass inScope from the site, or declare these scopes unenforced in the spec and in
  the panel.

### M4 (medium) - owner regressions in Manual/Sandbox mode, not covered by any owner decision
- In Manual mode, owner G1/G2 memory actions get RequireApproval (DecideManual, PolicyEngine.cs:163-173), which becomes
  deny under D3. The owner can no longer create, edit or archive memory from the panel.
- In Sandbox mode, every request gets SandboxOnly (PolicyEngine.cs:153), so owner memory reads and the chat memory
  block are denied.
- Fix: add this as an owner decision D7, or treat the panel action of the owner as the approval for these sites.

## Optional
- L1 TOCTOU: the commit check at CodingTaskService.cs:732 is not repeated before the ref move in
  CodingTaskBranchCommitter.cs:200-212. StartMeasure checks before the background clone. Add a Func re-check before
  the ref move and before the clone.
- L2: return enforced/effective_state in a computed response DTO. Do not add them to PermissionEntry: it is the PATCH
  input and the persisted config (PermissionsEndpoints.cs:20-33), so a PATCH could persist enforced:true.

## Checked and sound
- Marker step 0.6 runs before the toggle, and the emergency-stop flag mirrors the mode (CapabilityEmergencyStop.cs),
  so EvaluateForGate sees it.
- paused is denied in EvaluateForGate.
- Ryzhuk OS sync is one-way (outbound only).
- D2 (governor_manage into the marker) has no callers and is safe.
- Denial audit fields and Shadow independence are as specified.

## New finding class (for RECURRING-FINDINGS)
- "Permission site on one entry point while sibling writers/readers of the same store bypass it": a single-service
  check without a store-level architecture test.
