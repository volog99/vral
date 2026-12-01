FEATO3 — sentinelle di deriva nel punto del mattino: fatto e approvato dalla revisione.
Il punto del mattino ora può mostrare una carta «drift» quando ieri l'assistente è andato peggio del solito.
Si guardano tre cose: errori di esecutori e modelli, lentezza delle risposte locali, token per risposta.
Nessun avviso finché non ci sono 14 giorni di dati; la carta contiene solo numeri e frasi fisse, mai testo delle conversazioni.
Puoi nascondere queste carte come le altre (riscontro «nascondi» sul tipo `drift`); da verificare su Windows solo l'aspetto nel pannello.

Verdict: APPROVE (revisore-sicurezza, round 2, head c334916; review: docs/cloud-reports/FEATO3-review.md)
Deroga: 582 righe al primo giro (303 di test DriftSentinelTests); giudicata giustificata dal revisore.

## Spec breve
- `DriftSentinel` (Core/Observability), costruttore `(SpanStore, TimeProvider)`, metodo `Evaluate()`. Pura lettura via `SpanStore.ListSince` (query parametrica, tetto 100000 righe).
- Finestre di 24 h che finiscono a `now`: ultimo giorno = [now-24h, now); base = 14 finestre precedenti.
- Metriche: (E) tasso di errore degli span `executor_call` + `model_call` (`cancelled` escluso; errore = esito fuori dall'insieme buono di `ListFailedSince`); (L) p95 nearest-rank di `duration_ms` sugli span `model_call` con `gen_ai.system=ollama` ed esito `ok`; (T) media dei token in uscita sugli stessi span con token > 0.
- Una metrica si valuta solo se l'ultimo giorno e ciascuna delle 14 finestre di base hanno almeno un campione; base = mediana dei 14 valori.
- Soglie costanti: E ultimo ≥ 2×mediana e +5 punti; L ultimo ≥ 2×mediana; T ultimo ≥ 2×mediana.
- Carta: `ActionCardType.Drift` (wire `drift`), priorità 2, id `drift:errors|latency|tokens`, azione `GET /v1/assistant/traces`. In `StoreActionCardSource`: try locale (un errore degli span toglie solo le carte drift, log del solo tipo di eccezione); nessuna lettura se il tipo è nascosto.

## Evidenze
- Commit: f157bb1 riuso · 001ba84 test rossi (9 rossi su 14) · 95bae2e codice · c334916 correzioni della revisione.
- Test: `DriftSentinelTests` (8), `ActionCardSourceTests.Drift_card_appears_and_can_be_hidden`, `ActionCardSourceTests.Failing_span_store_drops_only_the_drift_cards`, `CardFeedbackStoreTests` (wire `drift`).
- cmd: `scripts/verify.ps1 -Stage build` → `BUILD PASS: 0 errors, 0 warnings`.
- cmd: `-Stage test -NoRestore -Filter` (4 classi) → `Passed 115, Failed 0`.
- cmd: `-Stage fast -NoRestore` sul primo giro → `Passed: 10976, Failed: 0`; dopo le correzioni (c334916) → `TEST PASS fast`, `Passed: 10977, Failed: 0, Skipped: 34`.
- Revisione: round 1 CHANGES (2 test che non potevano fallire, try locale, lentezza test), round 2 APPROVE.
- Aperto (facoltativo): costo della scansione al tetto di 100000 righe quando la carta è visibile.
- Lezione nuova: un test di esclusione in cui includere per errore i dati allontana il valore dalla soglia non può mai fallire (mettere i dati esclusi dove la loro inclusione farebbe scattare il segnale).
