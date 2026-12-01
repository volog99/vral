# AUDITANCHOR2C — terza fetta del testimone del registro (W2b)

In parole semplici:
1. Il testimone ora «controfirma» ogni punto del registro che accetta, con la sua chiave e l'ora del suo orologio.
2. La controfirma è la prova che l'assistente potrà mostrare: «il testimone ha visto il registro arrivare fin qui a quest'ora».
3. Se qualcosa va storto mentre firma, il testimone non accetta nulla e non cambia nulla.
4. Non è ancora collegato al Broker né all'assistente: l'assistente si comporta come prima.
5. Il revisore di sicurezza l'ha approvata e tutte le prove automatiche sono verdi.

## Cosa è stato fatto
- `src/Ryzhuk.Assistant.Core/Audit/Witness/AuditCosignature.cs`: cosignature Ed25519 con marca temporale nel formato C2SP tlog-cosignature (tipo di chiave 0x04), firma e verifica severa che non lancia mai.
- `AuditWitnessCore`: ogni `ok` porta una cosignature calcolata dall'orologio del testimone e salvata nello stesso confronta-e-sostituisci; `Status` restituisce l'ultima cosignature e la chiave pubblica del testimone; la chiave privata non entra mai nello stato né nei risultati; firma fallita (nome, orologio, chiave chiusa, errore crittografico) = `unavailable` senza cambi.
- `src/Ryzhuk.Assistant.Core/Audit/SignedNoteText.cs`: regole dei nomi e base64 canonico in un solo posto, usate da nota e cosignature.
- Test: `AuditCosignatureTests.cs` (vettore noto calcolato a parte con Python `cryptography`, manomissioni, input ostile) e nuovi casi in `AuditWitnessCoreTests.cs`.
- Spec: nota per W6b (la reiscrizione azzera l'ultima cosignature). Riuso: `docs/process/riuso/AUDITANCHOR2C.md`.

## Verifica
- Gate completo sull'albero d42553d (base `origin/task/BATCH1128E`), 2026-11-28: `BUILD PASS (123.7s): 0 errors, 0 warnings`, `TEST PASS (2823s)` — Failed 0, Passed 14714, Skipped 122; `SBOM PASS`.
- Revisione: `revisore-sicurezza` giro 1 REQUEST_CHANGES (1 MEDIUM: ramo di firma fallita senza test; 2 LOW; diff oltre il tetto senza deroga), giro 2 APPROVE su d42553d.

## Limiti
- Diff 566 righe, oltre il tetto di 400, con riga `Deroga:` nel commit (test a risposta nota, di manomissione e di errore richiesti dai criteri; codice ≈220 righe).
- Prossima fetta: W3a (verifica dell'assistente contro il testimone, con testimone finto).
