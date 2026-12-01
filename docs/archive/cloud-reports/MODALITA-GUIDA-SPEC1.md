# MODALITA-GUIDA-SPEC1 — rapporto cloud

- FATTO: spec docs/superpowers/specs/2026-11-02-modalita-guida-design.md (28056 byte, 15 sezioni `## `) + 1 riga DOCUMENTATION_INDEX. RESTA: approvazione dell'owner; nessun codice (solo documenti).
- Base task/LACUNE-BASE 2bb8cf5a; head: ultimo commit del ramo task/MODALITA-GUIDA-SPEC1 (il commit di questo rapporto).
- Comandi: verify.ps1 -Stage build exit 0 «BUILD PASS: 0 errors, 0 warnings»; cloud-gitleaks scan exit 0 «no leaks found»; -Stage fast NON eseguito (diff solo docs/, nessun src/tests/android).
- Diff --stat: DOCUMENTATION_INDEX.md +1; 2026-11-02-modalita-guida-design.md +~330.
- Decisioni: `IDrivingState` unico, fail-closed (Unknown = guida, fermo solo con ActivityStill fresco); D5: ogni approvazione rimandata alla sosta, guardia su ogni punto di decisione (GUI-16), voce solo G0/G1+L0 dalla fase 3 dopo la prova §9; Android Auto solo MessagingStyle, risposta dettata = chat L0, mai approvazione.
- Cancello, non budget (C5/C6 restano a PRE); modi attivo/silenzioso/guida/notte su PresenceMode esistente + ore di silenzio di CAN D6.
- §11: GUI-Q1 consegna del rimandato (A, p 0,60), Q2 override passeggero (A, 0,70), Q3 risposte brevi in marcia (A, 0,70), Q4 soglia prova (B, 0,55). Nessuna D1-D13 riaperta.
- Fonti: L. 177/2024 (2024); Android Developers «messaging for Android Auto» (consultata 2026); Monk et al. arXiv 2601.15034 (2026); AI Act Reg. 2024/1689 (2024); Dittrich et al. 2025 da verificare.
- Conflitti: il link GU del rapporto (24G00195) apre il D.Lgs. 179/2024, non la L. 177/2024 (§10); CAN FR-15/QuietHoursPolicy e PRE §3.4 devono leggere IDrivingState (modifiche alle madri in §10, L1/L27).
- revisore-codice: VERDETTO DA CORREGGERE → punti 1-5 corretti (override non tocca lo stato grezzo, sigle D5, IOwnerClock non trovato).
- revisore-sicurezza: VERDETTO APPROVATO al terzo giro (2 high + 5 medium corretti; low finale sui punti di decisione applicato).
- Aperti: elenco completo delle rotte di decisione da chiudere nel piano; livello VER per accendere la voce (GUI-S8); API Android da verificare.
- Non verificato: testo della L. 177/2024 sulla durata della sospensione; paper Dittrich; API CarConnection/Activity Recognition.
