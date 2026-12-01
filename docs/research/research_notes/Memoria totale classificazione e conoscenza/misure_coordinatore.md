# Coordinator measurements (2026-10-31, from the owner's machine)

Use these measured facts in preference to the estimates in other notes.

- Claude Code transcripts snapshot `C:\Users\volob\RyzhukArchivio\claude-projects-2026-10-31`: 3,231 files, 1.415 GB.
  - It covers roughly 2026-10-15 to 2026-10-31, about 16 days, because older transcripts had already been deleted by the 30-day default.
  - That is about 88 MB/day, or about 30 GB/year raw, for Claude Code alone, before compression and before adding other providers or PC logs.
  - The 7-18 GB/year estimate in governo_qualita.md is therefore low.
- Subagent transcripts: 1,317 `subagents\*.jsonl` files on disk. 1,307 are in the snapshot and 142 have already been copied by the hourly bridge.
- AI tools present on the machine: `~/.claude`, `~/.codex`, `~/.cursor`, `%APPDATA%\Cursor`, `~/.ollama`.
  - The process also uses DeepSeek V4 (API) and ChatGPT Plus (PROCESSO.md §13).
- Telegram: only `tools\tg-panel\data\errors.log` is on disk; messages are not stored.
- The hourly bridge task `RyzhukPonteArchivio`: last run 2026-10-31 18:13, result 0. It copies only files modified in the last 48 h.
- Sysmon (2026-10-31): no Sysmon service is installed or running. Whether the optional feature exists on Windows 11 build 26300 could not be checked, because `Get-WindowsOptionalFeature` requires elevation. Installing Sysmon or enabling the feature needs admin, so it is an owner action.
- Free RAM is about 5-6 GB. The owner's target is 6,000 MB free after local work.
