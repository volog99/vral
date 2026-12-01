# PERMISSIONS-PROPOSED: permission rules for the OWNER to paste (PROC-AUDIT-FIX, 2026-10-20)

Status: proposed, not applied. No agent edits `.claude/settings.json` or any permission setting (PROCESSO §10, §14);
the owner pastes what he accepts. Rule precedence in Claude Code: deny > ask > allow, so the deny/ask entries below keep winning over
the broader allow entries. This file is security-routed (`docs/process/SECURITY-PATHS.txt`).
Source: audit `audit-processo-1020.md` findings S6, X7, X9, T8 and the stalls recorded in `PERMESSI-DA-DARE.md` (EXEC2 gate at 3.5 GB free).
A rule matches the command line the agent types, not what a permitted script starts internally (PROCESSO §6): allowing a bot script
allows what that script does, so allow only scripts whose behaviour is fixed and tested.

## 1. Deny `--no-verify` and force-push outside the owner flow (X9)
Why: gitleaks (pre-commit hook + `security.yml`) is the only secret control (secret scanning/push protection are not available on this plan);
`git commit --no-verify` skips the local half. Force-push can rewrite `main` (Admin token bypasses the ruleset).
`close-task.ps1 -Push`, `sync-git.ps1 -Push` and `cloud-merge.ps1` run their git commands inside the script (leased deletes, fast-forward
pushes) and are NOT matched by these rules, so the owner flow keeps working.
Keep the existing `ask` entry `git commit *-n*` (do NOT replace it by exact `-n` patterns): `-n` is the short form of `--no-verify`, and
`git commit -nm "x"` only matches a substring pattern. The pattern over-matches (any commit command containing `-n`, for example in the
message, asks); that is accepted: one extra prompt is cheaper than a skipped gitleaks. It does NOT cover short flags combined BEFORE the `n`
(`git commit -an`, `-sn`, `-ann`: the text `-n` is not a substring); those are an open residual of rule matching (getopt/pflag accept combined short flags), because a
pattern broad enough to catch them (`git commit -*n*`) would ask on nearly every commit. What still stands behind a skipped local hook: `security.yml`
(gitleaks) on push, `scan-range-guard.ps1` in `sync-git.ps1`/`close-task.ps1`. Owner decision: accept this residual, or make every agent `git commit *` an `ask`. Add these `deny` entries (substring forms, so `--no-verify` anywhere is caught):
```json
"deny": [
  "Bash(git commit *--no-verify*)",
  "Bash(git push *--force*)",
  "Bash(git push *--delete*)",
  "Bash(git push *--no-verify*)",
  "Bash(git push * +*)",
  "Bash(git push * -f)",
  "Bash(git push * -f *)",
  "Bash(git reset --hard origin/*)"
]
```
Residual gaps (accepted): a combined short force flag (`git push -uf origin x`, `-fu`) is not matched by the exact `-f` forms and falls to the existing
`ask` entry `git push *` (the owner sees it, so it is a prompt, not a silent run); a substring `*-f*` deny was not used because it would match ordinary branch names (`task/x-fix`).
`--force-with-lease` is matched by `--force*` and is therefore denied for agents too; the leased deletes the process needs happen inside
`close-task.ps1`/`sync-git.ps1`. Hook-based alternative (no settings change): a PreToolUse check in `guard-dotnet.ps1` style that exits 2 on these
patterns; not written, because rules are simpler.

