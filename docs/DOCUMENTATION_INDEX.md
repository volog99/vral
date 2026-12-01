# Documentation Index

First map of the repository, as tables by area: path | purpose | status (current / superseded / archived).
Orientation order is in `CLAUDE.md`; the previous prose index (2026-10-09 inventory plus later additions) is preserved verbatim in `docs/archive/DOCUMENTATION_INDEX-until-2026-10-26.md`.
Task and verification evidence live in `NEXT.md` and `docs/AI-HANDOFF.md`. Older entries in `CHANGELOG-DECISIONS.md`, `docs/archive/` and `docs/superpowers/` cite former paths; they are history and left unchanged.

## Come è organizzata la documentazione

- `docs/process/` e `docs/ROADMAP.json`: guide e riferimento (processo, regole, stato unico dei task).
- `docs/architecture/`: spiegazione (come è fatto il sistema) e contratti.
- `CHANGELOG-DECISIONS.md`: decisioni (DEC-nnn).
- `docs/superpowers/specs/` e `docs/superpowers/plans/`: specifiche di progetto e piani di attuazione.
- `docs/audits/`, `docs/cloud-reports/`: rapporti (audit datati, rapporti dei task cloud ancora citati).
- `docs/operations/`: guide operative e runbook.
- `docs/vision/`, `docs/research/`: spiegazione e ricerca di visione (input di progetto, non prova di implementazione).
- `docs/design/`: prototipi e riferimenti di design del pannello.
- `docs/archive/`: archivio di ciò che è finito o superato (righe in `docs/archive/README.md`).
- `docs/sources/`: fonti del proprietario, congelate, mai modificate.
- `NEXT.md` e `docs/AI-HANDOFF.md`: stato vivo del lavoro.

## 1. Start

| Path | Purpose | Status |
|---|---|---|
| `README.md` | Project overview, "Start here" block, RAM Guard usage | current |
| `AGENTS.md` | Authoritative rules for every agent | current |
| `CLAUDE.md` | Claude Code specifics: orientation order, gate, delegation | current |
| `NEXT.md` | Exactly one canonical next task (status block generated from `docs/ROADMAP.json`) | current |
| `docs/AI-HANDOFF.md` | Session history; read only the latest section | current |
| `CHANGELOG-DECISIONS.md` | Decision log (DEC-nnn); grep the id, never read whole | current |
| `docs/PROJECT_STATUS.md` | Generated project status block | current |
| `docs/ROADMAP.json` | Owner roadmap (Italian), the single status source, shown in "A che punto siamo" on `/assistant` | current |
| `docs/DEVELOPMENT-PROTOCOL.md` | Older development protocol; its full-read rule is superseded by the `CLAUDE.md` orientation | superseded |
| `docs/PROGETTAZIONE_RYZHUKASSISTANT.md` | Design document (newest sections: sec. 24, interview 2026-10-25, DEC-035) | current |
| `docs/REQUISITI_MATRICE.md` | Matrix requirement, code, test, state, gap for design sec. 1-25 (DOC-MATRIX1, 2026-10-25; static inspection, no "verified" row) | current |
| `docs/archive/AUDIT_INIZIALE_REPOSITORY_2026-10-24.md` | Initial GitHub/documentation audit (24 Oct 2026); findings are documentary and do not substitute for running Windows/.NET/PowerShell gates | superseded (archived 2026-11-27) |
| `docs/INTERVISTA_70_DECISIONI.md` | Inventory of pre-existing decisions and interview requirements (24 Oct 2026), with an explicit gap note: not the verbatim 70-question transcript; reconcile with canonical `RyzhukAI/ryzhukai.net/docs/07_RYZHUK_ASSISTANT_SPEC.md` and retrieve original Q&A before claiming full archival coverage | current |
| `docs/archive/STATO-PROGETTO-COMPLETO-2026-10-27.md` | Stato completo del progetto (storia, cosa funziona, cosa manca, 48 interventi delle ricerche), aggiornato a ogni chiusura task (STATODOC1, 2026-10-27); `docs/ROADMAP.json` prevale | superseded (archived 2026-11-27) |
| `docs/sources/` | Unchanged owner source files (interview 2026-10-25, `docs/sources/intervista-2026-10-25/`); design input, not evidence of implementation | current |
| `docs/cloud-reports/` | Cloud reports still cited by a live document (17 on 2026-11-27); finished and uncited ones live in `docs/archive/cloud-reports/`; see `docs/cloud-reports/README.md` | current |
| `.clinerules/00-ryzhuk-assistant.md` | Cline rules; design-doc path differs from `CLAUDE.md` | superseded |

Search: `python -I scripts/docs-search.py query "terms" [--area docs|sessions|memory|all] [--limit 10] [--context 1]` (offline full text, output capped at 3500 chars, snippets redacted); `python -I scripts/docs-search.py build` refreshes the incremental index (hash per file, stored outside git in `C:\Users\volob\.claude\tools\sessions\docs-index\docs.sqlite`); self-test `python -I scripts/tests/docs_search_test.py`.

## 2. Process

