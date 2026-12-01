---
name: ciclo-revisione
description: Run the review/fix loop of one task with bounded rounds and turns — pick the reviewer, brief it, route findings back to the author, focused re-review, decide. Use when an implementer reports DONE.
---

# Ciclo di revisione (DEC-005, DEC-032)

1. **Reviewer**: `scripts/pick-reviewer.ps1 -Repo <worktree> -FromGit`. `revisore-sicurezza` → security review; `revisore-codice` → correctness review; `both` → run both (in parallel); a diff > 1000 lines always gets `revisore-sicurezza` too. Never the author's agent.
2. **Brief (≤ 12 lines)**: worktree, exact diff range (`git diff <merge-base> HEAD`, or only the fix commits on a re-review), brief path, implementer report path, the 3-6 riskiest points to check, the stated risks/deviations to judge, "write findings progressively to `<reviews_dir>/<ID>/review-<ID>-<reviewer>.md` (default `%USERPROFILE%\.claude\tools\sessions\briefs`; exactly one `Verdict:` line and one `Head: <sha>` line, PROCESSO.md sec. 15), verdict APPROVE / APPROVE WITH FIXES / BLOCK, reply ≤ 12 lines".
3. **Red-first check**: a criterion without a quoted red line (or a reverted mutation with its red line) goes back to the implementer for that evidence; the reviewer's opinion does not replace it. Mechanical proof of the red: `scripts/red-proof.ps1 -Repo <worktree>` (or `review-pack.ps1 -RedProof`); `RED-COMPILE` or `GREEN` is not proof of red.
   Optional: the reviewer may attach `scripts/mutation-diff.ps1 -Base <base>` output (advisory, never a gate); a `[security]` survivor is a mandatory checklist point.
4. **Findings → author**, by the one fix rule of PROCESSO §3 step 4 (round 1 SendMessage to the same implementer if its context is alive, from round 2 a fresh one): blocking + every optional that is a defect in its own diff, each with "red first, quote the line". Pure style nits: skip.
5. **Re-review**: only the fix commits, same reviewer type, turn budget < 35. Max 2 rounds (PROCESSO §3 step 4): a third failure on the same point → diagnosis with evidence before another try.
6. **Decide**: APPROVE with no UNCHECKED item → `integra-task`; UNCHECKED items → a focused review of exactly those first. New finding classes → one line each in `docs/process/RECURRING-FINDINGS.md`.
7. An agent stopped at its cap without a report: SendMessage "commit WIP, write the report file, deliver now" — never relaunch from scratch.
