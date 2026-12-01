ESITO: ✅ FATTO. Spec CONTEXT-ENGINE (CTX, LACUNE #37), base task/LACUNE-BASE 5a8712f8 (il brief diceva 2bb8cf5a, che è un antenato), head 8b662002 (spec), poi questo rapporto.
SERVE DA TE: rispondere a §11 CTX-Q1..Q4 (previste: A 0,80 / A 0,85 / A 0,70 / A 0,85). Riga d'indice inserita come chiede il brief, ma LACUNE-comune vincolo 10 la riserva al coordinatore: decidi tu.
File: docs/superpowers/specs/2026-11-02-context-engine-design.md (+310, 29584 byte, 15 sezioni «## »); docs/DOCUMENTATION_INDEX.md (+1, riga 71).
Comandi: verify.ps1 -Stage build exit 0 «BUILD PASS: 0 errors, 0 warnings»; -Stage fast -NoRestore exit 0 «Failed: 0, Passed: 8441, Skipped: 34»; cloud-gitleaks scan exit 0 «no leaks found» prima di ogni push.
Decisioni: un solo assemblatore per chiamata, con candidati da P11/OBL/MEN (L21, C3); budget in token = 0,8 della finestra, voce meno saliente fuori con motivo; filtro d'accesso prima del punteggio, caveau solo con permesso VER monouso.
Codice citato via ref.ps1: BuildAnswerMessagesAsync ChatService.cs:653-701, BuildPromptBlockAsync MemoryService.cs:559-591, PromptMaxChars MemorySettings.cs:18-19, ContextBuilderEndpoints.cs:10-113; /context/preview non esiste.
Fonti: Lost in the Middle (TACL 2024); Context Rot (Chroma 2025); The Complexity Trap (2025); Effective context engineering (Anthropic 2025); LLMLingua-2 (2024).
Revisione revisore-codice: CHANGES (2 medie, 2 basse), corrette → VERDICT: APPROVE.
Revisione revisore-sicurezza: CHANGES (1 alta: permesso del caveau falsificabile; 4 medie; 1 bassa), corrette → VERDICT: APPROVE.
Rilievi aperti: nessuno alto; basse corrette. Nuova classe ricorrente proposta: «permesso di sicurezza come record del chiamante controllato da funzione pura».
Conflitti per §10: P11 §4.4 p.4 (packing) passa a CTX; MEN deve esporre la lettura della lavagna; VER §8.1 deve emettere e consumare il permesso; il pannello §16.5 deve leggere /context/preview.
RFC-024 e NEXT10 non lette (fuori dal repo). Classi Slow non eseguite qui: ContextPreviewEndpointsTests (solo progetto).