| Path | Purpose | Status |
|---|---|---|
| `docs/process/PROCESSO.md` | Canonical process rules (roles, task cycle, RAM, gate policy, git sync, tokens, cloud); sec. 15 = process v2 (2026-10-23) | current |
| `docs/process/SQUADRA.md` | Owner quick guide for the multi-model team (setup, daily commands, bans); rules in `PROCESSO.md` sec. 13 | current |
| `docs/process/CONSUMI.md` | Owner usage protocol (weekly modes POTENZA/NORMALE/FINE, 5-hour brake, anti-block, measurement; owner 2026-10-27); cited by `PROCESSO.md` sec. 8 | current |
| `docs/process/riuso/` | Reuse research per spec or task (DEC-049, PROCESSO.md sec. 16 step 2); template `MODELLO.md`, skill `ricerca-riuso`; required by `scripts/plan-brief.sh` | current |
| `docs/process/METODO-DI-LAVORO.md` | Owner's working method (phases, stop rules, evidence, tokens, tests, git), source text kept verbatim (2026-11-18); adopted via `PROCESSO.md` sec. 16 | current |
| `docs/process/METODO-CONFRONTO.md` | Point-by-point map of the working method against existing rules: present / added / conflict kept (owner 2026-11-18) / not applicable | current |
| `docs/process/REGOLE-BRIEF.md` | Owner rules for Opus/Fable use, brief fields, long context and prompt cache (owner 2026-10-27); cited by `PROCESSO.md` sec. 8 | current |
| `docs/process/PROC-TEAM-PIANO.md` | Approved team plan (DEC-029, 2026-10-21); still cited by `PROCESSO.md` | superseded |
| `docs/process/COMUNICAZIONE.md` | Registry of communication rules COM1..COM8 (ID, rule, check, state trial or armed, removal criterion) | current |
| `docs/process/ricerca/COMUNICAZIONE-RICERCA.md` | Research archive behind COMUNICAZIONE (rule numbers cited as R<n>) | current |
| `docs/process/ricerca/2026-11-27-migliorare-le-fasi.md` | Study 2026-11-27: how to improve every development phase (numbers of the day, top-10 changes PROC1127A-C, GATESTALE1) | current |
| `docs/process/RAPPORTO-SCHEMA.md` | Agent report schema v1 (verdict, finding, criterio N, non verificato; R01-R06), checked by `scripts/lint-rapporto.ps1` (CMX1) | current |
| `docs/process/RIPARTENZA.md` | Process v2 stage 9: restart checklist (`rz doctor --restart`) and rollback plan | current |
| `docs/process/STRUMENTI.md` | External tools registry (spec 6e), checked by `scripts/lint-strumenti.ps1` | current |
| `docs/process/AGENT-CONFIG.md` | Agent frontmatter tiers (model, effort, maxTurns caps), `scripts/lint-agents.ps1`, classifier limits (AGENTCFG1) | current |
| `docs/process/LEZIONI.md` | Lessons per area, appended with `scripts/lessons-add.ps1` | current |
| `docs/process/RECURRING-FINDINGS.md` | Checklist pasted into every brief | current |
| `docs/process/PERMISSIONS-PROPOSED.md` | Permission rules for the owner to paste (deny `--no-verify` and force-push, closed process list); nothing applied (PROC-AUDIT-FIX) | proposed |
| `docs/process/cloud-prompt.md` | Prompt used for cloud sessions | current |
| `docs/process/briefs/bugfix.md` | Brief template: bugfix | current |
| `docs/process/briefs/feature.md` | Brief template: feature | current |
| `docs/process/briefs/flake.md` | Brief template: flaky test | current |
| `docs/process/briefs/hook-security.md` | Brief template: hook or security change | current |
| `docs/process/briefs/panel-ui.md` | Brief template: panel UI | current |
| `docs/process/briefs/red-tests.md` | Brief template: red tests | current |
| `docs/process/briefs/script.md` | Brief template: script | current |
| `docs/process/FLAKY.txt` | List of known flaky tests (retry policy in `PROCESSO.md` sec. 5) | current |
| `docs/process/SECURITY-PATHS.txt` | The one list of security-sensitive paths (read by `scripts/pick-reviewer.ps1`, cited by `.claude/rules/security.md`) | current |
| `docs/process/reviewer-routing.json` | Reviewer routing data used by `scripts/pick-reviewer.ps1` | current |
| `docs/process/MATTINA.json` | Morning queue data for `scripts/mattina.ps1` | current |
| `.claude/rules` | Per-area rule files (csharp, docs, endpoint, panel-js, powershell-script, python-rz, security, sqlite-store, tests, implementer-discipline) | current |
| `.claude/agents` | Project subagent definitions (esploratore, implementatore-*, revisore-*, sincronizzatore-doc) | current |
| `.claude/skills` | Project skills (ciclo-revisione, gate-rosso, integra-task, prototipo-pannello, resoconto, ryzhuk-task, skill-intake, spec-ricercata, status) | current |
| `docs/superpowers/specs/2026-10-22-processo-v2-design.md` | Process v2 design spec | implemented |
| `docs/superpowers/specs/2026-11-02-equilibrio-rapporto-design.md` | Relationship balance (EQUILIBRIO-SPEC1): measured anti-sycophancy (SAR/CFR), honest disagreement, anti-dependence, human ties, AI transparency (AI Act art. 50) | proposed |
| `docs/superpowers/plans/2026-10-22-processo-v2.md` | Process v2 plan; still cited by `PROCESSO.md` | superseded |
| `docs/superpowers/plans/2026-10-29-pannello-p1-ossatura.md` | Panel slice P1 plan: tokens + inlined fonts, shell with rail and lens sheets, layer manager and hash routing, Battito with health and emergency stop | proposed |
| `docs/superpowers/specs/2026-11-02-oblio-salienza-design.md` | Forgetting as salience (OBLIO-SPEC1): decay curve, reinforcement by cited recall, dormant state, foreground set, rehearsal, prioritized Sleep replay; the full archive is never deleted | proposed |
| `docs/superpowers/specs/2026-11-01-porta-cervello-design.md` | Replaceable brain port: model cards, IChatClient adapters, privacy classes, owner constitution compiled per model family, entrance exam, neutral transcript, embedding spaces, tiers T0-T3 (CERV1-CERV8) | proposed |
| `docs/research/2026-11-27-funzioni-avanzate.md` | Research 2026-11-27: advanced features per area (memory, proactive, safety UX, voice, routing, evals) with top-15 by value/size and owner decisions | current |
| `docs/research/reports/Porta del cervello sostituibile.md` | Research report behind the brain port spec (notes in `docs/research/research_notes/Porta del cervello sostituibile/`); design input only | current |
| `docs/superpowers/specs/2026-11-01-mente-carlo-design.md` | Carlo's mind on top of the brain port: append-only blackboard, deterministic coordinator with budget classes B0-B3, single local voice with code-checked answer packet, measured self-model, body inventory and bench, quota broker (subscriptions then capped API), training curator and two-step training, "Mente" panel lens (MENTE1-MENTE8) | proposed |
| `docs/research/reports/Mente di Carlo multimodello.md` | Research report behind the mind spec (notes in `docs/research/research_notes/Mente di Carlo multimodello/`); design input only | current |
| `docs/superpowers/specs/2026-11-01-continuita-corpo-design.md` | Carlo's body continuity: hourly kopia backups over consistent `.rzb` v2 snapshots to PC, B2 with Object Lock and rotating USB disks, body key envelopes (TPM+Hello, paper, phone, Shamir 2-of-3), restore drills, epoch fencing and "PC lost", shadow migration, "Continuità" panel lens (CONT1-CONT9) | proposed |
| `docs/research/reports/Continuità del corpo di Carlo.md` | Research report behind the continuity spec (notes in `docs/research/research_notes/Continuità del corpo di Carlo/`); design input only | current |
| `docs/superpowers/specs/2026-11-02-strumenti-azioni-design.md` | Carlo's tools and actions: single `ActionGateway`, per-action-type earned autonomy (`AutonomyLedger`, no fixed owner yes), mandates, sagas and undo windows, `QuarantineReader`, `ToolForge` and WSL2 Laboratory, MCP from any source, own Chromium, full owner Chrome/Gmail/Calendar access, Carlo's own phone and SIM (STRUM1-STRUM14) | proposed |
| `docs/research/reports/Strumenti e azioni di Carlo.md` | Research report behind the tools and actions spec (notes in `docs/research/research_notes/Strumenti e azioni di Carlo/`); design input only | current |
| `docs/superpowers/specs/2026-11-02-fiducia-rispetto-design.md` | Carlo's trust and respect: Subjective Logic opinions per entity/quality/domain over an append-only evidence ledger, fixed respect floor plus esteem, owner rules as pinned opinions, sensitive topics never scored, minimum with the action-type autonomy, relation net as subjective Bayesian network later (FID1-FID9); approved by the owner 2026-11-02 | current |
| `docs/research/reports/Fiducia e rispetto di Carlo.md` | Research report for the trust and respect spec FIDUCIA-SPEC1: Subjective Logic over evidence counts, fixed respect floor plus esteem, per-entity signals, GDPR/AI Act/Italian law limits, threats, rules F1-F22 (notes in `docs/research/research_notes/Fiducia e rispetto di Carlo/`); design input only | current |
| `docs/superpowers/specs/2026-11-02-voce-percezione-design.md` | Carlo's voice and perception: streaming cascade with duplex behaviours in the product, two-pass local ASR, designed (never cloned) voice as a versioned VoiceIdentity with an exam for every TTS engine, push-to-talk plus wake word plus conversation window, turns recorded but never ambient audio, cameras off, vision UIA→OCR→local VLM, local first, phone and driving mode first, voice never an identity proof, AI disclosure and watermark to third parties (VOC1-VOC9); proposal from the owner's dossier, to be approved | proposed |
| `docs/research/reports/Voce e percezione di Carlo.md` | Research report for the voice and perception spec VOCE-SPEC1: Italian local ASR/TTS 2026, designed voices, full-duplex vs streaming cascade, VAD/turn/wake word/AEC, latency targets, local vision models, AI Act art. 50 and other legal limits, recommendations V1-V12 (notes in `docs/research/research_notes/Voce e percezione di Carlo/`); design input only | current |
| `docs/superpowers/specs/2026-11-02-canali-design.md` | Carlo's channels: one voice and one thread across Telegram, Android companion (owner and Carlo profiles), tray and panel; P0-P3 levels from a code table, quiet hours, 3 digests, P0 escalation to SMS and call, Carlo's phone as sentinel with channel lease when the PC is off, driving mode, no inbound ports, private classes never on Telegram (CAN1-CAN5); proposed, awaiting owner approval | current |
| `docs/research/reports/Canali di Carlo.md` | Research report for the channels spec CANALI-SPEC1: cross-channel gateways and their 2026 failures, notification levels, batching, FCM content-free push, WireGuard mesh, Telegram not E2E, Android SMS roles, on-device LLM (notes in `docs/research/research_notes/Canali di Carlo/`); design input only | current |
| `docs/superpowers/specs/2026-11-02-economia-carlo-design.md` | Carlo's economy: append-only hash-chained double-entry MoneyLedger (TigerBeetle model in SQLite), single SpendGate outside the model, AP2-style signed payment mandates, prepaid then virtual cards then agent tokens, layered money defences, tax data for the owner (owner keeps tax/legal responsibility), business plan and Mac Studio target from earned capital only (ECO1-ECO7); proposed, decisions from the owner dossier, to approve | proposed |
| `docs/research/reports/Economia di Carlo.md` | Research report for ECONOMIA-SPEC1: agent payments (AP2, Agent Pay, Visa Intelligent Commerce, Stripe SPT, x402, AgentCore Payments), double-entry ledgers, prompt-injection money defences, Italian tax categories, DAC7, AI Act art. 50, PSD3/PSR, Mac Studio price (notes in `docs/research/research_notes/Economia di Carlo/`); design input only | current |
| `docs/superpowers/specs/2026-11-02-obiettivi-autonomia-design.md` | Carlo's goals and autonomy: one goal graph on GoalService with origin and BDI state, model-proposed milestones checked by a deterministic validator, durable event-sourced plan runner, step level = min(mode, AutonomyLedger, trust, mission limits), opportunities to goals, mined and declared routines, measured needs and learning-progress curiosity, interruption-cost reports, autonomy index (OBI1-OBI10); decisions taken from the owner dossier, awaiting approval | proposed |
| `docs/research/reports/Obiettivi e autonomia di Carlo.md` | Research report for OBIETTIVI-SPEC1: milestone planning (GoalAct, HiPlan), long-running harnesses and durable execution, homeostatic needs and MAGELLAN learning progress, routine mining, interruption cost, levels of autonomy and assisted evaluation, rules O1-O12 (notes in `docs/research/research_notes/Obiettivi e autonomia di Carlo/`); design input only | current |
| `docs/superpowers/specs/2026-11-02-trasloco-carlo-design.md` | Moving Carlo from Claude Code files into the product: one home, Claude Code as an MCP door, signed `MoveBundle` v2 with per-record continuity invariants (dossier, prediction ledger, errors, growth), caveau to Segreti sealed in memory, fidelity bench (history cases, atomic consistency, blind owner-answer prediction), shadow then canary, lossless rollback under 5 min, daily re-export, bots ported by function (TRA1-TRA10); proposed, execution waits for the owner | proposed |
| `docs/research/reports/Trasloco di Carlo.md` | Research report for TRASLOCO-SPEC1: portable agent/memory formats (.af, .mem, aimem-bundle), signed cards prove integrity not identity, persona fidelity metrics, persona vectors and assistant axis, shadow/canary/rollback practice, recommendations T1-T6 (notes in `docs/research/research_notes/Trasloco di Carlo/`); design input only | current |
| `docs/superpowers/specs/2026-10-29-pannello-strumento-design.md` | Panel redesign "Strumento" (Filo, Battito, Da decidere, Lenti, Nucleo: Rete/Comunicazioni/Memoria, invisible observation, module contract, visual system, slices P1-P13); prototype `docs/design/pannello-strumento/anteprima.html` (generated from `src/` by `build.py`, checked by `verifica.js`; skill `prototipo-pannello`) | proposed |
| `docs/superpowers/specs/2026-11-28-pannello-chiaro-design.md` | Panel redesign «pannello chiaro» approved 2026-11-28 (DEC-055): Casa, plain language with «?» and technical details, one button per warning, undo, guided tour, phone tab bar; slices PC1-PC10; preview `docs/design/pannello-chiaro/anteprima.html` |
| `docs/superpowers/specs/2026-11-02-stati-interni-design.md` | Carlo's functional internal states (load, uncertainty, satisfaction, block pressure, curiosity) that change choices and tone; declared functional analogues, never felt emotions (STATI-SPEC1) | proposed |
| `docs/superpowers/specs/2026-11-02-specchio-metacognizione-design.md` | Specchio (SPECCHIO-SPEC1): metacognition in the product — satisfaction gate (5 criteria, threshold 9), incident log with true cause and structural remedy, self-forecasts for SelfTrust, fresh critic without the reasoning | proposed |
| `docs/superpowers/specs/2026-11-02-ricorrenze-design.md` | Recurrences and lived time (RICORRENZE-SPEC1): owner anniversaries in the vault, personal deadlines with lead times (licence, CQC, inspections), "a year ago", week and shift rhythms; time zone and Feb 29 rules | proposed |
| `docs/superpowers/specs/2026-11-02-presenza-design.md` | Spontaneous presence (PRESENZA-SPEC1): unrequested check-ins with daily interruption budget, breakpoint timing (never while driving), expected value, cooldown when ignored | proposed |
| `docs/superpowers/specs/2026-10-31-identita-design.md` | TASK-048 "Living identity" design spec: one living, versioned assistant identity (profile v1 becomes a facade), proposals and decisions, compiled prompt block; phase 1 plan `docs/superpowers/plans/2026-10-31-identita-fase1.md`; approved by the owner 2026-10-31, no code yet | proposed |
| `docs/superpowers/specs/2026-11-01-verifica-owner-design.md` | Owner identity verification and usage vault (2026-11-01): factors A phone/B home PC Windows Hello key in the TPM (2026-11-01, was: FIDO2 key)/C TOTP, 3 places, per-zone rules signed by the owner, continuous trust levels L0-L3, transaction signing, TPM-sealed vault with CVV and 2-of-3 recovery, injector so no model sees secret values, payment mandates, security delays, duress; amends memoria-unica O5/MU-24 after approval; text approved by the owner 2026-11-01 (was: awaiting owner approval); not yet implemented | proposed |
| `docs/superpowers/plans/2026-11-01-verifica-owner-p1-motore.md` | Owner verification sub-plan 1 of 5 (2026-11-01): trust engine L0-L3 with expiry, places, identity suspicion, signed zone rules of spec §7.2 with `IZoneAuthorizer`, delays and pending queue, duress and red alarm, factor C (TOTP RFC 6238); 10 tasks TRUST1-TRUST10 | proposed |
| `docs/superpowers/plans/2026-11-01-verifica-owner-p2-windows-hello.md` | Owner verification sub-plan 2 of 5 (2026-11-01): factor B on the home PC, Windows Hello spike, WebAuthn TPM passkey verifier, PC device key, home place evidence, vault second secret, Hello-gated rule signer, `/trust/b` endpoints and panel; 9 tasks HELLO0-HELLO8 | proposed |
| `docs/superpowers/plans/2026-11-01-verifica-owner-p3-telefono.md` | Owner verification sub-plan 3 of 5 (2026-11-01): factor A on the Android phone, key attestation, Play Integrity, pairing, signed challenges with shared vectors, phone routes, Kotlin client and screens; 8 tasks PHONE1-PHONE8 | proposed |
| `docs/superpowers/plans/2026-11-01-verifica-owner-p4-caveau.md` | Owner verification sub-plan 4 of 5 (2026-11-01): TPM-sealed vault with CVV, SLIP-39 2-of-3 recovery, versioned store, keyring, zone-gated reveal/use, duress decoys; 8 tasks VAULT1-VAULT8 | proposed |
| `docs/superpowers/plans/2026-11-01-verifica-owner-p5-iniettore.md` | Owner verification sub-plan 5 of 5 (2026-11-01): secret injector with placeholders, masking on every exit, `secret.http_request` mission tool, 0-leak canary tests; 5 tasks INJ1-INJ5 | proposed |
| `docs/superpowers/specs/2026-10-31-coordinatore-design.md` | TASK-046 coordinator cycle inside the product (deterministic journaled core, models as proposers, phases F1-F7); phase 1 plan `docs/archive/plans/2026-10-31-coordinatore-fase1.md`; approved by the owner 2026-10-31, no code yet | proposed |
| `docs/superpowers/specs/2026-10-31-memoria-design.md` | P11 "Always-local memory": memory system and panel view (supersedes the memory view of the panel spec once approved); phase 1 plan `docs/archive/plans/2026-10-31-memoria-fase1.md`; approved by the owner 2026-10-31, no code yet | proposed |
| `docs/archive/plans/2026-10-31-memoria-fase1.md` | Phase 1 plan of the memory design: pointer notes, roadmap rows MEMLOCAL1/MEMARCH1, DEC-042 (task MEMDOC1, Italian/English mixed as the other plans) | proposed |
| `docs/research/reports/Memoria a lungo termine assistente.md` | Research (2026-10-31): keep every byte in an immutable verbatim archive and recall with evidence; derived layers lose against well-indexed raw text; 4 phases; decisions taken (summaries option A, `cleanupPeriodDays` 36500) | proposed |
| `docs/superpowers/specs/2026-10-31-archivio-memoria-design.md` | Verbatim never-deleted session archive (separate .NET archivist, daily folders, hash chain + daily Merkle root with witness), per-session views with key points and index, hybrid search, cited summaries; phases ARC1-3; research in `docs/research/reports/` (approved 2026-10-31); §13 amendment (year/month/day, BagIt, Memoria lens, cloud transcripts) approved 2026-10-31 | proposed |
| `docs/research/reports/Memoria assistente navigazione e gestione.md` | Research (2026-10-31): navigation by day, cited search that can say "not found", governance of memories, trust and poisoning rules; recommended design for the Memoria lens and the archive; owner decisions A-I (approved 2026-10-31) | proposed |
| `docs/superpowers/specs/2026-10-31-registro-azioni-errori-design.md` | Daily action log (who, when, what, why, outcome; hook-written, hash-chained, one file per day) and single AI-agent error register where every entry closes only with an automatic guard proven by a red test; tasks AZIONI1-2, ERRORI1-2; approved 2026-10-31 | proposed |
| `docs/research/reports/Memoria totale classificazione e conoscenza.md` | Research (2026-10-31): capture of every AI transcript across providers (raw bytes + one canonical model) and a PC activity log without admin in phase 1, ten versioned facets with SKOS, three-tier search index, rebuildable knowledge projections; owner decisions D1-D13 (all defaults approved 2026-10-31) and a 3-phase plan; notes in `docs/research/research_notes/Memoria totale classificazione e conoscenza/` | proposed |
| `docs/research/reports/Memoria misure numeriche e andamenti.md` | Research (2026-10-31): "Misure" metrics layer keeping every numeric value forever (OTel model, UCUM units, context snapshot, link to the original event), change-point analysis with cause finding, catalogue-based Italian questions with code-computed cited numbers, panel and Telegram digest; owner decisions M1-M13 (all defaults approved 2026-10-31) and a 3-phase plan; notes in `docs/research/research_notes/Memoria misure numeriche e andamenti/` | proposed |
| `docs/research/reports/Memoria totale buchi e velocità.md` | Research (2026-11-01): gap inventory of still-unrecorded data by loss urgency (Windows rolling stores, Claude Code files outside the sweep, OTel, toolchain/env snapshots, off-PC security trails and legal deadlines); raw kept byte-identical with a per-day raw map (file/hash/version chain/record offsets), derived fast layers (FTS shards per year, Parquet+DuckDB, selective binary vectors, bitemporal facts, overlay corrections); design corrections C1-C12, proposed MU-120…MU-148, tasks and owner decisions B1-B15; notes in `docs/research/research_notes/Memoria totale buchi e velocità/` | proposed |
| `docs/superpowers/specs/2026-10-31-memoria-unica-design.md` | Unified memory design (2026-10-31): single entry point over the archive, registers, P11 and the three memory research reports; owner rules O1-O10, 119 requirements MU-01..MU-119 (MU-98..MU-113: forgotten sources found by the 2026-10-31 census; MU-114..MU-119: owner-controlled "Fonti e accessi" panel area, 2026-11-01), 22 source conflicts resolved, phased task list; open points E1-E3 decided by the owner 2026-10-31 (no agent reads the raw archive, O10), E4-E5 decided 2026-11-01 (chosen in the panel area), E6 open; awaiting owner approval of the whole document | proposed |
| `docs/vision/2026-11-01-schema-memoria.md` | Plain-language one-page scheme of the unified memory (2026-11-01, owner request): single entry (drop box + archivist), sealed daily vault, derived copies, what/who/how/why table per source, who may look (O10), special rooms (Secrets, notebook, "Fonti e accessi", Sleep), golden rules, honest limits; the unified design prevails | proposed |
| `docs/superpowers/specs/2026-10-13-agent-activity-design.md` | "Attivita agenti" panel spec: who did what, tokens, cost, Max quota (approved 2026-10-13) | current |
| `docs/superpowers/specs/2026-10-13-approved-coding-agent-tasks-design.md` | Approved coding-agent tasks (TASK-003c): isolated clone, patch-only delivery, dual hash-bound approvals, threat model | current |
| `docs/superpowers/specs/2026-10-27-broker-uia-design.md` | PrivilegedBroker (AS-12) + UI Automation design: owner decisions 2026-10-27, free SYSTEM shell + taint guard (supersedes RFC-020 §3.4) | proposed |
| `docs/superpowers/specs/2026-11-02-episodi-design.md` | Carlo's episodic memory (EPISODI-SPEC1): episodes with who/what/when/where/outcome/lesson, recall by similarity and time ("l'ultima volta che…"), derived from the archive, lessons into P11 memory | proposed |
| `docs/superpowers/specs/2026-11-02-umorismo-design.md` | Humor and play (UMORISMO-SPEC1): deterministic HumorGate, anchored callback jokes, cheek dial, closed list of silence contexts (driving, declared tiredness, serious problem, ...) | proposed |
| `docs/superpowers/specs/2026-11-02-cura-benessere-design.md` | Cura del benessere dell'owner (CURA-SPEC1): fatica, sonno, ore di guida Reg. 561/2006 e pause, alimentazione da segnali dichiarati o oggettivi, mai riconoscimento delle emozioni | proposed |
| `docs/superpowers/specs/2026-11-02-abitudini-procedure-design.md` | Habits and procedural memory (ABITUDINI-SPEC1): sequences that succeed n times with the same acceptance check compiled into versioned procedures, run without replanning, retired at first failure; activation left to owner (HP1) | proposed |
| `docs/superpowers/specs/2026-11-02-ragionamento-morale-design.md` | Moral reasoning (MORALE-SPEC1): explicit deliberation on value conflicts (values from the constitution, options, choice, who decides); fixed authority order in code, never above owner, law or `PolicyEngine` | proposed |
| `docs/superpowers/specs/2026-11-02-spazio-luoghi-design.md` | Owner places and routes (SPAZIO-SPEC1): declared places or granted, revocable phone GPS; stay points, travel times, parking tied to remaining driving time; places TLP AMBER, raw GPS track RED never in a prompt, 90-day retention, own encrypted store outside the vault | proposed |
| `docs/superpowers/specs/2026-11-02-mappa-capacita-umane-design.md` | Map of human brain capacities (DSM-5, CHC, CoALA, GWT) → covering spec → status; 8 new spec IDs; functional-analogue honesty; human limits (owner option B) | proposed |
| `docs/superpowers/specs/2026-11-02-attenzione-design.md` | Carlo's attention (ATTENZIONE-SPEC1): salience selector on the MENTE blackboard, only the top k entries broadcast (global workspace analogue), inhibition with closed reason codes, task-switch cost and fatigue term; policy, approvals and emergency stop never weighted, always broadcast | proposed |
| `docs/superpowers/specs/2026-11-02-prospezione-design.md` | Imagination and prospection (PROSPEZIONE-SPEC1): "what if" simulation before irreversible steps, plan pre-mortem, alternative futures with recorded probabilities scored by Brier through the Specchio/SelfTrust calibration | proposed |
| `docs/superpowers/specs/2026-11-02-creativita-design.md` | Creativity (CREATIVITA-SPEC1): divergent generation by closed strategy families in independent branches, then convergent grid selection with fresh critic; novelty vs the archive (nearest-neighbour similarity, duplicates discarded) and owner-judged utility (0-3, Brier calibration) | proposed |
| `docs/superpowers/specs/2026-11-02-teoria-mente-owner-design.md` | Theory of mind on the owner: predicts choices from declared facts, measured on behaviour (MD7), AMBER local; a prediction is never an approval nor enters `AutonomyLedger`; reuses FIDUCIA §13 and TRASLOCO `FidelityBench` (C) | proposed |
| `docs/superpowers/specs/2026-11-02-gusto-estetica-design.md` | Owner's aesthetic taste (GUSTO-SPEC1): text, panel, music, food preferences as `preference` memories with mandatory evidence (declared/chose/edited/rejected), evidence-built "perché credo ti piaccia", Beta counts, declared exploration, health in the vault | proposed |
| `docs/superpowers/specs/2026-10-16-ram-guard-design.md` | RAM Guard (RAMGUARD1): PowerShell bot without LLM that frees RAM; usage in `README.md`, code `scripts/ram-guard.ps1` | current |
| `docs/superpowers/specs/2026-11-03-cervello-multimodello-design.md` | Multi-model brain CERVELLO2: one model ("neuron") per role, phases by hardware (8 GB laptop → Mac Studio), role evals, cross-family critic, uncensored-neuron rules, slices N1-N8; owner approved D1-D5 2026-11-03 | approved |
| `docs/research/reports/2026-11-03-cervello-neuroni-ricerca.md` | Research for CERVELLO2: local model candidates per role, Ollama settings, routing/critic/abliteration evidence, licences (R1-R55) | current |
| `docs/superpowers/specs/2026-11-03-annunci-a-tetto-design.md` | ANNUNCI-A-TETTO: paid campaigns only inside a spending mandate | approved |
| `docs/superpowers/specs/2026-11-03-brief-marca-design.md` | BRIEF-MARCA: one brand page per line of business | approved |
| `docs/superpowers/specs/2026-11-03-catena-fornitura-design.md` | CATENA-FORNITURA: external packages (lockfile, wait period, SBOM, provenance) | approved |
| `docs/superpowers/specs/2026-11-03-contratto-eseguibile-design.md` | CONTRATTO-ESEGUIBILE: the LACUNE boundary rules as executable checks (`LACUNE-regole.toml`) | approved |
| `docs/superpowers/specs/2026-11-03-dissenso-registrato-design.md` | DISSENSO-REGISTRATO: dissent written first, measured afterwards | approved |
| `docs/superpowers/specs/2026-11-03-eco-abitualita-design.md` | ECO-ABITUALITA: personal vs resale, counters and warnings on the TaxBook | approved |
| `docs/superpowers/specs/2026-11-03-effetto-verificato-design.md` | EFFETTO-VERIFICATO: telling "executed" from "happened" | approved |
| `docs/superpowers/specs/2026-11-03-etichette-contenuti-design.md` | ETICHETTE-CONTENUTI: the labels gate before every publication | approved |
| `docs/superpowers/specs/2026-11-03-harness-progetto-design.md` | HARNESS-PROGETTO: the worksite of every owner software project | approved |
| `docs/superpowers/specs/2026-11-03-idea-a-prodotto-design.md` | IDEA-A-PRODOTTO: from opportunity to product (user research, one-page PRD, prices to test) | approved |
| `docs/superpowers/specs/2026-11-03-inserzioni-prezzi-design.md` | INSERZIONI-E-PREZZI: honest listings and prices from similar sold items | approved |
| `docs/superpowers/specs/2026-11-03-laboratorio-costo-zero-design.md` | LABORATORIO-A-COSTO-ZERO: trying raw ideas on local models before the cloud | approved |
| `docs/superpowers/specs/2026-11-03-opportunita-esperimenti-design.md` | OPPORTUNITA-ED-ESPERIMENTI: from a card with real signals to the experiment with maximum loss | approved |
| `docs/superpowers/specs/2026-11-03-piano-b-design.md` | PIANO-B: when Carlo is blocked, three alternatives inside the rules | approved |
| `docs/superpowers/specs/2026-11-03-pubblica-social-design.md` | PUBBLICA-SOCIAL: per-platform connectors, drafts and publication queue | approved |
| `docs/superpowers/specs/2026-11-03-registro-provenienza-design.md` | REGISTRO-PROVENIENZA: one registry of where everything comes from | approved |
| `docs/superpowers/specs/2026-11-03-regole-piattaforme-design.md` | REGOLE-PIATTAFORME: what an agent may do on each platform | approved |
| `docs/superpowers/specs/2026-11-03-sessione-agente-isolata-design.md` | SESSIONE-AGENTE-ISOLATA: Carlo's Windows account and desktop | approved |
| `docs/superpowers/specs/2026-11-03-stime-calibrate-design.md` | STIME-CALIBRATE-DEL-LAVORO: time and cost estimates from measured history | approved |
| `docs/superpowers/specs/2026-11-03-taccuino-lavoro-design.md` | TACCUINO-DI-LAVORO: the work notebook outside the model context | approved |
| `docs/superpowers/specs/2026-11-03-threat-model-carlo-design.md` | THREAT-MODEL-CARLO: threat model of the whole system | approved |
| `docs/superpowers/specs/2026-11-03-tripwire-comportamento-design.md` | TRIPWIRE-COMPORTAMENTO: automatic brake on bursts, drift and data leaks | approved |
| `docs/research/briefs/APPROVAZIONI-LACUNE.md` | Owner approvals of the LACUNE specs (date, spec, branch, owner answer) | current |
| `docs/superpowers/specs/2026-11-01-rete-casa-design.md` | Home network watch and network memory (owner decisions D1-D6, open D7-D8): three home states, immediate alarms, day-partitioned raw layer with RFC 9162 Merkle and signed manifest, rebuildable index, grounded queries, phases R1-R5 | proposed |
| `docs/research/reports/Rete di casa allarmi e memoria.md` | Research report behind the home network spec: path-of-trust alarms, owner-device traffic metadata (ETW, Android), tamper-evident memory, 25 prioritized spec changes; notes in `docs/research/research_notes/Rete di casa allarmi e memoria/` | current |

