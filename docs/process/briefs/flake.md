<!-- Template brief processo v2 (test instabile: causa provata prima della correzione, niente retry o sleep). Genera il brief con
     powershell -NoProfile -File scripts/make-brief.ps1 -Task <id> -Type flake [-Area <area>] [-Tipo normale|src|sicurezza] [-Goal "..."] [-Criteria "a;b"] [-Items "path:1-40;Simbolo"] [-Worktree <path>]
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
Tetti: letture 30, turni 60, diff 200 righe
Stop: causa dimostrata (riga di log o percorso nel codice) e test stabile su 3 esecuzioni filtrate; oppure tetto raggiunto: rapporto FATTO / RESTA.
Verifica: powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~<Classe>" tre volte; poi -Stage fast -NoRestore.
Tipo: normale