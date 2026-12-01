---
name: resoconto
description: Report comparing the old agent configuration (before DEC-031) with the strengthened one, measured on real subagent runs (owner-invoked only).
disable-model-invocation: true
---

# Resoconto squadra agenti (DEC-031)

1. Run `powershell -NoProfile -File scripts/agent-usage.ps1` from the repo root (on Linux `~/.dotnet/tools/pwsh`). Never read transcripts yourself: the script output is the only data source. If it fails, say so in one line with its error and stop.
2. Configuration: for each file in `.claude/agents/` take `model`, `effort`, `maxTurns` now and before DEC-031 with `git log --format=%h -1 --grep="DEC-031"` then `git show <hash>^:.claude/agents/<file>` (frontmatter lines only, grep `^(model|effort|maxTurns):`).
3. Write the report in Italian to `.claude/reports/resoconto-<yyyy-MM-dd-HHmm>.md` (create the folder) and reply with its path plus the "Conclusioni" section:
   - **Configurazione**: one table, agent | attuale (prima) | migliorata (ora).
   - **Utilizzo a confronto**: per agent, the old-model row vs the new-model row from the script (runs, PASS %, BLOCKED, turni medi, durata media, token in/out medi); then the per-model totals.
   - **Consumo**: share of total input/output tokens by model (output tokens are a lower bound; say how many runs have outcome "unknown" from the Totals line) (Opus spends the Max quota faster: say how much more per run, from the numbers).
   - **Conclusioni** (max 5 points): better / worse / no difference per role, only where both sides have at least 5 runs; otherwise write "campione insufficiente (n=…)". Recommend keeping, reverting or adjusting each change (DEC-031 says revert if no quality gain). Never invent numbers; distinguish measured vs inferred.
