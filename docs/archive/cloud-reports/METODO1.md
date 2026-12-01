# METODO1 — cloud report

ESITO: ✅ metodo di lavoro del proprietario integrato dove aggiunge regole; nei conflitti restano le regole attuali (owner 2026-11-18). SERVE DA TE: merge con `close-task.ps1 -Push` su Windows.
- Base main db73f49; commit ff1f433 (integrazione), 9cd3a83 e e0cfc15 (correzioni della revisione).
- Nuovi: `docs/process/METODO-DI-LAVORO.md` (testo del proprietario, invariato), `docs/process/METODO-CONFRONTO.md` (presente / aggiunto / conflitto: resta / non applicabile), `PROCESSO.md` §16 (fasi idea → riuso → mockup → spec → piano con Registro → esecuzione → fine blocco), `scripts/prepr.ps1` + self-test (residui nelle righe aggiunte: TODO/FIXME/XXX, console.log, debugger, .only).
- Regole: `implementer-discipline.md` (prove, non memoria), `tests.md` (campo vuoto, dati finti, casualità fissata, asserzioni parlanti), `endpoint.md` (messaggi chiari, log oscurati), `csharp.md` (interfacce piccole); skill `spec-ricercata` (riuso, casi limite) e `ryzhuk-task` (prepr, Registro).
- Comandi (2026-11-18, pwsh 7.6 Linux): `prepr-selftest.ps1` ALL PASS (24 casi; mutazioni su cap 2 MB, symlink e rinomini → rosso); `prepr.ps1` PREPR OK; `check-docs.ps1` DOCS PASS (440 files); `cloud-parity-check.ps1` PARITY OK; `lint-agents.ps1` AGENTS OK; `lint-automazioni.ps1` AUTOMAZIONI OK; `check-instruction-drift.ps1` DRIFT OK. Nessun build/test C#: nessun file in src/ o tests/.
- Revisione: revisore-sicurezza, APPROVE WITH FIXES (1 MEDIUM parsing dei nomi, 5 LOW) → corretti; 2 LOW di regressione (rinomini, caratteri di controllo) → corretti; verdetto finale APPROVE, Head e0cfc15.
- Non provato: Windows PowerShell 5.1 (solo pwsh qui); casi con virgolette, symlink e CR saltati su Windows dal self-test.
- Nota: `RECURRING-FINDINGS.md` cambia anche in STATUSFIX1 (PR #126), in un punto diverso del file.
