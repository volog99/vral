# Agent configuration (AGENTCFG1, 2026-10-19)

The frontmatter of `.claude/agents/*.md` can be checked with
`powershell -NoProfile -File scripts/lint-agents.ps1 [-Dir <path>]` (`AGENTS OK` / `AGENTS FAIL` + one reason per violation;
exit 0 ok, 1 violations, 2 directory missing/unreadable). Self-test: `scripts/tests/agentcfg1-selftest.ps1` (throwaway files in %TEMP%).

**The lint is run manually.** It is not wired into `verify.ps1`, `close-task.ps1` or any hook (out of scope for AGENTCFG1); nothing
runs it automatically, so an agent file edited without running it is unchecked. The owner may wire it into a gate later.

## Tiers

| Tier | Agents | maxTurns cap | effort |
|---|---|---|---|
| implementers | `implementatore-*` | 80 | low/medium/high (currently high) |
| reviewers | `revisore-*` | 60 | low/medium/high (currently high) |
| scouts (haiku) | `esploratore`, `sincronizzatore-doc` | 20 | `low` (required for every haiku agent) |

Every file also needs `name` (equal to the file stem), `description`, `model` in haiku/sonnet/opus, an integer `maxTurns` >= 1, and a
report cap "at most 15 lines" under a `## Report` heading, on a `Report contract:` line, or (`revisore-*`) on the ranked-list line; a
mention in ordinary prose does not count. Keys are compared case-sensitively, as the consumer does (`MaxTurns:` fails as miscased).
Keys `permissionMode`, `hooks` and `mcpServers` are forbidden. Read-only tiers (`revisore-*`, `esploratore`; `sincronizzatore-doc`
edits docs and is excluded) need `disallowedTools` with `Edit`, `Write`, `NotebookEdit` and an explicit `tools` list without
`Edit`/`Write`/`NotebookEdit`/`PowerShell`. A name outside every tier fails closed: add the tier to `lint-agents.ps1` when adding
an agent type. Files over 256 KB or with a NUL byte fail.

## maxTurns ceiling

The harness enforces `maxTurns`: the subagent stops when it reaches the cap, so the value is a hard ceiling on its cost. The lint, when
run, checks the declared caps against the tier table; no real agent is launched to prove it (self-test case `cap-low` only
checks that a temp agent with `maxTurns: 1` passes the lint).

## Permissions and the classifier

- `.claude/settings.json` already denies `Read` on `**/bin/**`, `**/obj/**`, `**/TestResults/**`, `**/.vs/**` (permissions deny list;
  verified with grep, not edited here).
- Observed 2026-10-19, no repo test: the permission classifier denies `kill`/`taskkill` of processes, Windows Defender changes and
  writes to memory files even when an allow rule exists. These are not agent steps: the owner runs them with the `!` prefix, or an autonomous script (e.g. the process
  guard) does the work. Do not plan agent work that depends on them, and do not try to widen allow rules to get around it.
- The 15-line report cap is enforced by `.claude/hooks/report-contract.ps1` (SubagentStop: a longer report is refused once, then allowed).
