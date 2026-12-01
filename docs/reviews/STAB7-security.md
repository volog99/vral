# STAB7 security/correctness review (revisore-sicurezza)

Verdict: APPROVE
Head: 82e29ca

Range: `git diff 1968d5c..HEAD -- src tests` (16 files). Read-only review; findings traced on the code at the head above.

## Blocking

### M1 (medium): a cancelled deferred pass loses the mission resume, with no audit (regression)
- `src/Ryzhuk.Assistant.Core/Missions/MissionDeferredResultSink.cs:64-70` now passes the pass token to `TryResumeAsync`, after `EnqueueSubTask` has already stored the result. Before this change it was `CancellationToken.None`, and the removed comment said "Fire and forget is not allowed to lose the resume".
- Path: `ExecutionService.Deferred.cs:154` commits the run (`CompleteDeferred`, so it is no longer pending) -> `:177` `DeliverAsync(..., ct)` -> `EnqueueSubTask` stores the answer -> `MissionService.cs:390` `_stopGate.WaitAsync(ct)` throws OCE -> the OCE escapes `Deferred.cs:179` and `:57` (both `when not OCE`) and is swallowed in `PollOnceAsync` (`:335`).
- When it happens: (a) host shutdown cancels `stoppingToken` during the window; (b) the emergency stop engages mid-pass. `PollOnceAsync` links the token to the stop (`Deferred.cs:330-333`), so the stop cancels it too.
- What breaks: the mission stays paused with `WaitingPausePrefix` and its result queued. Nothing re-delivers a settled run, and no other code resumes such a pause (grep: only `MissionDeferredResultSink.cs:70`), so it waits forever.
  - Shutdown case: no audit is written. The old code completed the resume.
  - Stop case: the old code wrote `mission.emergency_stop_refused:resume` (deny, `MissionService.cs:582`) and `executor.deferred resume_failed` (`Deferred.cs:181`). The new code writes neither, against the rule that every deny or failure is audited.
- The new test `MissionDeferredResultSinkTests.DeliverAsync_with_a_cancelled_token_throws_and_does_not_resume` asserts exactly this lost resume as intended behaviour.
- Reach today: no production code pauses a mission with `WaitingPausePrefix`. It is reached only when a mission carries that reason, which is the EXEC2c contract this sink exists for.
- Fix:
  - Keep `CancellationToken.None` for the post-commit `TryResumeAsync`: the work is local and the run is already committed. This is the same rationale `OwnerRequestService.ScheduleResume` documents.
  - Alternatively, catch OCE in `SettleDeferredAsync` around `DeliverAsync`, write `resume_failed`, then rethrow.
  - Change the test to assert that a cancelled token still resumes (or audits) the mission.

## Optional (low)

### L1: graceful shutdown no longer waits for sweep-scheduled ticket resumes
- `OwnerRequestService.cs:163` `WhenResumesIdleAsync` is documented as "(shutdown and tests)" but has no production caller (grep: tests only). `OwnerRequestService` is not a hosted service.
- Path: `GET /owner-requests` -> `SweepQuietly` expires a blocker ticket whose mission it paused -> `ScheduleResume` (`:277`) runs the resume on the thread pool -> the owner stops the host -> the process exits before the task ends.
- Result: the ticket is committed `expired` and the mission stays paused with the ticket's reason. No open ticket is left to trigger another resume, and no audit is written.
- Before this change the resume ran inside the request, and Kestrel drains in-flight requests on a graceful stop.
- Fix: await `WhenResumesIdleAsync()` from a host stop hook (as `ExperimentService.StopAsync` does with `WhenIdleAsync`), or recover ticket-paused missions with no open blocker at startup.

