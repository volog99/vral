# CLOUD-047a — experiments, owner requests, owner rules (repo part)
Slices (all done, one commit each on task/CLOUD-047a): 047a1 owner rules + evaluator + PolicyEngine hook; 047a2 owner requests; 047a3 opportunity experiments; 047a4 durability (runner, idempotency, timeout, loop detector).
Tests added: 129 (fast: rules 26, requests 27, experiments 30, runner 21, adapters 7; Slow Kestrel: rules 6, requests 5, experiments 7). Written together with the code in each slice (not strictly red-first); mutation check: always-true key reservation fails 2 runner tests.
Gate: build Release `BUILD PASS 0 errors, 0 warnings`; `-Stage fast -NoRestore` on final tree 5507 passed / 1 failed = `Fabric.PeerIdentityStoreTests.Concurrent_first_creation_yields_a_single_identity` (flaky alone too, 1 in 3 runs; Fabric untouched; not in the known-flake list). Slow classes OwnerRules/OwnerRequests/OpportunityExperiments/OpportunitiesEndpoints/FailureMemory endpoints: all pass.
Time ~55 min, tokens ~0.5M (estimate). gitleaks not installed here: manual grep of the diff for secret patterns found none; run gitleaks before merge.
Deviations: route /v1/assistant/opportunity-experiments; `Policy` module cannot depend on OwnerRules (architecture test), so OwnerRuleVerdict lives in Core.Policy. FailureMemorySources gains "experiment".
Open security questions for the reviewer:
1. PolicyEngine only TIGHTENS with the owner verdict (deny/ask); an allow rule is honoured only in ExperimentService (auto-approve in supervised/mission, never manual/emergency/locked/safe/sandbox). Is that the right split?
2. Blocker tickets pause a mission via MissionService.Pause (stop at next safe point): if the owner marks done before the mission actually paused, Resume is a no-op and it stays paused (race, documented, not fixed).
3. Owner-request expiry is lazy (read/answer/supervisor tick), no dedicated worker; experiment spend is capped by its own budget but NOT yet tied to the 042 budget service / 044b mission caps (only the loop cap reads 044b).
4. Unknown side-effect after a crash = pause + owner decides done/retry; automatic retry of side-effect steps is never done. Executor step with budget 0 is sent with a 0.01 EUR TaskBudget floor (ExecutionService gates still apply).
5. Memory/lesson text derived from assistant-authored fields is stored tagged +untrusted. Per-step cumulative spend is not tracked (only per-action <= step budget and total <= budget).
Not done / out of scope: panel pages, tg-panel bot, ROADMAP/NEXT docs (coordinator), no hosted worker for owner-request expiry.
