# PERMREAL1S - independent security review 3 (spec rev 3 only)

Verdict: APPROVE
Head: 84e9688

Scope: docs/superpowers/specs/2026-11-27-permessi-reali-design.md rev 3 (sec. 4.1, 4.2 table, 5 slices C/F, 6 D4, 7),
checked against src/ at 84e9688 (read-only). Only holes introduced by rev 3; resolved items are not re-raised.
Naming as in review 2:
- "commit permission" = the D8 entry.
- "VCS" = the version-control tool.
- "VCS dir" = its metadata directory.

## Status of review 2 findings
- N1 resolved.
  - The check now sits at the trusted exit: DeliverAsync, between the host bundle verify
    (Quarantine/MissionQuarantine.cs:180-187) and the fetch (:189-197).
  - DeliverAsync has a single caller (Missions/MissionRunner.cs:1057, reached from :565, :652 and :672). Its failure path
    marks the mission Failed and writes audit (:1065-1073).
  - BaseSha is computed by the host at clone time (MissionService.cs:167, IsolatedCloneManager.cs:242). A null BaseSha is
    already refused (MissionQuarantine.cs:96-99).
  - The refusal happens before the fetch, so no object is imported.
  - The argv filter is gone: MissionCommandAllowList now appears only in comments.
- N2 resolved.
  - The re-check goes next to the emergency stop in RunToCompletionLockedAsync (MissionRunner.cs:181), before
    BuildRepositoryContextAsync (:202).
  - ContinueAsync has a single caller (:203).
  - Reattach at startup (AssistantApiHost.cs:232-239) only re-registers the clone; execution resumes through the same loop.
- L1 resolved.
  - A shared private helper; scope and untrusted are checked only in the precondition.
  - paused stays in AssistantService, as in EvaluateForGate. No permission capability is control-plane
    (PolicyEngine.cs:18-22).
- L2 resolved: every public MemoryStore member is covered. MemoryRanker is built only inside MemoryService
  (MemoryService.cs:68).
- L3 resolved (D4).
- L4 resolved: ExperimentMeasurer.cs:91 is inside the factory, which is called for each side from :196.

## Optional (low)

### L5 - "tip of rz/ID" is ambiguous: the attacker picks the ref name
- Facts:
  - The sandbox can write the clone's ref store (the read-only VCS dir protection is off, MissionQuarantine.cs:150-152).
  - The sandbox bundle create receives the short name (:146) and resolves it with the VCS DWIM rules.
  - The fetch refspec is short too (:189). Whatever single ref the bundle carries under refs/rz/ID or refs/tags/rz/ID is
    imported into the quarantine ref.
- Path:
  - The commit permission is off. A step deletes refs/heads/rz/ID and puts the new commit at refs/tags/rz/ID.
  - The bundle header now lists only refs/tags/rz/ID.
  - An implementation that looks up refs/heads/rz/ID finds nothing. So does one that calls "bundle list-heads <file>
    rz/ID", which matches names exactly.
  - If that implementation treats "absent" as "no new commits", the fetch delivers the commit.
- Fix (spec text):
  - Read the tip from the header of the verified bundle (host VCS, quarantine VCS dir).
  - Require exactly one ref, of any name, whose object id equals BaseSha.
  - Refuse in every other case: no ref, more than one ref, or a different id.
  - Optionally use the full refs/heads/ name in both the bundle create and the refspec.
- Test: commit on refs/tags/rz/ID, heads ref deleted, permission off -> nothing fetched, mission Failed.

### L6 - the permission must be read at that point, not passed in by the caller
- The spec places the check after the verify. It could instead be built as a flag that ApplyQuarantineAsync computes
  before :1057.
- In that case the sandbox bundle create (:156, which can run up to the VCS timeout) falls between the check and the
  effect. If the owner turns the permission off during that window, the commit is still delivered.
- Fix: state that DeliverAsync itself calls IPermissionCheck after the verify (sec. 7, "Toggle cambiato").

### L7 - repo_read is checked per turn, the emergency stop per tool call
- The emergency stop is re-checked before every tool call of the turn (MissionRunner.cs:506). The new repo_read check
  runs only before the turn.
- Path: the owner turns repo_read off while the model is answering. The fs.read/list/search and shell.run calls of that
  answer (:756-802) still read the clone into the persisted transcript.
- Why it is low: the next turn is blocked, so the content does not reach the model.
- Fix: add the same check next to :506, with the closed not-executed text for the remaining calls.
- Test: repo_read turned off during the model call -> no tool call of that turn runs.

## Checked and sound
- Mission delivery has a single exit and a single caller.
- The refusal comes before any import.
- BaseSha is owned by the host.
- The per-turn check is well placed and covers queued, paused and reattached missions.
- Also sound: the scope of the precondition refactor, the breadth of the store test, and D4.

## New finding class (for RECURRING-FINDINGS)
- "Trusted-exit check keyed on a name the untrusted side resolves".
  - The check looks up one specific ref or name, while the export step resolves the same short name with fallback (DWIM)
    rules that the sandbox controls.
  - The check and the effect must read the same fully qualified object, or the whole exported manifest.
