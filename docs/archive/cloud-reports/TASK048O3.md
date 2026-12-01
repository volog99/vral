# TASK048O3 report (profile accept-hash, GAP1 slice 5)
Base 50e418b; head = commit "TASK048O3: ..." plus the review-fix commit on task/TASK048O3 (see git log).
Commands: verify -Stage build exit 0 "BUILD PASS 0 errors, 0 warnings"; -Stage fast -NoRestore exit 0 "Passed 7089, Failed 0, Skipped 34"; targeted Profile+ChatEndpoints tests "Passed 226" then (after review fixes) 66 passed.
Files: ProfileEndpoints.cs, ProfileService.cs, AssistantProfile.cs (ProposalChanged), ChatPanel.cs, ProfileEndpointTests.cs, ProfileServiceTests.cs, ChatEndpointsTests.cs (~75 lines src+tests).
Design: GET /profile adds proposal_hash (SHA-256 over proposal fields+timestamp); POST /profile/accept body {"proposal_hash"}; checked inside the store lock after emergency stop/file-invalid/no-proposal; missing or stale -> 409 proposal_changed, audited profile.refused (code only), Italian message; panel sends the hash.
Criteria: 1 ProfileEndpointTests.Put_ByTheOwner_Activates..., Get_ReturnsBothSlots...; 2 Accept_WithStaleOrMissingHash_Is409_Audited_AndAcceptsNothing; 3 same test (audit count + message) and ChatEndpointsTests asserts proposal_hash:prfHash; 4 existing profile tests green (updated to the new Accept signature).
Red evidence: with the hash check disabled (mutation, reverted) the new test failed "Assert.Equal() Failure: Values differ".
Slow classes: none touched. gitleaks binary missing: regex scan of git diff origin/main..HEAD found nothing.
revisore-codice: APPROVED (no blocking findings).
revisore-sicurezza: APPROVE WITH FIXES, all low, no exploitable bug.
Open findings: no hostile-pass tests of POST /profile/accept body (malformed, oversize, utf-7, text/plain) and no failing-audit test for the new refusal (both low, tests only; RECURRING-FINDINGS candidate "existing route gains a body, hostile pass not extended"). Optional: panel does not auto-reload after proposal_changed.
Fixed from review: panel test asserts proposal_hash:prfHash; 409 body asserted not to echo the hash.
