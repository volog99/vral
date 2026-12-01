# MCPPIN2 cloud report
Base origin/main adad974; head 7279533 (+ this report). Files: McpServerRegistry.cs +50, ToolRegistry.cs +34, ToolStore.cs +7, tests/Mcp/McpPin2Tests.cs +321 (new; 4 files, 411+/1-: over the 280 cap, mostly tests).
Commands: verify -Stage build exit 0 "BUILD PASS 0 errors, 0 warnings"; -Stage test -Filter Mcp exit 0 "Passed 725, Failed 0"; -Stage fast -NoRestore exit 0 "Passed 7488, Failed 0, Skipped 34"; gitleaks scan origin/main "no leaks found" before every push.
C1 per-server SemaphoreSlim (released in finally; stop or cancel while queued exits without writing, audited). Red before: Two_refreshes_of_one_server_never_overlap "Expected 1, Actual 2". Different servers stay parallel (green).
C2 Concurrent_drop_and_relist_keep_the_pin... is green before and after: UNVERIFIED red. The loss window sits between Upsert's two SQL statements, which connector signals cannot reach; C4's transaction closes it. This test only checks the end state.
C3 CreateRefusal: id must be ToolIdOf(SourceServer, Name). Red before: ValidateCreate test "Assert.NotNull() Failure", handler test "No exception was thrown". After security review it also refuses an invalid or reserved server id, a tombstoned id, and (in ApplyCreate) an id taken meanwhile; mutation turns 2 tests red.
C4 Upsert and DeleteBySourceServer each run in one transaction. Red before: trigger tests "Expected Off, Actual On" and "Assert.NotNull() Failure".
C5 mutations: SemaphoreSlim(2,2) turns C1 red ("Actual 2") but not C2 (see C2); disabling the C3 check turns its test red. Both reverted.
C6 all Mcp classes green (725). Slow classes were not run separately here.
revisore-codice: VERDICT: APPROVE (re-review after CHANGES: finding 1 accepted as documented, stop-shortcut LOW fixed).
revisore-sicurezza: VERDICT: APPROVE (re-review after CHANGES: dotted SourceServer / Local create could clear a tombstone, fixed).
Open LOW: ApplyCreate's check-then-Upsert is not atomic (only an unapproved first-sight row is at risk); the POST /tools race returns 500, not 409; _refreshGates is never pruned (bounded by server ids).
RECURRING-FINDINGS candidates: "tombstone/pin cleared by an unrelated writer", "derived-id form check without validating its parts".
