# OBLIO-SPEC1 — rapporto
ESITO ✅ FATTO: spec «oblio come salienza» scritta, revisionata, pushata. SERVE DA TE: approvare la spec e rispondere a FP1-FP4. RESTA: niente.
Base `task/RICERCA-ASSISTENTI1` e06cd1e; head = commit di questo rapporto su `task/OBLIO-SPEC1` (spec a ca9453b + ritocco taint episodi).
File: `docs/superpowers/specs/2026-11-02-oblio-salienza-design.md` (nuovo, ~25,8 KB, 14 sezioni `## `), `docs/DOCUMENTATION_INDEX.md` (+1 riga).
Comandi: `verify.ps1 -Stage build` exit 0 «BUILD PASS: 0 errors, 0 warnings»; `-Stage fast -NoRestore` exit 0; gitleaks scan «no leaks found». Classi Slow: nessuna (solo documenti).
Criteri: 1 `grep -c "^## "` = 14; 2 `wc -c` = 25844 ≤ 30000; 3 simboli da `ref.ps1` (es. `MemoryStore.Delete` MemoryStore.cs:343-378, `MemoryService.SplitUnverified` MemoryService.cs:597-602, `RetentionCenter` RetentionCenter.cs:87-656); 4 fonti in §1; 5 tabella sorelle (P11 §4.3-4.6, archivio R1/§2, EPISODI ED5/§3, STATI D3, OBIETTIVI D1); 6 D1 «L'archivio integrale non si cancella mai» + test `FullDecayYear_KeepsArchiveFilesByteIdenticalAndRowCountsNonDecreasing`; 7 riga 65 dell'indice.
Decisioni chiave: D1 due piani (archivio mai toccato, oblio solo nella salienza derivata); D3 curva R=e^(-t/S) in fase 1, FSRS tarato in fase 3; D5 rinforzo solo da citazione [m:id] o conferma owner (mai per ricordi contaminati).
Fonti: MemoryBank (2023/AAAI 2024), A-MEM (2025), Sleep-time compute (2025), FSRS-6 (2025, cifre secondarie), Letta Context Repositories (2026).
Punti aperti owner: FP1 dormant per giorni P11 o salienza; FP2 ripasso su Telegram o solo pannello; FP3 FSRS per lo studio dell'owner in spec a parte; FP4 dire sempre «l'ho ritrovato nell'archivio».
Conflitti: nessuno con le sorelle; da chiarire nel piano MEMSLEEP1 la tensione interna a P11 (decadimento nel Sonno vs «zero changes to mem_records after a Sleep»).
revisore-codice: VERDICT: APPROVE (dopo 4 medium corretti). revisore-sicurezza: VERDICT: APPROVE (dopo 1 high + 2 medium + 1 low corretti; ritocco low sul taint degli episodi applicato).
Classi nuove proposte per RECURRING-FINDINGS (non toccato, docs/process vietato): rinforzo attivabile da contenuto non fidato; memoria non fidata consegnata all'owner come fatto di Carlo.