## 2. Repetitive safe actions that stall the factory (S6, X7)
Add to `permissions.allow` (read-only or fixed-behaviour; each one was a classifier denial or a prompt that stopped a gate or a session).
Pattern rule: an allow glob must never leave a free `*` where a path can sit (it matches `..`, so `scripts/*.ps1` also matches `scripts/../x.ps1`), and a
wildcard directly after a script name (`x.ps1*`) lets `x.ps1/../y.ps1` run: every script gets an EXACT rule plus a `<space>*` rule. The script list below is
the default; each name is a fixed-behaviour, read-only or inner-loop script. The `PowerShell(...)` entries repeat the `Bash(...)` ones one for one.
```json
"allow": [
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/actions/runs)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/actions/runs/*)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/actions/runs?*)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/actions/workflows)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/actions/workflows/*)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/actions/workflows?*)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/rulesets)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/rulesets/*)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/rulesets?*)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/branches)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/branches/*)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/branches?*)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/pulls)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/pulls/*)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/pulls?*)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/commits)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/commits/*)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/commits?*)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/compare)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/compare/*)",
  "Bash(gh api repos/RyzhukAI/RyzhukAssistant/compare?*)",
  "Bash(gh run list)",
  "Bash(gh run list *)",
  "Bash(gh run view *)",
  "Bash(gh run watch *)",
  "Bash(dotnet build-server shutdown)",
  "Bash(powershell -NoProfile -File scripts/verify.ps1)",
  "Bash(powershell -NoProfile -File scripts/verify.ps1 *)",
  "PowerShell(powershell -NoProfile -File scripts/verify.ps1)",
  "PowerShell(powershell -NoProfile -File scripts/verify.ps1 *)",
  "Bash(powershell -NoProfile -File scripts/status.ps1)",
  "Bash(powershell -NoProfile -File scripts/status.ps1 *)",
  "PowerShell(powershell -NoProfile -File scripts/status.ps1)",
  "PowerShell(powershell -NoProfile -File scripts/status.ps1 *)",
  "Bash(powershell -NoProfile -File scripts/check-docs.ps1)",
  "Bash(powershell -NoProfile -File scripts/check-docs.ps1 *)",
  "PowerShell(powershell -NoProfile -File scripts/check-docs.ps1)",
  "PowerShell(powershell -NoProfile -File scripts/check-docs.ps1 *)",
  "Bash(powershell -NoProfile -File scripts/check-instruction-drift.ps1)",
  "Bash(powershell -NoProfile -File scripts/check-instruction-drift.ps1 *)",
  "PowerShell(powershell -NoProfile -File scripts/check-instruction-drift.ps1)",
  "PowerShell(powershell -NoProfile -File scripts/check-instruction-drift.ps1 *)",
  "Bash(powershell -NoProfile -File scripts/lint-brief.ps1)",
  "Bash(powershell -NoProfile -File scripts/lint-brief.ps1 *)",
  "PowerShell(powershell -NoProfile -File scripts/lint-brief.ps1)",
  "PowerShell(powershell -NoProfile -File scripts/lint-brief.ps1 *)",
  "Bash(powershell -NoProfile -File scripts/pick-reviewer.ps1)",
  "Bash(powershell -NoProfile -File scripts/pick-reviewer.ps1 *)",
  "PowerShell(powershell -NoProfile -File scripts/pick-reviewer.ps1)",
  "PowerShell(powershell -NoProfile -File scripts/pick-reviewer.ps1 *)",
  "Bash(powershell -NoProfile -File scripts/ref.ps1)",
  "Bash(powershell -NoProfile -File scripts/ref.ps1 *)",
  "PowerShell(powershell -NoProfile -File scripts/ref.ps1)",
  "PowerShell(powershell -NoProfile -File scripts/ref.ps1 *)",
  "Bash(powershell -NoProfile -File scripts/gate-summary.ps1)",
  "Bash(powershell -NoProfile -File scripts/gate-summary.ps1 *)",
  "PowerShell(powershell -NoProfile -File scripts/gate-summary.ps1)",
  "PowerShell(powershell -NoProfile -File scripts/gate-summary.ps1 *)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/stato.py get *)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/stato.py show *)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/stato.py list)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/stato.py list --attive)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/stato.py list --json)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/stato.py list --attive --json)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/stato.py digest)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/stato.py can-launch)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/stato.py cloud-status)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/stato.py cloud-status --json)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/stato.py ultimo-evento)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/ledger-lint.py)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/ledger-lint.py *)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/pulitore.py --branches --dry-run)",
  "Bash(python -I C:/Users/volob/.claude/tools/sessions/pulitore.py * --dry-run)"
]
```
Allow rules are reviewed as a SET: two allowed scripts, where one writes the state the other trusts, are a no-prompt primitive. Hence `stato.py` is allowed
only for its read-only subcommands (`get`/`show`, `list`, `digest`, `can-launch`, `cloud-status`, `ultimo-evento`); `add`, `move`, `advance`, `heartbeat`, `cost-add`,
`cloud-start`, `cloud-end`, `set-max`, `set-max-cloud`, `clear-pid`, `init` stay a prompt (they can record any pid, mark real tasks failed, change limits, add costs).
Deliberately NOT in the list (M2, re-review): `make-brief.ps1`, `review-pack.ps1`, `review-dispatch.ps1` and `permissions-audit.py`. Each takes a free output or root parameter (`-Out`, `-Root`, `-Force`, `--out`, `--settings`): with a rule `<script> *` the agent could write a chosen file anywhere (for example over `%USERPROFILE%\.claude\settings.json`, a hook script or `.claude/agents/*.md`) with no prompt, which breaks the premise of this section (fixed behaviour, read-only). An allow glob cannot pin the value of a flag (a free `*` matches `..`), so these four stay a prompt. If the owner wants them silent, the script must first refuse an output path outside `%USERPROFILE%/.claude/tools/sessions/briefs/` and refuse `-Root`/`-Force`/`--settings` overrides outside a test switch, with a self-test; then add the rule. Not done in this task (the scripts and their self-tests are outside its scope).
`git worktree add/remove` is not allowed here: a name pattern would leave a free `*` (`.claude/worktrees/../../x` matches); the launcher and `close-task.ps1` create and
remove worktrees, a typed one is a prompt. Optional extra `deny` entry: `"Bash(git worktree *..*)"`.
`gh api` is limited to explicit read endpoints (GET is the default verb). Pair them with these `deny` entries; they are substring forms on purpose, because
the verb or the body can be attached to the flag (`-XPUT`, `--method=PUT`, `-fenforcement=disabled`, `--input=x`). Flags can also be COMBINED (pflag/getopt:
`-iXDELETE`, `-iffoo=bar`), and then neither `*-X*` nor `*-f*` matches. So the first two entries deny ANY flag, before or after the endpoint: only a bare
`gh api <endpoint>` read can run. The substring entries stay as a second layer:
```json
"deny": [
  "Bash(gh api -*)",
  "Bash(gh api * -*)",
  "Bash(gh api *-X*)",
  "Bash(gh api *--method*)",
  "Bash(gh api *-f*)",
  "Bash(gh api *-F*)",
  "Bash(gh api *--field*)",
  "Bash(gh api *--raw-field*)",
  "Bash(gh api *--input*)",
  "Bash(gh api *..*)",
  "Bash(gh auth token*)",
  "Bash(gh auth refresh*)"
]
```
What this covers: a typed `gh api` command that carries ANY flag (`-X`, `-f`, `-F`, `-i`, `-H`, `--jq`, attached, `=` or combined spellings) is denied, so a write
verb or body cannot be added; reads without flags (the default verb is GET) run. It also denies `..` in the command. Costs: no `--jq`/`-q`/`-i`/`-H` on `gh api`
(filter the output outside), and the substring entries over-match an endpoint containing `-f`/`-F`. What it does NOT cover: a script that calls the API
(a rule matches only the typed command, PROCESSO §6); a flag-like text inside a quoted endpoint is also denied. A write that is not typed as `gh api`
(`gh pr merge`, `gh repo edit`, `gh workflow run`) is outside these rules and stays under the existing `ask`/classifier. The same reasoning applies to
`git push` and `git commit` above: combined short flags are the residual, and it falls on the existing `ask`.
Keep the existing `ask` entries (`close-task.ps1`, `context-pack.ps1`, `git push *`, force worktree variants): ask beats the broad allow.
`cloud-merge.ps1`, `github-setup.ps1`, `sync-git.ps1` and `close-task.ps1` are deliberately NOT in the list (merge/push, rulesets and settings changes with `-Apply`).
Review before pasting:
- The sessions-dir path is the literal path the agent types (forward slashes shown); adjust it to the exact form used in the commands.
- `gh api repos/RyzhukAI/RyzhukAssistant/<read endpoints>` returns issue, PR and Actions data: untrusted data (PROCESSO §9).

