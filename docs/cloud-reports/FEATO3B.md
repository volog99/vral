FEATO3B — la sentinella di deriva ora usa molta meno memoria con tanti dati: fatto e approvato.
Con 100000 span il calcolo delle carte «drift» usava 148 MB e 0,68 secondi a ogni punto del mattino.
Ora legge solo i dati che servono: 34 MB e circa 0,44 secondi; i risultati sono identici a prima.
Il tempo resta sopra l'obiettivo di 0,25 secondi: la parte che resta è la lettura del database; decidere se basta.
Per te non cambia nulla nell'uso; il punto del mattino è solo più leggero.

Verdict: APPROVE (revisore-sicurezza, round 2, head 6c2371a; review: docs/cloud-reports/FEATO3B-review.md)

## Spec breve
- Misura: `DriftSentinel.Evaluate()` su un `SpanStore` reale con 100000 span (15 giorni, misto `model_call`/`executor_call`), 1 riscaldamento + 5 esecuzioni, byte allocati con `GC.GetAllocatedBytesForCurrentThread`.
- Soglie della decisione: cambiare solo se tempo > 250 ms oppure allocazioni > 50 MB.
- Cambio: `SpanStore.ListDriftSamplesSince` (sostituisce `ListSince`, senza altri chiamanti) restituisce una struct `DriftSample` per riga con i tre attributi estratti in SQL (`json_extract`, percorsi costanti, `json_valid`), stesso tetto di righe (le più recenti).

## Evidenze
- Prima: 678,4 ms e 147.704.129 B per `Evaluate`. Dopo: 436,8 ms (390-446 tra esecuzioni) e 34.184.915 B.
- Commit: 735ada8 riuso · 512e923 spec · 5fb8c06 test rosso («allocated bytes per Evaluate: 147704129») · a8484de codice.
- Test: `DriftSentinelCostTests.Evaluate_at_row_cap_stays_within_budget` (Slow, tetto 50 MiB); `DriftSentinelTests` invariati e verdi.
- cmd: `scripts/verify.ps1 -Stage build` → `BUILD PASS: 0 errors, 0 warnings`; `-Stage fast -NoRestore` → `TEST PASS fast`, `Passed: 11220, Failed: 0, Skipped: 34`; filtro `DriftSentinel|ActionCardSourceTests` → 28 passati.
- Revisione: APPROVE al primo giro; il revisore ha confrontato vecchio e nuovo codice su 12 insiemi di dati casuali: segnali identici byte per byte; allocazioni stabili (34,19 MB su 3 giri).
- Seguito (round 2): tolta la riga di misura dal test; un attributo non testuale (`true`, `1`, `null`) è trattato come assente (`json_type = 'text'`), test `DriftSentinelTests.Non_string_attribute_values_are_absent_never_counted` (rosso prima: «dal 2% al 18%»). Commit 8d2fff1, 6c2371a.
- cmd (6c2371a): `-Stage build` → `BUILD PASS: 0 errors, 0 warnings`; `-Stage fast -NoRestore` → `Passed: 11221, Failed: 0, Skipped: 34`.
- Nota fuori task: `SecretPatternsParityTests` fallisce quando un clone di ryzhukai.net è accanto al repo: la copia locale ha 2 schemi (`private-key-full-block`, `bearer-token`) che la copia del sito non ha; la copia del sito è indietro.
- Tempo (~0,33-0,44 s per chiamata) sopra l'obiettivo di 0,25 s: accettato dal coordinatore per una carta giornaliera.
