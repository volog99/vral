# Re-review PERMREAL1B fixes (revisore-sicurezza, read-only)
Verdict: APPROVE
Head: 15ead6f
Range: 4d7233d..15ead6f (worktree /home/user/RyzhukAssistant/.claude/worktrees/permreal1b)

## Previous findings
- F1 fixed: src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:227-231 denies "modalita' non gestita" when the shared step is None and the
  mode is not Manual/Supervised/Mission/Sandbox (allowlist). Enum (src/Ryzhuk.Assistant.Contracts/Enums.cs:42) has exactly those four plus
  Locked/SafeMode/EmergencyStop, which return Locked/SafeMode/Final before the check, so defined-mode outcomes are unchanged. Owner rule
  is only applied on Allow, so it cannot re-open the deny. Test PermissionPreconditionTests.Undefined_autonomy_mode_is_denied_for_every_origin
  ((AutonomyMode)99, G0 and G2, every origin, asserts Deny + "non gestita") fails if the check is removed (G2 owner -> Allow; untrusted -> other reason).
- F2 fixed: PermissionCheck.cs:30,33,36 anchor with \A...\z. Tests Trailing_newline_makes_action_and_correlation_invalid and
  Trailing_newline_makes_capability_invalid assert exact "invalid" output and would fail with the old dollar anchor.
- F3 fixed: AssistantServicePermissionCheckTests.Active_owner_deny_rule_for_the_capability_denies_and_cites_the_rule uses the real DI
  OwnerRuleService/OwnerRulePolicySource (scope action:write_files), asserts Allow before and Deny citing rule.Id after; removing
  AssistantService.cs:939 OwnerRule makes it fail.

## New issues introduced
- None. Undefined mode in audit autonomyMode renders as a number (no free text).

## Evidence
- Filtered gate (3 touched classes): TEST PASS, Passed: 165, Failed: 0 (log /tmp/claude-0/-home-user-RyzhukAssistant/3aebc358-d4f1-5d4d-a404-5b636a36eeae/scratchpad/verify.log).
- Pre-existing gap from review 1 (PatchConfig accepts an undefined autonomy_mode) remains out of this slice; not re-raised.
