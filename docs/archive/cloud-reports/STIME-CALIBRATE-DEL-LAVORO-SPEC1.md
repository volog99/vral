ESITO ✅ FATTO: spec STC docs/superpowers/specs/2026-11-03-stime-calibrate-design.md (28.3 KB), base 30400024, head c48c98f1 (+ questo rapporto). SERVE DA TE: rispondere a STC-Q1..Q3.
Comandi: lint-spec.py --owns "" --uses L4,L22,L23,L24,L27 exit 0 «SPEC OK» (0 WARN); verify -Stage build exit 0 «BUILD PASS 0 errors, 0 warnings»; -Stage fast -NoRestore exit 0 «Passed 8441, Failed 0»; gitleaks scan origin/task/LACUNE-BASE «no leaks found». Slow: nessuna (solo documenti).
Diff: git diff --stat 30400024 = 1 file, 293 righe (solo la spec); DOCUMENTATION_INDEX non toccato.
Riga d'indice proposta: | docs/superpowers/specs/2026-11-03-stime-calibrate-design.md | STC: stime di tempo e costo del lavoro dallo storico misurato, intervallo a copertura dichiarata, «non so, prima volta» | bozza |
Riga tabella 64 spec proposta: | 4 | 148 | STIME-CALIBRATE-DEL-LAVORO | STC | stime-calibrate | nuova; legge L4,L22,L23,L24,L27 |
Decisioni: STC-D2 intervallo [X(j),X(n+1−j)] con copertura ≥1−2j/(n+1) via CAL (20 casi ⇒ 17/21); STC-D3 sotto ⌈2/α⌉−1 casi «non so, prima volta» + stima larga della madre dichiarata; STC-D5 ogni uscita = incidente Estimate SPECCHIO, ricalibrazione solo sopra il tasso atteso.
Codice (ref.ps1): RunItem/TaskActivity/CostTotal IAgentActivityStore.cs:11-36, IAgentActivityStore 105-142, UsageGuard.cs:40-474, MissionLimitsEvaluator.cs:7-177, MissionStore.cs:101-481.
§11: STC-Q1 copertura 80%/90% (A p=0,7); STC-Q2 ogni uscita incidente (A p=0,75); STC-Q3 stima solo all'avvio (A p=0,65). Nessuna OD riaperta.
Fonti: Angelopoulos-Barber-Bates «Theoretical Foundations of Conformal Prediction» 2024; Gibbs-Cherian-Candès JRSS-B 2025; METR «Measuring AI Ability to Complete Long Tasks» 2025; OTel GenAI semconv 2024-25; Flyvbjerg-Gardner 2023 (contesto).
Conflitti/§10: OBS (L22) senza spec ⇒ fase 1 da IAgentActivityStore; kind P11 `estimate` da approvare (L23); OBIETTIVI FR-15 tiene le stime dei piani; doppione BudgetOverrun SPECCHIO; CAL senza OrderRank (da verificare).
revisore-codice: VERDICT CHANGES (0 high; 1 medium, 2 low) ⇒ tutti corretti in c48c98f1.
revisore-sicurezza: VERDICT CHANGES (0 high; 3 medium, 2 low) ⇒ tutti corretti in c48c98f1 (provenienza, WorkRef, Abandoned=uscita, caveau per ogni tipo, What fisso).
Aperti: nessuna nuova revisione dopo le correzioni; classi nuove proposte per RECURRING-FINDINGS: «esito censurato scartato invece di contato», «difesa che i tipi non esprimono».
Non verificato: pagina della rivista JRSS-B (doi), anno dello studio Flyvbjerg 23 tipi, norme (AI Act 50, GDPR 2(2)(c)) solo citate in §10.
Perché non nel bot: nessuno script proposto.
