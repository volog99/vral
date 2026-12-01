# STATI-SPEC1 — rapporto cloud

- FATTO: spec `docs/superpowers/specs/2026-11-02-stati-interni-design.md` (14 sezioni `## `, 24920 byte) + riga in `docs/DOCUMENTATION_INDEX.md`. RESTA: approvazione dell'owner (§11 FP1-FP4).
- Base `task/RICERCA-ASSISTENTI1` e06cd1eb; head: ultimo commit di questo ramo (8ccb0925 + correzioni dei rilievi bassi e questo rapporto).
- `scripts/verify.ps1 -Stage build` → exit 0, «BUILD PASS: 0 errors, 0 warnings». Fast/Slow non eseguiti (solo documenti, nessun file in src/tests). `cloud-gitleaks.sh scan` → exit 0, «no leaks found» prima di ogni push.
- Diff: 2 file, 284 righe aggiunte (spec 283, indice 1).
- Decisioni chiave: D1 analoghi funzionali, mai emozioni provate (Butlin et al. 2023); D2 stati calcolati nel prodotto, non dall'autoresoconto del modello (Lindsey, Anthropic 2025); D8 blocco limitato, i dinieghi parcheggiano subito, senza cambio di strategia o di modello.
- Altre fonti: Farquhar et al., Nature 2024 (entropia semantica, D4); OpenAI «Expanding on sycophancy» 2025 (tetto sull'approvazione, D5); Long, Sebo et al. 2024 (D9).
- Simboli localizzati con ref.ps1: IMissionQueue, MissionQueueWorker, MissionRunner, MissionLimitEnforcer, UsageGuard, AssistantEventBus, EventLogStore, AuditLedger, AssistantProfile, ProfileService, AutonomyLevels, CapabilityEmergencyStop, MorningSummaryService (file:riga nella spec).
- revisore-codice: VERDICT: APPROVE (2 rilievi medi e 2 bassi corretti).
- revisore-sicurezza: VERDICT: CHANGES (1 high) → corretto → nuova revisione VERDICT: APPROVE; 2 rilievi bassi facoltativi applicati.
- Rilievi aperti: nessuno. Nuova classe proposta per RECURRING-FINDINGS: «diniego contato come fallimento» (non aggiunta: docs/process vietato).
- Conflitti con le sorelle: nessuno; SPECCHIO, CURA, EQUILIBRIO e PRESENZA sono in scrittura e vanno riallineate quando i loro rami escono.
