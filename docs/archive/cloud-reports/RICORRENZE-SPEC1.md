ESITO: ✅ spec RICORRENZE-SPEC1 scritta, criteri 1-7 verdi, due revisioni APPROVATO.
SERVE DA TE: 🟡 approvare la spec e rispondere a FP1-FP4 (29/2 → 28/2 o 1/3; «un anno fa» quotidiano o su richiesta; lutti taciuti o ricordati; turni dichiarati o dedotti).
Base e06cd1eb (task/RICERCA-ASSISTENTI1); head della spec 654fc2ac, ramo task/RICORRENZE-SPEC1.
FATTO: docs/superpowers/specs/2026-11-02-ricorrenze-design.md (14 sezioni "## ", 28210 byte); riga in docs/DOCUMENTATION_INDEX.md:66.
Diff: 2 files changed, ~264 insertions (solo documenti, nessun src/ o tests/).
Decisioni chiave: D1 un solo deposito (P11 + caveau, indice derivato); D2/D3 date locali con fuso IANA, 29/2 → 28/2, scadenze sempre al giorno prima; D5 «un anno fa» al massimo 1 al giorno nel riepilogo.
Fonti: RFC 9557 (2024, fuori dalle note); Generative Agents (Park et al., 2023); Pixel Daily Hub sospeso (2025); ChatGPT Pulse, chiusura annunciata (2026); Gemini Daily Brief (2026).
Codice localizzato con ref.ps1: MorningSummaryService.cs:66-344, BudgetService.Occurrences :482-509, GoalService.cs:6-505, AuditLedger.cs:16-894, LocalSecretBox.cs:6-60.
Sorelle citate, non riscritte: EPISODI (InRange, Salience), OBIETTIVI D1/D7 (RoutineMiner), CANALI D5/CN-S2/QuietHoursPolicy, VERIF §8 caveau.
Comandi: verify.ps1 -Stage build → exit 0, "BUILD PASS: 0 errors, 0 warnings"; cloud-gitleaks scan → exit 0, "no leaks found" (a ogni push).
verify -Stage fast -NoRestore → exit 0, "Failed: 0, Passed: 8441, Skipped: 34"; non eseguite: classi Slow (non girano nel cloud).
revisore-codice: APPROVATO (3 note basse corrette).
revisore-sicurezza: APPROVATO dopo 2 giri (1 alta + 3 medie corrette: mappa delle classi con default caveau, scheda del caveau minima, Quiet, cambi da fuori solo come proposta).
Conflitti con le sorelle: nessuno; CURA/PRESENZA/OBLIO non hanno ancora file, quindi il confine va riverificato quando ci saranno.
Aperti: anticipi reali CQC/patente da verificare; ICU Europe/Rome sul PC da verificare.