### L2: post-commit cancellation check drops the memory record
- `OwnerRequestService.cs:217`: the new `ct.ThrowIfCancellationRequested()` sits at the start of `AfterResolution`. It runs after `TryResolve` committed the answer.
- Path: a `POST /owner-requests/{id}/answer` or `/done` whose `RequestAborted` fires during the commit (for example a SQLite busy wait, after the audit callback's own check at `:322`).
- Result: the committed answer gets no `RecordDecision` (`:223`) and no resume attempt, and nothing is audited. The old code always wrote the memory record and only lost the resume.
- Fix: drop the check in `AfterResolution`, and resume with `CancellationToken.None` once committed (the same rationale as `ScheduleResume`).

## Checked and sound
- Ticket resume guard: the re-read inside the stop gate (`MissionService.TryResumeAsync`, `MissionServicePauser.ResumeAsync`) still wins over an owner takeover/cancel; first-resolution-wins plus the atomic `TryResumeAsync` prevent a double resume. A background resume that loses ends as an audit notice.
- Background task: `ResumeAfterResolutionAsync` catches non-OCE errors, `ScheduleResume` catches OCE, so both end in `Warn`. The resume is deregistered only after it completes.
- `OwnerRouteKit.GuardAsync` and `ReadAndRunAsync` match `Guard`/`ReadAsync` (Authorize first, then the same map, 503 set and body checks), and `ReadAsync` delegates without changing behaviour.
- `ExperimentService.ReconcileOnStartupAsync`: same order and outcomes, plus a cancellation check between experiments only.
- `ZoneRuleSetProvider`: comments only. The new test covers the registered production signer and anchor (`TrustServiceCollectionExtensions.cs:26-27`).
- Tests: the existing assertions are unchanged (sync calls converted to async only). The new tests use TCS gates with bounded `WaitAsync` and no sleeps.

## Round 2 (fix commit 0ba4589, range 56e5880..HEAD on src and tests)

The Verdict and Head lines above are updated for this round.

### R2-M1 (medium, blocking): the M1 fix moves the lost resume, it does not remove it
`MissionDeferredResultSink.cs:57` adds `ct.ThrowIfCancellationRequested()` at the top of `DeliverAsync`. Its comment says "nothing is written yet, so this is the one safe place to honour a cancellation". At the system level that is false, because the caller has already settled the run before calling the sink:
- `ExecutionService.Deferred.cs:154`: `CompleteDeferred`, so the run is no longer pending.
- `:161`: the spend is booked.
- `:164`: the audit line is written.
- `:171`: the result message is recorded.
- `:177`: only then is `DeliverAsync(..., ct)` called.

Path: the pass token is cancelled between `:154` and `:177`, by host shutdown or by the emergency stop through the link at `:330-333`. The OCE thrown at sink line 57 is not caught at `:179` or `:57` (both are `when not OCE`) and `PollOnceAsync` swallows it at `:335`.

Result: the answer is never queued for the mission and the mission is never resumed. It stays paused "in attesa di un lavoro differito" for good, and no audit records it. This is worse than round 1, where at least the answer was queued.

Before STAB7, `Deliver` had no token. Under a stop it queued the answer and wrote `mission.emergency_stop_refused:resume` and `resume_failed`.

The renamed test `DeliverAsync_with_a_cancelled_token_throws_and_queues_nothing` (`MissionDeferredResultSinkTests.cs:126`) asserts this loss as safe.

Fix:
- Remove the check at line 57. `DeliverAsync` should ignore `ct` (or the parameter can be dropped), since the cancellation point that matters is already at `Deferred.cs:106`, before anything is written.
- Change the test to assert that a cancelled token still queues the answer and resumes the mission.

### Closed
- **M1, late-cancellation half:** `TryResumeAsync(..., CancellationToken.None)` at sink line 74 is correct. It is covered by `A_cancellation_after_the_answer_was_queued_still_resumes_the_mission`, which uses a gated queue and a bounded Yield poll with no sleeps.
- **L2:** `AfterResolution` takes no token, and `ResumeAfterResolutionAsync` resumes with `None`. It is covered for answer, done and expire by `A_cancellation_after_the_commit_still_records_the_memory_and_resumes_the_mission`, which also asserts the resume token cannot be cancelled. The pre-commit cancellation (the audit callback at `OwnerRequestService.cs:322`) still rolls back.
- **L1:** `OwnerRequestResumeDrain` waits on `WhenResumesIdleAsync` in `StopAsync`, bounded by the host's stop token. `AddHostedService` deduplicates the registration, and `MissionService` is registered in the same composition (`DependencyInjection.cs:348` and `:454`), so building the service eagerly at start cannot fail for a missing dependency. Tests cover the registration and a stop that waits for a pending resume.

## Round 3 (fix commit 1fb7d02, range 5bb6416..HEAD on src and tests)

The Verdict and Head lines above are updated for this round.

### R2-M1: closed
- `MissionDeferredResultSink.DeliverAsync` no longer reads `ct`. Its only remaining token use is `TryResumeAsync(..., CancellationToken.None)` at sink line 76. After the run is settled (`ExecutionService.Deferred.cs:154`), a pass cancelled by shutdown or the stop link now always queues the answer and always attempts the resume.
- The only cancellation point left is `Deferred.cs:106`, before the result fetch and before anything is written.
- The emergency stop is still enforced. `TryResumeAsync` calls `RefuseUnderEmergencyStop` inside the stop gate, which writes the `mission.emergency_stop_refused:resume` deny audit and throws `CapabilityEmergencyStopException` (an `InvalidOperationException`). `Deferred.cs:179` catches it and writes `resume_failed`.
- Test: `DeliverAsync_with_an_already_cancelled_token_still_queues_the_answer_and_resumes_the_mission` now asserts one queued sub-task, `Running` status and a null pause reason. With the round-2 code, which threw at the top of `DeliverAsync`, this test fails.

No new issues in this diff (2 files, +10/-9).
All findings from rounds 1-2 are closed: M1, R2-M1, L1, L2.
