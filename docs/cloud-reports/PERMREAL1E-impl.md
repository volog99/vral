# PERMREAL1E: implementation report

FATTO
- `Policy/MemoryWriteGate.cs` (new, same shape as `MemoryReadGate`): capability `memory_write`, G1, inScope true, fixed Italian texts; D6 exact sentence in `LearningOffNotice`.
- `MemoryService`: check after the owner-only `Deny` and before any write in Create, Update, Promote, RestoreSnapshot, RestoreArchived, Invalidate, SummarizeAsync (plus a second check right before the store write after the model call), RecordConfirmedProposal, LearnFromOwnerMessage (new `LearnFromOwnerMessageChecked` returns `LearnOutcome` with the verdict), new `RecordDecisionFromSink` (origin SelfInitiative).
- Sinks (`MemoryStoreRequestSink`, `StoreExperimentLessonSink`) call `RecordDecisionFromSink`; the service is resolved lazily through `IServiceProvider` (no DI cycle; a composition without `MemoryService` writes nothing, fail closed).
- D6 in `ChatService`: notice once per `conversationId`, in-process bounded set (2000 conversations, oldest forgotten); nothing persisted, so a restart (or more than 2000 conversations) can repeat the notice once. Mode/pause denial gets a fixed sentence naming the reason.
- M1: `Echo` in `MemoryService`: with `memory_read` denied the write answers keep only id, kind and state (Create, Update, Promote, RestoreSnapshot, RestoreArchived, Invalidate, Archive via ArchiveConfirmed, SummarizeAsync); the endpoints are unchanged (they serialise `Item`).
- `memory_write` removed from `PermissionCatalog.NotYetEnforced`; tests that used it as a marked name now use `memory_delete`.
- Tests: `Policy/MemoryWritePermissionTests.cs`, `Architecture/MemoryWriteSourceRuleTests.cs`; `ChatEndpointsTests` safe/emergency case now expects the notice after the answer.

RESTA
- `memory_delete` (Archive, ArchiveConfirmed) and the full store architecture test: PERMREAL1E2.
- `RetentionCenter` and `MemoryRanker` stay on the closed allow-list of the write source rule (retention maintenance; embedding vectors only).

## Fix round 1 (review PERMREAL1E-review-1, Head e5de025)
- B1: `MemoryWriteSourceRuleTests` now classifies public and internal store methods by reflection (`InsertConflictVerdict` and `Open` are writes, `ListConflictVerdicts` a read) and scans in two passes: first all of `src/` for capitalised members/methods that hold a store, then every file (method groups, `Lazy<>.Value`, `Func<>()`, methods returning the store, `stores[0]`, foreach/lambda variables, a member declared in another file). `MemoryConflictDetector` stays out of `MemoryService` and is on the allow-list for `InsertConflictVerdict` only (it records ids and a closed verdict after a write MemoryService already allowed), no routing change.
- O1: the allow-list is file -> allowed store methods (ranker: `SaveEmbedding`; detector: `InsertConflictVerdict`; retention: `MarkSummariesDormantBefore`); a stale entry fails. The retention reason now says: owner-configured retention policy run automatically by RunAutomatic, and the owner-confirmed purge.
- O2: the "already told" memory is keyed by (cause kind, conversation): the exact D6 "off" sentence has its own slot, mode notices are once per conversation too.
- O3/O4: new tests with a real conversation and the exact full reply.

## Prove (mutation, each reverted)
- ERRORE: the first draft of the rule scanned only public methods and one file at a time, so the internal `InsertConflictVerdict` writer and cross-file/`Lazy` shapes passed unseen; fixed by the two-pass scan and the NonPublic classification.
- Mutation set (key = conversationId only; `Echo` removed from SummarizeAsync; detector removed from the allow-list; `.Value` support removed), run `-Filter "Off_notice_still|Summarize_response_has_no_text|MemoryWriteSourceRule"`:
  - `Failed Ryzhuk.Assistant.Tests.Policy.MemoryWritePermissionTests.Off_notice_still_shown_after_a_mode_notice [537 ms]` (Assert.Equal() Failure: Values differ)
  - `Failed Ryzhuk.Assistant.Tests.Policy.MemoryWritePermissionTests.Summarize_response_has_no_text_when_memory_read_off [51 ms]`
  - `Failed ...MemoryWriteSourceRuleTests.Memory_store_writes_only_from_memory_service_or_allowed_list [619 ms]` (detector not allowed)
  - `Failed ...MemoryWriteSourceRuleTests.A_planted_store_write_is_detected(code: "class R { private readonly Lazy<MemoryStore> _s = ...", detected: True)` and the two other `.Value` rows.
  - `Failed!  - Failed: 6, Passed: 31, Skipped: 0, Total: 37`.
- O4: with a placeholder reason the exact assertion failed: `Expected: ···"a in memoria è negata (PLACEHOLDER-SAFE)."` / `Actual: ···"n memoria è negata (In modalità sicura si"···`, then pinned to the real sentences.
- The other planted rows (method group, `Func`, method returning the store, `stores[0]`, cross-file record, `InsertConflictVerdict`, `Open`) are each new; they did not exist against the old regex, which the reviewer showed misses them (review B1).
- Gate lines: `BUILD PASS (74.8s): 0 errors, 0 warnings`; filtered `TEST PASS (241.1s)` `Passed: 1379, Failed: 0, Skipped: 1`; fast `Failed: 1, Passed: 11288` (only the base issue RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings).
