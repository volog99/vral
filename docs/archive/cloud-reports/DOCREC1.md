# ESITO: ✅ DOCREC1 fatto: 5 classi in RECURRING-FINDINGS.md, 1 test flaky in FLAKY.txt. Base adad974, head d8867f7 (più questo rapporto).
# SERVE DA TE: merge di task/DOCREC1 (cloud-merge.ps1); aprire una task di follow-up per correggere il test (cancellazione da gate al posto del CTS da 30 ms, TrayControllerTests.cs:447), poi togliere la voce flaky.
- File: docs/process/RECURRING-FINDINGS.md +5, docs/process/FLAKY.txt +3 -1 (2 files changed, 8 insertions, 1 deletion). Nessuna riga esistente riscritta.
- Righe aggiunte: Security (JSON top-level kind -> 400/fail closed; tabella history/derivata coperta da delete/purge/retention; substring guard nella forma trasformata di ogni rewriter, da SPOTLIGHT2), Tests (one serialized writer per store, test con due writer), Gates (filtro senza test = «no test selected», non pass né summary unreadable).
- Classi 2-4: nessuna riga sorgente nei rapporti MEMTEMP1B/RECEIPT2/PANEL-P1d, quindi è rimasta la formulazione del brief. Classe 5 presa da SPOTLIGHT2.md:12. Nessuna classe saltata.
- Voce flaky: Ryzhuk.Assistant.Tests.Tray.TrayControllerTimeoutTests.CallerCancellation_StillPropagatesInsteadOfBeingReportedAsTimeout. Riga namespace: `namespace Ryzhuk.Assistant.Tests.Tray;` (TrayControllerTests.cs:4).
- Deviazione: il brief scriveva il metodo come `CallerCancellation_StillPropagates`, ma il confronto è esatto (verify.ps1:665-669), quindi quel nome non avrebbe mai corrisposto: ho usato il nome reale (riga 443).
- Header: la frase «The file is empty on purpose today.» è diventata «Today it lists one entry.». Il commento della voce elenca tutte le occorrenze (TRUFFLE2, CLOUDV1b, SEARX1FIX1, BROKERPROTO1): correzione chiesta dal revisore sicurezza (MEDIUM).
- Prova del registro: nessun self-test legge il file reale. Ho usato il Read-FlakyRegistry di verify.ps1 caricato via AST: base `entries=0 containsTarget=False`, branch `REGISTRY OK entries=1 containsTarget=True securityArea=False` (exit 0).
- verify -Stage build: exit 0, `BUILD PASS (187.5s): 0 errors, 0 warnings`.
- verify -Stage test -Filter TrayControllerTimeoutTests: exit 0, `Passed! - Failed: 0, Passed: 5`.
- verify -Stage fast -NoRestore: exit 0, `Passed! - Failed: 0, Passed: 7477, Skipped: 34`. Classi Slow: nessuna toccata.
- gitleaks scan origin/main: exit 0, `no leaks found`.
- revisore-codice: VERDICT: APPROVE (low: virgolette «» non ASCII). revisore-sicurezza: VERDICT: APPROVE, dopo la correzione del commento (era CHANGES).
- Aperti (low): la voce non ha un ID task né una data di rimozione. La causa (race fra due timer nel test, prodotto corretto) non è stata riprodotta sotto carico. Il retry flaky non è stato provato su un trx reale.
