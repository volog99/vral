# TACCUINO-DI-LAVORO-SPEC1 — rapporto
FATTO: spec `docs/superpowers/specs/2026-11-03-taccuino-lavoro-design.md` (29207 byte, prefisso TCU). Base 30400024 (task/LACUNE-BASE), head della spec c7b1ff3d. RESTA: nulla del brief; decisioni dell'owner in §11.
Verifica: `lint-spec.py … --base 30400024 --owns "" --uses "L21,L23,L24,L27"` exit 0, SPEC OK, 0 WARN; `verify.ps1 -Stage build` exit 0, BUILD PASS 0 errori 0 avvisi; `-Stage fast -NoRestore` exit 0, Passed 8441 Failed 0 (Slow non eseguiti: nessun codice toccato); gitleaks: no leaks found.
File: `git diff --stat 30400024` → 1 file, 279 righe aggiunte (solo la spec; DOCUMENTATION_INDEX non toccato).
Riga d'indice proposta: | `docs/superpowers/specs/2026-11-03-taccuino-lavoro-design.md` | TCU taccuino di lavoro (estende CTX): task, criteri, decisioni, messaggi dell'owner aperti, prossimo passo; bozza |
Riga per la tabella delle 64 spec: | — | 149 | TACCUINO-DI-LAVORO | TCU | taccuino-lavoro | CTX (L21); kind P11 (L23) |
Decisioni: TCU-D1 taccuino scritto dal codice, non riassunto dal modello; TCU-D2 write-ahead del messaggio prima della chiamata; TCU-D5 un messaggio si chiude solo con una risposta consegnata o con il ritiro dell'owner.
Punti §11: TCU-Q1 scheda a ogni chiamata (A, p 0,75); TCU-Q2 nessuna chiusura automatica (A, p 0,80); TCU-Q3 promemoria FollowUp dopo il riavvio (A, p 0,60).
Fonti: Anthropic «Effective harnesses for long-running agents» (2025); Anthropic «Effective context engineering for AI agents» (2025); Laban e altri «LLMs Get Lost in Multi-Turn Conversation» (2025); Wu e altri «LongMemEval» (ICLR 2025); Liu e altri «Lost in the Middle» (TACL 2024).
Codice localizzato con ref.ps1: ChatService.BuildAnswerMessagesAsync ChatService.cs:653-701; MemoryKinds MemoryModels.cs:3-11; ChatTurn ChatModels.cs:47-60; ConversationStore.cs:9-298; ChatSettings.HistoryTurns ChatSettings.cs:34-35.
Conflitti con le sorelle (in §10): CTX-05 riserva `Mandatory` ad ATT AD2 (modifica alla madre CTX, L27); `MemoryKinds.IsKnown` va esteso con `work_note` (madre P11, L23); `ChatTurn` non ha id; il default d'accesso `Personal` di fase 1 va confermato rispetto a C19/C26.
revisore-sicurezza: VERDICT: APPROVE (dopo 2 giri: 1 alta sul taint del testo scritto dal modello, corretta con TCU-S6).
revisore-codice: VERDICT: CHANGES REQUESTED al 3° giro per 1 media (chiave di idempotenza), corretta in c7b1ff3d (TCU-03 + test `TwoDistinctOk_OpenTwoMessages`); dopo la correzione non ha fatto un nuovo controllo. Nessuna alta.
Finding aperti: bassa §10.1, la proposta allarga la regola `Mandatory` di CTX-05 (resta una proposta per la madre).
