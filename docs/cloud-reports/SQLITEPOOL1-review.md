# Review SQLITEPOOL1 (revisore-sicurezza)
Verdict: APPROVE
Head: 6dcce4cbcec22f48885a09cf9ccf840f01621886

## Round 2 (focused re-review of 4d73ae32..6dcce4cb; ceefb12f red self-test, 6dcce4cb fix)
Round 1 findings (head 4d73ae32, Verdict CHANGES): (1) qualified-name bypass + 6 pooled sites left, (2) string-literal-unaware scanner, (3) overstated count / doc wording.

1. Qualified-name bypass: FIXED. `$newConnection` = `(?<![\w.])new\s+(global::)?([A-Za-z_]\w*\s*\.\s*)*SqliteConnection(?=\s*\(|\s*$)` (scripts/lint-tests.ps1:53) matches
   `Microsoft.Data.Sqlite.SqliteConnection(`, `global::...`, and `(` on the next line; does not match `SqliteConnectionStringBuilder`/`SqliteConnectionFactory`.
   My round-1 scratch file (A.cs/B.cs/C.cs shapes) now: all flagged. Scratch OK.cs (qualified + Pooling=false, builder, next-line paren with ")" in a string, verbatim, raw interpolated, StringBuilder, Factory, `new Foo.Bar(`) -> 0 false positives.
   6 sites converted to SqliteConnectionFactory.Open (ChatConfigurationTests:70, ChatModelRoutingTests:286/537, OrchestratorTests:327, OrchestratorVerdictTests:299, WeeklySummaryEndpointsTests:340): `.Open()` removed only, usings present, no assertion/retry/wait change; touched tables (chat_*, goal_activities child rename) have no FK parent drop, same reasoning as round 1. Real tree: LINT PASS; self-test all PASS (9 new Pool2 cases incl. qualified, global::, next-line paren, paren in regular/verbatim/char/raw literal not excused by a later Pooling = false).
2. Scanner (Get-ConstructorArguments, lint-tests.ps1:60-130): FIXED for regular/verbatim/raw/char literals and comments (block + trailing dropped, proved: `/* Pooling = false */` and `// Pooling = false` do not excuse; `"a(b.db"` followed by a later `Pooling = false` string is flagged). Fail-closed direction kept (unterminated/next-line non-paren -> flagged).
3. Help block merged, counts corrected in docs/cloud-reports/SQLITEPOOL1.md (27 pooled + 8 via variable + 6 qualified = 41 in 28 files; red line 35 = 27 + 8 consistent).

## Optional / low (not blocking)
- Residual evasion needs deliberate effort: `new` and the type name on different lines; a verbatim literal that starts with an escaped quote (`@"""x"`) is read as a raw-string opener and can swallow up to 9 lines. A one-line `/* new SqliteConnection(...) */` is a harmless false positive. No concrete accidental path found.
- spec bullet 2 in docs/cloud-reports/SQLITEPOOL1.md still says "stessa istruzione" while the rule scans the constructor argument list; wording only.

## Checked and sound
Allow file unchanged (no entries); red-first (ceefb12f self-test failed on old rule per coordinator; 6ac2f525 LINT FAIL 35 confirmed in round 1); factory semantics (WAL, FK ON, busy_timeout 5000, Pooling forced false) match production.
New finding class for RECURRING-FINDINGS: "lint rule keyed on a short type name misses the fully-qualified/aliased form of the same call".
