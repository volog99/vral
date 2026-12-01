# TRIFECTA2 report
Base 8af08ba (origin/main); head = commit that adds this file (see branch task/TRIFECTA2).
Verify: `-Stage build` exit 0 "BUILD PASS 0 errors, 0 warnings"; `-Stage fast -NoRestore` exit 0 "Passed! Failed: 0, Passed: 7159, Skipped: 34". gitleaks scan origin/main: no leaks. Slow classes: none touched, none run.
Files: src/.../Chat/ChatService.cs (per-conversation SessionTaintCell, ConcurrentDictionary + CAS OR, seeded from HasUntrustedContent, ExecutorFactsFor ORs session taint into StepFacts), tests/.../Chat/ChatExecutorRoutingTaintTests.cs (+5 tests).
Criteria: 1 split trifecta -> RequireApproval AskAlways like the one-step engine decision (Split_trifecta_across_steps...). 2 isolation (Same_steps_spread_over_two_conversations...). 3 restart (Untrusted_bit_is_seeded_from_the_store..., second ChatService). 4 monotonic (Session_taint_never_decreases...; only Or(), no clear API). Concurrency: Concurrent_callers_never_lose_a_session_taint_bit.
Mutation (5): ExecutorFactsFor using only the step taint -> Split test red "Expected: 1 Actual: 2" (executor ran twice); plain non-atomic OR -> concurrency test red "Expected: PrivateData | UntrustedInput Actual: PrivateData". Both reverted. Red-first caveat: code was written before the first test run; proof is by mutation.
Reviews: revisore-sicurezza APPROVE WITH FIXES (no high); revisore-codice APPROVE WITH FIXES (no high). Medium (concurrency test) fixed.
Open (low, not fixed): only UntrustedInput survives restart, PrivateData is memory-only (documented in code); self-check fix round reuses facts from before run 1 (ChatService ~l.456, predates this task); map never evicted (one small cell per conversation).
Why not in the bot: no new script added.
