# TASK048O4PORT — cloud report
ESITO: ✅ test ostili di POST /profile/accept riportati su main, tutti verdi, nessuna modifica al prodotto. SERVE DA TE: merge (cloud-merge.ps1).
- Base main 02ecca72, head ba7f7e7b (2 commit cherry-pick -x da e90ef800 e 2840e437, senza docs/cloud-reports/TASK048O4.md).
- git diff --stat origin/main: tests/Ryzhuk.Assistant.Tests/Profile/ProfileEndpointTests.cs | 120 +++ (1 file).
- verify -Stage build: exit 0, "BUILD PASS: 0 errors, 0 warnings".
- verify -Stage test -NoRestore -Filter Profile: exit 0, "Passed: 207, Failed: 0".
- verify -Stage fast -NoRestore: exit 0, "Passed: 8283, Skipped: 34, Failed: 0" (run twice).
- Mutation A (accept without service.Accept): 4 red, e.g. Accept_ValidHash_WithFailingAudit_Gives503 "Expected: 503 Actual: 200"; StaleHash/ControlChars "Expected: 409 Actual: 200". Restored.
- Mutation B (naive unbounded reader that echoes the body): 9 red, e.g. Accept_MalformedBody "DoesNotContain() Failure: Sub-string found", Oversize "Expected: RequestEntityTooLarge Actual: OK". Restored.
- Criterion 2: 401 without/wrong token and non-owner 403 were already covered on main (MissingOrWrongToken_Gets401, origin loop ~:163).
- revisore-codice: VERDICT: APPROVE (low: malformed theory asserts 400 but not the invalid_body code).
- revisore-sicurezza: VERDICT: APPROVE (low: no replay test with the same valid hash; BOM row is also truncated; duplicate proposal_hash keys are last-wins on accept, already on main, rejectDuplicateKeys not set).
- Open: the 3 low findings above (none high). Slow classes not run here (none touched).
- gitleaks scan origin/main: no leaks found.
