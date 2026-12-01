FEATM3B: i ricordi usati di recente salgono un poco nel blocco "Memoria", con un tetto alla spinta.
Una parte fissa delle caselle resta sempre ai ricordi non spinti, così i ricordi usati non soffocano gli altri.
Nuova lettura GET /v1/assistant/memory/rest-proposal: elenca i ricordi non fissati inutilizzati da 90 giorni o più.
È solo una proposta: nulla si archivia da solo; per archiviare resta la route esistente DELETE /working-memory/{id}.
Stato: implementato, revisione di sicurezza APPROVE al secondo giro; gate veloce verde. Decisione aperta per il titolare sotto.

## Spec (breve)
- Costanti in un solo posto: `MemoryUsageRules` (Core/Memory): `BoostWindowDays = 30`, `BoostUsesCap = 5`,
  `BoostPerUse = 0.01`, `MaxBoost = 0.05` (tetto rigido = `BoostUsesCap * BoostPerUse`), `DiscoveryShareDivisor = 3`
  (caselle di scoperta = `RelevantItems / 3`, almeno 1 se `RelevantItems >= 2`), `RestAfterDays = 90`,
  `RestProposalMax = 50`, `RestTextChars = 120`.
- Spinta: per un ricordo con `last_used_at` negli ultimi 30 giorni, `boost = min(uses, BoostUsesCap) * BoostPerUse`
  (mai oltre `MaxBoost`); punteggio finale = coseno + spinta. La soglia `MinRelevance` si applica al coseno puro:
  la spinta non fa mai entrare un ricordo non pertinente. Solo per il blocco "Memoria"; la ricerca resta semantica pura.
- Quota di scoperta: dei `RelevantItems` posti, al massimo `RelevantItems - discovery` vanno a ricordi spinti;
  i posti di scoperta vanno solo a ricordi non spinti (se mancano, restano vuoti). Tabella d'uso vuota = ordine identico a oggi.
- Lettura dell'uso fallita = nessuna spinta (best effort, la chat non si ferma).
- Proposta «a riposo»: ricordi attivi, non invalidati, non fissati (fissato = preferenza `regola` di fonte fidata),
  con `COALESCE(last_used_at, created_at)` più vecchio di 90 giorni; i più vecchi prima, al massimo 50.
  Ogni voce: `id`, `text` (≤ 120, ripulito), `last_used_at` (null se mai usato), `archive_route`
  (`DELETE /v1/assistant/working-memory/{id}`). Owner only come le altre GET della memoria; riga `MemoryRead` in
  `TrustRouteTable`. Nessun effetto: niente scritture su item o `memory_usage`.

## Esito
- Commit: riuso e516e75, spec cdeaa1f, `test:` rossi poi codice (implementatore-dotnet), fix giro 1 15e73e3 (solo test).
- File: nuovo `src/Ryzhuk.Assistant.Core/Memory/MemoryUsageRules.cs` (tutte le costanti + spinta e selezione pura);
  `MemoryService.cs`, `MemoryStore.cs`, `MemoryModels.cs`, `WorkingMemoryEndpoints.cs`, `TrustRouteTable.cs` (riga `GET /memory/rest-proposal` in MemoryRead);
  test `MemoryUsageBoostTests.cs`, `MemoryUsageRestTests.cs` (Slow).
- Deroga al tetto di diff (righe di test richieste dalla task); motivo nella riga `Deroga:` dell'ultimo commit di codice, giudicata accettabile dal revisore.
- Gate (Linux, `scripts/verify.ps1`): build PASS 0 warning; filtrati `MemoryUsage|TrustRoute` 170 passati; fast PASS 10981 passati, 0 falliti (prima del fix solo-test); fast sull'albero finale (15e73e3+report) PASS 10981/0; filtrati `MemoryUsage|TrustRoute` sull'albero finale 86 passati, 0 falliti (2026-11-28).
- Revisione: `revisore-sicurezza`, file `docs/cloud-reports/FEATM3B-review.md`.
Verdict: APPROVE (giro 2, Head 15e73e3)

## Decisione per il titolare
- Con le impostazioni di default (6 caselle, 2 di scoperta) dopo un turno tutti i ricordi entrati nel blocco risultano usati:
  su un argomento con 6 decisioni pertinenti, dal secondo turno ne entrano 4 per 30 giorni, perché le caselle di scoperta
  restano vuote se non ci sono ricordi non spinti (come da spec). Alternativa: riempire le caselle di scoperta vuote con i
  successivi ricordi spinti. Serve una scelta del titolare.

## Lezione
- Nuova classe per RECURRING-FINDINGS: una lista in sola lettura con filtri di stato nella spec (attivo, non invalidato,
  non fissato) i cui test seminano solo righe che passano, così togliere un filtro non rompe nulla.
