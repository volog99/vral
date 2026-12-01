Nel pannello ci sono cinque cose nuove da guardare, tutte di sola lettura: non cambiano niente da sole.
Accanto a ogni approvazione e missione c'è il bottone «Perché?», che spiega in italiano cosa è successo e perché.
Nella lente Sicurezza c'è «Prova un permesso»: scegli permesso, origine e rischio, e vedi cosa deciderebbe l'assistente, senza eseguire nulla.
Nella lente Soldi c'è la card «Settimana», con il riassunto, lo stato del budget e il giorno in cui il tetto verrebbe raggiunto. Nella lente Adesso ci sono le schede del mattino, al massimo 7 più «altre N».
Nella lente Memoria c'è «Pulizia ricordi», con le tre liste. Resta da provare su Windows lo script di prova del pannello, che su Linux non gira.

# PANELNEW1 — nuove funzioni di sola lettura nel pannello

## Spec (breve)
- (a) «Perché?» su ogni riga di approvazione (`GET /decisions`) e di missione (`GET /missions`), nella nuova card «Da decidere e missioni» della lente Adesso (spec 2026-10-29 §3.1/§4.4; prima non c'era nessun elenco). Chiama `GET /explain/{approval|mission}/{id}` e mostra `summary_it` e i passi.
- (b) «Prova un permesso» nella lente Sicurezza: tre liste chiuse (i permessi presi da `PermissionCatalog.Names` lato server, 3 origini, 4 rischi). Chiama `GET /policies/simulate` e mostra decisione, `reason_it`, `note_it` e le ipotesi.
- (c) Card «Settimana» nella lente Soldi (`GET /summary/week`). (e) Schede del mattino nella lente Adesso: solo `GET /summary/morning`, mai POST, al massimo 7 più «altre N». (d) «Pulizia ricordi» nella lente Memoria (`GET /memory/hygiene`): tre sezioni e i troncati. «Dimentica» riusa la conferma esistente, il path inviato dal server non viene mai usato e c'è un bottone per ciascun ricordo di una coppia in contraddizione.
- In tutti i moduli: dati solo come testo, nessun token nello storage, ogni campo con una spiegazione, 401/403/404/400/503/rete in italiano semplice, stati vuoti.

## File
- Nuovi: `src/Ryzhuk.Assistant.Api/Panels/{PerchePanel,ProvaPermessoPanel,SettimanaPanel,MattinoPanel,PuliziaRicordiPanel}.cs`.
- Modificato: `src/Ryzhuk.Assistant.Api/Endpoints/DashboardEndpoints.cs` (segnaposto e Replace).
- Test: `tests/Ryzhuk.Assistant.Tests/Panel/{PerchePanelTests,PerchePanelBrowserTests,ProvaPermessoPanelTests,SettimanaPanelTests,MattinoPanelTests,PuliziaRicordiPanelTests,ReadOnlyPanelAsserts,ReadOnlyPanelsBrowserTests}.cs`, `PanelHtml.cs` (LensMap).
- Riuso: `docs/process/riuso/PANELNEW1.md`.

## Commit
c8c8f57 riuso · 67b00b6 test A rossi · e1d1b28 A · 08524fb test B rossi · dc73ff4 B · b9e0cbf unione A+B · 1d6bf02 correzioni delle revisioni · 0b6dd9e etichette semplici con testo troncato. Poi il ramo è stato reso lineare con un rebase sul lotto, con albero identico a 0b6dd9e: 7f48623 test B · 8d9f63b B · 63feb86 correzioni · 9078644 etichette.

## Gate (Linux, 2026-11-27)
- `verify.ps1 -Stage build`: BUILD PASS, 0 errori e 0 warning (implementatori, sulle fette e sulla correzione).
- Test filtrati del pannello (8 classi, browser su chromium): Passed 58, Failed 0, Skipped 0.
- Coordinatore, sul ramo finale (0b6dd9e): `verify.ps1 -Stage build` → `BUILD PASS (196.1s): 0 errors, 0 warnings`; `-Stage fast -NoRestore` → `TEST PASS fast (160.9s)`, Passed 10898, Failed 0, Skipped 34.
- `scripts/smoke-panel.ps1`: non eseguito, perché su pwsh Linux `Start-Process -WindowStyle` non è supportato. Va rieseguito su Windows.

## Revisione
- A: revisore-sicurezza, `Verdict: APPROVE` (Head e1d1b28); 6 finding facoltativi, corretti in 1d6bf02.
- B: revisore-sicurezza, `Verdict: REQUEST_CHANGES` (Head dc73ff4); un finding bloccante: in una coppia in contraddizione «Dimentica» colpiva sempre il primo ricordo. Corretto in 1d6bf02.
- Correzioni: revisione mirata di 1d6bf02 `Verdict: REQUEST_CHANGES` (etichette ricavate da testo troncato), corretto in 0b6dd9e; revisione mirata finale `Verdict: APPROVE` (Head 0b6dd9e).

Verdict: APPROVE

## Finding aperti
- Nessun finding bloccante aperto.
- Da fare su Windows: `scripts/smoke-panel.ps1`.
- Nuove classi di finding proposte per RECURRING-FINDINGS (le aggiunge il coordinatore del lotto): mappe di etichette non allineate al vocabolario chiuso del server; un bottone d'azione su un elemento a coppia legato solo al primo id; testo d'unione troncato ri-analizzato lato pannello.

## ERRORE
- ERRORE: un implementatore ha avviato il build mentre scriveva ancora i file (errori CS0103 nel log). Regola: il build parte solo a file finiti.
- ERRORE: il primo fetch senza gli header di origine owner dava 400. Regola: controllare gli header richiesti dalla rotta con un test sull'host reale.
- ERRORE: un heredoc che nominava git è stato bloccato dall'hook. Regola: i testi lunghi si scrivono con lo strumento Write.
- ERRORE: il coordinatore ha lanciato il gate con `cd … &&` e `; tail`, e l'hook di stop non lo ha riconosciuto. Regola: verify.ps1 si lancia come comando unico, senza catene.
