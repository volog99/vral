ESITO: ✅ OSVSCAN1FIX1 fatta: criteri 1-7 verdi, 2 rilievi della revisione di sicurezza chiusi; branch lineare (OSVSCAN1 ribasata, lo scan gitleaks rifiuta i merge).
SERVE DA TE: 🟡 eseguire il self-test su Windows PowerShell 5.1 (criterio 1 provato su Linux solo simulando la code page OEM con Latin1); poi merge.
Base 250da4a (origin/main) · head del codice 0faac39 (+ commit del rapporto).
Cmd: scripts/tests/osv-scan-selftest.ps1 exit 0 "osv-scan selftest: all passed"; verify -Stage build exit 0 "BUILD PASS: 0 errors, 0 warnings"; verify -Stage fast -NoRestore exit 0; gitleaks scan exit 0 "no leaks found".
Rossi prima del codice: "FAIL missing lockfile on disk", "FAIL osv-scanner exit 128: exit 2 code=0", "FAIL non-empty config: exit 2", "FAIL quoted git paths", "FAIL scanner vanished mid-scan: exit 2 code=0".
Criteri 1, 3 e 6 provati con mutazione: con la decodifica Latin1 al posto di UTF-8 il fake esce 127 ("FAIL non-ASCII lockfile: scanner got an existing path ... cafÃ©"); con la vecchia regex \S* fallisce "config path with space matches".
Correzioni: git ls-files -z decodificato in UTF-8 (encoding ripristinato nel finally), lockfile assente su disco => exit 2, scanner exit 128 => exit 2, toml non vuoto => exit 2, output e $LASTEXITCODE azzerati prima di ogni chiamata.
File: scripts/osv-scan.ps1 (+154), scripts/tests/osv-scan-selftest.ps1 (+215), scripts/osv-scanner-empty.toml (+3), docs/cloud-reports/OSVSCAN1.md (+12): diff contro main, compreso il lavoro di OSVSCAN1.
revisore-codice: VERDICT: APPROVE (3 rilievi minori opzionali).
revisore-sicurezza: VERDICT: CHANGES (MEDIUM: percorsi tra virgolette senza -z; LOW: exit code stantio), corretti in 0faac39; ri-revisione VERDICT: APPROVE.
Aperti (low, opzionali): nomi tracciati che differiscono solo per CR o LF (solo Linux) => un lockfile scansionato due volte e l'altro mai; [Console]::OutputEncoding senza console su PS 5.1 => exit 1 invece di 2 (resta comunque fail-closed).
Rischio: un lockfile tracciato senza pacchetti (osv-scanner exit 128) ora fa uscire 2 la scansione reale, come chiede il brief.
Classi Slow non eseguite qui: nessuna toccata (diff solo negli script). Lo stop hook segnala tests/ per via di scripts/tests/: falso positivo.
Nuove classi proposte per RECURRING-FINDINGS: "elenco percorsi git letto senza -z"; "variabile rimasta da una chiamata nativa fallita sotto Continue".
