> Superseded (archived 2026-10-26): one-time measurement of 2026-10-19; current rules: docs/process/PROCESSO.md (sec. 5)
# Test speed measurement (PROC5, 2026-10-19)

One full `scripts/verify.ps1` run on branch `task/PROC5-proc5` (tree = main b0fb806 + scripts only), no other task session running.
Caveat: "idle" = no other test/dotnet process; free RAM was only ~3.0-3.2 GB (the gate waited once for RAM >= 3000 MB), so absolute times are a slightly pessimistic upper bound.

## Numbers
- Build 34.6 s, restore 1.8 s, tests 495.4 s (xUnit duration 8 m 11 s), 0 failed, 7618 passed, 30 skipped, 7648 total.
- Sum of per-test durations 2805 s (parallel xUnit: wall 495 s). 1311 tests take more than 1 s.
- Source: trx in `%TEMP%` (`ryzhuk-verify-20261019-102510-*.trx`), log `ryzhuk-verify-20261019-102403.log`.

## Top 20 slowest tests
| # | s | Test | Likely cause (from name; not profiled) |
|---|---|---|---|
| 1 | 19.5 | Tray.Use1aScriptsTests.Use1a_start_script_sends_the_owner_token_to_our_published_host | spawns the PowerShell start script plus a real Kestrel host |
| 2 | 11.1 | Missions.MissionRunnerLeaseTests.Lease_table_holds_no_entry_for_missions_that_ran_to_completion | real mission runner run to completion, waits on timers |
| 3 | 10.1 | PageRequestTests.Internal_ListAll_still_returns_every_row_while_ListPage_is_bounded | bulk seeding of rows (1000+) one insert at a time |
| 4 | 9.3 | ListPagingEndpointTests.Approvals_list_pages_only_pending_rows_newest_first_with_a_stable_cursor | host start + bulk seeding through the API |
| 5 | 9.1 | SelfImprovement.ExperimentPromotionTests.Startup_ClaimedRollback_PreImageIsFailed_AndAnythingElseIsUnrecorded | real git repo + process |
| 6 | 8.3 | Approvals.ApprovalsServiceStrictTests.ApproveAndDenyRace_AtMostOneWins | race test with many iterations on SQLite |
| 7 | 8.2 | ListPagingEndpointTests.Missions_limit_1000_returns_everything_and_no_cursor_on_the_last_page | 1000-row seeding |
| 8 | 8.2 | ListPagingEndpointTests.Missions_default_page_is_the_200_newest_of_1000_as_a_plain_array_with_a_next_cursor | 1000-row seeding |
| 9 | 8.0 | Approvals.ApprovalsServiceStrictTests.ApproveAndResolveAsDeniedRace_AtMostOneWins | race iterations on SQLite |
| 10 | 7.9 | ListPagingEndpointTests.Missions_cursor_pages_return_every_one_of_1000_rows_once_in_order_even_under_equal_timestamps | 1000-row seeding |
| 11 | 7.7 | RyzhukOsGraphIntegrationTests.Coda_di_replica_audit_sopravvive_al_riavvio_e_si_svuota_al_ritorno_di_ryzhuk_os | host restart |
| 12 | 7.6 | PolicyVersionTests.Versions_are_pruned_to_the_newest_1000 | 1000+ version inserts |
| 13 | 7.4 | CodingTasks.CodingTaskMergeTests.CleanFilterFromGitAttributes_OnEitherSide_NeverRuns | real git processes |
| 14 | 7.4 | Broker.CommandBrokerTests.Output_enorme_e_limitato_e_mostra_la_coda_non_la_testa | huge process output |
| 15 | 7.0 | RyzhukOsAdapterTimeoutTests.Chat_lenta_oltre_i_5_secondi_di_controllo_riesce | real >5 s wait by design |
| 16 | 6.0 | SelfImprovement.ExperimentPromotionTests.Rollback_NeverRewritesHistory_TheBranchOnlyFastForwards | real git |
| 17 | 5.9 | SelfImprovement.ExperimentPromotionTests.Rollback_ApprovedAfterTheHeadMoved_RollbackFailed_NoRefChange | real git |
| 18 | 5.7 | CodingTasks.CodingTaskLifecyclePauseTests.PauseWithStartedWorker_QueuedTaskWaits_AndRunsAfterResume | worker lifecycle with real waits |
| 19 | 5.3 | CodingTasks.CodingTaskVerticalSliceTests.Slice_WorkOrder_To_Evidence_To_AwaitingApproval_To_CommitOnRzBranch | real git + host |
| 20 | 5.3 | SelfImprovement.ExperimentPromotionTests.ReplayedRollbackApprove_RevertsExactlyOnce | real git |

The top 20 add up to ~165 s of the 2805 s CPU-ish total (6 %): the cost is a long tail, not a few outliers.

## Heaviest classes (sum of test durations, test count)
ExperimentPromotionTests 180 s (45), CodingTasksEndpointTests 154 s (150), ExperimentsEndpointTests 132 s (77), CodingTaskMergeTests 126 s (58), CodingTaskLifecycleRestartTripwireTests 71 s (40), ListPagingEndpointTests 65 s (22), CodingTaskTrustedGitTests 64 s (56), PresenceModeTests 57 s (32). Git/Kestrel-heavy classes dominate, as `[Trait("Category","Slow")]` already assumes.

## Proposals (nothing changed in this task)
1. Seed bulk rows (items 3, 4, 7, 8, 10, 12) with one transaction / multi-row insert instead of 1000 single inserts; expected -30 to -50 s of summed test time.
2. Race tests (6, 9, and MissionQueueWorkerResilienceTests `Sqlite_concurrent_*`, #22 at 5.3 s): fewer iterations or a barrier-based single round; keep one security-relevant "at most one wins" assertion.
3. Share one git fixture per class (`IClassFixture`) for ExperimentPromotionTests / CodingTaskMergeTests instead of one repo per test.
4. Verify that classes of items 1, 5, 11, 13, 16-20 carry `[Trait("Category","Slow")]` so `-Stage fast` skips them (grep before changing).
5. Item 15 waits by design for a 5 s timeout: inject a smaller timeout.
Each needs its own task with a before/after number from this table.

## dotnet-tia trial status
- Pinned in `dotnet-tools.json` (`dotnet-tia` 0.3.0, rollForward false), wired as `scripts/verify.ps1 -Stage impact` (`dotnet tia run --base <ImpactBase>`).
- Decision 2026-10-16: shadow mode, iteration only, never a merge gate (the full gate stays mandatory).
- Not measured in this task: no before/after saving is recorded anywhere in the repo, so the trial status is "tool wired, no result documented". A later task should run `-Stage impact` on 3 real diffs and record seconds saved vs `-Stage fast`.
- Alternative already in place: `-Stage fast -Changed` (textual `select-tests.ps1` mapping, iteration only).
