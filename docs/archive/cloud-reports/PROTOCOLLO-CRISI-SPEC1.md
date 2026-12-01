# PROTOCOLLO-CRISI-SPEC1 — report
FATTO: spec CRI, solo documenti. Base 22d8052c (task/LACUNE-BASE; il brief citava 5a8712f8, antenato); head: vedi git log task/PROTOCOLLO-CRISI-SPEC1.
File: docs/superpowers/specs/2026-11-02-protocollo-crisi-design.md (18397 B, 14 sezioni `## `); nessun altro file toccato (DOCUMENTATION_INDEX no).
Comandi: lint-spec.py = SPEC OK (exit 0); verify.ps1 -Stage build = BUILD PASS 0 errors 0 warnings; -Stage fast -NoRestore: 8440 passati, 1 fallito (TrayControllerTimeoutTests.CallerCancellation_StillPropagatesInsteadOfBeingReportedAsTimeout, non toccato da questo diff doc-only, probabile Linux); Slow: nessuna.
Criteri: 1 ok (14 sezioni, 18397 B); 2 AuditLedger.cs:16-894, IntentClassifier.cs:8-91, CrisisRouter/WellbeingSignal assenti da src (ref.ps1); 3 fonti: AI Act 2024, SB 243 2025, Anthropic «Protecting the well-being of users» 2025, L'Espresso 2026; 4 L1,L3,L10,L11,L12,L15,L16,L27-L30,L35 citate; 5 OD6 + consenso in due tempi (CRI-D3), test `ContactUnreachable_OffersEmergency112` e `NoDiagnosis_ReplyNeverLabelsOwner`; 6 §11 Q1-Q5 con A/B e p.
Revisori: revisore-codice VERDICT ok (medium Driving+Imminent corretto); revisore-sicurezza VERDICT changes sul primo giro (2 high, 5 medium): corretti con CRI-S2, S8-S13, §10.3 e 9, Q5; secondo giro non rifatto.
Aperti: base giuridica art. 9(2)(a), SB 243, orari Telefono Amico: «da verificare» (§10). Modifiche a EQU (livello da CrisisRouter, pre-approvazione) in §10.
Perché non nel bot: non applicabile, nessuno script.
Riga indice proposta: | docs/superpowers/specs/2026-11-02-protocollo-crisi-design.md | CRI: protocollo di crisi (persona di fiducia, 112), estende EQU D10/FP3; bozza |
