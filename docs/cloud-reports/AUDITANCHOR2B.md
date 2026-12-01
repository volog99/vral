# AUDITANCHOR2B — seconda fetta del testimone del registro (W2a)

In parole semplici:
1. È pronta la «testa» del testimone: la parte che decide se accettare un nuovo punto del registro.
2. Accetta solo un seguito coerente di quello che ha già visto; un registro accorciato, riscritto o un biglietto vecchio vengono rifiutati.
3. Se qualcuno prova a mostrare due versioni diverse dello stesso punto, se lo ricorda (tiene la prima prova).
4. Non è ancora collegata al Broker né all'assistente: l'assistente si comporta come prima.
5. Il revisore di sicurezza l'ha approvata e tutte le prove automatiche sono verdi.

## Cosa è stato fatto
- `src/Ryzhuk.Assistant.Core/Audit/Witness/AuditWitnessState.cs`, `IAuditWitnessStore.cs` (con archivio in memoria a confronta-e-sostituisci), `AuditWitnessCore.cs`: `AddCheckpoint` (codici fissi `ok, not_enrolled, bad_signature, bad_request, conflict, bad_proof, fork, unavailable`; salva prima di dire `ok`; mai eccezioni su input ostile; prova al massimo 256 righe) e `Status` (contatori e ora del testimone, nessuna chiave).
- Test: `tests/Ryzhuk.Assistant.Tests/Audit/AuditWitnessCoreTests.cs` (28 casi: limite esatto 256 righe e pezzo successivo, conflitti, fork, archivio che fallisce, swap perso con lo stato del vincitore, 16 chiamanti in parallelo).
- Spec: nota per W5 (stato corrotto dal disco = `unavailable`; uno stato assente non si ricrea con una versione riusata).
- Riuso: `docs/process/riuso/AUDITANCHOR2B.md`. Nessuna dipendenza nuova.

## Verifica
- Gate completo sull'albero eb9e2ac (sopra `task/AUDITANCHOR2A`, base `origin/task/BATCH1128A`), 2026-11-28: `BUILD PASS: 0 errors, 0 warnings`, `TEST PASS (3094.2s)` — Failed 0, Passed 14306, Skipped 122; `SBOM PASS`.
- Revisione: `revisore-sicurezza` giro 1 REQUEST_CHANGES (2 MEDIUM, 1 LOW: tutti buchi nei test, codice giudicato corretto), giro 2 APPROVE su eb9e2ac.

## Limiti
- Il rosso «prima del codice» è andato perso (la prima esecuzione era in coda dietro un altro gate): sostituito da prove di mutazione riportate dall'implementatore.
- Diff 568 righe (270 codice, 298 test), oltre il tetto di 400: accettato dal revisore come unità coesa.
- Ramo costruito sopra `task/AUDITANCHOR2A` (W1), da cui dipende.
- Prossima fetta: W2b (cosignature del testimone).
