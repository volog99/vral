# Review PERMREAL1B (revisore-sicurezza, read-only)
Verdict: REQUEST_CHANGES
Head: 4d7233d
Range: 49d9a20..4d7233d (worktree /home/user/RyzhukAssistant/.claude/worktrees/permreal1b)

## Blocking
### F1 (medium) Precondition allows any unknown AutonomyMode (fail-open default)
- src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:184 returns SharedStep.None for every mode that is not EmergencyStop/Locked/SafeMode,
  and :236 then returns "shared.Decision ?? PolicyDecision.Allow(...)". An undefined value such as (AutonomyMode)99 therefore yields Allow
  for G2 with the permission on (any origin except untrusted_content), while DecideCore for the same request throws at :113 (fails closed).
- Reachable state: AutonomyMode carries a type-level JsonStringEnumConverter, which accepts integers (scratch probe:
  {"autonomy_mode": 99} deserializes to 99, Enum.IsDefined=false). PATCH /config (src/Ryzhuk.Assistant.Api/AssistantApiHost.cs:353 ->
  AssistantService.PatchConfig, src/Ryzhuk.Assistant.Core/Runtime/AssistantService.cs:648) has no Enum.IsDefined check, and an approved
  self-initiative config.patch replays the same payload (AssistantService.cs:139). Only RecoveryConfigValidator rejects it, at the next start.
- Attack once PERMREAL1C-G wire IPermissionCheck: a prompt-injected self-initiative config patch with an integer mode is approved by the
  owner (or sent by mistake); every site precondition (repo commit, memory_write, self_improve_experimental) then answers Allow in a mode
  the engine itself cannot interpret, violating .claude/rules/security.md "unknown state denies".
- Fix: in PreconditionCore allow only Manual/Supervised/Mission/Sandbox explicitly (switch, default Deny "modalita non gestita"); add a
  PermissionPreconditionTests row with (AutonomyMode)99 -> Deny for G0 and G2. (Separate pre-existing gap, not this slice: PatchConfig
  should reject an undefined autonomy_mode with 422.)

## Optional (non-blocking)
### F2 (low) Audit field validators admit a trailing LF
- src/Ryzhuk.Assistant.Core/Policy/PermissionCheck.cs:30,33,36 anchor with a dollar sign, which in .NET also matches before a final LF.
  Scratch probe: "mission.create\n" and "corr-1\n" both match. So an action, correlationId or capability ending in LF reaches the audit
  record raw (detail "action=... correlation=corr-1<LF> origin=..."); the ledger JSON-escapes it, so no line forging, but the
  "no free caller text" contract of criterion 4 is not met for that input. Fix: anchor with \z; add those two inputs to the invalid tests.
### F3 (low) Criterion 3 "same owner rule" has no regression test through the service
- AssistantService.cs:939 passes OwnerRule today (correct), but AssistantServicePermissionCheckTests never configures an owner rule;
  deleting that line keeps every PERMREAL1B test green, and a site would then ignore an explicit owner deny rule on the capability.
  Fix: one test with an active deny rule on action:write_files -> CheckPermission Deny citing the rule.

## Checked and sound
- DecideCore refactor: step 0 control plane still first; 0.5/0.6/1/2 map to Final+Finish exactly; Locked keeps
  LethalTrifecta(UntrustedClamp(..)) without cross-cutting; SafeMode keeps LethalTrifecta(UntrustedClamp(CrossCutting(..))); step 5
  unchanged; ApplyOwnerRule unchanged. Outcomes identical for every defined mode.
- Precondition table vs spec 4.1: empty capability, unknown and control-plane capability (unknown deny), marker, off, emergency_stop,
  locked/safe_mode G0 only, untrusted_content deny in every mode, out of scope, owner rule Deny->Deny / Ask->Deny / Allow no effect,
  rule store failure -> Uncovered(Ask) -> Deny. Paused denies in AssistantService.CheckPermission under the same lock and
  ResolvePermission as EvaluateForGate.
- PermissionCheck: null/whitespace capability denies without engine call; engine exception -> Deny, text not copied; non-Allow outcomes
  (RequireApproval/SandboxOnly) -> Deny; audit throw swallowed, verdict stays Deny; no caller "approved" parameter; reason is engine text
  (owner rule ids already cited the same way by Decide). Actor labels identical to AssistantService.ActorLabel (:1331). The Policy->Audit
  architecture map entry adds no security exposure. Tests can fail (matrix expectations written from the table; paused test needs the branch).

## New finding classes (for RECURRING-FINDINGS)
- Denylist default-allow over an enum: a security switch that names the denied values and allows the rest lets an undefined enum value
  (integers accepted by JsonStringEnumConverter) through; allowlist the permitted values and test an undefined cast.
- .NET dollar anchor admits a trailing newline: validators for audit/log fields must anchor with \z.
