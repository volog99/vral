<!-- Template brief processo v2 (pannello HTML/JS: testo mai come markup, nessun token nel browser). Genera il brief con
     powershell -NoProfile -File scripts/make-brief.ps1 -Task <id> -Type panel-ui [-Area <area>] [-Tipo normale|src|sicurezza] [-Goal "..."] [-Criteria "a;b"] [-Items "path:1-40;Simbolo"] [-Worktree <path>]
     (parte fissa docs/process/briefs/TESTA.txt in testa), compila i {{segnaposto}} rimasti, poi scripts/lint-brief.ps1 deve stampare BRIEF OK.
     Con -Tipo src|sicurezza aggiungi `Consumatori:` (chi legge ogni nuovo tipo, rotta, tabella, flag o contatore; vedi feature.md). -->
Task: {{ID}}
Worktree: {{absolute path}} (primo comando `git rev-parse --show-toplevel`; se diverso fermati)
Agente: implementatore-pannello-script. Rule files to read: panel-js, csharp
Obiettivo: {{OBIETTIVO}}
File:
{{FILE}}
Criteri:
{{CRITERI}}
ErroriNoti:
{{ERRORI}}
Tetti: letture 30, turni 80, diff 400 righe (PROCESSO §3)
Stop: smoke del pannello PASS; criteri tutti verdi con un test ciascuno; oppure tetto raggiunto; oppure 2 giri rossi della verifica: commit WIP locale, rapporto FATTO / RESTA e fermati.
Verifica: powershell -NoProfile -File scripts/verify.ps1 -Stage build; -Stage test -NoRestore -Filter "FullyQualifiedName~PanelTests"; powershell -NoProfile -File scripts/smoke-panel.ps1 (PASS); -Stage fast -NoRestore.
Tipo: normale