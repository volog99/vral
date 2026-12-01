ESITO: ✅ BESTPRACT1 fatto: 31 miglioramenti con fonte ufficiale in docs/cloud-reports/BESTPRACT1-research.md, 8 idee scartate, self-test ALL PASS.
SERVE DA TE: scegliere quali righe attuare. Priorità: 1 (@AGENTS.md), 2 (onFailure block sulle guardie), 3-4 (push e comandi cloud senza prompt, riga 3 solo dopo la 2).
Base origin/main d7a96a5; head d2e094a + questo commit (rapporto + ritocco riga 3).
Comandi: self-test bestpract1 exit 0 ALL PASS (rosso prima del rapporto: "FAIL S1 report -- report not found"); verify -Stage build exit 0 "BUILD PASS: 0 errors, 0 warnings"; verify -Stage fast -NoRestore exit 0; gitleaks scan origin/main exit 0 "no leaks found".
S6: git diff --name-only origin/main = docs/cloud-reports/BESTPRACT1-research.md, scripts/tests/bestpract1-report-selftest.ps1 (+ questo rapporto, voluto dal prompt cloud).
File: BESTPRACT1-research.md +70, bestpract1-report-selftest.ps1 +183. Classi Slow: nessuna toccata.
revisore-codice: VERDICT: APPROVE (1 med: onFailure, subagentPromptCacheTtl e MAX_SUBAGENT_SPAWN_DEPTH da confermare; li ho letti nelle pagine hooks, prompt-caching e sub-agents).
revisore-sicurezza: VERDICT: CHANGES, poi APPROVE su d2e094a (righe 3, 4, 6 e 18 corrette con i rischi scritti; aggiunto *heads/main* alla riga 3).
Aperti (low): righe 12 e 30 con fonte debole; per la riga 30 il file da cambiare CLAUDE.md è solo un segnaposto; l'interazione memory/disallowedTools (riga 18) non è verificata.
Non letti: le code delle pagine hooks, sub-agents, skills, sandboxing e mcp (elenco in "Not checked"); nessuna impostazione è stata provata.
Deviazione: una modifica al self-test fatta con un heredoc python (regola 1 del prompt); il file è stato poi rivisto e ritestato.
