PANELFLAKE1: il test del «battito» del pannello che sotto carico vedeva 2 controlli invece di 1 ora è stabile.
La causa era nel test: l'orologio finto del browser seguiva anche il tempo reale, così su una macchina lenta passava più di 1 secondo in più e scattava il controllo dei 30 secondi.
Ora quel test ferma l'orologio finto e il tempo si muove solo quando il test lo fa avanzare; il pannello non è cambiato.
Con la macchina sotto carico il test è passato 20 volte su 20; tutta la classe passa (47 test).
Verdict: APPROVE (revisore-sicurezza; Head 56561df)

## Causa (con evidenza)
- `NewClockPageAsync` (`PanelShellBrowserTests.cs`) usa `page.Clock.InstallAsync()` senza pausa: Playwright riallinea il tempo finto a quello reale (revisore: sorgente Playwright 1.63, ogni ≤100 ms). Il test avanza 29 s e si aspetta che il timer di 30 s (`BattitoPanel.cs:114`) non sia scattato: oltre 1 s reale di ritardo lo fa scattare.
- Prova: in un'esecuzione di debug il tempo finto è avanzato di 1521 ms durante 1,5 s di attesa reale; nuovo test `Battito_backoff_wait_moves_only_with_the_fake_clock` (conta le fetch dentro la pagina, ritardo reale di 1,5 s come iniezione di guasto) rosso senza la pausa: `the 30 s back-off wait fired after 29 s of fake time; health fetches 3 -> 4`.
- Nessuna corsa nel JS del pannello (`tick`/`gen`/`clear`), confermato dal revisore.

## Correzione
- Solo test (+47/-3): helper `PauseClockAsync` estratto da `StoppedPageAsync` e riusato; chiamato prima di `ReconnectAsync` nel test instabile, nel nuovo test e in `Quick_click_on_stop_sends_nothing` (margine di soli 800 ms). Asserzioni del test originale invariate; nessun retry o asserzione allargata.

## Evidenza
- Commit: 308179d (riuso), 411d9f6 (test rosso), 56561df (correzione). DIFF 50/400, PREPR OK.
- `verify.ps1 -Stage build` BUILD PASS 0 errori 0 warning; `-Stage test -NoRestore -Filter PanelShellBrowserTests` con `RYZHUK_TEST_BROWSER=/opt/pw-browsers/chromium`: TEST PASS 47/0, Skipped 0 (rieseguito dal coordinatore: 47/0).
- Sotto carico (8 cicli `yes` su 4 core): 20 esecuzioni consecutive del test originale, 20 pass. Il rosso sul codice vecchio sotto carico non è stato riprodotto in quelle prove; la causa è provata dal test di iniezione.
- Review: APPROVE, 2 note basse facoltative, NON applicate (follow-up): `PauseClockAsync` con margine di 500 ms fallisce in modo rumoroso se una chiamata dura di più; `Holding_stop…` (righe ~469-475, 3,5 s) e `Riprendi_disarms…` (righe ~523-524, 4 s) restano senza pausa con margini ampi.
