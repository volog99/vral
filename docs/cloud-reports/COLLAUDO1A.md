Rapporto COLLAUDO1A (in italiano semplice).
Ho costruito lo script che lancia il collaudo (fasi 0-5), il giro "da proprietario" sulle pagine di lettura e la sua autoprova.
Il giro, su dati finti, ha provato 97 pagine: 91 VA, 3 RISPOSTA ATTESA, 3 NON VA.
L'autoprova passa (ALL PASS) e ogni controllo e' stato visto rosso almeno una volta con una modifica temporanea del codice.
Non e' stata eseguita la fase 1 (il controllo completo da 45 minuti): NON ESEGUITA.

# Dettagli tecnici (DONE / REMAINING)
DONE
- scripts/collaudo-pc.ps1 (orchestratore), scripts/collaudo/tour-proprietario.ps1, scripts/collaudo/collaudo-lib.ps1 (funzioni condivise, file in piu rispetto al brief), scripts/tests/collaudo-selftest.ps1, docs/collaudo/README.md.
- Autoprova: `powershell -NoProfile -File scripts/tests/collaudo-selftest.ps1` -> ALL PASS.
- Giro in Linux contro l'host vero (porta 8831, dati temporanei): TOUR pagine 97: VA 91, RISPOSTA ATTESA 3, NON VA 3, uscita 0.
- Orchestratore -Fase 0,2,3,4,5: arriva in fondo e scrive rapporto.md; uscita 1 perche le fasi 2, 3, 4 sono NON VA (vedi sotto). Uscita 0 solo se ogni fase eseguita e' VA.

REMAINING / NON ESEGUITO
- Fase 1 (verify.ps1 completo): NON ESEGUITA. Il codice che estrae le righe BUILD/TEST/Passed!/Failed!/SBOM e' scritto ma non provato su un'uscita vera (UNVERIFIED).
- Scenari del proprietario (COLLAUDO1B): il giro scrive SALTATA per ora.

NON VA trovati sull'host vero (da trattare come lavori)
- GET /memory: 503 ryzhuk_os_unavailable (dipende da Ryzhuk OS, assente nel cloud: probabile ambiente).
- GET /memories/search e GET /working-memory/search: 422 validation_error senza parametro di ricerca. Il brief elenca solo 400/401/403/404/409/412/428 come attesi: 422 e' contato NON VA; decisione del coordinatore se aggiungerlo agli attesi.
- Fase 3 NON VA: scripts/smoke-panel.ps1 usa Start-Process -WindowStyle Hidden anche su Linux ("The parameter '-WindowStyle' is not supported ... on this edition of PowerShell"). Fuori dai file del brief, non toccato. Correzione di una riga: saltare -WindowStyle quando $IsLinux, come fa il tour.
- Fase 2: 69 provate, 28 NON VA su Linux (27 autoprove piu i test Python rz). Non analizzate una per una: probabile dipendenza da Windows.

Proprieta verificate: nessun processo Ryzhuk.Assistant.Host dopo i giri (pgrep), cartelle temporanee ryzhuk-collaudo-* e ryzhuk-smoke-* rimosse, nessuna stringa di 43 caratteri tipo chiave nei file di uscita, nessun percorso della home in rapporto.md e giro-lettura.*. I registri grezzi in log/ contengono percorsi (16 file): sono registri, non rapporto.

Red-first (mutazioni del codice, ognuna vista rossa, poi ripristinata):
- filtro `{` rimosso -> FAIL parser-keeps-get-without-parameter
- 403 tolto dagli attesi -> FAIL classifier-403-and-the-listed-codes-are-RISPOSTA-ATTESA
- Fallita ignorata -> FAIL classifier-timeout-is-NON-VA
- blocco OutsideGroup spento -> FAIL parser-outside-group-only-get-rows-of-the-block
- confronto con la cartella vera tolto -> FAIL real-dir-detected-exact-and-inside e tour-refuses-the-real-data-dir (il tour parte, uscita 0)
- Protect-CollaudoText restituisce il testo -> FAIL redaction-masks-token-and-paths
- lo stream legge il corpo -> FAIL http-stream-reads-only-the-headers
- titolo della sezione in inglese -> FAIL report-section-headings-and-labels-are-italian
- pipe non scappata -> FAIL report-section-table-escapes-pipes
- fasi sempre eseguite -> FAIL orchestrator-fase-0-runs-nothing-else
- titolo del rapporto in inglese -> FAIL orchestrator-report-is-italian-with-every-phase-listed
- fase 9 accettata -> FAIL orchestrator-rejects-a-phase-out-of-range
- fase 2 senza script che passa -> FAIL orchestrator-phase-2-with-no-script-is-NON-VA-not-a-silent-pass
- guardia dati veri tolta nel tour -> FAIL tour-refuses-the-real-data-dir-with-exit-2-and-creates-nothing
- porta privilegiata accettata -> FAIL tour-rejects-a-privileged-port
- Mutazione equivalente (nessun rosso): orchestrator-repeated-phase-runs-once (il ciclo delle fasi e' su una lista fissa; il controllo resta come caso doppione).

Rischi: diff 846 righe contro il tetto 400 (prepr: DIFF OVER CAP); i quattro file chiesti dal brief lo superano da soli. Una mutazione ha lanciato per errore verify.ps1 vero tramite l'orchestratore mutato: fermato per PID, nessun effetto su file.

ERRORE: mutazione `if ($false)` sul filtro delle fasi ha lanciato davvero verify.ps1 -> le mutazioni dell'orchestratore vanno fatte con un seam che non lancia fasi lunghe.
ERRORE: (Get-Process).Path e' dotnet nel wrapper powershell del cloud -> Get-CollaudoPsExe sceglie pwsh o powershell dal PATH.
ERRORE: @() e ConvertTo-Json su una List[object] davano "Argument types do not match" in pwsh 7.6 -> usare .ToArray().

Perche non nel bot: orchestratore di prove locali senza modello, passo gia script.
Checklist: default di produzione = giro contro l'host vero ok; segreti assenti = check redaction-* ok; failure path/audit n/a; cancellazione/concorrenza n/a; input strano (BOM, CRLF, non ASCII) = parser su fixture ok; conteggi audit n/a; red-first ok (sopra); filtro vuoto = fase 2 senza script NON VA ok; guard-git n/a.
