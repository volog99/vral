> Superseded (archived 2026-10-26): note of 2026-10-19 on worktree LSP noise; current rules: docs/process/PROCESSO.md (sec. 3)
# LSP diagnostics noise from `.claude/worktrees` (PROC5)

Task worktrees live inside the repo (`.claude/worktrees/<task>`), so a C# language server started at the repo root can index each worktree copy of the solution and report duplicate symbols/diagnostics.

## What exists
- Claude Code itself: no documented project or user setting to exclude directories from LSP diagnostics was found (an agent query on 2026-10-19 reported none; not independently confirmed in the official docs). No `settings.json` or other global/user config was edited.
- Repo-level, added by PROC5: `omnisharp.json` at the repo root with `FileOptions.SystemExcludeSearchPatterns` for `**/.claude/worktrees/**`, `**/.worktrees/**`, `bin`, `obj`. It is honoured only by OmniSharp-based servers; whether the language server used by Claude Code reads it is NOT verified. `.claude/worktrees/` is already in `.gitignore` (version control only).

## Practical rule
Start the editor/LSP from the worktree you are editing (cwd = that worktree), not from the main checkout, and use `scripts/ref.ps1` for symbol lookup (Roslyn index, unaffected). If noise persists, report which server is used so a server-specific exclude can be added.
