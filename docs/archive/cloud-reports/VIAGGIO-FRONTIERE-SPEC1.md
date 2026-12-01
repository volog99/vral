## ESITO: COMPLETATO
## SERVE DA TE: rispondere a FRO-Q1..Q4 (§11), approvare la spec, inserire la riga d'indice qui sotto.
VIAGGIO-FRONTIERE-SPEC1 — FATTO. Base task/LACUNE-BASE f6981e95; head d21c99b2 (+ this report). Spec docs/superpowers/specs/2026-11-02-viaggio-frontiere-design.md, 30602 B.
Comandi: lint-spec.py --base f6981e95 --owns L31 --uses L5,L17 exit 0 «SPEC OK» (0 WARN); verify.ps1 -Stage build exit 0 «BUILD PASS 0 errors, 0 warnings»; -Stage fast -NoRestore exit 0 «TEST PASS fast, 8441 passed, 0 failed»; gitleaks scan «no leaks found». Slow classes: not run (docs only).
git diff --stat f6981e95: 1 file (the spec), +~330 lines; DOCUMENTATION_INDEX untouched.
Riga d'indice proposta: | `docs/superpowers/specs/2026-11-02-viaggio-frontiere-design.md` | FRO: `ITripContext` fase 1 (L31), documenti di frontiera ETA/EES su L17 e L5 | bozza |
Decisioni: FRO-D1 ITripContext fase 1 non condizionale; FRO-D2/D3 provenienza per campo fissata dal servizio, Current nullo con Status (NoTrip/Stale/Conflict) come stato sconosciuto; FRO-D5/D6 documenti nel caveau L17, scadenze RIC L5, regole d'ingresso solo voci DOM.
Codice (ref.ps1): MemoryStore.cs:8-810, QuarantinedVault.cs:5-110 (non è il caveau); ITripContext, TripSnapshot, VehicleProfile, DeadlineRegister, IOwnerClock assenti.
§11: FRO-Q1 stato incerto (A p=0,70), Q2 anticipo avviso ETA (A p=0,65), Q3 conservazione storico (A p=0,60), Q4 dichiarazione viaggio (A p=0,75); nessuna OD riaperta.
Fonti: Reg. (UE) 2025/1534 (2025); GOV.UK ETA e guida vettori (2025-2026); Reg. (UE) 2024/1717 (2024); Reg. (UE) 2020/1054; secondarie TIMOCOM 2026, Arletti 2026.
Sorelle: accolte in VehicleProfile le richieste DIV §10.5 (rimorchio, merce, codice galleria, strade) e MUL §10.6 (History); TAC-07 compatibile. Nessun conflitto con L1-L35; nota: C26 citato come in L24, ma in UMANO-confini C26 è la regola TLP→Access.
Revisori: revisore-codice VERDETTO: APPROVATO (dopo correzione di 4 medium); revisore-sicurezza VERDETTO: APPROVATO (dopo correzione di 1 high: dati del caveau nel prompt).
Aperti (low, non bloccanti): FRO-S4 fissare app id, https e confronto `.gov.uk` per etichetta; avvio fail-closed se due sorgenti si registrano come Tachograph.
Classe ricorrente nuova proposta: «campo di provenienza auto-dichiarato in un record di osservazione».
