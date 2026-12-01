PANELFLAKE2: nessun test del browser del pannello dipende più dal margine del tempo reale.
Gli ultimi due test con tempi misurati (tenere premuto «Stop» per 1 secondo, finestra di 4 secondi di «Riprendi») ora fermano l'orologio finto prima di misurare.
Due nuovi test lo provano: con 1,5 secondi di ritardo reale simulato fallivano senza la pausa e passano con la pausa.
Il pannello non è cambiato; tutta la classe passa (49 test) e i test toccati passano 10 volte su 10 sotto carico.
Verdict: APPROVE (revisore-sicurezza; Head ee5addc)

## Cosa è cambiato
- Solo `tests/Ryzhuk.Assistant.Tests/Panel/PanelShellBrowserTests.cs`: `PauseClockAsync` (di PANELFLAKE1) in `Holding_stop_for_one_second_stops_and_riprendi_needs_two_clicks` e `Riprendi_disarms_after_four_seconds` (dopo «Fermato», prima del primo clic), e nei nuovi `Riprendi_arm_window_moves_only_with_the_fake_clock` e `Stop_hold_moves_only_with_the_fake_clock`.
- Già in pausa: `Quick_click_on_stop_sends_nothing`, i due test Battito di PANELFLAKE1 e i 6 test di `StoppedPageAsync`.
- Sicuri senza pausa (motivo verificato dal revisore): i test che asseriscono solo che l'hold di 1 s è scattato (il tempo in più lo fa solo scattare prima), il test 401 (nessun timer dopo il 401) e quelli senza tempi misurati.

## Evidenza
- Commit: 11d218a (riuso), 667588d (test rossi), ee5addc (correzione). DIFF 62/400, PREPR OK.
- Rosso a 667588d: `Riprendi_arm_window_moves_only_with_the_fake_clock` `Expected: "Conferma: riprendi" / Actual: "Riprendi"`; anche `Stop_hold_moves_only_with_the_fake_clock` rosso (Failed 2).
- BUILD PASS 0 errori 0 warning; classe `PanelShellBrowserTests` con `RYZHUK_TEST_BROWSER=/opt/pw-browsers/chromium`: 49/0, Skipped 0 (rieseguita dal coordinatore: 49/0).
- Sotto carico (8 cicli `yes` su 4 core, chiusi dopo): 10 esecuzioni consecutive dei 10 test toccati, 10/0 ogni volta.
- Review: APPROVE; nota bassa facoltativa non applicata (già in PANELFLAKE1): `PauseClockAsync` con margine di 500 ms fallisce in modo rumoroso se una chiamata dura di più.
