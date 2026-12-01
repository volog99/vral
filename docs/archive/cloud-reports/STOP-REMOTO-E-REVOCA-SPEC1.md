# STOP-REMOTO-E-REVOCA-SPEC1 — rapporto
FATTO: spec `docs/superpowers/specs/2026-11-02-stop-remoto-revoca-design.md` (27374 byte, 15 sezioni `## `), riga in `docs/DOCUMENTATION_INDEX.md:86`. RESTA: niente per i criteri.
Base origin/task/LACUNE-BASE 5a8712f (il brief diceva 2bb8cf5: la base è avanzata di 2 commit di soli documenti). Spec head 71a384e; il commit del rapporto segue.
Comandi: verify -Stage build exit 0 «BUILD PASS: 0 errors, 0 warnings»; verify -Stage fast -NoRestore exit 0 «TEST PASS fast»; cloud-gitleaks scan exit 0 «no leaks found». Le classi Slow non girano qui (la spec non tocca codice).
Diff: 2 file, 330 inserimenti (spec nuova + 1 riga d'indice).
Decisioni: STP-D1 `EmergencyStop` è una facciata sopra `AutonomyMode.EmergencyStop`, già persistito (SECFIX1; `CapabilityEmergencyStop.cs:18`, ctor di `AssistantService.cs:97-180`); STP-D3 la revoca passa da `DelegationRegistry` (L32), R1-R10 in §4; STP-14 tutte e 4 le strade d'uscita richiedono `OwnerProof`.
§11: STP-Q1 ambito del bottone (A Full, p 0,65); Q2 token owner non ruotato con Full (A, p 0,80); Q3 revoche manuali (A in fase 1, B in fase 2, p 0,60); Q4 uscita col solo OwnerProof (A, p 0,75). Nessuna OD riaperta.
Fonti: AI Act 2024/1689 art. 14(4)(e) (2024); PLD 2024/2853 (2024); RFC 9700 (2025); OpenID SSF/CAEP/RISC 1.0 final (2025); OWASP Agentic Top 10 (2025).
Conflitti: la riga #30 e GAP-S8 («solo in memoria») sono superati dal codice SECFIX1; `LACUNE-comune` vincolo 10 vieta `DOCUMENTATION_INDEX.md`, il brief (criterio 7) lo chiede: ho seguito il brief, decide il coordinatore. STP-14 restringe `/resume` (oggi `PolicyEngine.cs:70-71` consente OwnerCommand): è una modifica di sicurezza per il piano.
revisore-codice: VERDICT: APPROVE (dopo 1 giro; 2 medium sistemati).
revisore-sicurezza: VERDICT: APPROVE (dopo 1 giro; 1 high sistemato: le strade d'uscita senza prova; 2 low opzionali applicati).
Finding aperti: nessuno. Classe proposta per RECURRING-FINDINGS: «un cancello nuovo su una strada lascia aperte le strade equivalenti più vecchie».
Riga d'indice proposta: quella già inserita alla riga 86.
