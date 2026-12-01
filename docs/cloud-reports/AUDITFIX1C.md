# AUDITFIX1C — report (GAP-S2)
✅ ESITO: base c3b1f72 (origin/main), head 6c456a9; 8 label-only permissions now denied with audit + marker guard. SERVE DA TE: decidere su governor_manage e sul pannello (sotto).
- verify -Stage build: exit 0, "BUILD PASS: 0 errors, 0 warnings"; -Stage test -Filter PolicyEngine|Permission|Architecture: exit 0 "TEST PASS"; -Stage fast -NoRestore: exit 0 "Passed: 8270, Failed: 0, Skipped: 34". Slow classes not run (cloud).
- Files: PermissionCatalog.cs +17 (NotYetEnforced), PolicyEngine.cs +7 (step 0.6 deny "permesso non ancora applicato"), tests Policy/NotYetEnforcedPermissionTests.cs +64, Architecture/NotYetEnforcedPermissionSourceRuleTests.cs +108 (196 lines).
- C1 red first: "delete_files, origin: OwnerCommand, mode: Supervised [FAIL]" (8 names x every origin x every mode x G0/G1 x owner rule null/allow/ask/deny).
- C2 mutation (git_commit removed from marker): "permission without an enforcement site, add it to PermissionCatalog.NotYetEnforced: git_commit".
- C3 mutation (literal "git_commit" added in src): "stale NotYetEnforced marker (the permission now has a site, remove it from the marker): git_commit".
- C4: PermissionSyncService untouched; Permission* tests green.
- revisore-codice: VERDICT: APPROVE (3 LOW). revisore-sicurezza: VERDICT: APPROVE (3 LOW). Fixed: name-based exemption, owner-rule variants in theory.
- Open LOW: governor_manage has no gate caller (exempt by name, also a label); panel/graph and OS sync still show the 8 as "on" though always denied (label/state drift: candidate RECURRING-FINDINGS class); literal scan = evidence, not proof.
- Declared: ToolCallsEndpoints plan.Capability would deny a tool with one of the 8, but PlanToolCall never yields them (security review): no behaviour change today.
- Why not in the bot: no new script added.
- gitleaks scan origin/main: no leaks found.
