<!-- Template brief processo v2 (solo test rossi per i criteri, senza codice di produzione oltre a stub che lanciano NotImplementedException). Genera il brief con
     powershell -NoProfile -File scripts/make-brief.ps1 -Task <id> -Type red-tests [-Area <area>] [-Tipo normale|src|sicurezza] [-Goal "..."] [-Criteria "a;b"] [-Items "path:1-40;Simbolo"] [-Worktree <path>]
     (parte fissa docs/process/briefs/TESTA.txt in testa), compila i {{segnaposto}} rimasti, poi scripts/lint-brief.ps1 deve stampare BRIEF OK.
     Con -Tipo src|sicurezza aggiungi `Consumatori:` (chi legge ogni nuovo tipo, rotta, tabella, flag o contatore; vedi feature.md). -->
Task: {{ID}}
Worktree: {{absolute path}} (primo comando `git rev-parse --show-toplevel`; se diverso fermati)
Agente: implementatore-dotnet. Rule files to read: csharp, tests
Obiettivo: {{OBIETTIVO}}
File:
{{FILE}}
Criteri:
{{CRITERI}}
ErroriNoti:
{{ERRORI}}
Tetti: letture 30, turni 40, diff 400 righe (PROCESSO §3)
Stop: ogni criterio ha un test che fallisce per il motivo giusto (asserzione o stub, non compilazione); oppure tetto raggiunto: rapporto FATTO / RESTA.
Verifica: powershell -NoProfile -File scripts/verify.ps1 -Stage build; poi -Stage test -NoRestore -Filter "FullyQualifiedName~<Classe>": ogni test nuovo rosso, citato riga per riga.
Tipo: normale