### Scripts referenced from the docs

| Path | Purpose | Status |
|---|---|---|
| `scripts/check-docs.ps1` | Docs hygiene gate: valid UTF-8 for md and json, ROADMAP parses, runs `rz docs --check` (`-NoGenerated` skips); prints `DOCS PASS (n files)` | current |
| `scripts/status.ps1` | Renders the status blocks of `docs/PROJECT_STATUS.md` and `NEXT.md` from `docs/ROADMAP.json`; `-Check` exits 1 if stale | current |
| `scripts/mattina.ps1` | Morning queue (`docs/process/MATTINA.json`): list, `-Run`, `-Done <id>`, `-Add`; zero AI tokens | current |
| `scripts/audit-export.ps1` | Secret-free STATO/ledger export for AUDIT-PROC (PROC5, 2026-10-19) | current |
| `scripts/agent-usage.ps1` | Read-only report of subagent runs by agent, model, effort (DEC-031, `/resoconto`) | current |
| `scripts/ci-failures.ps1` | CI triage via `gh api` only, 40-line cap (TOOLS1, DEC-032) | current |
| `scripts/integrate-task.ps1` | Squash, rebase, ff-only merge of a task worktree into a non-main branch, scan before plain push (TOOLS1) | current |
| `scripts/lint-tests.ps1` | Test lint rules (raw audit count, raw read of the live audit log, File.Delete plus CreateDirectory) | current |
| `scripts/rz/automazioni.toml` | Automation registry (spec 6f), checked by `scripts/lint-automazioni.ps1` | current |
| `.github/workflows/secrets.yml` | CI secret scan of every push and PR (pinned gitleaks, range scan, config from origin/main); runs only when started by hand (DEC-033) | current |

