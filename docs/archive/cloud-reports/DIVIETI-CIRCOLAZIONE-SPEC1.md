# DIVIETI-CIRCOLAZIONE-SPEC1 — rapporto cloud
FATTO: spec DIV `docs/superpowers/specs/2026-11-02-divieti-circolazione-design.md` (29084 B, 15 sezioni `## `) + 1 riga in `docs/DOCUMENTATION_INDEX.md`. RESTA: nulla per la spec; lettura alla fonte dei testi di §10.6-8.
Base task/LACUNE-BASE 2bb8cf5a; head = commit di questo rapporto su task/DIVIETI-CIRCOLAZIONE-SPEC1.
Red-first: `grep -c "^## "` sul file → «No such file» e `grep -n … DOCUMENTATION_INDEX.md` → exit 1; ora 15 e riga 87.
verify -Stage build → exit 0 «BUILD PASS: 0 errors, 0 warnings»; verify -Stage fast -NoRestore → exit 0 (solo doc, nessun src/test toccato). Classi Slow non eseguite (cloud).
gitleaks scan origin/task/LACUNE-BASE → «no leaks found» prima di ogni push.
Diff: 2 file, 300 inserimenti (spec nuova, una riga d'indice).
Decisioni: calendari come voci DOM con validità e provenienza (L3, DIV-18: solo le voci confermate dall'owner danno copertura); valutatore deterministico nel fuso della voce via CAL (L4); Kind `RouteRestriction` (L24), avviso dalla sera prima e rimandato alla sosta in marcia (L1, D5).
§11: DIV-Q1 orario dell'avviso (A 0,65), Q2 profilo del mezzo (B 0,60), Q3 inserimento delle voci (B 0,65), Q4 esenzioni (B 0,55), Q5 altri Stati (B 0,70).
Fonti primarie: DM MIT 325/2025; BGBl. II 77/2026 e 338/2025 (RIS); arrêté del 26/12/2025 (FR). MIT e RIS davano HTTP 503 e sono state lette dagli indici: in §10.6-8 come da verificare.
Codice: MorningSummaryService.cs:66-344, MemoryStore.cs:8-810, Enums.cs:66-90 (ref.ps1); IDrivingState/IDomainCorpus/DeadlineRegister assenti.
revisore-codice: VERDETTO: APPROVATO (dopo un giro di correzioni; nessun high).
revisore-sicurezza: VERDETTO: APPROVATO (1 high su integrità del corpus corretto con provenienza e regola additiva, poi 2 riesami).
Finding aperti: nessuno. Classe proposta per RECURRING-FINDINGS: «dati di modello da fonti non fidate trasformano Unverified in Clear».
Conflitti con confini o sorelle: nessuno; da allineare con DOM (firma di IDomainCorpus), PRE (Kind), CAN (riga P1) in §10.
