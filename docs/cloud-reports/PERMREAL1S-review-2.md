# PERMREAL1S - independent security review 2 (spec rev 2 only)

Verdict: REQUEST_CHANGES
Head: 17134f0

Scope: docs/superpowers/specs/2026-11-27-permessi-reali-design.md rev 2 (sec. 4-7) checked against src/ at 17134f0 (read-only).
Naming notes:
- "commit permission" = the D8 entry at PermissionCatalog.cs:37.
- "VCS" stands for the version-control tool.
- Both literals are left out because the local heredoc hook rejects them.

## Status of review 1 findings
- H1 resolved: sec. 4.1 precondition skips the per-origin table, IPermissionCheck has no caller-set approval flag (sec. 8).
- H2 resolved: both sinks (MemoryStoreRequestSink.cs:11, ExperimentAdapters.cs:39) are routed through MemoryService, List:71 is a
  named site, per-method read test. Remaining test-breadth gap is L2 below.
- H3 partly resolved: IsolatedCloneManager.CreateAsync:51 / CreateAtCommitAsync:273 are the only clone points in src (callers
  MissionService.cs:140, CodingTaskRunner.cs:287, ExperimentMeasurer.cs:91 and :196 via the factory), so new work is covered.
  Missions that already exist are not: see N2.
- M1 not resolved: see N1.
- M2 resolved: the only forward-merge callers are CodingTaskService.Merge.cs:233 and ExperimentService.Promotion.cs:307; revert
  goes through CompleteRevertAsync (Promotion.cs:461) with the shared GateReason left unchanged.
- M3 resolved by D7 (declared). M4 resolved by the precondition table. L2 (read DTO) resolved. L1 half open (L4 below).

## Blocking

### N1 (medium) - mission commit control: host-side ref read plus "quarantine" as the penalty leaks the commit
- Spec 4.2 row (c), slice F, sec. 7 "Commit fuori argv".
- Facts:
  - IMissionQuarantine.DeliverAsync (Quarantine/MissionQuarantine.cs:42, doc :45-63) is not an isolation step. It is the only exit
    from the mission clone: it bundles rz/ID, fetches it into the host quarantine repo and returns Diff + ImportCommand to the owner
    (MissionRunner.cs:1046-1062 ApplyQuarantineAsync).
  - The host never runs VCS commands inside the mission copy (ADR-114): CommandBroker.cs:172-175,
    CommandAllowlistConfig.cs:250-258.
  - The cited argv filter MissionCommandAllowList.cs:22 has no live caller. The legacy path is removed (MissionRunner.cs:852-860).
    Mission commands go through CommandBroker into the sandbox.
- Attack: with the permission off, a prompt-injected step creates a commit inside the sandbox.
  - The "ref comparison of the worktree" can be done in only two ways: host VCS commands on attacker-writable repo metadata, which
    the invariant above forbids, or parsing attacker-controlled files. A step can defeat the parsing with a metadata-dir redirect
    file, packed refs or another ref storage format.
  - Even when the comparison catches the change, the specified reaction (IMissionQuarantine) delivers that exact commit to the owner.
  - The step failure does not stop the mission. At awaiting_approval, ApplyQuarantineAsync delivers rz/ID anyway.
- Fix:
  - Enforce at the trusted exit. In DeliverAsync/ApplyQuarantineAsync, after the host bundle verify against the host-owned bare repo
    (before the fetch into quarantine), re-check the permission. When it is off, refuse delivery if the tip of rz/ID differs from
    BaseSha: mission Failed, nothing fetched, audit written.
  - Put any argv pre-filter in CommandBroker, not in MissionCommandAllowList.
  - Drop "worktree in quarantena" as the penalty.
  - Test: commit made by a non-VCS program with the permission off -> no rz/ID in the quarantine repo, mission Failed.

### N2 (medium) - repo_read is checked only when a clone is created; existing missions keep reading after "off"
- Facts:
  - The clone is made at mission creation (MissionService.cs:140).
  - The turn loop re-checks emergency stop, cancel and limits before every turn (MissionRunner.cs:163-200), but the spec adds no
    repo_read re-check there.
  - Non-terminal mission clones are reattached at startup (AssistantApiHost.cs:232-239).
  - fs.read/list/search read the clone (MissionRunner.cs:756-799).
- Attack: the owner turns repo_read off after a mission was created (queued, paused, or running with prompt-injected content). The
  next turns, or the resume after a restart, still read every file of the clone. Meanwhile the panel reports repo_read as enforced
  (the GAP-S2 class).
- Fix: check repo_read before every turn in RunToCompletionLockedAsync, next to the emergency-stop check, failing closed
  (pause or fail, plus audit). Add to slice C: "created while on, set off, run -> no fs call, no context, audit".

## Optional (low)
- L1 Precondition vs the DecideCore refactor:
  - "fuori scope -> nega", "untrusted_content -> nega" and paused are not DecideCore steps. Scope lives inside
    DecideSupervised/DecideMission (PolicyEngine.cs:175-200). untrusted is a clamp to RequireApproval (:270-280).
  - Moving them into the shared function would break slice B ("nessun cambio di decisione").
  - Fix: state that the shared helper is steps 0.5/0.6/1/2/3-4 only, and that scope, untrusted and paused live only in the
    precondition.
  - Also: EffectiveState makes the origin matter (owner_command_only, PermissionCatalog.cs:94-102), so the sec. 4.2 claim
    "queste scelte non cambiano l esito" is inaccurate. It fails closed, so this is not a hole.
- L2 Architecture test breadth:
  - Slice E names only MemoryStore.Insert/Archive/Restore*. It leaves out Update, Invalidate, TryChangeTrust, RevertTrustChange,
    TryArchive and UndoArchive (MemoryStore.cs:316-797).
  - Slice D has no store-reader test (Get, List, Page, SearchText, ListForGalaxy, LatestSummary, History, ListSnapshots).
  - No bypass exists today: callers are only MemoryService, MemoryRanker and the RetentionCenter counts. The gap is a weaker
    regression guard.
  - Fix: cover every public instance member, and name the exceptions (MemoryRanker; RetentionCenter Count*/MarkSummariesDormantBefore).
- L3 paused now also denies the owner memory panel and the chat memory block. Today the memory endpoints do not consult paused.
  This is not in D4: add it there.
- L4 self_improve_experimental is checked only in StartMeasure (ExperimentService.cs:131). The clone runs later in Task.Run (:165),
  and the toggle is not re-checked there. Re-check it inside MeasureAsync before the clone.

## Checked and sound
- No caller approval flag.
- Revert has its own closure.
- Memory sinks routed through MemoryService; no direct SQL on memory tables outside MemoryStore.
- ExperimentService.StartMeasure is the only measure entry.
- Coding-task commit and merge sites are complete: commit-tree/update-ref appear only in Committer, Merger, the trusted task helper
  and clone cleanup.

## New finding class (for RECURRING-FINDINGS)
- "Enforcement placed on an untrusted workspace instead of its trusted exit": a check that reads state the sandboxed code controls,
  or that reuses the export channel as the penalty, instead of gating the host-owned exit point.