Other tooling of the task process: `scripts/lint-brief.ps1`, `scripts/context-pack.ps1`, `scripts/pick-reviewer.ps1`, `scripts/make-brief.ps1 -Task <id>` (fixed head `briefs/TESTA.txt` plus 8 fields), `scripts/lessons-add.ps1`; self-tests under `scripts/tests/` (process-selftest, pv2-agents-selftest, pv2-restart-selftest, pv2-strumenti-selftest, lint-rapporto-selftest, lint-automazioni-selftest, agentcfg1-selftest, agent-usage-selftest, ci-failures-selftest, integrate-task-selftest, lint-tests-selftest, mattina-selftest, ram-guard-selftest, audit-export selftest).

### Design specs and plans not listed before (DOCS1, 2026-11-27)

| Path | Date; title; status | Status |
|---|---|---|
| `docs/superpowers/specs/2026-11-02-aiuto-legale-design.md` | 2026-11-02; AIUTO-LEGALE — riconoscere quando serve un avvocato e verificare la soglia del patrocinio; status: approvata | current |
| `docs/superpowers/specs/2026-11-02-anti-manipolazione-design.md` | 2026-11-02; AMA — Divieto di manipolazione, anche verso l'owner; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-calcolo-esatto-design.md` | 2026-11-02; CALCOLO — calcoli esatti eseguiti da codice, mai dal modello; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-casella-pa-design.md` | 2026-11-02; CASELLA-PA — casella ufficiale unica (SEND, PEC, App IO, cassetto fiscale, pagoPA, delega INPS); status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-conoscenza-dominio-design.md` | 2026-11-02; CONOSCENZA-DOMINIO — corpus normativo versionato e playbook del mestiere; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-conservazione-terzi-design.md` | 2026-11-02; CONSERVAZIONE-TERZI — conservazione e cancellazione vera dei dati di terzi; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-context-engine-design.md` | 2026-11-02; CONTEXT-ENGINE — il contesto di ogni chiamata: candidati, budget, priorità, anteprima; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-dati-terzi-design.md` | 2026-11-02; DATI-TERZI — dati di colleghi, familiari e clienti, corrispondenza inclusa; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-divieti-circolazione-design.md` | 2026-11-02; DIVIETI-CIRCOLAZIONE — divieti di circolazione dei mezzi pesanti e avvisi sul percorso; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-documenti-trasporto-design.md` | 2026-11-02; DOCUMENTI-TRASPORTO — documenti di trasporto elettronici eCMR ed eFTI: lettura, archivio e presentazione al controllo; status: approvata | current |
| `docs/superpowers/specs/2026-11-02-emergenza-estero-design.md` | 2026-11-02; EMERGENZA-ESTERO — incidente o malore in un altro Stato; status: approvata | current |
| `docs/superpowers/specs/2026-11-02-equilibrio-esteso-design.md` | 2026-11-02; EQUILIBRIO-ESTESO — limiti misurati, aiuto a regolare le emozioni, fiducia calibrata; status: approvata | current |
| `docs/superpowers/specs/2026-11-02-mandato-spesa-design.md` | 2026-11-02; MANDATO-SPESA — mandati di spesa AP2, SCA dell'owner e verifica del beneficiario; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-modalita-guida-design.md` | 2026-11-02; MODALITA-GUIDA — cosa Carlo dice e chiede col mezzo in marcia; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-multe-estere-design.md` | 2026-11-02; MULTE-ESTERE — notifiche di multa da altri Stati UE; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-paga-ccnl-distacco-design.md` | 2026-11-02; PAGA-CCNL-DISTACCO — controllo della busta paga sul CCNL merci e logistica, trasferte, straordinari, distacco e crediti di lavoro; status: approvata | current |
| `docs/superpowers/specs/2026-11-02-patente-estera-design.md` | 2026-11-02; PATENTE-ESTERA — conversione di una patente extra-UE (art. 135 CdS) e scadenze collegate; status: approvata | current |
| `docs/superpowers/specs/2026-11-02-pedaggi-carburante-design.md` | 2026-11-02; PEDAGGI-CARBURANTE — pedaggi EETS, carte carburante e riconciliazione degli scontrini con le note spese; status: approvata | current |
| `docs/superpowers/specs/2026-11-02-protocollo-crisi-design.md` | 2026-11-02; PROTOCOLLO-CRISI — cosa fa Carlo in una crisi dell'owner; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-rimesse-design.md` | 2026-11-02; RIMESSE — costo totale delle rimesse verso casa e storico degli invii; status: approvata | current |
| `docs/superpowers/specs/2026-11-02-sec-mcp-design.md` | 2026-11-02; SEC-MCP — Sicurezza degli strumenti MCP: niente token passthrough, consenso per ogni server; status: status not stated | current |
| `docs/superpowers/specs/2026-11-02-sec-modelli-design.md` | 2026-11-02; SEC-MODELLI — sicurezza dei modelli locali: Ollama mai esposto in rete, firma e provenienza; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-sensori-cabina-design.md` | 2026-11-02; SENSORI-CABINA — microfono e camera in cabina con terzi presenti; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-soggiorno-design.md` | 2026-11-02; SOGGIORNO — rinnovo del permesso di soggiorno e grafo delle dipendenze dei documenti; status: approvata | current |
| `docs/superpowers/specs/2026-11-02-sorveglianza-sanitaria-design.md` | 2026-11-02; SORVEGLIANZA-SANITARIA — idoneità alla mansione, visite e scadenze; status: status not stated | current |
| `docs/superpowers/specs/2026-11-02-stop-remoto-revoca-design.md` | 2026-11-02; STOP-REMOTO-E-REVOCA — stop d'emergenza persistente, verso Ryzhuk OS, con revoca dei permessi esterni; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-tachigrafo-56-design.md` | 2026-11-02; TACHIGRAFO-56 — registrazioni a 56 giorni, tipo di carta e stampa prima della restituzione; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-trasparenza-terzi-design.md` | 2026-11-02; TRASPARENZA-TERZI — Carlo dichiara di essere un'AI a chi non è l'owner; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-02-viaggio-frontiere-design.md` | 2026-11-02; VIAGGIO-FRONTIERE — viaggio corrente, profilo del mezzo e documenti al passaggio di frontiera; status: approvata | current |
| `docs/superpowers/specs/2026-11-03-auto-estensione-banco-design.md` | 2026-11-03; AUTO-ESTENSIONE — BANCO: ingresso, classi, giudice, deriva e limiti delle estensioni di Carlo; status: approvata rev 3.1 (BANCO) | current |
| `docs/superpowers/specs/2026-11-27-permessi-reali-design.md` | 2026-11-27; PERMREAL1 — permessi applicati davvero: un punto di controllo reale per i permessi del marcatore NotYetEnforced e governor_manage, visibilità nel pannello, slice A-G; status: approvata dal proprietario il 2026-11-27 (rev 3) | current |
| `docs/superpowers/specs/2026-11-03-auto-estensione-design.md` | 2026-11-03; AUTO-ESTENSIONE — NUCLEO: macchina a stati, registro, rollback e difese delle estensioni di Carlo; status: approvata rev 3.1 (NUCLEO) | current |
| `docs/superpowers/specs/2026-11-03-banco-misura-design.md` | 2026-11-03; BANCO-E-MISURA — banco di prova privato e registro dell'efficacia vera; status: bozza, da approvare dall'owner | current |
| `docs/superpowers/specs/2026-11-27-testimone-registro-design.md` | 2026-11-27; AUDITANCHOR2 — testimone del registro delle azioni fuori dalla portata dello stesso utente (dentro il Broker LocalSystem; protocollo C2SP tlog-witness); status: approvata dal proprietario 2026-11-27 | current |
| `docs/superpowers/plans/2026-10-27-broker-uia.md` | 2026-10-27; PrivilegedBroker + UI Automation implementation plan (spec `docs/superpowers/specs/2026-10-27-broker-uia-design.md`) | current |
| `docs/superpowers/plans/2026-11-27-batch1127-autonomia.md` | 2026-11-27; Piano BATCH1127, autonomous day (owner 2026-11-27): improvements, documentation order (DOCS1) | current |
| `docs/superpowers/plans/2026-11-28-settimana-batch.md` | 2026-11-28; Piano della settimana 28/11-4/12: coda per giorno, regole di passo, giri del coordinatore, decisioni DT | current |

