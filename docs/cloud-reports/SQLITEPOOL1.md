SQLITEPOOL1 — tutti i test aprono il database senza pool, con un controllo che lo impone: fatto e approvato.
Dopo DRIFTFLAKE1 restavano 27 punti nei test che aprivano il database con il pool attivo, nel modo che può far fallire a caso altri test (più 8 punti già senza pool tramite una variabile, convertiti per uniformità, e 6 punti con il nome del tipo qualificato che il controllo iniziale non vedeva).
Si spostano tutti sul modo usato dal programma vero e si aggiunge un controllo automatico che blocca un nuovo caso.
Solo test e script di controllo: il programma non cambia.
Il controllo ora riconosce anche le forme lunghe del nome e ignora parentesi dentro testi e commenti.

Verdict: APPROVE (revisore-sicurezza, round 2, head 6dcce4cb; review: docs/cloud-reports/SQLITEPOOL1-review.md)

## Spec breve
- I 27 `new SqliteConnection(` con pool attivo, gli 8 già senza pool tramite una variabile (convertiti per uniformità) e i 6 `new Microsoft.Data.Sqlite.SqliteConnection(` con pool attivo (il controllo ora riconosce anche il nome qualificato, `global::` e la parentesi a capo), in 28 file di test, passano a `SqliteConnectionFactory.Open(...)` (o, dove serve una connessione non aperta o un'opzione diversa, `Pooling = false` esplicito nella stringa).
- Nuova regola in `scripts/lint-tests.ps1`: `new SqliteConnection(` in `tests/` (anche `Microsoft.Data.Sqlite.SqliteConnection(`, `global::…` e la parentesi a capo) è un errore se i suoi argomenti (parentesi bilanciate, fino a 8 righe, saltando testi tra virgolette e commenti) non contengono `Pooling = false` (qualsiasi spaziatura e maiuscole); eccezioni giustificate solo in `scripts/lint-tests.allow`; esempio positivo e negativo nel self-test `scripts/tests/lint-tests-selftest.ps1`.
- Nessuna asserzione, retry o attesa cambiati.

## Percorsi e consumatori
- Nessuna rotta, tabella o flag. Consumatore della regola: `scripts/verify.ps1` (passo LINT) e chi scrive test.
- Base: `task/BATCH1128E` + merge di `task/DRIFTFLAKE1` (impilato su DRIFTFLAKE1).

## Evidenze
- Commit: riuso, spec, 6ac2f525 regola rossa («LINT FAIL: 35 …»), 4d73ae32 conversione, ceefb12f self-test rosso della revisione («7 FAIL»), 6dcce4cb correzioni (prima della conversione «LINT FAIL: 6»).
- cmd: `scripts/lint-tests.ps1` → `LINT PASS`; `scripts/tests/lint-tests-selftest.ps1` → `all PASS`.
- cmd: `-Stage build` → `BUILD PASS: 0 errors, 0 warnings`; classi toccate (23 + famiglie) → `Passed: 1148, Failed: 0`; 5 classi del secondo giro → `Passed: 119, Failed: 0`; `-Stage fast -NoRestore` (coordinatore, dopo il rebase su `origin/task/BATCH1128E` fb77fdd3 che contiene DRIFTFLAKE1) → `BUILD PASS: 0 errors, 0 warnings`, `TEST PASS fast`, `Passed: 11384, Failed: 0, Skipped: 34`.
- Revisione: round 1 CHANGES (forma qualificata non vista, 6 punti rimasti; parentesi dentro le stringhe; conteggi), round 2 APPROVE.
- Aperti (bassi): `new` e il nome del tipo su righe diverse sfuggono ancora alla regola; un testo verbatim che inizia con virgolette raddoppiate può far leggere fino a 9 righe.
- Base: `origin/task/BATCH1128E` fb77fdd3 (contiene già DRIFTFLAKE1; la storia è lineare, nessun merge).
