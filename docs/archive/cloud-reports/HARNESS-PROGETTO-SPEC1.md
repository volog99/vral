# HARNESS-PROGETTO-SPEC1 — rapporto

FATTO: spec #128 scritta; RESTA: approvazione owner, riga d'indice (coordinatore). Base 30400024, ramo task/HARNESS-PROGETTO-SPEC1 (head: vedi `git log`).
File: docs/superpowers/specs/2026-11-03-harness-progetto-design.md (20299 byte, solo documenti; `git diff --stat 30400024`: spec + questo rapporto).
Verifica: `lint-spec.py ... --uses L18,L21,L23,L27` = SPEC OK, nessun WARN (exit 0); `verify.ps1 -Stage build` = BUILD PASS, 0 errori, 0 avvisi. Test Slow: nessuno.
Riga d'indice proposta: `docs/superpowers/specs/2026-11-03-harness-progetto-design.md` — HARNESS-PROGETTO (HRP): requisiti a domande, spec con criteri verificabili, ADR, stato nel repo del progetto; estende approved-coding-agent-tasks e COORD; bozza.
Riga per la tabella delle 64: onda 6, #128, HARNESS-PROGETTO, HRP, harness-progetto, «estende approved-coding-agent-tasks e COORD (L27); legge L18, L21, L23».
Codice: CodingTaskRecord `CodingTaskModels.cs:74-197`, CodingTaskService `CodingTaskService.cs:15-1164`, Orchestrator.BuildPackage `Orchestrator.cs:333-372` (COORD §4.6 dice :171, stale), TaskPackage `ExecutorModels.cs:55-135`.
Decisioni: stato in `.carlo/` nel repo (D1); lista funzioni JSON con passaggio a Passing solo da ricevuta host del verificatore (D2, S7); contratto e stato precedente fuori dal repo, `.carlo/**` in ForbiddenPaths (D7).
§11: Q1-Q4 con A/B e p (0.85, 0.7, 0.9, 0.75); nessuna OD riaperta.
Fonti: Anthropic «Effective harnesses for long-running agents» 2025; METR arXiv 2507.09089 (2025); METR «Recent Frontier Models Are Reward Hacking» 2025; MADR 4.0.0 (2024); Spec Kit (affermazioni di venditore, non prova).
Revisione: revisore-codice = issues minori, corretti (riferimenti, tipi §3, test mancanti); revisore-sicurezza = issues (H1, H2 alti, M1-M4), corretti con D7, S5-S9 e test di manomissione; NON rieseguita una seconda revisione dopo le correzioni.
Conflitti: nessuno con L18/L21/L23/L27. Aperti in §10: campo ProjectRef nella madre, ContextLayer in CTX, #139 senza spec, CRA e DEC-040 da verificare, FID senza spec.
Perché non nel bot: nessuno script nuovo.