### docs/audits/ (dated audits kept live)

| Path | Purpose | Status |
|---|---|---|
| `docs/audits/SPEC-CODE-AUDIT-2026-10-30.md` | Spec <-> code gap list (spec 07, RFC-008/009/020, panel spec) with priorities (AUDIT1) | current |
| `docs/audits/2026-11-28-rfc008-vs-codice.md` | The 17 RFC-008 §8 panel cards vs code: done/partial/missing with file:line evidence, top-5 gaps (AUDIT2) | current |
| `docs/audits/SOLO-AUDIT-2026-11-06.md` | Dated audit 2026-11-06 | current |
| `docs/audits/SPEC-CANDIDATES-68-2026-11-06.md` | Candidate specs list of 2026-11-06 | current |
| `docs/audits/2026-11-27-stabilita.md` | Stability audit 2026-11-27: flaky registry, wall clock, swallowed errors, sleep-ordered tests; top-10 fixes STAB1-STAB6 | current |
| `docs/audits/SPEC-COVERAGE-MATRIX-2026-11-06.md` | Spec coverage matrix of 2026-11-06 | current |

### Other files (DOCS1, 2026-11-27)

| Path | Purpose | Status |
|---|---|---|
| `docs/COMPONENT-MAP.md` | Map function -> source folders -> test folders -> key doc (proposed, no test run) | current |
| `docs/research/CATALOGO-SPEC-CARLO.md` | Catalogue of Carlo's specs by category, regenerated on each spec | current |
| `docs/operations/infrastructure-targets.example.json` | Example infrastructure targets file (shape only, not live data) | current |
| `docs/cloud-reports/README.md` | What goes in `docs/cloud-reports/` and when a report moves to the archive | current |
| `vercel.json` | Vercel project config: git deployment disabled | current |
| `omnisharp.json` | OmniSharp editor config (LSP noise note: `docs/archive/process/LSP-NOISE.md`) | current |

