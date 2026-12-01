<!-- Template brief processo v2 (correzione di un difetto C# per implementatore-dotnet: prima il test che riproduce il difetto). Genera il brief con
     powershell -NoProfile -File scripts/make-brief.ps1 -Task <id> -Type bugfix [-Area <area>] [-Tipo normale|src|sicurezza] [-Goal "..."] [-Criteria "a;b"] [-Items "path:1-40;Simbolo"] [-Worktree <path>]
     (parte fissa docs/process/briefs/TESTA.txt in testa), compila i {{segnaposto}} rimasti, poi scripts/lint-brief.ps1 deve stampare BRIEF OK.
     Con -Tipo src|sicurezza il brief ha anche `Consumatori:` (per ogni nuovo tipo, rotta, tabella, flag o contatore: chi lo legge e dove; riga TrustRouteTable per ogni nuova rotta; oppure "nessuno: <perche>"): lint-brief.ps1 lo esige. -->
Task: {{ID}}
Worktree: {{absolute path}} (primo comando `git rev-parse --show-toplevel`; se diverso fermati)
Agente: implementatore-dotnet. Rule files to read: csharp
Obiettivo: {{OBIETTIVO}}
File:
{{FILE}}
Criteri:
{{CRITERI}}
ErroriNoti:
{{ERRORI}}
Tetti: letture 30, turni 60, diff 400 righe (PROCESSO §3)
Stop: il test che riproduce il difetto passa da rosso a verde senza altri rossi; criteri tutti verdi con un test ciascuno; oppure tetto raggiunto; oppure 2 giri rossi della verifica: commit WIP locale, rapporto FATTO / RESTA e fermati.
Verifica: powershell -NoProfile -File scripts/verify.ps1 -Stage build; poi -Stage test -NoRestore -Filter "FullyQualifiedName~<Classe>" sulle classi toccate (riga rossa prima, verde dopo); infine -Stage fast -NoRestore piu le classi Slow toccate.
Consumatori: {{CONSUMATORI}}
Tipo: src