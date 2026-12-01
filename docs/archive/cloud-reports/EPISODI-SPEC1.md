# EPISODI-SPEC1 — rapporto cloud
ESITO ✅ FATTO: spec `docs/superpowers/specs/2026-11-02-episodi-design.md` (27676 byte, 14 sezioni `## `) + riga in `docs/DOCUMENTATION_INDEX.md:69`. RESTA: approvazione owner (§12), punti aperti FP1-FP4.
Base `e06cd1eb` (task/RICERCA-ASSISTENTI1); head = commit di questo rapporto, sopra b1efa202.
Comandi: `verify.ps1 -Stage build` exit 0 «BUILD PASS: 0 errors, 0 warnings»; `-Stage fast -NoRestore` exit 0 «Failed: 0, Passed: 8441, Skipped: 34»; `cloud-gitleaks.sh scan` exit 0 «no leaks found». Classi Slow non eseguite (non toccate: solo documenti).
Diff: 2 file, spec nuova + 1 riga d'indice; niente src/, tests/, docs/process/.
Decisioni chiave: ED2 episodi derivati e ricostruibili in `archivio-indice.db` (id deterministico, db ombra, segni dell'owner firmati in `memoria.db`); ED3/ED4 confini deterministici poi per sorpresa, richiamo per somiglianza + contiguità, tempo risolto in codice; ED9 la lezione va a P11 come proposta, solo l'owner la conferma.
§3 tipo `Episode` (campi, origine, salienza); §7 test `LastTime_ReturnsMostRecentSimilarEpisode_WithDateAndCitation` («l'ultima volta che…»).
Fonti: Pink et al. 2025 (arXiv 2502.06975), EM-LLM ICLR 2025, LongMemEval ICLR 2025, Zep 2025, Sleep-time compute 2025, Generative Agents 2023.
Codice localizzato con ref.ps1: MemoryKinds MemoryModels.cs:3-11, MemoryService.cs:13-814 (SplitUnverified :597-602), MissionStore.cs:101-481, ControlPlaneGate.cs:68-175 e altri; `Episode` non esiste.
Punti aperti owner: FP1 dove vivono gli episodi (prevedo A); FP2 luogo da GPS (A); FP3 avvisi automatici prima di agire (A); FP4 eventi di vita privata (A).
Conflitto tra sorelle (owner): archivio §7 usa un modello cloud nel Sonno, P11 §4.5 lo vieta; qui vale P11 (§10.5).
Revisori: revisore-codice VERDICT: APPROVE (2 medium corretti); revisore-sicurezza VERDICT: APPROVE (2 high + 6 medium + 3 low corretti).
Finding aperti: nessuno; low cosmetico (ordine EP-14..16 nella tabella). Classi proposte per RECURRING-FINDINGS: «taint dagli id citati e non dagli input», «filtro prima dell'espansione».
SERVE DA TE: approvare la spec e decidere FP1-FP4 e il conflitto archivio §7 / P11 §4.5.