## 3. Architecture

| Path | Purpose | Status |
|---|---|---|
| `docs/architecture/ASSISTANT-ARCHITECTURE.md` | Assistant architecture | current |
| `docs/architecture/CAPABILITY-SECURITY.md` | Capability and security model | current |
| `docs/architecture/AI-CODING-AGENT-INTEGRATION.md` | Coding-agent integration | current |
| `docs/architecture/AUDIT-STORAGE-GROWTH-DESIGN.md` | Audit storage growth design (moved from docs/audits/, 2026-10-22) | current |
| `docs/architecture/LOCAL_AI_POCKETPAL_INTEGRATION.md` | Local AI with PocketPal integration | current |
| `docs/architecture/LOCAL_PERSONAL_AI_REPOSITORY.md` | Local personal AI repository | current |
| `docs/architecture/SELF-ASSESSMENT-BENCHMARKS.md` | Self-assessment benchmarks | superseded |
| `docs/architecture/infrastructure-control-plane.md` | Infrastructure control plane | current |
| `docs/architecture/infrastructure-provider-contract.md` | Infrastructure provider contract | current |
| `docs/architecture/local-control-panel-vault-and-investment-reports.md` | Local control panel: vault and investment reports | current |

## 4. Operations

| Path | Purpose | Status |
|---|---|---|
| `docs/operations/CLOUD-RUNBOOK.md` | Cloud session limits, token and cache discipline, setup additions | current |
| `docs/operations/MCP-REA.md` | Install the REA reverse-engineering MCP server (`scripts/mcp/install-rea.ps1`) and register it | current |
| `docs/operations/USAGE-CAPS.md` | How a usage cap is set and raised: only `PUT /budget/usage-caps` | current |
| `docs/operations/searxng.md` | SearXNG operation notes | current |
| `docs/operations/server-inventory.md` | Server inventory | current |
| `docs/operations/infrastructure-adapter-status.md` | Infrastructure adapter status | current |
| `docs/operations/infrastructure-bootstrap.md` | Infrastructure bootstrap | current |
| `docs/operations/infrastructure-credentials.md` | Infrastructure credentials handling | current |
| `docs/operations/infrastructure-preflight.md` | Infrastructure preflight | current |

