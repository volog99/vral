Ora il titolare può dire, per ogni tipo di carta del mattino, «utile», «non utile» o «nascondi».
Il riscontro si salva per tipo, senza testo né id delle carte. Un tipo nascosto non compare più, e gli altri due valori spostano la priorità di un gradino.
Tre comandi nuovi solo per il titolare: lasciare il riscontro, vedere le preferenze, azzerarle.
Ogni modifica e ogni tentativo rifiutato finiscono nel registro di audit. Il riepilogo inviato resta fatto solo di cifre.
Revisione di sicurezza approvata al secondo giro. Il pannello che mostra le carte arriva in una fetta successiva.

# FEATP1B — riscontro per tipo sulle carte del mattino

## Spec
- **Negozio:** `CardFeedbackStore` (Core/Summary) su `paths.DatabasePath`, tabella `summary_card_feedback (type TEXT PRIMARY KEY, value TEXT NOT NULL, updated_at TEXT NOT NULL)`, creata con `CREATE TABLE IF NOT EXISTS` come `SnapshotStore`, aperta con `SqliteConnectionFactory`. Una riga per tipo (upsert: l'ultimo riscontro vince). Mai testo di carta, mai id di carta. Solo i 4 nomi di tipo fissi e i 3 valori fissi; righe con tipo o valore sconosciuti si ignorano in lettura.
- **Ordinamento:** `StoreActionCardSource` riceve il negozio (facoltativo). Tipo `nascondi` = carta mai mostrata e non contata in `altre`. `non_utile` = priorità +1, `utile` = priorità −1, sempre nei limiti 1..3. La priorità nel JSON è quella corretta. Poi lo stesso ordine (priorità, tipo, id) e il massimo 7.
- **Route (owner_command come `/summary/morning`):** `POST /summary/cards/feedback` `{type, value}` → 200 `{type, value, updated_at}`; 400 per tipo/valore sconosciuti o corpo malformato. `GET /summary/cards/preferences` → `{preferences:[{type,value,updated_at}]}`. `POST /summary/cards/preferences/reset` → `{removed:n}`. Righe in `TrustRouteTable`: GET in `JobsRead`, le due POST in `JobsWrite`.
- **Audit:** `summary.cards.feedback` (solo tipo e valore) e `summary.cards.preferences.reset` (solo il numero), scritti PRIMA dell'effetto (audit fallito = niente salvato, 500 italiano fisso). Negozio fallito = 500 italiano fisso + record `error` con il solo tipo di eccezione. 403 sulle route card = un record `summary.cards.denied`. `summary.morning.sent` resta a sole cifre (test).
- **Non si toccano:** pannelli, `NEXT.md`, `docs/ROADMAP.json`, `CHANGELOG-DECISIONS.md`.

## File
- Nuovi: `src/Ryzhuk.Assistant.Core/Summary/CardFeedbackStore.cs`, `tests/Ryzhuk.Assistant.Tests/Summary/CardFeedbackStoreTests.cs`, `docs/process/riuso/FEATP1B.md`.
- Modificati: `src/Ryzhuk.Assistant.Core/Summary/ActionCardSource.cs`, `src/Ryzhuk.Assistant.Core/DependencyInjection.cs`, `src/Ryzhuk.Assistant.Api/Endpoints/MorningSummaryEndpoints.cs`, `src/Ryzhuk.Assistant.Api/Trust/TrustRouteTable.cs`, `tests/Ryzhuk.Assistant.Tests/Summary/ActionCardSourceTests.cs`, `tests/Ryzhuk.Assistant.Tests/Summary/MorningSummaryEndpointsTests.cs`.
- Commit: d3d04a7 riuso, 55526e7 spec, 571eafa `test: FEATP1B red tests` (33 rossi per asserzione/stub), 92ed2c7 feat, cc6228c fix giro 1.

## Gate (Linux, 2026-11-27)
- `verify.ps1 -Stage build`: BUILD PASS, 0 errori, 0 avvisi (implementatore, su cc6228c).
- Filtrati (ActionCardSourceTests, MorningSummaryEndpointsTests, CardFeedbackStoreTests, TrustRouteMapTests): Passed 114, Failed 0 (implementatore, cc6228c).
- `-Stage fast -NoRestore` coordinatore su 92ed2c7: TEST PASS fast, Passed 10885, Failed 0, Skipped 34.
- `-Stage fast -NoRestore` coordinatore su cc6228c: TEST PASS fast (166.8s), Passed 10887, Failed 0, Skipped 34.

## Revisione
- revisore-sicurezza, giro 1 (92ed2c7): REQUEST_CHANGES — 403 senza audit, effetto salvato prima dell'audit, negozio fuori da `SqliteConnectionFactory`. Corretti in cc6228c.
- Verdict: APPROVE (revisore-sicurezza, giro 2, Head: cc6228cced7921a943d481de23b5131349e924d5)

## Finding aperti (bassi, non bloccanti)
- `Reset_keeps_preferences_when_audit_fails` non controlla il testo del messaggio fisso.
- Il caso «`Reset()` fallisce dopo il record ok» non è esercitato (il DROP TABLE fa fallire prima `Count()`).
- Il `removed=` dell'audit di reset è letto prima di `Reset()`: un riscontro contemporaneo può far differire il numero dalla risposta (solo il titolare può causarlo).
- Corpi rifiutati da `OwnerJsonBody` (JSON malformato, content type, 413) non scrivono audit: comportamento comune alle altre route del titolare.
- Diff 894 righe con i test (sorgente ~260), oltre il tetto di 400: il grosso sono i test ostili e di audit chiesti dalla revisione.

## ERRORE
- ERRORE: xUnit2031 (`Assert.Single` su `.Where`) → usare `Assert.Single(seq, predicate)`.
- ERRORE: `Assert.Throws<ArgumentException>` su un `ArgumentOutOfRangeException` → `ThrowsAny` quando il codice lancia una sottoclasse.
- ERRORE: giro di correzione scritto senza test rosso prima → rosso dimostrato dopo con una mutazione (6 test rossi).
- ERRORE: negozio nuovo con `new SqliteConnection` invece di `SqliteConnectionFactory` → nuova classe in RECURRING-FINDINGS.
- ERRORE: effetto salvato prima dell'audit, test che afferma l'assenza di un audit di rifiuto → nuove classi in RECURRING-FINDINGS.
- ERRORE: diff oltre il tetto di 400 righe → per le route con audit e casi ostili dividere test e route in due fette.
