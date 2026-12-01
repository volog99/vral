> Superseded (archived 2026-10-26): measurements of 2026-10-14; current rules: docs/process/PROCESSO.md (sec. 13)
# Token efficiency — measurements and rules (2026-10-14)

Source: transcripts of one long coordinator session (TASK-003b/003c, agent activity, prompt skill), 908 coordinator
turns and 104 subagents. Script: measured from the session JSONL `usage` fields. "Input-equivalent" weights cache
writes 1.25x and cache reads 0.1x.

## Where the tokens went
| Area | Input-eq | Share | Cause |
|---|---|---|---|
| Implementer subagents (25) | 23.3M | 47% | long runs: context grows to 150-168k and is re-paid every turn |
| Coordinator session | 14.1M | 28% | 908 turns x ~123k average context; 59k fixed baseline; 18 compactions |
| Reviewers (code + security, 41) | 7.9M | 16% | whole-file reads of large sources |
| Other (scouts, docs, research) | 4.7M | 9% | — |

Measured drivers:
- Single largest item: one implementer (T10) ran 458 turns up to 168k context = 7.35M (20% of subagent spend).
  Typical bounded slices cost ~0.6M.
- Subagents did 442 whole-file reads (~1.1M tokens before re-paying), top: `CodingTaskLifecycleTests.cs` (102 KB, read
  470k chars in total), service classes of 50-70 KB, design specs read whole.
- 86 full gate runs for ~25 implementer dispatches (rule: one each); ~6.5 h of waiting, little token cost.
- After each coordinator compaction the full text of every skill invoked earlier is re-injected (~1M chars total).
- One implementer edited the wrong worktree: rework and a manual patch transfer (quality and tokens).

## Rules applied (agents and `ryzhuk-task` skill)
1. Slices of about 8 files or fewer; split larger tasks before dispatch.
2. Briefs carry `path:line` ranges and the pasted spec lines, not whole-document paths.
3. Agents read with Grep then ranged Read; whole files only when small or mostly edited; capped shell output.
4. Full gate exactly once per dispatch, again only after fixing a failure it reported.
5. Reports capped (owner request 2026-10-14): implementer, test-fixer, docs-sync 15 lines; code review 20; security review 30; no diffs or code in reports.
6. Implementers verify `git rev-parse --show-toplevel` before editing.
7. One coordinator session per task; heavy process skills only when that stage runs; no source/log reading in the
   coordinator (repo-scout, or local models via the `local-first` skill for long logs/diffs).
8. Coordinator messages to the owner: a few short lines; long briefs go in a file the agent reads, not inline.

## Not changed / follow-ups
- Large files (`CodingTaskLifecycleTests.cs` 102 KB, `MissionRunner.cs` 72 KB, `TranscriptActivityCollectorTests.cs`
  75 KB): splitting them would cut review/implementation reads further; candidate refactor task, not done here.
- The ~59k fixed baseline is mostly the harness system prompt and tool schemas; only plugins/connectors are under our
  control. Re-measure after the rules above have been used on a few tasks, with the same script.

## Re-measurement and enforced rules (2026-10-15)
Tool: `python %USERPROFILE%\.claude\tools\token-report\token_report.py <session.jsonl> [--since ISO]` (per-agent
input-eq, turns, peak context, whole-file reads). Since the 2026-10-14 rules: 53.65M input-eq, subagents 80% (115);
the largest implementers still ran 126-167 turns at the ~166k context ceiling (~2-2.5M each).
Text filling subagent context, by tool: Read whole 30% (433 reads, 73 over 20k chars), Read ranged 29%,
Bash grep 16%, Grep 8%, git 8%, other shell 6%, gate output 1.4%. The prose rule on ranged reads was not followed.
Enforced now (hooks, `.claude/settings.json`):
- `.claude/hooks/guard-read.ps1`: Read of a file over 24 KB needs `limit` <= 400 (Grep -n first). Edit works after a
  partial Read (verified).
- `.claude/hooks/guard-dotnet.ps1` rule 3: `cat`/`Get-Content` of a whole file over 24 KB is blocked in the shell.
Next levers (not applied): split slices that exceed ~60 turns; Grep tool with `head_limit` instead of Bash grep;
batch small follow-ups into one dispatch; one review agent for several small diffs; re-measure with the tool above.
