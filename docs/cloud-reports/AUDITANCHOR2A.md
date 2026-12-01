# AUDITANCHOR2A — prima fetta del testimone del registro (W1)

In parole semplici:
1. Prima fetta costruita del «testimone» del registro delle azioni, quello che hai deciso di mettere nel Broker.
2. L'assistente sa ora calcolare un'«impronta» di tutto il registro, che cambia se anche una sola riga viene toccata.
3. Sa scrivere e controllare un «biglietto firmato» con questa impronta: è quello che in seguito consegnerà al testimone.
4. Per ora nulla è collegato: l'assistente si comporta come prima.
5. Il revisore di sicurezza l'ha approvata e tutte le prove automatiche sono verdi.

## Cosa è stato fatto
- `src/Ryzhuk.Assistant.Core/Audit/AuditChainHead.cs`: testa SHA-256 a catena (`rz-audit-head-v1`, seq u64 big-endian, mac di 32 byte da esadecimale minuscolo); il primo record deve avere seq 1, niente buchi.
- `src/Ryzhuk.Assistant.Core/Audit/AuditCheckpointNote.cs`: nota C2SP `signed-note` / `tlog-checkpoint` firmata Ed25519 (NSec, già presente); verifica severa che non lancia mai eccezioni; nomi solo ASCII stampabile; seq e base64 canonici.
- Test: `tests/Ryzhuk.Assistant.Tests/Audit/AuditChainHeadTests.cs`, `AuditCheckpointNoteTests.cs` (vettori noti calcolati a parte in Python; casi di manomissione con firma valida, così i controlli di forma sono davvero raggiunti; prove di mutazione riportate dall'implementatore).
- Riuso: `docs/process/riuso/AUDITANCHOR2A.md`. Nessuna dipendenza nuova.

## Verifica
- Gate completo sull'albero finale 580a7ad (base `origin/task/BATCH1128A`), 2026-11-28: `RESTORE PASS`, `BUILD PASS (126.8s): 0 errors, 0 warnings`, `TEST PASS (3003.7s)` — Failed 0, Passed 14278, Skipped 122; `SBOM PASS`.
- Revisione: `revisore-sicurezza` giro 1 REQUEST_CHANGES (1 MEDIUM: test di manomissione che non raggiungevano i controlli di forma; 2 LOW + 1 nota), giro 2 APPROVE su 5fc9c19 (stesso contenuto di 580a7ad dopo il cherry-pick sulla nuova base).

## Limiti
- Diff 642 righe con i test (codice ≈300, test ≈340), oltre il tetto di 400: il revisore l'ha giudicato accettabile per due tipi puri non collegati; le fette successive restano a un tipo per fetta.
- Nulla è collegato al registro, al Broker o all'host: arriva con W2-W6.
