# MCP1BAFIX1 — cloud report
ESITO: ✅ the two body guards of the allowlist PUT now have tests; no production change. Base 9dcb7f0 (task/MCP1BA); head: the commit after this report.
SERVE DA TE: nothing; branch task/MCP1BAFIX1 is ready for review and merge after task/MCP1BA.
- Files: tests/Ryzhuk.Assistant.Tests/McpAllowlistBodyGuardTests.cs (new Slow class, +147). McpEndpoints.cs unchanged (no bug found).
- verify -Stage build: exit 0, "BUILD PASS: 0 errors, 0 warnings".
- verify -Stage test -Filter McpAllowlist: exit 0, "Passed: 27, Failed: 0" (the 25 existing + 2 new, existing ones unchanged: criterion 4).
- verify -Stage fast -NoRestore: exit 0, "Passed: 7483, Skipped: 34, Failed: 0".
- C1+C3: Server_deleted_while_the_body_streams_is_404_and_creates_no_approval (Expect 100-continue + TaskCompletionSource gate). Mutation `var resourceHash = servers.CurrentHash(id) ?? "";` -> red "Expected: NotFound Actual: Accepted"; reverted.
- C2: Chunked_body_over_the_production_cap_is_413_and_creates_no_approval (no Content-Length, size from OwnerRouteKit.MaxBodyBytes). Removing `limit.MaxRequestBodySize = OwnerRouteKit.MaxBodyBytes;` -> red "Expected: RequestEntityTooLarge Actual: Accepted"; reverted.
- Slow classes: the new class and McpAllowlistEndpointTests ran with -Filter on Linux (green); no other Slow class touched.
- revisore-sicurezza: VERDICT: APPROVE (no findings). revisore-codice: VERDICT: APPROVE (3 low; 2 disposal lows fixed, re-run 27/27 green).
- Open (low): if the ApplyDelete assert ever fails, the pending send task waits until DisposeAsync (harmless).
- gitleaks scan origin/task/MCP1BA: no leaks found.
