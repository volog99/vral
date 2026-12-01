Il riepilogo del mattino ora propone fino a 7 «carte d'azione», non solo numeri.
Ogni carta dice una cosa da fare: una scadenza vicina, un obiettivo fermo da una settimana, approvazioni o missioni che aspettano, la spesa del mese vicina al tetto.
Ogni carta porta a una pagina che esiste già; non si è aggiunto nessun nuovo modo di modificare dati.
Il titolo di un obiettivo compare solo nella risposta riservata al titolare: mai nell'avviso del vassoio, mai nel registro.
Riscontro 👍/👎 e disegno nel pannello arriveranno nelle prossime fette.

# FEATP1A — carte d'azione del mattino (P1, fetta a)

FEATP1A base origin/task/BATCH1127 (c0603de) head 674ae2c (+ questo rapporto); riuso f989fbb, test rossi 5acc768, codice 2ff3358, correzioni 674ae2c.
verdict: APPROVE (revisore-sicurezza: CHANGES a 2ff3358 con 2 medi e 4 lievi, poi APPROVE a 674ae2c)

## Spec (approvata dal coordinatore, DEC-050)
- `cards` nel JSON di GET/POST /v1/assistant/summary/morning: massimo 7, il resto contato in `altre`; `cards` = null esplicito se la sorgente non risponde.
- Tipi chiusi: `goal_deadline_soon` (obiettivo attivo, scadenza ≤ 3 giorni, anche superata), `approvals_waiting`, `budget_near_cap` (spesa del mese ≥ 80% del tetto), `goal_stalled` (ultima modifica dell'obiettivo o delle sue attività ≥ 7 giorni fa).
- Decisione presa durante la revisione: le approvazioni scadono dopo 24 ore, quindi «aspettano da più di 24 ore» non poteva mai accadere. Contano quelle in attesa da almeno 12 ore e non scadute (carta `approvals` → GET /approvals). Le missioni in attesa da più di 24 ore hanno una carta separata (`missions-awaiting` → GET /missions).
- Id: `deadline:<goal>`, `stalled:<goal>`, `approvals`, `missions-awaiting`, `budget-month`. Ordine: priorità, tipo, id.
- `goal_title` tagliato a 80 caratteri e presente solo nel JSON autenticato. Il testo della carta, il `text` del vassoio e l'audit `summary.morning.sent` non cambiano e restano solo conteggi.

## Prove
- cmd: verify.ps1 -Stage build → "BUILD PASS: 0 errors, 0 warnings"; -Filter Summary → "Passed: 161, Failed: 0"
- rosso prima: 11/12 falliti a 5acc768; giro di correzione 10/15 falliti prima del codice
- cmd: -Stage fast -NoRestore → "Failed: 1, Passed: 10481". L'unico fallito è `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings` (`missing_field phases[13]…issues[0]` in docs/ROADMAP.json). Viene dal lotto, non da questa task: il diff non tocca docs/ROADMAP.json.
- test chiave: `ActionCardSourceTests` (soglie, ordine, tetto 7, testi italiani, log con solo il tipo), `MorningSummaryOrchestratorTests.Goal_titles_never_reach_tray_text_or_audit`, `MorningSummaryEndpointsTests.Production_wires_the_action_card_source` (Slow: 4 carte e route ≠ 404)

## Aperto
- finding: low | tests/.../MorningSummaryEndpointsTests.cs:151 | blocking no | la spesa seminata usa il giorno UTC, il budget usa il giorno locale. Nell'ultima ora o due del mese il test può perdere la carta `budget-month`.
- diff 651+ righe con i test (src circa 230): oltre il tetto di 400, colpa soprattutto dei test.
- `ApprovalsService.Enqueue` usa `DateTimeOffset.UtcNow` e non accetta un orologio iniettato; i test spostano il `now` passato alla sorgente.
- non verificato: esecuzione su Windows; aspetto nel pannello (fetta c).
- perché non nel bot: nessuno script nuovo.
