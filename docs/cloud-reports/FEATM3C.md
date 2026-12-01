FEATM3C: le caselle di scoperta del blocco "Memoria" vanno solo ai ricordi pertinenti mai usati.
Fra questi si scelgono i più vicini alla domanda, sempre sopra la soglia di pertinenza.
Se non ci sono ricordi mai usati, le caselle restano vuote: non si riempiono con ricordi già spinti.
Le altre caselle restano come in FEATM3B (punteggio più spinta, tetto ai ricordi spinti).
Stato: implementato, revisione APPROVE senza rilievi; gate veloce verde.

## Spec (breve)
- Decisione del coordinatore (DEC-050) sulla domanda aperta di FEATM3B. Ramo impilato su `task/FEATM3B` (non ancora integrato).
- "Mai usato" = nessuna riga in `memory_usage` o `uses = 0`. Per saperlo il servizio passa a `Select` TUTTE le righe d'uso
  (non solo la finestra di 30 giorni); la spinta resta limitata alla finestra da `Boost`. Lettura fallita = mappa vuota
  (tutti "mai usati", nessuna spinta: ordine identico al ranking semplice, come oggi).
- Selezione con `N = RelevantItems`, `D = DiscoverySlots(N)`: le caselle principali (`N - D`) vanno ai migliori per
  coseno + spinta fra tutti i pertinenti, con al massimo `N - D` spinti come oggi; le `D` caselle di scoperta vanno ai migliori per
  coseno fra i pertinenti MAI USATI non già scelti. Un ricordo usato più di 30 giorni fa (non spinto) può entrare nelle
  principali ma non nelle caselle di scoperta. Uscita in ordine di punteggio finale. Mappa d'uso vuota = ranking semplice.

## Esito
- Commit: riuso 057549f, spec 1eeed00, test rossi 0fe925f, codice 6da1586 (implementatore-dotnet). Diff 134/400 (`prepr` PREPR OK).
- File: `MemoryUsageRules.cs` (`Select` riscritta), `MemoryService.cs` (`ReadAllUsageBestEffort` legge tutta `memory_usage`),
  test in `MemoryUsageBoostTests.cs` (3) e `MemoryUsageRestTests.cs` (1, `Service_DiscoveryUsesFullUsageTable`).
- Gate (Linux, `scripts/verify.ps1`, 2026-11-28, albero 6da1586): build PASS 0 warning; filtrati `MemoryUsage|TrustRoute` 90 passati 0 falliti;
  fast PASS 10984 passati, 0 falliti.
- Revisione: `revisore-sicurezza`, `docs/cloud-reports/FEATM3C-review.md`, nessun rilievo.
Verdict: APPROVE (Head 6da1586)
- Nota: la lettura di tutta `memory_usage` a ogni blocco costa una riga per item (tabella piccola).