## 3. Closed list of processes the bots may close (S6, S7)
The kill path is the Pulitore/Guardiano bots only (zero token), with this closed list verified by the owner; never by hand from the Coordinator.
A name that is not on the list is never closed. Add the bot commands (not `taskkill`/`Stop-Process` themselves) to the allow list, e.g.
`Bash(python -I C:/Users/volob/.claude/tools/sessions/pulitore.py --branches --dry-run)` (only the `--dry-run` forms are allowed above; `--apply`/`--force` stay a prompt, because pulitore trusts the pid that `stato.py move` stored and kills it, and it has no name list of its own), so the denials stop stalling gates:
- `dotnet build-server shutdown` (the supported command, not a kill);
- `csharp-ls` (language server child of a finished session);
- `PhoneExperienceHost`, `NVIDIA Overlay`, `NitroSense`, `CrossDevice` (optional apps, owner memory "Free RAM": close by path);
- an orphan `testhost`/`dotnet` whose parent run has finished (pid + start time recorded by the run; never a process of a running gate);
- the window/terminal of a task whose state is `unita`/`chiusa` and which `finestra-idle.ps1` reports `IDLE`.
Never closed, by any bot or agent: `claude` sessions (coordinator, task or other windows), Windows Terminal, anything under `C:\Windows`,
Windows Defender / Security services, startup programs, and any process the run did not start unless it is on the list above.

## 4. Notes
- Cloud limit (T9): 240 USD is a warning threshold (PROCESSO §9, `docs/operations/CLOUD-RUNBOOK.md`); nothing to paste here. The stato.py comment/docstring fix is
  listed in the runbook (the coordinator edits `stato.py`).
- Actions minutes budget (S5): `GITHUB-ACTIONS.md` (planned under `docs/operations/`) does not exist on `main` (it lives on `task/ACTIONS1`), so the wording is kept here
  until that task merges, then move it there: GitHub Pro includes 3000 Actions minutes per month; Windows runners bill 2x (1 real minute = 2 billed),
  so 3000 included minutes are about 1500 real Windows minutes. The Cassiere runs `actions-usage.ps1` daily and warns on Telegram at 50% (1500 billed
  minutes) and at 80% (2400 billed minutes) of the included amount; push `task/**` (which triggers `ci-gate`) once at the end of a slice, not on every commit.
- A prompt-submit hook that warns when a token pattern (`gh[pousr]_`, `github_pat_`) is pasted (X2) and a hook-free replacement of the cheap guards by a bash
  hook (T8) are owner decisions; not proposed as settings text here.
