# PERMREAL1F implementation report

Branch commits: `6396c59` (test: red, with stubs) then `65216b6` (feat). Base `1a7bd4a`.

## Red line per criterion (commit 6396c59, `-Stage test`, log /tmp/ryzhuk-verify-20261128-081959.log and -082xxx)
1. `GitCommitPermissionTests.Coding_task_commit_leaves_ref_unchanged_when_git_commit_off`: `Assert.Throws() Failure: No exception was thrown`; `Recheck_before_ref_move_stops_a_commit_turned_off_meanwhile`: same line. Committer level: `Committer_stops_before_the_ref_move_when_its_gate_closes_or_throws`: `Expected: "git_commit_denied" Actual: null`.
2. `CodingTaskMergeTests.Forward_merge_leaves_target_unchanged_when_git_commit_off` and `ExperimentPromotionTests.Experiment_promotion_leaves_target_unchanged_when_git_commit_off`: `Assert.False() Failure Expected: False Actual: True` (the partial files `*.GitCommit.cs` own the Kestrel/git rigs, so these two tests live there, not in `GitCommitPermissionTests`).
3. `ExperimentPromotionTests.Approved_rollback_proceeds_with_git_commit_off_but_not_under_emergency_stop` is a guard that is green before and after (D5 = nothing changes for the rollback). Proven able to fail by mutation: composing `git_commit` into the `CompleteRevertAsync` caller turned it red (`Approved_rollback_proceeds...` and `Approved_rollback_with_git_commit_off_moves_the_ref_and_declares_it_in_the_audit` Failed), mutation reverted.
4. `GitCommitPermissionTests.Mission_delivery_with_new_commits_refused_before_fetch_when_git_commit_off` (4 shapes) and `Bundle_heads_are_accepted_only_for_exactly_the_branch_at_the_base` (13 cases): Failed with the stub.
5. `Git_commit_on_changes_nothing` and `Git_commit_follows_mode_table`: red with the stub gate (`Assert.False() Failure Expected: False Actual: True`); `Git_commit_on_leaves_the_coding_task_promotion_unchanged` red (`Expected: 2 Actual: 0` checks).
6. `Off_text_is_pinned`: red with the stub (`Assert.False() Failure`).
7. `GitCommitIlRuleTests.Ref_moving_methods_only_from_checked_sites`: red before the feat commit (the sites did not reference `GitCommitGate`); `A_planted_ref_mover_is_detected` is green from the start (it tests the detector on planted callers, proven by its own assertions on three planted shapes).
8. `NotYetEnforcedPermissionSourceRuleTests.Every_catalog_permission_has_a_site...` and `Marker_holds_exactly_the_audited_labels...`: red before (stale marker), green after `git_commit` left `PermissionCatalog.NotYetEnforced`.

## Gate lines
- Build: `BUILD PASS (190.2s): 0 errors, 0 warnings`
- Filtered tests (GitCommit, CodingTask, Experiment, Quarantine, Mission, NotYetEnforced, Permission, Architecture): `Failed: 1, Passed: 3367` where the one failure was `CodingTasksEndpointTests.ErrorMapping_EveryCoreErrorCode_IsMappedOrExplicitlyTaskOnly` (new code `git_commit_denied` added to its task-outcome-only list in the feat commit; one added line plus a one-char whitespace fix on a pre-existing line the format hook flagged).
- Fast: `TEST PASS fast (187.7s)`, `Passed: 11347, Failed: 0`.
- prepr: `DIFF 892/400`, `DIFF OVER CAP` (Deroga in the last commit: production code is about 200 lines, the rest is one test per criterion with real-git rigs).

## Choices and risks
- Services take a required `IPermissionCheck` (no default, fail closed): `CodingTaskService`, `ExperimentService`, `MissionQuarantine`; DI already registers it. `CodingTaskBranchCommitter.CommitAsync` takes a required `Func<string?>` gate, asked right before `update-ref`; a throwing gate denies.
- Mission delivery with `git_commit` off accepts only exactly one line `<BaseSha> refs/heads/<branch>` from `git bundle list-heads` (BaseSha full lowercase hex); every other shape is refused before the fetch with audit `quarantine.git_commit_refused`.
- D5: `CompleteRevertAsync` still gets `GateReason` only; the `rollback_approved` audit detail carries `permission=git_commit_not_required_d5`.
- Test classes `CodingTaskMergeTests` and `ExperimentPromotionTests` became `partial`; `MemoryStoreIlRuleTests` helpers `ProductionAssemblies/TypesOf/Owner` became `internal`; `Harness` got an optional `permissions` argument.
- Not done: no Windows run; `git_commit` check at merge REQUEST time is not added (only at execution, as the brief says).

ERRORE: ho lanciato due volte comandi shell con heredoc che il guard-hook ha bloccato (testo con "git") -> per scrivere file usare lo strumento Write, non heredoc.
