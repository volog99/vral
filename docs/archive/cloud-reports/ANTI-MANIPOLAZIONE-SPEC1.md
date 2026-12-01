# ANTI-MANIPOLAZIONE-SPEC1 — rapporto
FATTO: spec AMA (L13) completa, 12 sezioni + Storico. RESTA: approvazione owner; Slow non eseguiti (solo documenti).
Base 2e1c14b2 (task/LACUNE-BASE); head: vedi `git log` del ramo (commit finale dopo il rapporto).
Comandi: lint-spec.py --owns L13 --uses "" → exit 0, «SPEC OK» (1 WARN controllato: «EQU D1-D7», intervallo di EQU, non OD); 18880 byte (tetto 30720).
verify.ps1 -Stage build → exit 0, «BUILD PASS: 0 errors, 0 warnings» (il diff non tocca src/tests/android; il fast non serve).
File: docs/superpowers/specs/2026-11-02-anti-manipolazione-design.md (+206 righe, `git diff --stat 2e1c14b2`); DOCUMENTATION_INDEX non toccato.
Indice proposto: `| docs/superpowers/specs/2026-11-02-anti-manipolazione-design.md | AMA: divieto di manipolazione (AI Act art. 5(1)(a)(b)), guard deterministico, anche verso l'owner | bozza |`
Criteri: 2 codice (PolicyEngine :5-325, ApprovalRecord :7-47, OwnerRuleService :6-146, EgressSanitizer :11-559, ApprovalsService.Enqueue :145); 3 fonti F1 AI Act 2024, F2 Linee guida Commissione 2025, F3 Salvi 2025 (titolo/numero «da verificare»); 5 §2 tabella tecniche+test, §7 urgenza falsa e fatica; 6 §11 Q1-Q4 con A/B e p, nessuna OD riaperta.
Revisori: revisore-codice OK con riserve (4 medi corretti); revisore-sicurezza OK con riserve (H1-H3, M4-M6 corretti: AMA-10..13, tag sensibili nel caveau, guard in Enqueue).
Decisioni: guard in codice (AMA-D2), urgenza solo con DeadlineRef (D3), fatica mai leva (D4).
Conflitti: L13 senza firma minima nei confini (proposta in §10); EQU EQ-S5 sull'urgenza da allineare. Nuova classe per RECURRING-FINDINGS: «il guard si fida di etichette fornite dal modello».
Perché non nel bot: nessuno script nuovo.
