# BANCO-E-MISURA-SPEC1 — rapporto
FATTO: spec #145 scritta. RESTA: nulla di bloccante; punti §10 aperti per il piano.
Base 30400024 (task/LACUNE-BASE); file `docs/superpowers/specs/2026-11-03-banco-misura-design.md`, 15,4 KB (tetto 30720). Head: vedi push.
- C1 lint-spec (--owns "" --uses L18,L22,L27,L34): SPEC OK, nessun WARN.
- C2 codice localizzato con ref.ps1: EvalCase/IEvalDomain/IEvalJudge/EvalCaseLoader EvalModels.cs:5-103, EvalRunner.cs:19-109, EvalReport EvalRunner.cs:11-17, PathScope.cs:3-173, SecretRedactor.cs:16-205.
- C3 fonti: SWE-bench (2024), Leaderboard Illusion (2025), AI Agents That Matter (2024), METR (2025), OTel GenAI (2024-26); SWE-Bench Illusion e UICrit «da verificare».
- C4-C5 L18/L22/L27/L34 citate, nessuna ridefinita; BNM-D1, D3, D7, test ModelChange_RerunsAllSuites_BeforePromotion in §7.
- C6 §11: 4 punti Q1-Q4 con A/B e p; nessuna OD riaperta.
- C7 DOCUMENTATION_INDEX non toccato (solo spec + questo rapporto).
Riga d'indice proposta: `| docs/superpowers/specs/2026-11-03-banco-misura-design.md | Spec #145 BANCO-E-MISURA (BNM): suite private + registro efficacia su EVA | bozza |`; riga tabella 64 spec: `| 4 | 145 | BANCO-E-MISURA | BNM | banco-misura | EVA L18, CER PC-12, #87 |`.
Revisori: revisore-codice e revisore-sicurezza non eseguiti (solo documento, nessun path di SECURITY-PATHS); verdetto: non applicabile. Build non eseguita (nessun src toccato).
Pezzi condivisi mancanti (§10): evento «cambio di modello» CER→EVA; fatti firmati PR accettata/difetto riaperto. Modifica proposta a CER PC-12 (§10.2).
Perché non nel bot: nessuno script nuovo.
