<!-- Template brief processo v2 (script PowerShell non di gate con self-test in una cartella usa e getta). Genera il brief con
     powershell -NoProfile -File scripts/make-brief.ps1 -Task <id> -Type script [-Area <area>] [-Tipo normale|src|sicurezza] [-Goal "..."] [-Criteria "a;b"] [-Items "path:1-40;Simbolo"] [-Worktree <path>]
     (parte fissa docs/process/briefs/TESTA.txt in testa), compila i {{segnaposto}} rimasti, poi scripts/lint-brief.ps1 deve stampare BRIEF OK.
     Con -Tipo src|sicurezza aggiungi `Consumatori:` (chi legge ogni nuovo tipo, rotta, tabella, flag o contatore; vedi feature.md). -->
Task: {{ID}}
Worktree: {{absolute path}} (primo comando `git rev-parse --show-toplevel`; se diverso fermati)
Agente: implementatore-pannello-script. Rule files to read: powershell-script
Obiettivo: {{OBIETTIVO}}
File:
{{FILE}}
Criteri:
{{CRITERI}}
ErroriNoti:
{{ERRORI}}
Tetti: letture 25, turni 60, diff 400 righe (PROCESSO §3)
Stop: criteri tutti verdi con un test ciascuno; oppure tetto raggiunto; oppure 2 giri rossi della verifica: commit WIP locale, rapporto FATTO / RESTA e fermati.
Verifica: powershell -NoProfile -File scripts/tests/<nome>-selftest.ps1 (deve finire ALL PASS, uscita 0); se tocchi C#, scripts/verify.ps1 -Stage build e -Stage fast -NoRestore.
Tipo: normale