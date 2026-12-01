# AUDITMUT1 review (revisore-sicurezza, independent, read-only)

Verdict: APPROVE
Head: 56e81d9f446621d93929316bcd566f62881fcd3a

## Round 2 (fix commit 56e81d9, diff bf7da47..56e81d9)
- Finding 1 (Note :151 All()->Any()) is resolved. `A_validly_signed_note_with_a_malformed_seq_is_refused` now includes "42\u0000", which kills the mutant: the implementer quotes the red line (seq "42\0", Assert.False, Actual True). This matches the round-1 trace (TryParse accepts the trailing NUL, so only All(IsAsciiDigit) rejects it). The added "\u000042" case is extra hostile coverage: TryParse refuses a leading NUL.
- The diff is 2 test lines and `src/` is unchanged. Gate rerun at 56e81d9: STALE CHECK OK, TEST PASS, `Failed: 0, Passed: 85` (log /tmp/ryzhuk-verify-20261128-032309.log).
- Per the coordinator, the Stryker run on the two Audit files went from 101 killed / 25 survived to 109 killed / 17 survived. The 17 are the equivalents confirmed below plus All->Any, which this fix kills. No open findings.

## Round 1 (history; head bf7da47, result CHANGES)


Range: diff 7c492fc..HEAD (reuse doc + test commit bf7da47; `src/` unchanged).
Gate rerun at head: `scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~Audit.AuditC"` -> `Failed: 0, Passed: 83` (log /tmp/ryzhuk-verify-20261128-025350.log).
Severity: one low finding, but it breaks acceptance criterion 1 (a real survivor left alive and labelled equivalent). It is a one-line test fix; production code is correct.

## Findings

1. (low, must fix before merge) `src/Ryzhuk.Assistant.Core/Audit/AuditCheckpointNote.cs:151` Linq `All()->Any()` is labelled equivalent, but it is NOT.
   - Cause: .NET `long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, ...)` accepts trailing NUL characters. On runtime 10.0.15: `"42\0"` -> True, 42; `"42\0\0"` -> True, 42; `"4\0"` -> True, 4 (checked with pwsh on the same runtime).
   - Trace: `Verify` rejects only CR and the length at :85-86, so NUL reaches `CanonicalSeq(lines[1])` at :99. With `Any`, `"42\0"` has an ASCII digit, so it is not rejected at :151; `TryParse` at :156 returns 42, and `TryVerify` returns true with Seq 42 for a validly signed note whose seq line is `42\0`. The original `All(char.IsAsciiDigit)` refuses it, so the digit-only check is load-bearing, not redundant.
   - Impact if it regresses: the verifier accepts a non-canonical seq text, which breaks the canonical-form contract at :147 (two different note texts map to one checkpoint). A valid signature over that exact text is still needed, so a forger without the key gains nothing. The impact is low, but this is the exact class the task had to kill.
   - Fix: add `[InlineData("42\u0000")]` (and, for example, `[InlineData("1\u0000\u0000")]`) to `A_validly_signed_note_with_a_malformed_seq_is_refused` (`tests/Ryzhuk.Assistant.Tests/Audit/AuditCheckpointNoteTests.cs:276-288`). Prove red by hand-applying `!text.Any(char.IsAsciiDigit)` and quote the red line. None of the current inputs ("4a", "-1", " 1", "1 ", Arabic-Indic digits) kill this mutant, because TryParse rejects them anyway.

## Equivalence claims checked and confirmed
- ChainHead :29 :56 :71 :78 and Note :47 :52 :58 (String): no production code calls `AuditChainHead` or `AuditCheckpointNote` (grep of `src/` finds only the declarations), so no exception message is read anywhere.
- Note :75 Logical/Equality and :78 Boolean: `Verify` (:82-126) cannot throw. The null key and wrong algorithm are refused at :85 before any use. Indexing is guarded by `lines.Length == 6` (:93) and `StartsWith` (:105). TryParse and TryFromBase64String do not throw. NSec Verify gets only an Ed25519 key and a 64-byte span (:107, :119). So the catch is unreachable, and its original result is fail-closed (false). The catch swallows no verification failure.
- Note :86 `>` -> `>=`: the longest note that can verify is 563 UTF-16 chars (200+1+19+1+44+1 body, 1 blank, 1+1+200+1+92+1 signature line), well below 2048. A 2048-char note is refused either way.
- Note :151 Logical (first operator, A && B): "" is still refused by TryParse. More than 19 digits is refused by the leading-zero check or by overflow, and NUL padding is refused by All.
- Note :163 Logical, :165 Boolean, :171 Boolean: `CanonicalBase64` is private. It has two callers and both check the length: :99 (head.Length != 32) and :106-107 (blob.Length != 68). An empty or failed decode can never verify.
- Note :168 Arithmetic (`* 4 * 3`): a larger buffer gives the same `written`. The `/ 4 / 3` variant is killed by the round-trip test.

## New tests (checked)
- They are killing and not tautological: ChainHead :49 (exact ArgumentNullException, ParamName records); Note :39 (ParamName key); :42 Statement+String (the message assertion tells our guard apart from the NSec algorithm-mismatch error); :85 (the null public key would give an NRE that escapes the catch filter, for all five operators); :138 x2 (! and ~ round trip); :151 Equality (>= 19 against the 19 digits of long.MaxValue).
- They are deterministic: random keys, but every assertion is independent of the key; no clock, no sleep.

## New class for RECURRING-FINDINGS
- "Equivalence claim that relies on .NET number parsing": int/long.TryParse accepts trailing NUL even with NumberStyles.None, so a digit-only pre-check is a real guard. A mutant that weakens it is killable with an input like "42\0".
