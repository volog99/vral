<!-- Template brief processo v2 (hook o script di gate: percorso di sicurezza, review del batch con revisore-sicurezza). Genera il brief con
     powershell -NoProfile -File scripts/make-brief.ps1 -Task <id> -Type hook-security [-Area <area>] [-Tipo normale|src|sicurezza] [-Goal "..."] [-Criteria "a;b"] [-Items "path:1-40;Simbolo"] [-Worktree <path>]
     (parte fissa docs/process/briefs/TESTA.txt in testa), compila i {{segnaposto}} rimasti, poi scripts/lint-brief.ps1 deve stampare BRIEF OK.
     Con -Tipo src|sicurezza il brief ha anche `Consumatori:` (per ogni nuovo tipo, rotta, tabella, flag o contatore: chi lo legge e dove; riga TrustRouteTable per ogni nuova rotta; oppure "nessuno: <perche>"): lint-brief.ps1 lo esige. -->
Task: {{ID}}
Worktree: {{absolute path}} (primo comando `git rev-parse --show-toplevel`; se diverso fermati)
Agente: implementatore-pannello-script. Rule files to read: powershell-script, security
Obiettivo: {{OBIETTIVO}}
File:
{{FILE}}
Criteri:
{{CRITERI}}
ErroriNoti:
{{ERRORI}}
Tetti: letture 30, turni 80, diff 400 righe (PROCESSO §3)
Stop: ogni caso ostile del self-test verde e chiuso in modo sicuro (fail closed); criteri tutti verdi con un test ciascuno; oppure tetto raggiunto; oppure 2 giri rossi della verifica: commit WIP locale, rapporto FATTO / RESTA e fermati.
Verifica: powershell -NoProfile -File scripts/tests/<nome>-selftest.ps1 (deve finire ALL PASS, uscita 0); se tocchi C#, scripts/verify.ps1 -Stage build e -Stage fast -NoRestore.
Consumatori: {{CONSUMATORI}}
Tipo: sicurezza