# SPOTLIGHT1 report
Base origin/main 8af08ba; head: see `git log task/SPOTLIGHT1` (report commit follows the code commits).
- verify -Stage build: exit 0, "BUILD PASS: 0 errors, 0 warnings". -Stage fast -NoRestore: exit 0, "Passed: 7165, Skipped: 34, Failed: 0". Slow classes not run (none touched).
- Files: UntrustedText.cs (Spotlight, NewNonce via RandomNumberGenerator, 16 hex), ChatService.cs, MemoryService.cs (SplitUnverified), ResearchModels.cs, SpotlightTests.cs (new), ResearchReportTests.cs and ResearchEndpointsTests.cs [modifica-test] (old fixed delimiter -> nonce delimiter).
- Crit 1/2: SpotlightTests helper tests (forged close, wrong nonce, nested, invisible, weak nonce, random nonce).
- Crit 3: chat tests on built system message (untrusted summary; untrusted conversation; owner rule stays outside; trusted case StartsWith AnswerSystemPrompt, no sentence = unchanged).
- Crit 4: research tests use nonce delimiters; page cannot write "<<<".
- Crit 5 mutation: no stripping -> red Spotlight_removes_a_forged_closing_delimiter... and ..._invisible_characters_or_nested_fragments; chat spotlight disabled -> red both chat spotlight tests. Reverted. Research report test cannot forge the real nonce, so it is not red by that mutation (covered by helper tests).
- Honesty: the helper was written before its tests (red-first not observed); mutation runs are the proof.
- Review: revisore-codice APPROVE (minor: vacuous research forge check removed). revisore-sicurezza BLOCK on 2 mediums, both fixed: owner rules were wrapped (now only the unverified section is wrapped unless the conversation itself is tainted, as the brief requires); wrong-nonce forged delimiters now defanged. No re-review run after the fixes.
- Open: LOW GuardOutgoing runs after Spotlight, which drops private-use chars the quarantine normaliser keeps; no production path traced. A tainted conversation still wraps the owner rules (brief design, owner to confirm).