## 5. Vision

| Path | Purpose | Status |
|---|---|---|
| `docs/research/reports/Assistenti migliori e lacune di Carlo.md` | Deep research 2026-11-02: best personal/work assistants vs Carlo's 24 specs, 28 gaps by priority (4 P1) with coverage evidence (appendix A); notes in `docs/research/research_notes/Assistenti migliori e lacune di Carlo/` | current |
| `docs/research/reports/Lacune di Carlo spec mancanti.md` | Deep research 2026-11-02 (rev. 2, fresh critic 9/10): 68 missing specs (23 high, 25 medium, 19 low, 1 conditional; 39 new, 25 extensions, 4 alignment), 13 owner decisions A/B, already-covered and already-decided items; notes in `docs/research/research_notes/Lacune di Carlo spec mancanti/` | current |
| `docs/research/briefs/LACUNE-comune.md`, `docs/research/briefs/LACUNE-confini.md` | LACUNE series inputs 2026-11-02: common contract for the 64 missing specs (prefixes, waves, structure) and boundary ADR L1-L54 (rev 1.8; row #72, owner decisions D1-D13) |
| `docs/research/briefs/LACUNE-decisioni-rev17.md` | LACUNE coordinator decisions 1-25 behind the boundary ADR rows (appendix of `LACUNE-confini.md`) |
| `docs/vision/OPPORTUNITA-ED-ESPERIMENTI.md` | Opportunities, experiments, owner requests and owner-rules register (DEC-028); sec. 7 binding (local brain, external executors) | current |
| `docs/archive/vision/PIANO-INTEGRAZIONE-VISIONE.md` | Approved integration plan (2026-10-15): phases V1-V9 = TASK-040..048 | superseded |
| `docs/archive/vision/PIANO-FASI-SUCCESSIVE.md` | Plan of phases 2..10 after phase 1 (2026-10-14) | superseded |
| `docs/archive/vision/MIGLIORAMENTI-2026-10-16.md` | Owner-approved improvement list (2026-10-16); sec. 0 "local brain, external executors" | superseded |

## 6. History / Archive

Archive convention and moved-file rows: `docs/archive/README.md`. Former paths of documents moved on 2026-10-22: architecture files from the root of docs/ to `docs/architecture/` (same file name); docs/TOKEN-EFFICIENCY.md to `docs/process/` (later archived); docs/PIANO-FASI-SUCCESSIVE.md to `docs/vision/`; docs/BLOCK-3..5-*.md, dated docs/audits/ and finished cloud reports to `docs/archive/`.

| Path | Purpose | Status |
|---|---|---|
| `docs/archive/README.md` | Index of archived material | archived |
| `docs/archive/DOCUMENTATION_INDEX-until-2026-10-26.md` | Verbatim previous documentation index | archived |
| `docs/archive/NEXT-until-2026-10-15.md` | Verbatim previous `NEXT.md` (per-task notes, TASK-003c/004/005) | archived |
| `docs/archive/AI-HANDOFF-until-2026-10-15.md` | Verbatim previous `docs/AI-HANDOFF.md` up to 2026-10-15 | archived |
| `docs/archive/AUDIT_TECNICO_2026-10-23.md` | Technical audit snapshot 2026-10-23 | archived |
| `docs/archive/plans-2026-10-finished.md` | Plans of finished tasks merged verbatim (agent-activity, agent-activity-r2, approved-coding-agent-tasks) | archived |
| `docs/archive/research-2026-10-15.md` | Online research 2026-10-15 merged verbatim (components, devspeed, A-Z improvement) | archived |
| `docs/archive/process/TOKEN-EFFICIENCY.md` | Measured token spend of agent sessions (2026-10-14) | archived |
| `docs/archive/process/TEST-SPEED.md` | Top-20 slow tests, idle-run measurement (PROC5) | archived |
| `docs/archive/process/LSP-NOISE.md` | Worktree LSP noise, `omnisharp.json` (PROC5) | archived |
| `docs/archive/audits/2026-10-12-branch-cleanup.md` | Branch cleanup audit 2026-10-12 | archived |
| `docs/archive/audits/CODE-AUDIT-1017.md` | Code audit 2026-10-17 | archived |
| `docs/archive/blocks/BLOCK-3-WINDOWS-CONTROL.md` | Block 3 notes | archived |
| `docs/archive/blocks/BLOCK-4-PERMISSION-AUDIT.md` | Block 4 notes | archived |
| `docs/archive/blocks/BLOCK-5-WINDOWS-SCOPE.md` | Block 5 notes | archived |
| `docs/archive/briefs/F4-fix.md` | One-off brief F4-fix | archived |
| `docs/archive/briefs/F4-gate.md` | One-off brief F4-gate | archived |
| `docs/archive/briefs/F7-fix.md` | One-off brief F7-fix | archived |
| `docs/archive/briefs/F7-sync.md` | One-off brief F7-sync | archived |
| `docs/archive/briefs/FLAKE2.md` | One-off brief FLAKE2 | archived |
| `docs/archive/cloud-reports/AUDIT-PROC-1.md` | Cloud report AUDIT-PROC-1 | archived |
| `docs/archive/cloud-reports/CLOUD-047a.md` | Cloud report CLOUD-047a | archived |
| `docs/archive/cloud-reports/CLOUD-C1.md` | Cloud report CLOUD-C1 | archived |
| `docs/archive/cloud-reports/CLOUD-FIX1.md` | Cloud report CLOUD-FIX1 | archived |
| `docs/archive/cloud-reports/CLOUD-FIX2.md` | Cloud report CLOUD-FIX2 | archived |
| `docs/archive/cloud-reports/CLOUD-INFRA1.md` | Cloud report CLOUD-INFRA1 | archived |
| `docs/archive/cloud-reports/CLOUD2.md` | Cloud report CLOUD2 | archived |
| `docs/archive/cloud-reports/CLOUDV1b.md` | Cloud report CLOUDV1b | archived |
| `docs/archive/cloud-reports/EXEC2.md` | Cloud report EXEC2 | archived |
| `docs/archive/cloud-reports/FIX-047a.md` | Cloud report FIX-047a | archived |
| `docs/archive/cloud-reports/FIX-047a2.md` | Cloud report FIX-047a2 | archived |
| `docs/archive/cloud-reports/OBS1.md` | Cloud report OBS1 | archived |
| `docs/archive/cloud-reports/SCORE1.md` | Cloud report SCORE1 | archived |
| `docs/archive/cloud-reports/TOKEN1.md` | Cloud report TOKEN1 | archived |

### Removed documents (see git history)

These paths of the old index no longer exist in the tree; their content is in git history or merged into the archive files above. They are deliberately not written as links.

| Former path | What it was | Status |
|---|---|---|
| docs/vision/research/research-components.md, research-devspeed.md | Online research 2026-10-15; merged into `docs/archive/research-2026-10-15.md` | removed, see git history |
| docs/vision/research/PIANO-MIGLIORAMENTO-AZ.md and az-*.md | A-Z improvement research; merged into `docs/archive/research-2026-10-15.md` | removed, see git history |
| docs/superpowers/plans/2026-10-13-agent-activity.md | Agent-activity plan, phase 1; merged into `docs/archive/plans-2026-10-finished.md` | removed, see git history |
| docs/superpowers/plans/2026-10-13-agent-activity-r2.md | r2 plan (TASK-006); merged into `docs/archive/plans-2026-10-finished.md` | removed, see git history |
| docs/superpowers/plans/2026-10-14-approved-coding-agent-tasks.md | Plan for approved coding tasks; merged into `docs/archive/plans-2026-10-finished.md` | removed, see git history |
| docs/vision/RyzhukAssistant_Visione_e_Requisiti_v1.0.docx and VISIONE-E-REQUISITI-v1.0.txt | Owner vision v1.0 (2026-10-15), source document; not in the tree | removed, see git history |
| docs/TOKEN-EFFICIENCY.md, docs/AUDIT_TECNICO_2026-10-23.md | Former root locations; now under `docs/archive/` | removed, see git history |
