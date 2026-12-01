PIANO-B-SPEC1 — FATTO (spec scritta; seconda revisione di sicurezza non rieseguita) / RESTA: ri-review dopo i fix, #119 senza ID
Base 30400024, ramo task/PIANO-B-SPEC1; spec docs/superpowers/specs/2026-11-03-piano-b-design.md (~21 KB, tetto 30720). Solo documenti.
Verifica: lint-spec.py (--uses L3,L8,L10,L24,L27) SPEC OK, nessun WARN; verify.ps1 -Stage build exit 0 "BUILD PASS 0 errors, 0 warnings"; -Stage fast NON eseguito (nessun file src/tests toccato).
Codice (ref.ps1): GoalService Core/Goals/GoalService.cs:6-505; MissionStore Core/Missions/MissionStore.cs:101-481; AutonomyLedger, IDrivingState, MandateStore non trovati (progetto).
Fonti 2024-2026: AI Act Reg. UE 2024/1689 (2024); Anthropic Building effective agents (2024); Anthropic Agentic Misalignment (2025); Cemri et al. Why Do Multi-Agent LLM Systems Fail? (2025). Titoli da riaprire (PNB-V6).
Decisioni: tre alternative proposte dal modello come passi tipizzati, recinzioni e fatti derivati dal codice; scelta deterministica (meno irreversibile, poi costo, poi tempo); BLOCCATO con carta Question se nessuna regge. 300 € solo nel mandato MAN.
§11: PNB-Q1..Q4 con A/B e p; OD1-OD13 e decisioni del capo non riaperte.
revisore-codice: APPROVE WITH FIXES, fix applicati (nomi IDomainCorpus/IManipulationGuard, SpendIntent, test 21-23, mappa requisiti).
revisore-sicurezza: BLOCK su H1-H3 (metadati dichiarati dal modello; prove fuori da PlanValidator; mandato aggirabile per effetto); corretti in 8fb7bb03 (catalogo chiuso, PlanVersion per prova, PNB-S8..S10, test 24-28); M1-M3 coperti da PNB-S10. Nuova ri-review NON fatta.
Riga d'indice proposta: | docs/superpowers/specs/2026-11-03-piano-b-design.md | PIANO-B: tre alternative dentro le regole quando Carlo è bloccato, BLOCCATO se nessuna regge (estende OBI) | bozza |
Conflitti: pezzo condiviso mancante #119 (PlatformRuleTable) in §10 PNB-V2; modifica a OBI §6 in PNB-V1; 300 € vs MAN-D7 partenza 0 € in PNB-V8. DOCUMENTATION_INDEX non toccato.
Perché non nel bot: nessuno script nuovo.
Classe nuova per RECURRING-FINDINGS: "metadati dichiarati dal modello usati come input di una recinzione".
