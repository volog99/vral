# PRESENZA-SPEC1 — rapporto cloud
ESITO: ✅ FATTO. Spec `docs/superpowers/specs/2026-11-02-presenza-design.md` (bozza, da approvare) + riga in `docs/DOCUMENTATION_INDEX.md`. RESTA: approvazione owner (FP1-FP4).
SERVE DA TE: rispondere a FP1 (riga `presence.checkin` P1 nella PriorityTable di Canali), FP2 (budget 2/giorno), FP3 (check-in nelle pause di guida 45 min), FP4 («basta» = spento finché riacceso).
Base task/RICERCA-ASSISTENTI1 e06cd1eb; head 4d59d9e5 (prima del commit di questo rapporto).
Criteri: `grep -c "^## "` = 14; `wc -c` = 29983 (≤ 30000); riga indice trovata (riga 66); §3.4 «Calcolo del momento», §3.3 budget, §7 `Veto_WhileDriving_NoMessageEverSent`.
Simboli da ref.ps1: PresenceMode Enums.cs:73, TrayEventInterpreter TrayNotifications.cs:19-116, MorningSummaryService.cs:66-344, ChatService.cs:24-1128, OwnerRuleStore.cs:7-256 e altri; non trovati: InterruptionPolicy, NotificationHub, QuietHoursPolicy.
Decisioni chiave: budget fisso 2/giorno, distanza 3 h (D2); momento solo ai punti di pausa (D3); veto guida fail-closed su battito > 5 min (D4); raffreddamento 2^(k-1) giorni, max 14 (D5).
Fonti: Kuo et al. «Developer Interaction Patterns with Proactive AI» (IUI '26, 2026); «Proactive Agent: Shifting LLM Agents…» (2024); «Need Help? Designing Proactive AI Assistants for Programming» (2024/CHI 2025, legame frequenza da verificare); L. 177/2024 art. 173 CdS; ChatGPT Pulse (2025-2026).
Sorelle citate, non riscritte: Canali D5/D6/D12/FR-15, Obiettivi FR-11 InterruptionPolicy, STATI, EPISODI §3, UMORISMO §5, VOCE FR-11. Proposta nuova a Obiettivi: `Origin = Spontaneous` (§10).
Comandi: verify.ps1 -Stage build → exit 0 «BUILD PASS: 0 errors, 0 warnings»; -Stage fast -NoRestore → exit 0 «Failed: 0, Passed: 8441, Skipped: 34» (diff solo docs; Slow non eseguiti); cloud-gitleaks scan → exit 0 «no leaks found» (ad ogni push).
File: docs/DOCUMENTATION_INDEX.md +1; docs/superpowers/specs/2026-11-02-presenza-design.md nuovo (~390 righe).
revisore-codice: VERDICT: APPROVE (dopo 2 giri: 1 high + 3 medium corretti).
revisore-sicurezza: VERDICT: APPROVE (3 medium + 2 low corretti: battito, taint, comandi solo restrittivi da Telegram/SMS, budget, classe caveau).
Aperti (low, facoltativi): righe 44/360 dicono ancora che il segnale di guida viene dalla QuietHoursPolicy; `CheckInCandidate` senza campo di provenienza.
Nuove classi per RECURRING-FINDINGS proposte dal revisore: un timestamp usato sia per vitalità sia per transizione in un veto di sicurezza; iniezione indiretta da record derivati; attivazione di regole da canale senza prova d'identità.
