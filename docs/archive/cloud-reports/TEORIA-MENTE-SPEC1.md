# TEORIA-MENTE-SPEC1 — rapporto cloud
ESITO ✅ FATTO: spec `docs/superpowers/specs/2026-11-02-teoria-mente-owner-design.md` (15 sezioni `## `, 28541 byte) + 1 riga in `docs/DOCUMENTATION_INDEX.md`. RESTA: approvazione owner (§11 FP1-FP4).
Base task/UMANO-BASE c6a1d4aa; head: commit finale di questo rapporto su task/TEORIA-MENTE-SPEC1 (fix review 769dac70).
Comandi: verify -Stage build exit 0 «BUILD PASS: 0 errors, 0 warnings»; verify -Stage fast -NoRestore exit 0 «Passed! Failed: 0, Passed: 8441, Skipped: 34»; gitleaks scan «no leaks found». Classi Slow non eseguibili qui: nessuna toccata (solo documenti).
diff --stat: 2 files changed, 290 insertions(+) (spec + indice; più questo rapporto).
Decisioni chiave: TM-D1 confine onesto (analogo funzionale, mai «ti capisco»); TM-D3 misura su comportamento e giudizio (MD7, SimpleToM); TM-D4 una previsione non è mai approvazione né entra in `AutonomyLedger`.
Riuso: FIDUCIA §13 (`EntityDossier`, previsioni calibrate), TRASLOCO D7/§3.4 `FidelityBench` (C); differenza da `previsioni.py` in §11.
Codice localizzato con ref.ps1: ProfileStore, MemoryStore, ApprovalsService, ApprovalStore, AuditLedger, AutonomyLevels, IdentityReplyGrader, ModelRouteDataClassification.
Fonti esterne: SimpleToM (2024/ICLR 2026), Generative Agent Simulations of 1,000 People (2024), Clever Hans or Neural ToM? (EACL 2024), Towards Understanding Sycophancy (ICLR 2024); Strachan 2024 «da verificare».
revisore-codice: VERDICT: APPROVE (3 low, 2 applicati, OBLIO «da verificare» resta).
revisore-sicurezza: VERDICT: CHANGES → fix (1 high AMBER all'uscita, 4 medium) → re-review VERDICT: APPROVE; 3 low applicati.
SERVE DA TE: FP1 terzi (prevedo A), FP2 non chiedere su tono/ordine/formato (A), FP3 riga nel riepilogo (A), FP4 import previsioni.py (A).
Conflitto aperto: TRASLOCO §3.7 `dossier.predict` via MCP verso agenti esterni contro TM-R14 (AMBER solo locale), §10.8: decide l'owner.
Nuova classe proposta per RECURRING-FINDINGS: classificazione dei dati applicata alla nascita e non all'uscita del testo derivato.
