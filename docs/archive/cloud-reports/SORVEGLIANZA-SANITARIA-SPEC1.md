FATTO. SORVEGLIANZA-SANITARIA-SPEC1, base task/LACUNE-BASE 2e1c14b2; head = ultimo commit di task/SORVEGLIANZA-SANITARIA-SPEC1.
File: docs/superpowers/specs/2026-11-02-sorveglianza-sanitaria-design.md (19048 byte, solo documenti; `git diff --stat 2e1c14b2` = questa spec + questo rapporto, DOCUMENTATION_INDEX non toccato).
Verifica: lint-spec (--owns "" --uses L3,L5,L16) = SPEC OK, nessun WARN; verify -Stage build exit 0 "BUILD PASS 0 errors, 0 warnings"; -Stage fast -NoRestore "Passed! 8441, Failed 0, Skipped 34". Slow: non eseguite.
Codice (ref.ps1): MemoryStore.cs:8-810, LocalSecretBox.cs:6-60, AuditLedger.cs:16-894, MorningSummaryService.cs:66-344; nessun simbolo caveau in src (SecretVault assente).
Fonti: AI Act Reg. UE 2024/1689 (2024); L. 132/2025 (2025); Dir. UE 2025/2205 patenti (2025); Reg. UE 2024/1183 eIDAS 2 (2024); EDPB Linee guida 01/2025 pseudonimizzazione (2025). Dettagli degli articoli «da verificare» in §10.
Decisioni: SAN-D1 ricorda e non interpreta; SAN-D3 data dal documento, DOM (L3) solo per plausibilità; SAN-D5 dato solo nel compartimento Salute, avvisi sempre generici (caveau, C19). Scadenze in RIC (L5).
§11: SAN-Q1..Q5 con A/B per esteso e p (0,65-0,70); nessuna OD1-OD13 riaperta.
Revisori: revisore-codice APPROVE WITH FIXES (4 MED corretti); revisore-sicurezza BLOCK al 1° giro (3 HIGH, corretti), APPROVE WITH FIXES al 2° (4 MED corretti nel testo, non rivisti una terza volta).
Aperti: §10 punti 1-15 (L16 senza firma minima: proposta `FitnessSnapshot`; VER §7/§8.1; ASR locale TASK-023; cancellazione dati già in chat).
Conflitto con i confini: L16 assegna a SAN l'idoneità ma senza interfaccia nella firma minima (brief: SAN non possiede righe).
Riga d'indice proposta: | docs/superpowers/specs/2026-11-02-sorveglianza-sanitaria-design.md | SORVEGLIANZA-SANITARIA: scadenze di idoneità alla mansione (visite, accertamenti, patente), bozza |
Perché non nel bot: nessuno script nuovo.
