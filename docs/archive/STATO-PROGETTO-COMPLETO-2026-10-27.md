---
titolo: Stato completo del progetto — Ryzhuk Assistant e la sua fabbrica
aggiornato_al: 2026-10-27
commit: f6136738 (task/STATODOC1); main locale 65a3abee
prossimo_aggiornamento: alla prossima chiusura task (vedi sezione Z2)
lingua: it
convenzioni: id sezione stabile in {#...}; tabelle con colonne ID | cosa | stato | fonte | data
parole_di_stato: proposto / implementato / verificato / bloccato / non eseguito (più «parziale», «in corso», «da fare»)
---

# Stato completo del progetto — Ryzhuk Assistant

Un solo documento per tutto: l'ASSISTENTE (il prodotto) e la FABBRICA (la macchina che lo costruisce). Per l'IA: id stabili, una riga = un fatto, ogni sezione ha «Fonte di verità» in testa e «Aggiorna quando» in fondo. Per una persona: italiano semplice, tabelle, glossario in fondo.

Regole di lettura: ogni affermazione cita la fonte (percorso, sha breve, ID task o numero DEC). Dove la fonte manca c'è scritto «non trovato». «Implementato» = codice in `src/` più test in `tests/`. «Verificato» = un comando osservato con esito e data. Se questo file contraddice `docs/ROADMAP.json`, vale la roadmap (DEC-024), ma la sezione A8 dice dove la roadmap oggi è indietro.

---

## Leggi prima {#leggi-prima}

Fonte di verità: questo file, sezioni A, B, E; `docs/ROADMAP.json`; `CHANGELOG-DECISIONS.md`.

**Che cos'è.** Ryzhuk Assistant è un assistente personale locale per Windows (.NET 10). Lavora per obiettivi, usa un modello locale come «cervello» (Ollama) e delega il lavoro pesante a esecutori esterni (DEC-027). La «fabbrica» è l'insieme di regole, agenti, bot e script con cui Claude Code costruisce l'assistente (`docs/process/PROCESSO.md`).

**A che punto siamo (2026-10-27).**
- Roadmap: 51 task fatte su 60; fasi 0-6 e 9 chiuse; 7, 8, 10, 11 aperte (`docs/PROJECT_STATUS.md`, dato del 2026-10-22).
- Ultimo gate completo su main: exit 0, 9500 passati, 0 falliti, 40 saltati (dato del coordinatore, 2026-10-27).
- Programma dei 48 interventi dalle ricerche: 11 fatti, 3 in corso, 1 chiuso senza codice (sezione A7).
- Decisioni del 2026-10-27: voce reale rimandata; Android congelato (ADR-065); Privileged Broker e UI Automation approvati come progetto (16 task, `task/BROKERUIA-SPEC`).

**I 5 prossimi passi (tutti proposte, fonti in E1/E2).**
1. Avviare ACTPLAN1 e BROKERPROTO1 (prime del piano Broker/UIA, già in coda).
2. Riallineare `docs/ROADMAP.json`, fermo al 2026-10-22.
3. Chiudere MCP1 (MCP1b/c, revisione di sicurezza) e accodare MCPPIN2.
4. Togliere il merge manuale della PR di pubblicazione (CLOSEPUB1, in corso nel cloud) e stabilizzare i gate con poca RAM (GATERAM2).
5. Chiudere il contratto di autorizzazione (SEC-AUTHCONTRACT1) prima di dare più autonomia all'assistente.

## Indice {#indice}

| N | Sezione | Ancora |
|---|---|---|
| 0 | Leggi prima | [#leggi-prima](#leggi-prima) |
| A | **Parte A — L'assistente** | [#parte-a](#parte-a) |
| A1 | Cos'è | [#a1](#a1) |
| A2 | Cronologia completa | [#a2](#a2) |
| A3 | Specifiche e documenti di progetto | [#a3](#a3) |
| A4 | Roadmap e fasi | [#a4](#a4) |
| A5 | Funzionalità dell'assistente | [#a5](#a5) |
| A6 | Stato per area (cosa funziona oggi) | [#a6](#a6) |
| A7 | Programma dei 48 interventi | [#a7](#a7) |
| A8 | Cosa non funziona o è fragile | [#a8](#a8) |
| A9 | Task fatte e task da fare | [#a9](#a9) |
| A10 | Cosa manca | [#a10](#a10) |
| A11 | Proposte per l'assistente | [#a11](#a11) |
| B | **Parte B — La fabbrica** | [#parte-b](#parte-b) |
| B1 | Cos'è | [#b1](#b1) |
| B2 | Fasi di lavoro e ciclo di una task | [#b2](#b2) |
| B3 | Regole | [#b3](#b3) |
| B4 | Agenti (subagent del progetto) | [#b4](#b4) |
| B5 | Skill | [#b5](#b5) |
| B6 | Hook | [#b6](#b6) |
| B7 | Script del repository | [#b7](#b7) |
| B8 | Bot e strumenti del coordinatore | [#b8](#b8) |
| B9 | Modelli e squadra | [#b9](#b9) |
| B10 | Cloud | [#b10](#b10) |
| B11 | Gate di verifica | [#b11](#b11) |
| B12 | Lista «Mai» | [#b12](#b12) |
| B13 | Lezioni e finding ricorrenti | [#b13](#b13) |
| B14 | Cosa non funziona nella fabbrica | [#b14](#b14) |
| B15 | Proposte per la fabbrica | [#b15](#b15) |
| C | **Parte C — Tutte le decisioni** | [#parte-c](#parte-c) |
| C1 | Elenco DEC-001…DEC-035 e DEC-RAMCUT1 | [#c1](#c1) |
| C2 | Decisioni del proprietario del 2026-10-27 | [#c2](#c2) |
| D | **Parte D — Rischi e debito tecnico** | [#parte-d](#parte-d) |
| G | Glossario | [#glossario](#glossario) |
| Z1 | Come si aggiorna | [#z1](#z1) |
| Z2 | Registro aggiornamenti | [#z2](#z2) |

---

# Parte A — L'assistente {#parte-a}

## A1 Cos'è {#a1}

Fonte di verità: `C:\work\_volo\projects\ryzhukai.net\docs\07_RYZHUK_ASSISTANT_SPEC.md` (v2.1, 2026-09-28); `docs/PROGETTAZIONE_RYZHUKASSISTANT.md` (sez. 24, DEC-035); `README.md`.

| ID | Cosa | Stato | Fonte | Data |
|---|---|---|---|---|
| A1-01 | Assistente personale locale che lavora per obiettivi; modello locale come cervello, esecutori esterni (Claude Code, cloud) per il lavoro pesante | implementato | DEC-027 | 2026-10-16 |
| A1-02 | Stack: .NET 10 / C#, progetti `src/` Api, Contracts, Core, Host, Tray, Tray.Core | implementato | `src/` | — |
| A1-03 | Test: `tests/Ryzhuk.Assistant.Tests` (444 file .cs) più FakeMcpServer | implementato | `tests/` | — |
| A1-04 | Companion Android Kotlin in `android/localpersonalai` (42 file .kt), nessun test, congelato | parziale | ADR-065, README Android | 2026-10-08 |
| A1-05 | Pacchetti: OllamaSharp 5.5.0, Microsoft.Extensions.AI 10.10.0, Microsoft.Agents.AI 1.22.0, ModelContextProtocol 2.2.0, NSec 26.4.0, JsonSchema.Net 9.4.0, Playwright 1.63.0 (solo test), xunit 2.9.3, NetArchTest | implementato | `Directory.Packages.props` | — |
| A1-06 | API `/v1/assistant` su loopback con bearer token del proprietario protetto da DPAPI, stream SSE | implementato | `Core/Security/OwnerTokenStore` | — |
| A1-07 | Pannello web `/assistant`: viste Budget, Chat, CodingTasks, Commercial, Executors, Goals, Graph, Health, Memory, Opportunities, Permessi, Quality, Research, Roadmap, Traces | implementato | `src/Ryzhuk.Assistant.Api/Panels/` | — |
| A1-08 | Tray (TASK-022b) e canale Telegram (040b) | implementato | `7160b1c0` | 2026-10-15 |
| A1-09 | Relazione con Ryzhuk OS: adattatore e peer Fabric 1.2 (T-015, TASK-019a/b/c). Il pannello dentro Ryzhuk OS (AS-2) è nell'altro repository | implementato | `07_RYZHUK_ASSISTANT_SPEC.md` | 2026-09-28 |
| A1-10 | Primo commit del repository | — | `4f31e5fb` «chore: repository iniziale di Ryzhuk Assistant (ADR-077)» | 2026-09-27 |

Aggiorna quando: cambia lo stack, un pacchetto principale o una superficie (API, pannello, tray, canale).

## A2 Cronologia completa {#a2}

Fonte di verità: `git log` (405 commit first-parent su main, 1547 in totale; nessun commit tra 2026-09-30 e 2026-10-07); `docs/PROJECT_STATUS.md`; `docs/AI-HANDOFF.md`.

| ID | Cosa | Stato | Fonte | Data |
|---|---|---|---|---|
| A2-01 | Repository iniziale (ADR-077), servizio base T-013 | fatto | `4f31e5fb`, `e635d8d2` | 2026-09-27 |
| A2-02 | Registri, MCP Gateway e approvazioni (T-016); grafo e adattatore Ryzhuk OS (T-015); routing e memoria (T-018a2/b3a); test Windows (W-002); missioni su Agent Framework (T-019b/b2/b3); worktree isolato e Command Broker (T-061); sandbox Docker (T-061d-f) | fatto | `c1225db3` | 2026-09-28 |
| A2-03 | `fs.edit`, allowlist 1.2/1.3, protezione dai loop | fatto | git log | 2026-09-29 |
| A2-04 | PR #3 control plane indipendente; PR #1 companion Android; credential store e preflight dell'infrastruttura | fatto | git log | 2026-10-08 |
| A2-05 | Blocco dei server MCP disabilitati; audit di pulizia dei branch | fatto | git log | 2026-10-12 |
| A2-06 | Fase 0 di stabilizzazione: fix build, isolamento test, guardia host, CI Android; 003a/003b, TASK-006; DEC-001…016 | fatto | `7ae6afb0`, DEC-013 (gate 658/0/29) | 2026-10-13 |
| A2-07 | 003c, 004, 005/005b/005c, 002b, 007-012; Fase 1 e Fase 2 chiuse | fatto | `f68780ca` (gate 3045/0/0) | 2026-10-14 |
| A2-08 | Fasi 3-6; 013a/b/c, 011b, 014-021, 022a/b, 028-031, 032a/b, 034, chat 040a/040b, 043a/b, 042a/b; ROADMAP.json diventa fonte unica (DEC-024) | fatto | `8dd32840`, `c40b01de` (gate 3762, poi 4124) | 2026-10-15 |
| A2-09 | 049, 045a-d, voce 024 (motori finti), OPS1, 041, 044a/b, OPS2, USE1a+b, EXEC1a, SECFIX1 slice 1-5, AUTO1/2, RAMCUT1; DEC-026/027/028 | fatto | `a6fe88f8`, `e98538c1`, `b1b8023d` | 2026-10-16 |
| A2-10 | EXEC1b, QA1 eval, RAMGUARD1, QUALFIX1, SEC1, 045e, audit CLOUD-C1/C2 | fatto | `f3109a09`, `cff8e49d`, `7e18a6ae` | 2026-10-17 |
| A2-11 | PROCESSO.md diventa fonte unica del processo; F1-F9, SYNC1, HARDEN1, SCAN2 | fatto | `docs/process/PROCESSO.md` | 2026-10-18 |
| A2-12 | GATERAM1, GATE2, FLAKE2/3, CLOUD-FIX1/2b, HOOK1, PROC1-6, GATEPOL, AGENTCFG1, INFRA1, FIX-047a2, FLOW1, SCORE1 | fatto | git log | 2026-10-19 |
| A2-13 | OBS1 (osservabilità), OBS1-FIX, PROC-AUTO1 | fatto | `803ef73d` | 2026-10-20 |
| A2-14 | PR #6: EXEC2 (esecuzioni differite), 047b1, SECFIX-USE1, SECFIX-JOB1; DEC-031/032/033 | fatto | `4109a167`, `e0564be6`, `f29fd97d` | 2026-10-22 |
| A2-15 | PR #11 GATE3/PROC-AUDIT-FIX, #12 TESTSPEED2, #16/#24 processo v2 e `rz` (DEC-034); task 046 parcheggiata dal proprietario | fatto | git log, coordinatore | 2026-10-23 |
| A2-16 | #26 CLOUD2/TOKEN1, #27 TASK-025, #30 COORD-CODE, merge di MCP1a | fatto | `dc28d6e2`, `044be1f1` | 2026-10-24 |
| A2-17 | #31 TASK-033FIX, #32 PROC-ANTHROPIC1, #33 PROC-LINT1, #34 SYNC1, #37 MCP1FIX2, #38 PANELTEST1; import dell'intervista (DEC-035) | fatto | `df5b1686` | 2026-10-25 |
| A2-18 | PR #40-#60 (21 PR): notifiche cloud, SEARX1FIX1, ORDINE1/2/3, STALLED1 con 047B2FIX3, DOC-MATRIX1, TASK046C, TASK048O3, COMSRC/COM0/CMX1/3/4, RAMBASE1, OPPLLM1FIX2, PARITY1, report Telegram v2, CLOSEFLOW2/LINTBRIEF2; prime voci delle ricerche: NUGETLOCK1, LINTSEC1, OLLAMALOCAL1, GITLEAKSCLOUD1, GITHARD1 | fatto | `fcac6f99`, git log | 2026-10-26 |
| A2-19 | #62 LINTSECWIN1, #63 CLOUDBATCH1, #64 TRIFECTA2, #66 RECEIPT1, #67 SPOTLIGHT1, #68 SBOM1, #69 TRUFFLE1; CERVELLO1FIX1 (con CERVELLO1, PR 61), MCPPIN1FIX1 (PR #70-#71) | fatto | `7d2a1530`, `9152100e`, `65a3abee` | 2026-10-27 |
| A2-20 | Decisioni del proprietario sui 5 punti aperti; spec e piano Broker/UIA scritti su `task/BROKERUIA-SPEC` (non ancora in main) | proposto | `6c203e3f` | 2026-10-27 |

Aggiorna quando: si chiude una task o una PR (aggiungere o estendere la riga del giorno).

## A3 Specifiche e documenti di progetto {#a3}

Fonte di verità: `docs/superpowers/specs/`, `docs/superpowers/plans/`, `C:\work\_volo\projects\ryzhukai.net\docs\` (solo intestazioni lette), `docs/DOCUMENTATION_INDEX.md`.

Nota: il brief indicava `origin/task/BROKERUIA-SPEC`, che non esiste sul remoto (fetch fallito: «couldn't find remote ref»). La spec e il piano sono sul branch locale `task/BROKERUIA-SPEC` (`6c203e3f`) e sono stati letti da lì.

### Documenti locali nel repository

| ID | Documento | Cosa specifica | Stato | Fonte | Data |
|---|---|---|---|---|---|
| A3-01 | `docs/superpowers/specs/2026-10-13-agent-activity-design.md` | Pagina «attività agenti» per task (TASK-006) | implementato | intestazione «bozza da approvare»; TASK-006 done in roadmap, DEC-015 | 2026-10-13 |
| A3-02 | `docs/superpowers/specs/2026-10-13-approved-coding-agent-tasks-design.md` | Claude Code headless in clone isolato, solo patch (TASK-003c) | implementato | intestazione «bozza»; TASK-003c done, DEC-016 | 2026-10-13 |
| A3-03 | `docs/superpowers/specs/2026-10-16-ram-guard-design.md` | RAM Guard: bot che libera RAM chiudendo processi inutili (RAMGUARD1) | implementato | intestazione «approvato e implementato», soglie 85/75 | 2026-10-16 |
| A3-04 | `docs/superpowers/specs/2026-10-22-processo-v2-design.md` | Processo di sviluppo v2 (bot `rz`, gate, router revisori) | implementato | intestazione «attuato» (2026-10-26); regole in PROCESSO §15 | 2026-10-22 |
| A3-05 | `docs/superpowers/plans/2026-10-22-processo-v2.md` | Piano di attuazione del processo v2 (rev. 2, bot unico `rz`) | implementato (moduli `rz` ancora «in prova»: PROCESSO §15) | `docs/process/PROCESSO.md` | 2026-10-22 |
| A3-06 | `docs/superpowers/specs/2026-10-27-broker-uia-design.md` (branch `task/BROKERUIA-SPEC`) | PrivilegedBroker (AS-12) e UI Automation: servizio LocalSystem su named pipe, shell libera con guardia taint, UIA a 3 livelli; supera RFC-020 §3 punto 4 | proposto (intestazione: «bozza approvata a voce per sezioni; manca la revisione del testo scritto») | spec sul branch, `6c203e3f` | 2026-10-27 |
| A3-07 | `docs/superpowers/plans/2026-10-27-broker-uia.md` (stesso branch) | 16 task: T1 ACTPLAN1, T2 CMDRISK1, T3 ACTRUN1, B1 BROKERPROTO1, B2 BROKERSVC1, B3a BROKEROPS1, B3b BROKEROPS2, B4 BROKERSHELL1, B5 BROKERCLIENT1, B6 BROKERRECOV1, B7 BROKERINSTALL1, U1 UIA1, U2 UIAVIS1, U3 UIAELEV1, U4 UIACRED1, S1 AUTOSUM1 | proposto (nessun codice) | piano sul branch | 2026-10-27 |
| A3-08 | `docs/PROGETTAZIONE_RYZHUKASSISTANT.md` | Progetto esteso; sez. 24 e 25 = intervista del 2026-10-25 | implementato come documento | DEC-035 | 2026-10-25 |
| A3-09 | `docs/REQUISITI_MATRICE.md` | Matrice requisito → codice → test → gap (160 requisiti, 25 sezioni) | implementato come documento (nessuna riga «verificata») | intestazione del file (DOC-MATRIX1) | 2026-10-25 |

### Documenti esterni (`C:\work\_volo\projects\ryzhukai.net\docs\`)

| ID | Documento | Cosa specifica (dalle intestazioni) | Stato | Fonte | Data |
|---|---|---|---|---|---|
| A3-10 | `07_RYZHUK_ASSISTANT_SPEC.md` | Cos'è e componenti; sede e stato; modelli; auto-miglioramento a 5 livelli; Shared Growth Memory; priorità; osservabilità; sicurezza; roadmap | parziale: PrivilegedBroker, UIA, BehaviorProfile, Screenpipe, Skill Marketplace non hanno codice (A10) | intestazioni `^#` del file | 2026-09-28 |
| A3-11 | `10_NEXT_TASKS_FOR_CLINE.md` | Task T-001…T-125: T-013 servizio base (AS-1), T-014 voce in Ryzhuk OS (AS-2), T-015…T-020, T-019a/b/c/d, T-061/61d/61f, T-040…T-044, T-060…T-125 | parziale: T-013, T-015, T-016, T-019, T-061 con codice; il resto non verificato qui | intestazioni `^#` | 2026-09-28/30 |
| A3-12 | `rfcs/RFC-008-assistant-control-plane-neural-core.md` | Control plane e Neural Core: modalità, classi di rischio, matrice permessi (D8), grafo (D9), endpoint (D10), piano AS-1…AS-8 | implementato (policy, approvazioni, grafo, endpoint) | intestazioni; codice in A6 | 2026-09-27 |
| A3-13 | `rfcs/RFC-009-intelligence-modules.md` | 16 moduli di intelligenza: Advanced Memory Engine, Memory Curator, Context Builder, Model Router, Evaluation & Quality Center, Observability AI, Failure Memory; promotion gates | parziale: memoria, failure memory, osservabilità, eval presenti; gli altri non verificati | intestazioni; A6 | 2026-09 |
| A3-14 | `rfcs/RFC-020-assistant-di-sistema-e-peer-sviluppatore.md` | Livello A peer sviluppatore (AS-9), B assistente quotidiano (AS-10/11), C assistente di sistema protetto (AS-12), installer e aggiornamenti (AS-13) | parziale: A e B implementati; C proposto (A3-06); AS-13 parziale (TASK-033) | intestazioni; A6 | 2026-09-28 |

Aggiorna quando: si aggiunge o cambia di stato una spec, un piano o un RFC; quando `task/BROKERUIA-SPEC` entra in main.

## A4 Roadmap e fasi {#a4}

Fonte di verità: `docs/ROADMAP.json` (`updated_at` 2026-10-22), `docs/PROJECT_STATUS.md`.

| ID | Fase | Stato | Fonte | Data |
|---|---|---|---|---|
| A4-00 | Fase 0 — Stabilizzazione | fatta | ROADMAP.json, DEC-013 | 2026-10-13 |
| A4-01 | Fase 1 — L'assistente lavora con Claude Code (003a/b/c, 002, 004, 005, 006) | fatta | ROADMAP.json | 2026-10-14 |
| A4-02 | Fase 2 — Ciclo sviluppatore completo, AS-9 (007-012) | fatta | ROADMAP.json | 2026-10-14 |
| A4-03 | Fase 3 — Osservabilità e follow-up (013a/b/c, 014, 015, 016) | fatta | ROADMAP.json | 2026-10-15 |
| A4-04 | Fase 4 — Self-Improvement Lab, AS-8 (017, 018) | fatta | ROADMAP.json | 2026-10-15 |
| A4-05 | Fase 5 — Fabric peer 1.2, T-070 (019a/b/c) | fatta | ROADMAP.json | 2026-10-15 |
| A4-06 | Fase 6 — AutoSet e presenza, AS-10/11 (020, 021, 022a, 022b) | fatta | ROADMAP.json | 2026-10-15 |
| A4-07 | Fase 7 — Voce e percezione: 023 todo, 024 e 025 fatte | aperta | ROADMAP.json | — |
| A4-08 | Fase 8 — Ricerca Profonda: 026 e 027 todo (codice già presente, assorbite in 045) | aperta | ROADMAP.json, `REQUISITI_MATRICE.md` intestazione | — |
| A4-09 | Fase 9 — P1/P2 lato Assistant (028-031) | fatta | ROADMAP.json | — |
| A4-10 | Fase 10 — Distribuzione: 034, 032, EXEC1, QA1, SEC1, OBS1, EXEC2, RAMGUARD1, 033 fatte; USE1 in corso; MCP1 todo | aperta | ROADMAP.json | — |
| A4-11 | Fase 11 — Visione per obiettivi: 040, 043, 042, 049, 041, 044 fatte; 045, 046, 047, 048 in corso | aperta | ROADMAP.json | — |

Totale: 51 task fatte su 60 (`docs/PROJECT_STATUS.md`). Il riallineamento al codice è in A8.

Aggiorna quando: cambia lo stato di una fase o di una task in `docs/ROADMAP.json` (poi `scripts/status.ps1`).

## A5 Funzionalità dell'assistente {#a5}

Fonte di verità: `docs/REQUISITI_MATRICE.md` (stati: presente / parziale / mancante / disabilitato / non verificabile, per sezione) e A6.

Conteggio dei 160 requisiti della matrice (calcolato sulle righe `| R…` il 2026-10-27): 34 presenti, 90 parziali, 26 mancanti, 6 non verificabili, 4 disabilitati. Nessuna riga è «verificata» (intestazione della matrice).

| ID | Area | Funzionalità principali | Stato (matrice, per sezione) | Fonte |
|---|---|---|---|---|
| A5-01 | Visione e ciclo operativo | Obiettivi con risultati misurabili e dipendenze, ciclo piano-agisci-verifica | sez. 1: 1 presente, 1 parziale, 1 mancante, 1 non verificabile; sez. 2: 2 presenti, 3 parziali | `REQUISITI_MATRICE.md` sez. 1-2 |
| A5-02 | Identità e crescita | Profilo e personalità (048), livelli di autonomia 1-4 (044) | sez. 3: 1 presente, 4 parziali | sez. 3 |
| A5-03 | Memoria | Memoria con embeddings, memoria di lavoro, curatela, contraddizioni (MEM2 mancante) | sez. 4: 1 presente, 8 parziali | sez. 4 |
| A5-04 | Pianificazione e KPI | Obiettivi e piani (041), KPI per progetto (KPI1 mancante) | sez. 5: 1 presente, 3 parziali, 1 mancante | sez. 5 |
| A5-05 | Motore economico | Budget e contabilità (042), spesa solo entro limiti (DEC-025); pagamenti, rinnovi, liquidità mancanti (ECON1/2) | sez. 6: 2 presenti, 7 parziali, 2 mancanti, 1 non verificabile | sez. 6, DEC-025 |
| A5-06 | Ricerca e opportunità | Ricerca SearxNG (DEC-026), motore opportunità, scout settimanale, proposte LLM con Rule of Two | sez. 7: 2 presenti, 3 parziali | sez. 7, 045a-e |
| A5-07 | Processo commerciale | Bozze commerciali e store, CRM, consensi; invio assente per scelta | sez. 8: 1 presente, 5 parziali, 1 disabilitato, 1 mancante | sez. 8, COM0, CMX1/3/4 |
| A5-08 | Collaboratori e fornitori | Esecutori esterni, registro e routing | sez. 9: 3 parziali, 1 mancante | sez. 9, EXEC1/EXEC2 |
| A5-09 | Contenuti e presenza pubblica | Non coperta dal codice | sez. 10: 3 mancanti, 1 non verificabile | sez. 10 |
| A5-10 | Sviluppo e auto-miglioramento | Bridge Claude Code, patch approvate, Self-Improvement Lab | sez. 11: 2 presenti, 2 parziali, 1 disabilitato, 1 mancante | sez. 11, DEC-006, DEC-023 |
| A5-11 | Architettura logica | Host, API, policy, audit, missioni | sez. 12: 3 presenti, 5 parziali | sez. 12 |
| A5-12 | Modelli, agenti, automazione | Cervello locale Ollama, routing, schema JSON, cache | sez. 13: 1 presente, 4 parziali | sez. 13, CERVELLO1 |
| A5-13 | Controllo PC e background | Percezione processi/finestre (025), tray; UI Automation mancante | sez. 14: 3 presenti, 1 mancante | sez. 14 |
| A5-14 | Continuità e backup | Backup cifrato, safe mode, health e doctor; rotazione GFS mancante | sez. 15: 3 presenti, 5 parziali, 1 mancante | sez. 15 |
| A5-15 | Aggiornamenti e strumenti | Pacchetto Velopack, autostart; rollback e cablaggio mancanti | sez. 16: 4 parziali, 1 mancante | sez. 16, TASK-033 |
| A5-16 | Sicurezza e privacy | Policy versionata, approvazioni, audit firmato, quarantena, spotlighting, redazione, arresto di emergenza | sez. 17: 5 presenti, 7 parziali | sez. 17 |
| A5-17 | Amministrazione, legale, fiscale | Non coperta dal codice | sez. 18: 3 mancanti, 1 parziale | sez. 18 |
| A5-18 | Account e infrastruttura | Credential store e preflight | sez. 19: 3 parziali, 2 mancanti | sez. 19 |
| A5-19 | Ponte remoto e comunicazione | Chat nel pannello, Telegram, SSE | sez. 20: 5 parziali, 1 disabilitato, 1 mancante | sez. 20 |
| A5-20 | Contesto tecnico e coordinamento | Fabric peer 1.2, adattatore Ryzhuk OS | sez. 21: 2 presenti, 1 parziale, 1 non verificabile, 1 disabilitato | sez. 21 |
| A5-21 | Roadmap e regole di ripresa | Roadmap JSON, regole di ripartenza | sez. 22-23: 2 presenti, 5 parziali | sez. 22-23 |
| A5-22 | Intervista del 2026-10-25 | Decisioni DEC-035 (comportamento coscienza, riserva budget come avviso, approvazioni ibride) | sez. 24-25: 11 parziali, 2 presenti, 7 mancanti, 2 non verificabili | sez. 24-25, DEC-035 |

Aggiorna quando: si rigenera o si corregge `docs/REQUISITI_MATRICE.md`.

## A6 Stato per area (cosa funziona oggi) {#a6}

Fonte di verità: `src/` e `tests/`. Il criterio è: codice in `src/` più una classe di test in `tests/`. Un gate verde in passato non dimostra il comportamento runtime attuale. Nessuna riga è stata verificata eseguendo l'host in questa revisione.

| ID | Area · cosa fa | Stato | Fonte (codice · test · task) | Data |
|---|---|---|---|---|
| A6-01 | Host e API: servizio locale su loopback, `/v1/assistant`, SSE | implementato | `src/Ryzhuk.Assistant.Host`, `Api` · Secfix1HostListenerTests · T-013, SECFIX1 | 2026-10-16 |
| A6-02 | Autenticazione proprietario: bearer token con DPAPI, sessioni del pannello | implementato | `Core/Security/OwnerTokenStore`, `PanelSessionStore` · PanelSession*Tests · SECFIX1 | 2026-10-16 |
| A6-03 | Policy e approvazioni: motore versionato, `approval_id` reale | implementato | `Core/Policy`, `Core/Approvals` · PolicyEngineTests, PolicyVersionTests · T-016, 013c | 2026-10-15 |
| A6-04 | Audit: ledger e ricevute firmate (NSec) | implementato (residui: A8) | `Core/Audit` · AuditLedgerTests · RECEIPT1 (PR 66) | 2026-10-27 |
| A6-05 | Arresto di emergenza | implementato | EmergencyStopEndpointsTests | — |
| A6-06 | Command Broker e sandbox: comandi solo tramite broker, controlli solo in container | implementato | `Core/Broker` · test Slow di sicurezza · T-061, 009, DEC-020 | 2026-10-14 |
| A6-07 | Worktree e git: plumbing git, commit protetti, merge con seconda approvazione | implementato | `Core/Worktree` · 011a/011b · DEC-019, DEC-021 | 2026-10-15 |
| A6-08 | Coding agents: bridge Claude Code, task approvate, isolamento, tripwire | implementato | `Core/CodingAgents` · 003a/b/c · DEC-006 | 2026-10-14 |
| A6-09 | Missioni su Microsoft Agent Framework | implementato | `Core/Missions`, `Core/Orchestration` · MissionIntegrationTests, OrchestratorTests · T-019b | 2026-09-28 |
| A6-10 | Esecutori esterni ed esecuzioni differite | implementato (residuo EXEC2: A8) | `Core/Executors` · EXEC1a/b, EXEC2 | 2026-10-22 |
| A6-11 | Chat nel pannello e canale Telegram | implementato | `Core/Chat`, Telegram (9 file) · 040a/040b | 2026-10-15 |
| A6-12 | Cervello locale: Ollama con `num_ctx`, controllo di troncamento, schema JSON, cache v2 | implementato | `ChatModelInvoker.cs` · ExecutorSelfCheckTests · CERVELLO1, CERVELLO1FIX1 (fast 7175/0/34) | 2026-10-27 |
| A6-13 | Memoria con embeddings | implementato | `Core/Memory` · 043a/b | 2026-10-15 |
| A6-14 | Obiettivi e piano orientato agli obiettivi | implementato | `Core/Goals` · 042a/b, 044a/b | 2026-10-16 |
| A6-15 | Opportunità: motore, scout settimanale, proposte LLM con Rule of Two | implementato (045 ancora in_progress in roadmap) | `Core/Opportunities` · 045a-e, OPPLLM1/FIX1/FIX2 | 2026-10-26 |
| A6-16 | Commerciale: bozze e store, nessun invio | implementato (invio assente per scelta) | `Core/Commercial` · Commercial*Tests · COM0, CMX1/3/4 | 2026-10-26 |
| A6-17 | Ricerca via SearxNG | implementato | `Core/Research`, Searx (3 file) · SEARX1FIX1 · DEC-026 | 2026-10-26 |
| A6-18 | MCP: gateway, registro server, allowlist di lancio, pin hash dei server | parziale (MCP1b/c mancanti) | `Core/Mcp` · McpLaunchAllowlistTests · T-016, MCP1a, MCPPIN1 | 2026-10-27 |
| A6-19 | Sicurezza dell'input: quarantena, grant, sanitizzazione in uscita, spotlighting, trifecta | implementato (residui: A8) | `Core/Security/{Quarantine,Grants,Egress}` · EgressSanitizerTests · SEC1, SPOTLIGHT1, TRIFECTA2 | 2026-10-27 |
| A6-20 | Budget: spesa solo entro i limiti del proprietario | implementato | `Core/Budget` · DEC-025 | 2026-10-15 |
| A6-21 | Osservabilità: event log 30 giorni, tracce, redazione | implementato | `Core/Observability` · EventLogStoreTests · OBS1, DEC-018 | 2026-10-20 |
| A6-22 | Failure Memory | implementato | `Core/FailureMemory` · 016 · DEC-022 | 2026-10-15 |
| A6-23 | Self-Improvement Lab: esperimenti con promote/rollback | implementato (l'harness di 017 è un tripwire) | `Core/SelfImprovement` · 017, 018 · DEC-023 | 2026-10-15 |
| A6-24 | Fabric peer 1.2 con Ryzhuk OS | implementato | `Core/Fabric`, `Core/RyzhukOs` · RyzhukOsProtocolNegotiationTests · 019a/b/c | 2026-10-15 |
| A6-25 | Profilo hardware e proposte modello | implementato (applicare le proposte spetta al proprietario) | HardwareProfileTests, ModelProposalServiceTests · 020, 021 | 2026-10-15 |
| A6-26 | Presenza (`presence_mode`) | parziale: non applicato | NEXT.md · 022a | — |
| A6-27 | Tray | implementato | `src/Ryzhuk.Assistant.Tray*` · TrayControllerTests · 022b | 2026-10-15 |
| A6-28 | Voce: macchina a stati | non eseguito con motori reali (solo motori finti) | `Core/Voice` · VoiceSessionTests · 024 | 2026-10-16 |
| A6-29 | Percezione processi e finestre | non eseguito con provider reali (31 test, provider finti) | `Core/Perception` · PerceptionServiceTests · TASK-025 | 2026-10-24 |
| A6-30 | Backup | parziale: nessuna rotazione | `Core/Backup` · BackupServiceTests · REQUISITI_MATRICE gap 5 | 2026-10-25 |
| A6-31 | Health e doctor | implementato | `Core/Health` · HealthDoctorTests · D1 | — |
| A6-32 | Infrastruttura: credential store e preflight | implementato | InfrastructureCredentialStoreTests, InfrastructurePreflightTests | 2026-10-08 |
| A6-33 | Install e aggiornamento: libreria Velopack, autostart controllato | parziale: UpdateService non cablato in Host/Api | InstallUpdateTests · TASK-033, TASK-033FIX | 2026-10-25 |
| A6-34 | Eval di qualità e benchmark | implementato | `Core/Evals`, `Core/Benchmarks` · QA1, 002b | 2026-10-17 |
| A6-35 | Pannello: 15 viste con test | implementato | `Api/Panels/` · PANELTEST1 | 2026-10-25 |
| A6-36 | Android: companion `localpersonalai` | parziale: nessun test, controllo telefono non attivo | 42 file .kt; README Android | 2026-10-08 |

Gate di riferimento (osservati, non rieseguiti qui):

| ID | Cosa | Stato | Fonte | Data |
|---|---|---|---|---|
| A6-G1 | Gate 658/0/29 | verificato | DEC-013 | 2026-10-13 |
| A6-G2 | Gate 3045 | verificato | `docs/PROJECT_STATUS.md` | 2026-10-14 |
| A6-G3 | Gate 3762 e 4124 | verificato | `docs/PROJECT_STATUS.md` | 2026-10-15 |
| A6-G4 | Gate 9500 passati, 0 falliti, 40 saltati (exit 0) | verificato (dato del coordinatore) | coordinatore | 2026-10-27 |

Aggiorna quando: una task cambia il comportamento di un'area (aggiornare la riga e la data).

## A7 Programma dei 48 interventi {#a7}

Fonte di verità: `C:\Users\volob\Desktop\Ricerche\reports\Lista implementazione dalle ricerche.md` e stato del coordinatore del 2026-10-27.

Legenda: **fatto** = unito in main; **in corso** = run attivo o in chiusura; **base parziale** = esiste codice correlato ma non l'intervento; **da fare** = nessuna task.

| ID | Intervento | Stato | Fonte (task) | Data |
|---|---|---|---|---|
| I-01 | gitleaks nel cloud | fatto | GITLEAKSCLOUD1 (PR #60) | 2026-10-26 |
| I-02 | Lint di sicurezza | fatto | LINTSEC1 (#60), LINTSECWIN1 (#62) | 2026-10-27 |
| I-03 | Controllo CVE di Semantic Kernel | chiuso senza codice (SK assente da `Directory.Packages.props` e dai lockfile) | — | 2026-10-26 |
| I-04 | Lockfile NuGet | fatto | NUGETLOCK1 (#60) | 2026-10-26 |
| I-05 | osv-scanner | in corso (cloud) | OSVSCAN1, OSVSCAN1FIX1 | 2026-10-27 |
| I-06 | Scanner con versione fissata | in corso (cloud) | PINTOOLS1, PINTOOLS1FIX1 | 2026-10-27 |
| I-07 | lefthook / hook di formattazione | lancio cloud fallito (errore JSON nella trigger API) | FORMATHOOK1 | 2026-10-27 |
| I-08 | ccusage | in coda | CCUSAGE1 | 2026-10-27 |
| I-09 | Ollama solo su localhost | fatto | OLLAMALOCAL1 (#60) | 2026-10-26 |
| I-10 | Hardening di git | fatto | GITHARD1 (#60) | 2026-10-26 |
| I-11 | TruffleHog | fatto, LOW aperti | TRUFFLE1 (#69), TRUFFLE2 | 2026-10-27 |
| I-12 | SBOM | fatto | SBOM1 (#68) | 2026-10-27 |
| I-13 | IChatClient strutturato più riparazione | fatto (main) | CERVELLO1 (PR 61), CERVELLO1FIX1 (`9152100e`) | 2026-10-27 |
| I-14 | `num_ctx` | CERVELLO1 lo aggiunge già: da verificare se basta | — | 2026-10-27 |
| I-15 | Harness Forge | da fare | — | — |
| I-16 | Eval Ollama contro llama-server | da fare | — | — |
| I-17 | Offload locale | da fare | — | — |
| I-18 | Taint tracking | base parziale (SEC1 Quarantine/Grants) | SEC1 | 2026-10-17 |
| I-19 | Spotlighting e trifecta | fatto, residui | SPOTLIGHT1 (#67), TRIFECTA2 (#64) | 2026-10-27 |
| I-20 | Pin hash dei server MCP | fatto (MCPPIN1FIX1 unita); MCPPIN2 da accodare | MCPPIN1, MCPPIN1FIX1 | 2026-10-27 |
| I-21 | Account sandbox a basso privilegio più WFP | da fare | — | — |
| I-22 | Windows Sandbox (wsb) | da fare | — | — |
| I-23 | Ricevuta firmata | fatto, residui | RECEIPT1 (#66) | 2026-10-27 |
| I-24 | Prompt Guard 2 | da fare | — | — |
| I-25 | Red-teaming con promptfoo | da fare | — | — |
| I-26 | Valutazione di Cedar/Casbin | da fare | — | — |
| I-27 | Telegram solo proprietario con approvazioni inline | base parziale (040b; bot tg-panel fuori repo) | 040b | 2026-10-15 |
| I-28 | Motore opportunità a battito | base parziale (045e scout settimanale) | 045e | 2026-10-17 |
| I-29 | ActivityWatch | da fare | — | — |
| I-30 | Memoria Markdown più sqlite-vec | base parziale (043b embeddings) | 043b | 2026-10-15 |
| I-31 | Consolidamento della memoria in background | da fare | — | — |
| I-32 | Quartz.NET | da fare | — | — |
| I-33 | Checkpoint di Agent Framework | da fare | — | — |
| I-34 | EverythingSearch | da fare | — | — |
| I-35 | PdfPig / MarkItDown / Docling | da fare | — | — |
| I-36 | MailKit | da fare | — | — |
| I-37 | iCal / CalDAV | da fare | — | — |
| I-38 | Obsidian | da fare | — | — |
| I-39 | Android tramite Tailscale | da fare (Android congelato) | ADR-065 | — |
| I-40 | Voce con sherpa-onnx | da fare (TASK-023 todo; 024 solo motori finti) | ROADMAP.json | — |
| I-41 | UI Automation | proposto: piano UIA1/UIAVIS1/UIAELEV1/UIACRED1 | A3-07 | 2026-10-27 |
| I-42 | Automazione browser con Playwright | da fare (Playwright solo nei test) | `Directory.Packages.props` | — |
| I-43 | Modello sul telefono | da fare | — | — |
| I-44 | rtk | da fare | — | — |
| I-45 | Revisori di famiglie di modelli diverse | base parziale (DEC-029: proposta) | DEC-029 | 2026-10-21 |
| I-46 | Stryker (mutation testing) | base parziale (OPS2c `scripts/mutation-report.ps1`) | OPS2c | 2026-10-16 |
| I-47 | Snapshot con Verify | da fare | — | — |
| I-48 | OpenSpec | da fare | — | — |

Totale: 11 fatti (I-01, 02, 04, 09, 10, 11, 12, 13, 19, 20, 23) più I-03 chiuso senza codice; in corso I-05 e I-06; I-07 lancio fallito; I-08 in coda; il resto da fare o base parziale.

Aggiorna quando: una voce cambia stato.

## A8 Cosa non funziona o è fragile {#a8}

Fonte di verità: `docs/ROADMAP.json`, `NEXT.md`, `docs/cloud-reports/<TASK>.md`, `docs/process/LEZIONI.md`.

| ID | Cosa | Stato | Fonte | Data |
|---|---|---|---|---|
| A8-01 | `docs/ROADMAP.json` ha `updated_at` 2026-10-22: 045, 046, 047, 048, USE1, MCP1 risultano in_progress, ma in main ci sono 047a/b1/b2 (`4109a167`, `fcac6f99`), 048 con O3 (PR #46), 046a/b/c (PR #45), 025 (`dc28d6e2`) | aperto | ROADMAP.json; REQUISITI_MATRICE gap 15 | 2026-10-22 |
| A8-02 | L'intestazione di `NEXT.md` cita ancora «PROC-TEAM SETUP-1» | aperto | `NEXT.md` | 2026-10-27 |
| A8-03 | DEC-005: la regola «l'autore non approva da solo» è nella riga «Safety boundary», non nel titolo | verificato | `CHANGELOG-DECISIONS.md` DEC-005 | 2026-10-27 |
| A8-04 | FLAKE-LOAD (MEDIUM): test a tempo sotto carico (EgressSanitizerTests 200001 caratteri, MissionAuditRegressionTests.A012, HealthDoctorTests, RepositorySelfInspectionTests). `docs/process/FLAKY.txt` vuoto di proposito: i test di sicurezza non si ripetono | aperto | `NEXT.md` | 2026-10-27 |
| A8-05 | Il PATH di `cat` fa saltare 6 test | aperto | `NEXT.md` | 2026-10-27 |
| A8-06 | SEARX1FIX1: il test fe80 non verifica nulla sugli host senza IPv6 | aperto | `docs/cloud-reports/SEARX1FIX1.md` | 2026-10-26 |
| A8-07 | RECEIPT1: separatore «\|» ambiguo; troncamento della coda richiede un checkpoint; il verificatore deve fissare `.pub` e `.start` | aperto | cloud-reports RECEIPT1 | 2026-10-27 |
| A8-08 | SPOTLIGHT1: GuardOutgoing viene eseguito dopo Spotlight | aperto | cloud-reports SPOTLIGHT1 | 2026-10-27 |
| A8-09 | TRIFECTA2: PrivateData solo in memoria, mappa mai svuotata | aperto | cloud-reports TRIFECTA2 | 2026-10-27 |
| A8-10 | SBOM1: `last-gate.json` scritto anche per lo stadio sbom | aperto | cloud-reports SBOM1 | 2026-10-27 |
| A8-11 | OPPLLM1 F1 (medium): Rule of Two restituisce 409 senza raccogliere il run approvato; con FIX1/2 richieste parcheggiate solo in memoria, approvazioni rinviate non ripulite | aperto | cloud-reports OPPLLM1 | 2026-10-26 |
| A8-12 | TASK-033: UpdateService non cablato in Host/Api; `vpk` di Velopack non testato su Windows; VerifyStaged senza chiamanti | aperto | cloud-reports TASK-033/033FIX | 2026-10-25 |
| A8-13 | TASK-025: 5 LOW aperti, tra cui percorsi di rifiuto non auditati | aperto | cloud-reports TASK-025 | 2026-10-24 |
| A8-14 | TASK046C: MissionId porta l'id dell'attività; linguaggio naturale non interpretato | aperto | cloud-reports TASK046C | 2026-10-26 |
| A8-15 | TASK048O3: mancano i test di passaggio ostile | aperto | cloud-reports TASK048O3 | 2026-10-26 |
| A8-16 | MCP1FIX/MCP1FIX2: wrapper rinominati; il proprietario deve creare `<data>/mcp-servers`; il processo figlio MCP eredita l'ambiente | aperto | `NEXT.md` | 2026-10-25 |
| A8-17 | GITHARD1: un `credential.helper` vuoto dà un falso FAIL; non testato su Windows PowerShell 5.1 | aperto | cloud-reports GITHARD1 | 2026-10-26 |
| A8-18 | ORDINE2AT: chiave duplicata in guard-sources (LOW) | aperto | `NEXT.md` | 2026-10-26 |
| A8-19 | Follow-up di `NEXT.md`: EXEC2 stop tra claim e consegna; enum JSON dei coding agents numerici; parità dei secret-patterns; 047a esaurimento budget azioni e falso positivo `sk-`; stream aperti sopravvivono a `token rotate`; riga Telegram di RAMGUARD1; gitleaks di close-task senza `-m`; 015 senza pan/zoom; sonda di identità di 019c non collegata | aperto | `NEXT.md` | 2026-10-27 |
| A8-20 | Nei run cloud, in diversi rapporti gitleaks non è stato eseguito | aperto | cloud-reports | 2026-10-27 |

Aggiorna quando: un residuo si chiude (rimuovere la riga) o ne nasce uno nuovo da una revisione o da `docs/cloud-reports/`.

## A9 Task fatte e task da fare {#a9}

Fonte di verità: `docs/ROADMAP.json` (fatte), `stato.py list` (coda), `docs/PROJECT_STATUS.md`.

### Task fatte
Elenco per fase in A4 (51 su 60 al 2026-10-22). Dopo quella data, fatte in main (non riflesse in roadmap): vedi A2-14…A2-19 e A8-01.

### Task da fare

| ID | Task | Stato | Fonte | Data |
|---|---|---|---|---|
| A9-01 | TASK-023 spike della voce reale | da fare, solo proprietario | ROADMAP.json | 2026-10-27 (rimandata) |
| A9-02 | TASK-026, TASK-027 Ricerca Profonda | da fare in roadmap; assorbite in 045 | ROADMAP.json | — |
| A9-03 | USE1 chiusura distribuzione | in corso; SECFIX-USE1 non attende più la revisione | ROADMAP.json; decisione 2026-10-27 | 2026-10-27 |
| A9-04 | MCP1b/c più revisione di sicurezza | da fare (MCP1a unita, `044be1f1`) | ROADMAP.json | 2026-10-24 |
| A9-05 | 045, 047, 048 (Fase 11) | in corso in roadmap, molto codice già in main (A8-01) | ROADMAP.json | — |
| A9-06 | 046 | parcheggiata dal proprietario | git log, coordinatore | 2026-10-23 |
| A9-07 | In coda nel bot: GATERAM2, DEEPSEEK1, INTEG1, SCANBIN1, FIX-OBSTRACE1, LEGACY-RETIRE1, TOKEN1ENV | in coda | `stato.py list` | 2026-10-27 |
| A9-08 | Da accodare: MCPPIN2 (LOW L1/L2 di MCPPIN1FIX1), TRUFFLE2, CCUSAGE1 | proposto | coordinatore | 2026-10-27 |
| A9-09 | Piano Broker/UIA: ACTPLAN1, BROKERPROTO1 in testa alla coda, poi le altre 14 | proposto | A3-07 | 2026-10-27 |
| A9-10 | Run cloud attivi: PINTOOLS1FIX1, OSVSCAN1FIX1, CLOSEPUB1, LIMITI2, PROCDOC1 | in corso | coordinatore | 2026-10-27 |
| A9-11 | Task fallite per `stato.py`: CLOUDV1 (archiviata), AUDIT-PROC, RAMTRIM1, COM1, CMX2 | bloccato/fallito | coordinatore | 2026-10-27 |

Decisioni del solo proprietario (da `NEXT.md`): TASK-023; decisioni di TASK-033; applicare le proposte di 021; autostart del tray; CI Android (le Actions partono solo a mano, DEC-033).

Aggiorna quando: si chiude, si accoda o si parcheggia una task.

## A10 Cosa manca {#a10}

Fonte di verità: `07_RYZHUK_ASSISTANT_SPEC.md`, `docs/REQUISITI_MATRICE.md` (righe 300-320), `docs/ROADMAP.json`.

### Solo progettato (nessun codice in `src/`)

| ID | Cosa | Stato | Fonte | Data |
|---|---|---|---|---|
| A10-01 | PrivilegedBroker (AS-12) | proposto (piano 16 task) | spec 07, A3-06 | 2026-10-27 |
| A10-02 | UI Automation | proposto | spec 07, A3-06 | 2026-10-27 |
| A10-03 | BehaviorProfile | proposto | spec 07 | — |
| A10-04 | Screenpipe (fuori dalla v1 Broker/UIA) | proposto | spec 07; A3-06 D6 | 2026-10-27 |
| A10-05 | Skill Marketplace | proposto | spec 07 | — |
| A10-06 | KnowledgeGraph come componente dedicato (il grafo T-015 esiste) | proposto | spec 07 | — |
| A10-07 | Voce reale con sherpa-onnx | rimandato | decisione 2026-10-27 | 2026-10-27 |
| A10-08 | Mobile: Android non controlla il telefono | congelato | ADR-065 | — |

### Gap dei requisiti (`docs/REQUISITI_MATRICE.md` righe 300-320, solo proposte)

| ID | Gap | Stato | Fonte | Data |
|---|---|---|---|---|
| G-01 | Contratto di autorizzazione incompleto: `allowed_amount`, `frequency`, `approval_mode`, rivalutazione prima della mutazione (SEC-AUTHCONTRACT1) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-02 | Nessun motore di pagamenti, rinnovi, liquidità (ECON1) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-03 | Riserva «ultimo centesimo» e ripartizione del budget (ECON2) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-04 | Procedura di incidente assente (SEC-INCIDENT1) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-05 | Backup senza rotazione GFS, seconda destinazione, test di ripristino (BACKUP2) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-06 | Conflitto sulla retention: decisione del proprietario (DEC-RETENTION1) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-07 | Credenziali e pagamenti con autenticazione forte (SEC-VAULTUI1) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-08 | Categorie di permesso «contratti», «produzione», «critico» (POLICY-CATEGORIES1) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-09 | Invio commerciale, CRM a 9 stati, consensi (COMM2) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-10 | KPI per progetto (KPI1) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-11 | Comandi offline (OFFLINE1) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-12 | Contraddizioni di memoria (MEM2) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-13 | Rollback degli aggiornamenti (TASK-033) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-14 | Assistenza clienti e contenuti (backlog Fase 11) | proposto | REQUISITI_MATRICE | 2026-10-25 |
| G-15 | Riallineamento della roadmap | proposto | REQUISITI_MATRICE | 2026-10-25 |

Aggiorna quando: un gap si chiude con codice e test, o la spec cambia.

## A11 Proposte per l'assistente {#a11}

Fonte di verità: A8, A10, D. Tutte le voci sono **proposta**: nessuna è stata decisa dal proprietario. Ordinate per impatto (sicurezza e denaro prima).

| ID | Proposta | Stato | Fonte (gap, finding, rischio) | Impatto |
|---|---|---|---|---|
| E-A01 | Chiudere il contratto di autorizzazione (`allowed_amount`, `frequency`, `approval_mode`, rivalutazione) prima di aumentare l'autonomia | proposta | G-01; decisione D1 del 2026-10-27 (autonomia alta) | alto |
| E-A02 | Completare MCP1b/c, revisione di sicurezza, MCPPIN2; far ripulire l'ambiente al processo figlio MCP | proposta | A8-16; A9-04, A9-08 | alto |
| E-A03 | Chiudere gli stream aperti con il bearer alla rotazione del token | proposta | A8-19 (`NEXT.md`) | alto |
| E-A04 | Rendere persistenti e limitate (eviction) le mappe in memoria di TRIFECTA2 e le richieste parcheggiate di OPPLLM | proposta | A8-09, A8-11 | medio-alto |
| E-A05 | Fissare il formato canonico delle ricevute (RECEIPT1): separatore, checkpoint, chiavi `.pub` e `.start` | proposta | A8-07 | medio-alto |
| E-A06 | Procedura di incidente (SEC-INCIDENT1) e vault con autenticazione forte (SEC-VAULTUI1) | proposta | G-04, G-07 | medio-alto |
| E-A07 | Avviare ACTPLAN1 e BROKERPROTO1 e poi il resto del piano Broker/UIA, in ordine | proposta | A3-07 | medio |
| E-A08 | Cablare UpdateService in Host/Api e provare `vpk` su Windows; aggiungere rollback | proposta | A8-12; G-13 | medio |
| E-A09 | Backup con rotazione GFS, seconda destinazione e test di ripristino (BACKUP2) | proposta | G-05; D | medio |
| E-A10 | Rendere deterministici i test a tempo (FLAKE-LOAD) invece di ripeterli | proposta | A8-04 | medio |
| E-A11 | Test minimi per Android quando il mobile si sblocca; test con provider reali per voce e percezione | proposta | A1-04; A6-28, A6-29 | medio |
| E-A12 | Motore pagamenti/rinnovi (ECON1) e riserva (ECON2) prima di spese autonome | proposta | G-02, G-03; DEC-025 | medio |
| E-A13 | Rendere vere le righe della matrice: eseguire l'host in un data dir temporaneo e promuovere le righe a «verificato» | proposta | `REQUISITI_MATRICE.md` intestazione; A6 | medio |
| E-A14 | Residui minori: LOW di TASK-025, TASK046C, TASK048O3, GITHARD1, ORDINE2AT, pan/zoom di 015 | proposta | A8-13…A8-18 | basso |

Aggiorna quando: una proposta diventa task (rimuoverla da qui e metterla in A9) o viene scartata dal proprietario.

---

# Parte B — La fabbrica {#parte-b}

## B1 Cos'è {#b1}

Fonte di verità: `AGENTS.md` (autorevole), `CLAUDE.md`, `docs/process/PROCESSO.md`.

| ID | Cosa | Stato | Fonte | Data |
|---|---|---|---|---|
| B1-01 | La fabbrica è l'insieme di regole, agenti, skill, hook, script, bot e cloud con cui si sviluppa l'assistente | implementato | `AGENTS.md`, `CLAUDE.md` | 2026-10-27 |
| B1-02 | Fonte unica del processo: `docs/process/PROCESSO.md` (processo v2 in sez. 15; sostituisce la versione del 2026-10-18) | implementato | PROCESSO §15, DEC-034 | 2026-10-23 |
| B1-03 | Un coordinatore Opus parla con il proprietario; i bot fanno il meccanico; i subagent danno solo giudizio | implementato | PROCESSO §1 | 2026-10-26 |
| B1-04 | Stato in `STATO.json`, scritto solo da `stato.py`; stati `in_coda → lanciata → implementata → in_review → gate → unita → chiusa` | implementato | PROCESSO §7 | — |
| B1-05 | Stato del prodotto in `docs/ROADMAP.json` più `scripts/status.ps1` (DEC-024) | implementato (roadmap indietro: A8-01) | DEC-024 | 2026-10-15 |
| B1-06 | Stack della fabbrica: PowerShell 5.1 (script e hook), Python stdlib (bot, `rz`), bash (cloud), Claude Code | implementato | `.claude/rules/powershell-script.md`, `python-rz.md` | — |

Aggiorna quando: cambia un ruolo o la fonte unica del processo.

## B2 Fasi di lavoro e ciclo di una task {#b2}

Fonte di verità: `docs/process/PROCESSO.md` (sezioni: 1 Ruoli, 2 Avvio lavoro, 3 Ciclo di una task, 4 Risorse RAM, 5 Gate, 6 Git, 7 Stato, 8 Token e cache, 9 Cloud, 10 Mai, 11 Non fermarsi, 12 FLOW1, 13 Squadra, 14 Igiene dei token, 15 Processo v2).

| ID | Fase | Cosa succede | Fonte | Data |
|---|---|---|---|---|
| B2-01 | Avvio | Il comando «avvio lavoro» attiva il coordinatore: legge `STATO.json`, verifica la Sentinella, riassume in 5 righe. Nessun limite di 10 ore | PROCESSO §2; skill `avvio-lavoro` | 2026-10-18 |
| B2-02 | 1 Lancio | Il Lanciatore controlla RAM, duplicati, worktree pulito; crea worktree `.claude/worktrees/<slug>` su `task/<id>-<slug>` da `main` | PROCESSO §3.1, `scripts/new-task.ps1` | — |
| B2-03 | 2 Brief | Brief da template (`docs/process/briefs/`), `lint-brief.ps1` deve stampare `BRIEF OK`; fetta massima 300 righe di diff con i test | PROCESSO §3.2 | — |
| B2-04 | 3 Implementazione | Un sub agente nuovo per fetta, test rossi prima | PROCESSO §3.3 | — |
| B2-05 | 4 Revisione | Revisore scelto da `pick-reviewer.ps1`; fix con un `implementatore-dotnet` nuovo; ri-review solo delle parti cambiate; max 2 giri | PROCESSO §3.4, §13 R4 | — |
| B2-06 | 5 Gate | `verify.ps1` (B11) | PROCESSO §3.5, §5 | — |
| B2-07 | 6 Chiusura | Un solo comando: `scripts/close-task.ps1 -Push` (merge `--no-ff` in main, gate, gitleaks, push, cancellazione del branch, rimozione del worktree) | PROCESSO §3.6, §6 | — |
| B2-08 | 7 Pubblicazione | PR verso `main` (ruleset `main-protetto`: serve PR e due controlli verdi, niente force-push) con `publish-main-pr.ps1` | PROCESSO §6 | 2026-10-21 |
| B2-09 | 8 Pulizia | A task chiusa il Pulitore chiude sessione, terminale e host di test avviati dalla task; `finestra-idle.ps1` dice IDLE/BUSY | PROCESSO §3.8 | — |
| B2-10 | Fix urgente su main | Prima `git log -5` e `stato.py list`; si registra come task con un solo responsabile | PROCESSO §3.7 | — |
| B2-11 | Ciclo veloce | FLOW1: `close-flow.ps1`, `review-dispatch.ps1`, `make-brief.ps1` | PROCESSO §12 | 2026-10-19 |
| B2-12 | Non fermarsi | Decisione mancante → `Ruling:` nel registro e si continua; azione solo fisica → istruzioni in `OWNER-TODO.md` | PROCESSO §11 | — |

Aggiorna quando: cambia `docs/process/PROCESSO.md`.

## B3 Regole {#b3}

Fonte di verità: `AGENTS.md`, `CLAUDE.md`, `.claude/rules/*.md`.

| ID | Regola | Cosa dice (una riga) | Fonte | Data |
|---|---|---|---|---|
| B3-01 | `AGENTS.md` | Regole per ogni agente (autorevole) | `AGENTS.md` | — |
| B3-02 | `CLAUDE.md` | Aggiunge solo i dettagli di Claude Code; resta corto perché è in cache; lint limite 66 righe | `CLAUDE.md`, `scripts/lint-docs-size.ps1` | — |
| B3-03 | `.claude/rules/csharp.md` | Regole C#, caricate solo quando si toccano file .NET | file | — |
| B3-04 | `.claude/rules/docs.md` | Modifiche mirate ai documenti; parole di stato; una regola in un solo posto | file | — |
| B3-05 | `.claude/rules/endpoint.md` | Regole per nuovi endpoint HTTP | file | — |
| B3-06 | `.claude/rules/implementer-discipline.md` | Disciplina degli implementatori | file | — |
| B3-07 | `.claude/rules/panel-js.md` | Regole per HTML/JS nei `*Panel.cs` | file | — |
| B3-08 | `.claude/rules/powershell-script.md` | PowerShell 5.1 è il minimo | file | — |
| B3-09 | `.claude/rules/python-rz.md` | Regole Python per il demone `rz` | file | — |
| B3-10 | `.claude/rules/security.md` | Auth, approvazioni, policy, processi, file, segreti, audit, hook, workflow, script del gate | file | — |
| B3-11 | `.claude/rules/sqlite-store.md` | Regole per store SQLite e a file | file | — |
| B3-12 | `.claude/rules/tests.md` | Test a tempo e concorrenti | file | — |
| B3-13 | Regola d'oro del lavoro | Chi scrive non approva da solo (DEC-005); mai `dotnet build/test` grezzi; mai leggere `bin/`, `obj/`, `TestResults/` | CLAUDE.md; PROCESSO §5 | — |
| B3-14 | Buone pratiche Anthropic (2026-10-25) | Skill con effetti collaterali con `disable-model-invocation: true`; i revisori segnalano solo lacune con input concreto; ogni brief ha un criterio di successo | PROCESSO §1 | 2026-10-25 |
| B3-15 | Codice del coordinatore | Può scrivere codice solo se inerente al suo ruolo (script di processo, hook, `stato.py`, `rz`, merge, documenti di controllo) | PROCESSO §1 | 2026-10-24 |

Aggiorna quando: si aggiunge o cambia un file in `.claude/rules/` o cambiano `AGENTS.md` / `CLAUDE.md`.

## B4 Agenti (subagent del progetto) {#b4}

Fonte di verità: `.claude/agents/*.md` (intestazioni); `scripts/lint-agents.ps1` li controlla.

| ID | Agente | Modello | Scopo | Fonte |
|---|---|---|---|---|
| B4-01 | `implementatore-dotnet` | sonnet | Una fetta C#/.NET 10 con test prima e gate verde; ripara i propri test | `.claude/agents/implementatore-dotnet.md` |
| B4-02 | `implementatore-pannello-script` | sonnet | Una modifica a pannello HTML/JS o a uno script PowerShell/hook, con test o smoke | `.claude/agents/implementatore-pannello-script.md` |
| B4-03 | `revisore-codice` | sonnet | Revisione indipendente di correttezza, solo lettura, se `pick-reviewer.ps1` lo indica | `.claude/agents/revisore-codice.md` |
| B4-04 | `revisore-sicurezza` | opus | Revisione indipendente di sicurezza su capability, policy, approvazioni, broker, processi, segreti, audit | `.claude/agents/revisore-sicurezza.md` |
| B4-05 | `sincronizzatore-doc` | haiku | Riallinea i documenti di controllo su richiesta esplicita (DEC-024: nessun passo per task) | `.claude/agents/sincronizzatore-doc.md` |
| B4-06 | `esploratore` | haiku | Localizza file, simboli, usi, endpoint, sezioni di spec; restituisce percorsi ed estratti brevi | `.claude/agents/esploratore.md` |

Regole comuni: report al massimo di 15 righe (hook `report-contract.ps1`); l'autore non approva da solo.

Aggiorna quando: si aggiunge o cambia un file in `.claude/agents/` (poi `lint-agents.ps1`).

## B5 Skill {#b5}

Fonte di verità: `.claude/skills/*/SKILL.md` (progetto) e `C:\Users\volob\.claude\skills\*\SKILL.md` (personali); solo intestazioni lette.

### Skill del progetto

| ID | Skill | A cosa serve | Fonte |
|---|---|---|---|
| B5-01 | `ciclo-revisione` | Ciclo revisione/fix con giri e turni limitati | `.claude/skills/ciclo-revisione/SKILL.md` |
| B5-02 | `gate-rosso` | Gestione deterministica di un gate rosso: rilancio, bisect, max 2 giri, parcheggio | `.claude/skills/gate-rosso/SKILL.md` |
| B5-03 | `integra-task` | Integra una task finita, rivista e con gate verde nel branch PR cloud | `.claude/skills/integra-task/SKILL.md` |
| B5-04 | `resoconto` | Confronto tra configurazione agenti prima e dopo DEC-031 (solo il proprietario) | `.claude/skills/resoconto/SKILL.md` |
| B5-05 | `ryzhuk-task` | Ciclo di vita di una task (worktree, brief, implementazione, revisione, gate, close-task, PR) | `.claude/skills/ryzhuk-task/SKILL.md` |
| B5-06 | `skill-intake` | Lista di controllo prima di adottare una skill, plugin, server MCP o hook esterno (solo il proprietario) | `.claude/skills/skill-intake/SKILL.md` |
| B5-07 | `status` | Stato del progetto da `docs/ROADMAP.json` (solo il proprietario) | `.claude/skills/status/SKILL.md` |

### Skill personali

| ID | Skill | A cosa serve | Fonte |
|---|---|---|---|
| B5-08 | `avvio-lavoro` | La sessione diventa il Coordinatore, una sessione lunga guidata da STATO.json e dai bot | `C:\Users\volob\.claude\skills\avvio-lavoro\SKILL.md` |
| B5-09 | `claude-automation-recommender` | Consiglia hook, subagent, skill, plugin, server MCP per un codebase | `...\claude-automation-recommender\SKILL.md` |
| B5-10 | `local-first` | Pre-digerisce log, diff e file lunghi con un modello Ollama locale | `...\local-first\SKILL.md` |
| B5-11 | `scrivere-task` | Scrivere task e brief per altri agenti | `...\scrivere-task\SKILL.md` |
| B5-12 | `vercel-react-best-practices` | Prestazioni React/Next.js (non usata nel progetto: non trovato un uso) | `...\vercel-react-best-practices\SKILL.md` |
| B5-13 | `web-design-guidelines` | Revisione UI su accessibilità e linee guida; utile per il pannello | `...\web-design-guidelines\SKILL.md` |
| B5-14 | `writing-prompts` | Scrivere o rivedere prompt per altri modelli (brief, revisori, modelli locali piccoli) | `...\writing-prompts\SKILL.md` |

Aggiorna quando: si aggiunge, cambia o rimuove una skill.

## B6 Hook {#b6}

Fonte di verità: blocco `hooks` di `.claude/settings.json`; `.claude/hooks/`.

### Registrati in `.claude/settings.json`

| ID | Evento · filtro | Hook | Cosa fa | Fonte |
|---|---|---|---|---|
| B6-01 | SessionStart | `cloud-session-start.sh` | Prepara la sessione cloud (via `bash`) | settings.json |
| B6-02 | PreToolUse · Bash\|PowerShell | `guard-dotnet.ps1` | Blocca comandi dotnet non conformi (niente build/test grezzi) | header del file |
| B6-03 | PreToolUse · Bash\|PowerShell | `guard-git.ps1` | Sicurezza della storia git per gli agenti (processo v2 fase 7b) | header del file |
| B6-04 | PreToolUse · Read | `guard-read.ps1` | I file grandi si leggono per intervalli | header del file |
| B6-05 | PreToolUse · Edit\|Write\|MultiEdit\|NotebookEdit | `guard-sources.ps1` | I file in `docs/sources/` non si modificano (AUTO1) | header del file |
| B6-06 | PreToolUse · Edit\|Write\|MultiEdit\|NotebookEdit | `guard-tests.ps1` | Un agente non rende verde un test rosso indebolendolo | header del file |
| B6-07 | SubagentStop | `report-contract.ps1` | Impone il report di al massimo 15 righe (ORCH-N2) | header del file |
| B6-08 | Stop | `stop-gate.ps1` | Una sessione task non finisce se l'ultimo verify è fallito (HOOK1) | header del file |
| B6-09 | PostToolUse · Edit\|Write\|MultiEdit | `format-cs.ps1` | Controllo degli spazi su un file C# modificato (AUTO1) | header del file |

### Presenti nella cartella ma non nel blocco `hooks` del progetto

| ID | Hook | Cosa fa | Fonte |
|---|---|---|---|
| B6-10 | `filter-output.ps1` | Accorcia l'output di build e test (TOKEN1); probabile registrazione a livello utente: non trovato nel settings del progetto | header del file |
| B6-11 | `stop-guard.ps1` | Non lascia finire la sessione se l'ultimo verdetto build/test è ROSSO (TOKEN1) | header del file |
| B6-12 | `hook-state.ps1`, `lib/common.ps1`, `run-ps.sh` | Funzioni comuni e lancio PowerShell da bash | header; `common.selftest.ps1` |
| B6-13 | `*.selftest.ps1` | Auto-test degli hook (guard-dotnet, guard-git, guard-read, guard-sources, guard-tests, report-contract, stop-gate, format-cs, common) | cartella |

Aggiorna quando: si aggiunge o cambia un hook o il blocco `hooks` di `.claude/settings.json`.

## B7 Script del repository {#b7}

Fonte di verità: `scripts/` (78 voci); una riga per script dall'intestazione. Gli script `*.selftest.ps1` e le cartelle `rz/`, `ram-guard/`, `tests/`, `tools-mirror/`, `hooks/` sono omessi qui tranne dove indicato.

| ID | Script | Cosa fa | Fonte |
|---|---|---|---|
| B7-01 | `verify.ps1` | Gate compatto restore/build/test | header |
| B7-02 | `close-task.ps1` | Chiusura task in una chiamata (checks, gitleaks, merge, push) | header |
| B7-03 | `close-flow.ps1` | Coda meccanica della chiusura in un comando (FLOW1) | header |
| B7-04 | `publish-main-pr.ps1` | Pubblica la punta di `main` con una PR (SYNC3) | header |
| B7-05 | `sync-git.ps1` | Tiene `main` locale uguale a `origin/main` senza branch sparsi | header |
| B7-06 | `new-task.ps1` | Avvio task in una chiamata: worktree, branch, brief vuoto | header |
| B7-07 | `make-brief.ps1` | Costruisce un brief con testa fissa (processo v2) | header |
| B7-08 | `lint-brief.ps1` | Controlla gli otto campi di un brief | header |
| B7-09 | `context-pack.ps1` | Blocco `Refs:` di un brief con intervalli `file:inizio-fine` | header |
| B7-10 | `ref.ps1` | Ricerca simbolo esatta dall'indice Roslyn | header |
| B7-11 | `pick-reviewer.ps1` | Sceglie il revisore dai percorsi toccati | header |
| B7-12 | `review-pack.ps1` | Un file con il contesto minimo per il revisore | header |
| B7-13 | `review-dispatch.ps1` | Prepara i prompt dei revisori da un branch (FLOW1) | header |
| B7-14 | `integrate-task.ps1` | Integra un worktree in un branch senza AI (TOOLS1) | header |
| B7-15 | `status.ps1` | Genera i blocchi di stato da `docs/ROADMAP.json` | header |
| B7-16 | `docs-sync.ps1` | Imposta lo stato della task in ROADMAP.json dopo la chiusura (AUTO1-C) | header |
| B7-17 | `check-docs.ps1` | Controllo igiene dei documenti | header |
| B7-18 | `check-instruction-drift.ps1` | Deriva tra CLAUDE.md/AGENTS.md e il repo (AUTO2) | header |
| B7-19 | `lint-docs-size.ps1` | Limite righe di CLAUDE.md (66) e AGENTS.md (92) | header |
| B7-20 | `lint-agents.ps1` | Controlla le definizioni in `.claude/agents` (AGENTCFG1) | header |
| B7-21 | `lint-automazioni.ps1`, `lint-strumenti.ps1` | Controllano il registro automazioni e `STRUMENTI.md` | header |
| B7-22 | `lint-rapporto.ps1` | Controlla un report agente (schema v1) | header |
| B7-23 | `lint-security.ps1` | Lint di sicurezza (LINTSEC1) | header |
| B7-24 | `lint-tests.ps1` | Segnala asserzioni su conteggi grezzi del ledger audit | header |
| B7-25 | `gate-summary.ps1` | Riduce un log di verify a 10 righe | header |
| B7-26 | `summarize-failure.ps1` | Riduce un log fallito a 20 righe (E5) | header |
| B7-27 | `gate-ledger.ps1` | Conteggio dei gate completi per branch (usato da verify) | header |
| B7-28 | `select-tests.ps1` | Mappa i file cambiati in un filtro test per `-Stage fast -Changed` | header |
| B7-29 | `coverage-gate.ps1` | Copertura delle righe aggiunte in `src/` (F2) | header |
| B7-30 | `mutation-report.ps1` | Mutation testing settimanale del nucleo di sicurezza, solo report (F3) | header |
| B7-31 | `eval.ps1` | Esegue la suite golden-case (Category=Eval) | header |
| B7-32 | `load-repro.ps1` | Riproduce un test instabile sotto carico CPU | header |
| B7-33 | `smoke-panel.ps1`, `smoke-panel.mjs` | Smoke test isolato del pannello `/assistant` | header |
| B7-34 | `ram-guard.ps1` | RAM Guard: libera RAM chiudendo processi inutili | header; spec A3-03 |
| B7-35 | `rz.ps1` (+ `rz/`) | Wrapper del demone/CLI `rz` (processo v2) | header |
| B7-36 | `cloud-launch.ps1` | Lanciatore unico per task cloud (CLOUD2) | header |
| B7-37 | `cloud-merge.ps1` | Merge deterministico di un branch cloud in main locale | header |
| B7-38 | `cloud-parity-check.ps1` | Controllo meccanico della parità cloud | header |
| B7-39 | `cloud-cost-report.ps1` | Costi e vita dei run cloud (TOKEN1) | header |
| B7-40 | `cloud-notify.sh`, `cloud-notify-format.py` | Messaggi Telegram da una sessione cloud | header |
| B7-41 | `cloud-gitleaks.sh` | Installa gitleaks fissato e scansiona i commit nel cloud | header |
| B7-42 | `trufflehog-scan.sh` | Secondo scanner di segreti sulla storia, offline | header |
| B7-43 | `sbom.ps1` | SBOM CycloneDX delle dipendenze NuGet (SBOM1) | header |
| B7-44 | `git-harden.ps1` | Controlla o applica l'hardening di git (GITHARD1) | header |
| B7-45 | `install-hooks.ps1` | Installa gli hook git (pre-commit gitleaks, commit-msg `Task:`) | header |
| B7-46 | `install-sync-task.ps1` | Registra l'attività pianificata `RyzhukAssistant-SyncGit` | header |
| B7-47 | `scan-range-guard.ps1` | Rifiuta intervalli con marcatori di allow di gitleaks (SCAN2) | header |
| B7-48 | `lessons-add.ps1` | Aggiunge una lezione a `LEZIONI.md` | header |
| B7-49 | `task-retro.ps1` | Retrospettiva di tre righe di una task (F6) | header |
| B7-50 | `agent-usage.ps1` | Uso dei subagent dai transcript (DEC-031, `/resoconto`) | header |
| B7-51 | `audit-export.ps1` | Riepilogo senza segreti per AUDIT-PROC | header |
| B7-52 | `ci-failures.ps1` | Triage dei fallimenti CI a zero token (TOOLS1) | header |
| B7-53 | `prev-check.ps1` | Controlli di inizio sessione sulla task precedente | header |
| B7-54 | `mattina.ps1` | Coda del mattino: cose parcheggiate per il proprietario | header |
| B7-55 | `docs-search.py` | Ricerca full-text offline SQLite FTS5 sui documenti | header |
| B7-56 | `start-assistant.ps1`, `stop-assistant.ps1`, `install-shortcut.ps1` | Accende/ferma l'assistente e crea il collegamento sul desktop (USE1a) | header |
| B7-57 | `package-velopack.ps1` | Pacchetto Velopack del tray (TASK-033) | header |
| B7-58 | `localpersonalai-install.sh`, `localpersonalai-update.sh` | Installazione e aggiornamento del companion Android | nome file; header non trovato |
| B7-59 | `scripts/hooks/` | Hook git (commit-msg) | PROCESSO §6 |
| B7-60 | `scripts/tools-mirror/` | Copia dei tool del coordinatore | cartella; contenuto non letto |

Aggiorna quando: si aggiunge, rinomina o rimuove uno script.

## B8 Bot e strumenti del coordinatore {#b8}

Fonte di verità: `C:\Users\volob\.claude\tools\sessions\` (nomi file e prima riga di documentazione; i file `token` e `telegram.json` non sono stati aperti). Spec dei bot: PROCESSO §1 e §2; processo v2 in §15.

### I sei bot di PROCESSO §1

| ID | Bot | Cosa fa | File | Fonte |
|---|---|---|---|---|
| B8-01 | Sentinella | Controllo periodico della pipeline delle task (battito ogni minuto, F2b-2) | `sentinella.py`, `register-sentinella.ps1` | docstring |
| B8-02 | Guardiano RAM | Ammissione dei lanci in base alla RAM libera (1 task; 2 se RAM sopra soglia) | `guardiano_ram.py`, `ram_trim.py`, `ram_extra.py` | docstring; PROCESSO §4 |
| B8-03 | Lanciatore | Unico modo approvato per avviare una finestra di task | `lanciatore.ps1`, `launch-guard.ps1`, `launch-rc.ps1` | commento |
| B8-04 | Pulitore | Chiude i processi residui di una task finita; finestre inattive | `pulitore.py`, `pulitore_finestre.py`, `finestra-idle.ps1`, `register-pulitore-finestre.ps1` | docstring |
| B8-05 | Cassiere | Conteggio token e costi dai transcript, avviso di spesa cloud | `cassiere.py`, `cost_lib.py`, `cache.py`, `limiti.py` | docstring |
| B8-06 | Postino | Unico punto che invia brevi messaggi Telegram | `postino.py`, `tgformat.py` | docstring |

### Altri strumenti

| ID | File | Cosa fa | Fonte |
|---|---|---|---|
| B8-07 | `stato.py` | Fonte unica dello stato della pipeline (macchina a stati, CLI) | docstring |
| B8-08 | `rz.toml`, `rz-watchdog.xml`, `rz.log`, `rz.heartbeat` | Configurazione e controllo del demone `rz` (codice in `scripts/rz`) | nomi file |
| B8-09 | `chain-supervisor.py` | Supervisore della catena, un passaggio ogni 10 minuti | docstring |
| B8-10 | `antiblock.py`, `permissions-audit.py` | Cause note di catena ferma con uscita automatica; audit dei permessi (ANTIBLOCK1) | docstring |
| B8-11 | `coordkeep.py`, `keepawake.ps1`, `launch-coordinator.ps1` | Tiene vivo il coordinatore; consegna dei report cloud nella inbox locale; coordinatore non presidiato (COORDKEEP1) | docstring |
| B8-12 | `ensure_running.py`, `watch_cleanup.py`, `watch_lib.py`, `register-tasks.ps1` | Controllo che i bot siano vivi, pulizia dei nostri residui (WATCH1) | docstring |
| B8-13 | `gate_idle.py`, `register-gate-idle.ps1`, `test_gate_idle.py` | Gate in attesa (GATE3), ogni 10 minuti | commento |
| B8-14 | `fine-task-watch.py`, `lettore.py` | Osservatore di fine task e sintesi di fine task | docstring |
| B8-15 | `importa-catena.py`, `handoff-gen.py` | Mette la catena in coda in STATO.json; genera lo scheletro del handoff | docstring |
| B8-16 | `ledger-entry.py`, `ledger-lint.py` | Compone e controlla la voce di ledger | docstring |
| B8-17 | `digesto-avvio.py` | Riepilogo italiano di inizio sessione (hook SessionStart) | docstring |
| B8-18 | `bot-console.py` | Una finestra che mostra cosa fa ogni bot | docstring |
| B8-19 | `watchdog-bot.ps1` | Watchdog del bot Telegram tg-panel (ORCH-N8) | commento |
| B8-20 | `PROTOCOL.md`, `PROTOCOL-v2.md`, `PROTOCOL-v2-annex.md`, `OWNER-TODO.md`, `PERMESSI-DA-DARE.md`, `PROCESSI-DA-TENERE.md`, `IMPACT.md` | Protocollo e liste del proprietario | nomi file; contenuto non letto |
| B8-21 | `STATO.json`, `ledger.md`, `cloud-runs.json`, `cloud-inbox.md`, `limiti-config.json` | Stato, registro, corse cloud, inbox, soglie | nomi file; contenuto non letto |

Aggiorna quando: si aggiunge o cambia un bot o uno strumento in `tools\sessions\`.

## B9 Modelli e squadra {#b9}

Fonte di verità: DEC-029, DEC-030, DEC-031, `docs/process/SQUADRA.md`, PROCESSO §13.

| ID | Cosa | Stato | Fonte | Data |
|---|---|---|---|---|
| B9-01 | Squadra multi-modello con un orchestratore Opus; unità di lavoro = 1 brief + 1 worktree + 1 implementatore + 1 revisore indipendente; ≤ 300 righe di diff | proposto (voci [SETUP-1] valide solo quando il blocco è in main; stato di SETUP-1: non trovato) | DEC-029; PROCESSO §13 R1-R2 | 2026-10-21 |
| B9-02 | Routing: aree sensibili, script di gate e hook → Opus (DEC-031); feature, test, pannello → DeepSeek V4 Pro [SETUP-1]; meccanico → bot; due fallimenti → Opus con diagnosi | proposto | PROCESSO §13 R3 | 2026-10-21 |
| B9-03 | Revisione: autore Claude → Codex [SETUP-1] (prima `pick-reviewer.ps1`); autore DeepSeek → `revisore-codice`; area sensibile → anche `revisore-sicurezza`; massimo 2 giri | parziale (`pick-reviewer.ps1` implementato; Codex proposto) | PROCESSO §13 R4 | 2026-10-21 |
| B9-04 | Budget: 150 USD al mese (Claude Max 100, ChatGPT Plus 20, DeepSeek prepagato); avviso all'80%, blocco al 100%; il budget cloud è separato | proposto | PROCESSO §13 R7 | 2026-10-21 |
| B9-05 | Livelli ed esperienza degli agenti (1-5, XP, scheda personaggio) calcolati dal bot sui fatti del registro | proposto | DEC-030; PROCESSO §13 R14 | 2026-10-21 |
| B9-06 | Modelli oggi: coordinatore Opus; sessioni task Sonnet; implementatori e revisore-codice sonnet; revisore-sicurezza opus; sincronizzatore-doc e esploratore haiku | implementato | `.claude/agents/*.md`; PROCESSO §1; DEC-031 | 2026-10-22 |
| B9-07 | `/resoconto` confronta vecchia e nuova configurazione dei subagent su corse reali | implementato | DEC-031; skill `resoconto`; `scripts/agent-usage.ps1` | 2026-10-22 |
| B9-08 | Modelli locali (Ollama via MCP `local-llm`) per pre-digerire log e file; nel cloud non disponibili | implementato | skill `local-first`; CLOUD-RUNBOOK | — |
| B9-09 | Guida del proprietario: ufficio (Direttore Opus, segreteria bot, sviluppo Sonnet/DeepSeek, revisione Codex, sicurezza Opus), cosa fare una volta, ogni giorno, mai | implementato come documento | `docs/process/SQUADRA.md` (aggiornato 2026-10-21) | 2026-10-21 |

Aggiorna quando: cambia un modello, un routing o un budget (DEC nuova).

## B10 Cloud {#b10}

Fonte di verità: `docs/operations/CLOUD-RUNBOOK.md`, PROCESSO §9.

| ID | Cosa | Stato | Fonte | Data |
|---|---|---|---|---|
| B10-01 | Uso: solo review indipendenti di diff grandi, test C# indipendenti dalla piattaforma, lavoro pesante in RAM. Mai per Windows, Docker o bot | implementato | PROCESSO §9 | 2026-10-20 |
| B10-02 | Slot: massimo 6 run in parallelo (`stato.py set-max-cloud 6`, default nel codice 3, intervallo 1-20) | implementato | PROCESSO §9 | 2026-10-20 |
| B10-03 | Soglie di spesa: avviso a 200 USD (Cassiere) e 240 USD (budget del proprietario); non sono un tetto (`daily_cap_usd` = 0). Unico blocco: `stato.py cloud-start` con `RYZHUK_CLOUD_LIMITE` | implementato | PROCESSO §9; CLOUD-RUNBOOK «Cloud run accounting» | 2026-10-19 |
| B10-04 | Cosa non funziona nel cloud: strumenti locali (`local-llm`, UI automation, bot Telegram, Task Scheduler); hook `.ps1` richiedono `pwsh` come `powershell`; classi Slow e test solo-Windows; il gate di riferimento resta locale | implementato come regola | CLOUD-RUNBOOK «What does NOT work in the cloud» | 2026-10-17 |
| B10-05 | Parità cloud: stesse regole, qualità, cache e risparmio token; lancio solo da `cloud-launch.ps1`; controllo `cloud-parity-check.ps1` | implementato | CLOUD-RUNBOOK «Cloud parity»; PARITY1 | 2026-10-26 |
| B10-06 | Notifiche Telegram dal cloud: ACK all'inizio, REPORT alla fine, BLOCKED se bloccato; bot dedicato solo-invio; variabili `CLOUD_TG_TOKEN` e `CLOUD_TG_CHAT` solo nell'ambiente cloud | implementato | CLOUD-RUNBOOK «Telegram notifications» | 2026-10-17 |
| B10-07 | Ciclo di un run: `cloud-start` → lancio con criteri di accettazione → rapporto `docs/cloud-reports/<id>.md` (dato non fidato) → `cloud-merge.ps1` → `cloud-end` → `cassiere.py alert` | implementato | CLOUD-RUNBOOK «Cloud run accounting» | 2026-10-20 |
| B10-08 | Pubblicazione dal cloud: branch `task/<id>` con scansione gitleaks fail-closed; mai force-push | implementato | PROCESSO §6; CLOUD-RUNBOOK «Branch and secrets rules» | 2026-10-21 |
| B10-09 | Run cloud attivi il 2026-10-27: PINTOOLS1FIX1, OSVSCAN1FIX1, CLOSEPUB1, LIMITI2, PROCDOC1 | in corso | coordinatore | 2026-10-27 |
| B10-10 | GitHub Actions solo a mano, nessuna spesa su GitHub (dopo 50 USD addebitati) | implementato | DEC-033 | 2026-10-22 |

Altre sezioni del runbook (solo titoli): «Updating a NuGet package (NUGETLOCK1)», «Token discipline», «Cache discipline», «Setup script additions», «Merging a finished cloud branch», «Pre-authorised actions and run health (FLOW1)», «Launcher, parity check and run recording (CLOUD2)», «Standard cloud task prompt».

Aggiorna quando: cambia `docs/operations/CLOUD-RUNBOOK.md` o PROCESSO §9.

## B11 Gate di verifica {#b11}

Fonte di verità: `docs/process/PROCESSO.md` §5; `scripts/verify.ps1`.

| ID | Regola | Stato | Fonte | Data |
|---|---|---|---|---|
| B11-01 | Si usa solo `scripts/verify.ps1` (restore, build, test; Release; warning = errori). Stadi: `build`, `test -NoRestore -Filter`, `fast -NoRestore` (senza test Slow) | implementato | PROCESSO §5; CLAUDE.md | — |
| B11-02 | A fine task solo gate piccoli e mirati (fast più classi Slow toccate); il gate completo sull'albero finale in main (via `close-task.ps1 -SkipIfGated`) | implementato | PROCESSO §5 (GATEPOL) | 2026-10-19 |
| B11-03 | Gate a livelli (`gate-tier.ps1`) ritirato dal processo v2: il rischio si decide con `pick-reviewer.ps1` | implementato | PROCESSO §5; DEC-034 | 2026-10-23 |
| B11-04 | Un solo retry automatico, solo per test registrati in `docs/process/FLAKY.txt`; i test di sicurezza non si ripetono mai | implementato | PROCESSO §5 (F4) | — |
| B11-05 | Attesa RAM (GATERAM1): prima del lock, `verify.ps1` aspetta almeno 3000 MB liberi (controllo ogni 15 s, fino a 20 min), poi esce con codice di timeout; non uccide processi | implementato | PROCESSO §5 | 2026-10-19 |
| B11-06 | `-RequireIdle`: rifiuta di partire con codice 5 se un altro gate tiene il lock o un'altra task è lanciata | implementato | PROCESSO §5 (PROC2) | 2026-10-19 |
| B11-07 | Gate in serie: lock di macchina preso prima di restore/build e tenuto fino alla fine dei test; mai due gate completi insieme | implementato | PROCESSO §4, §5 (PROC-AUTO1-A) | 2026-10-20 |
| B11-08 | MSBuild con 2 nodi per ridurre la RAM (840 → 290 MB al picco) | implementato | DEC-RAMCUT1 | 2026-10-16 |
| B11-09 | Mai `-ExecutionPolicy Bypass`; mai `dotnet build/test` grezzi; mai leggere `bin/`, `obj/`, `TestResults/` | implementato | PROCESSO §5 | — |
| B11-10 | Prova del lock: `scripts/tests/verify-lock-selftest.ps1` (ALL PASS) | non eseguito in questa revisione | PROCESSO §5 | — |
| B11-11 | Controlli CI remoti sul PR di pubblicazione: `quality (ubuntu-latest)` e `quality (windows-latest)` | implementato | PROCESSO §6 | 2026-10-21 |

Aggiorna quando: cambia PROCESSO §5 o `scripts/verify.ps1`.

## B12 Lista «Mai» {#b12}

Fonte di verità: `docs/process/PROCESSO.md` §10 (la lista è lì: non è copiata qui). Rimandi essenziali per l'IA:
- host contro la data dir reale `%LOCALAPPDATA%\RyzhukAssistant` e `token rotate` sono vietati: PROCESSO §10, CLAUDE.md;
- kill di processi non avviati dal processo stesso, tranne la lista chiusa del §10: PROCESSO §10;
- niente GitHub Actions avviate dal processo e nessuna spesa su GitHub: DEC-033;
- niente force-push, mai `-ExecutionPolicy Bypass`: PROCESSO §5, §6.

Aggiorna quando: cambia PROCESSO §10.

## B13 Lezioni e finding ricorrenti {#b13}

Fonte di verità: `docs/process/LEZIONI.md`, `docs/process/RECURRING-FINDINGS.md`.

| ID | Cosa | Stato | Fonte | Data |
|---|---|---|---|---|
| B13-01 | `LEZIONI.md` contiene 3 lezioni (formato `data \| area \| causa \| regola`, aggiunte con `scripts/lessons-add.ps1`) | implementato | `LEZIONI.md` | 2026-10-26 |
| B13-02 | Lezione: con RAM sotto 2,5 GB il gate va eseguito a stadi (gate completo rosso non riproducibile dopo MCP1a) | implementato | `LEZIONI.md` | 2026-10-24 |
| B13-03 | Lezione: prima di close-flow su un branch cloud con fix locali serve allineare l'upstream (CLOSEFLOW2, `branch -d refused`) | implementato | `LEZIONI.md` | 2026-10-26 |
| B13-04 | Lezione: classificare un rosso sul baseline `origin/main` in un worktree temporaneo prima di attribuirlo al batch (token1-selftest 7 FAIL con WSL spento; follow-up TOKEN1ENV) | implementato | `LEZIONI.md` | 2026-10-26 |
| B13-05 | `RECURRING-FINDINGS.md` ha 152 voci di checklist in 5 gruppi: Always, Security-relevant slices, Tests, Gates and scripts, Process; viene incollata in ogni brief | implementato | `RECURRING-FINDINGS.md` | 2026-10-27 |
| B13-06 | Le 5 voci «Always» più recenti nel file: test con opzioni di produzione; nessun segreto nei dati salvati; percorsi di errore con audit; cancellazione e concorrenza; input anomali. (Il file non è datato per riga: non trovato un ordine temporale.) | implementato | `RECURRING-FINDINGS.md` sez. Always | — |
| B13-07 | Regole apprese nello sprint del 2026-10-22 (agenti senza report al tetto di turni, ecc.) | implementato | DEC-032 | 2026-10-22 |

Aggiorna quando: si aggiunge una lezione (`lessons-add.ps1`) o un finding ricorrente.

## B14 Cosa non funziona nella fabbrica {#b14}

Fonte di verità: dati del coordinatore del 2026-10-27, `docs/process/LEZIONI.md`, `NEXT.md`.

| ID | Cosa | Stato | Fonte | Data |
|---|---|---|---|---|
| B14-01 | La pubblicazione con `close-task.ps1` fallisce con «Auto merge is not allowed for this repository»: la PR di pubblicazione si unisce a mano con `gh pr merge --merge`, mentre PROCESSO §6 prevede l'auto-merge | aperto | coordinatore; PROCESSO §6 | 2026-10-27 |
| B14-02 | I gate lunghi in background vengono uccisi o ritardati quando la RAM libera è sotto circa 3 GB (obiettivo 4,5 GB) | aperto | coordinatore; LEZIONI 2026-10-24; memoria `owner-ram-baseline` | 2026-10-27 |
| B14-03 | `docs/ROADMAP.json` fermo al 2026-10-22: lo stato mostrato dal bot e dal pannello Roadmap è falso | aperto | ROADMAP.json; A8-01 | 2026-10-22 |
| B14-04 | `ram_trim --restore` è bloccato da lock vecchi di processi morti | aperto | coordinatore | 2026-10-27 |
| B14-05 | `token1-selftest` dà 7 FAIL anche su origin/main quando WSL è spento (follow-up TOKEN1ENV in coda) | aperto | LEZIONI 2026-10-26 | 2026-10-26 |
| B14-06 | Il lancio cloud di FORMATHOOK1 è fallito (errore di parsing JSON nella trigger API) | aperto | coordinatore | 2026-10-27 |
| B14-07 | `stato.py` riporta come fallite CLOUDV1 (archiviata), AUDIT-PROC, RAMTRIM1, COM1, CMX2 | aperto | coordinatore | 2026-10-27 |
| B14-08 | `docs/operations/CLOUD-RUNBOOK.md` dice che il clone porta «9 subagents» e 3 skill (`ryzhuk-task`, `skill-intake`, `status`), ma in `.claude/agents/` ci sono 6 agenti e in `.claude/skills/` 7 skill | aperto (documento non allineato) | CLOUD-RUNBOOK riga 5; elenco delle cartelle | 2026-10-27 |
| B14-09 | L'intestazione di `NEXT.md` cita ancora «PROC-TEAM SETUP-1» | aperto | `NEXT.md` | 2026-10-27 |
| B14-10 | Il gitleaks di `close-task` non ha `-m`; in diversi run cloud gitleaks non è stato eseguito | aperto | `NEXT.md`; cloud-reports | 2026-10-27 |

Aggiorna quando: un problema della fabbrica si risolve o ne compare uno nuovo.

## B15 Proposte per la fabbrica {#b15}

Fonte di verità: B14, B9, B13. Tutte le voci sono **proposta**. Ordinate per impatto.

| ID | Proposta | Stato | Fonte | Impatto |
|---|---|---|---|---|
| E-F01 | Eliminare il merge manuale della PR di pubblicazione: finire CLOSEPUB1 (già in corso nel cloud) oppure far abilitare l'auto-merge al proprietario nelle impostazioni del repository; aggiornare PROCESSO §6 con la scelta | proposta | B14-01; PROCESSO §6 | alto |
| E-F02 | Evitare gate uccisi con poca RAM: completare GATERAM2 (in coda); sistemare i lock vecchi di `ram_trim`; far partire i gate solo sopra la soglia e a stadi sotto 2,5 GB | proposta | B14-02, B14-04; LEZIONI 2026-10-24; B11-05 | alto |
| E-F03 | Riallineare `docs/ROADMAP.json` ora e poi automatizzare l'aggiornamento a ogni chiusura (esiste già `scripts/docs-sync.ps1`; non trovato perché non sia in uso) | proposta | B14-03; A8-01; DEC-024 | alto |
| E-F04 | Chiudere i cloud rimasti aperti sulla sicurezza della pipeline: gitleaks sempre eseguito nel cloud, `-m` nel gitleaks di close-task | proposta | B14-10 | medio-alto |
| E-F05 | Correggere TOKEN1ENV: i selftest non devono fallire con WSL spento | proposta | B14-05 | medio |
| E-F06 | Capire e riavviare FORMATHOOK1 (errore JSON nella trigger API); chiarire lo stato delle task fallite in `stato.py` | proposta | B14-06, B14-07 | medio |
| E-F07 | Allineare CLOUD-RUNBOOK (6 agenti, 7 skill) e l'intestazione di `NEXT.md` | proposta | B14-08, B14-09 | medio |
| E-F08 | Decidere se la squadra multi-modello (DeepSeek, Codex) si attua davvero: oggi proposta e senza stato di SETUP-1 | proposta | B9-01…B9-05; DEC-029, DEC-030 | medio |
| E-F09 | Alzare il numero di lezioni: sono 3 contro 152 voci di checklist; registrare con `lessons-add.ps1` le cause ricorrenti dei gate rossi e dei run cloud falliti | proposta | B13-01, B13-05 | basso-medio |
| E-F10 | Aggiungere un test automatico che questo file e `ROADMAP.json` non divergano (es. un controllo in `check-docs.ps1`) | proposta | A8-01; Z1 | basso-medio |
| E-F11 | Verificare le skill personali non usate dal progetto (`vercel-react-best-practices`) e toglierle se inutili | proposta | B5-12 | basso |

Aggiorna quando: una proposta diventa task o viene scartata.

---

# Parte C — Tutte le decisioni {#parte-c}

## C1 Elenco DEC {#c1}

Fonte di verità: `CHANGELOG-DECISIONS.md` (intestazioni `## DEC-…`). Totale: 36 voci, DEC-001…DEC-035 più DEC-RAMCUT1 (il conteggio con `grep -c '^## DEC-'` è 36). Ogni riga ha al massimo 20 parole.

| ID | Decisione (sintesi) | Stato | Fonte | Data |
|---|---|---|---|---|
| DEC-001 | Il lavoro riprende tra provider diversi usando lo stato nel repository, senza riletture complete né chat private | implementato | `CHANGELOG-DECISIONS.md` DEC-001 | 2026-10-13 |
| DEC-002 | Ogni modifica chiesta dal proprietario interrompe la task in un punto sicuro; prima si sincronizzano i documenti | implementato | DEC-002 | 2026-10-13 |
| DEC-003 | `NEXT.md` è l'unico puntatore alla prossima task; la storia sta nel registro | implementato | DEC-003 | 2026-10-13 |
| DEC-004 | Con requisiti nuovi si aggiornano prima documenti e decisioni, poi specifica, codice e test | implementato | DEC-004 | 2026-10-13 |
| DEC-005 | L'autovalutazione deve poggiare su test e benchmark ripetibili, non su dichiarazioni; l'autore non approva da solo | implementato | DEC-005 | 2026-10-13 |
| DEC-006 | Integrare presto Claude Code e Codex CLI: prima lettura, poi task approvate in worktree isolato, senza costi API nascosti | implementato | DEC-006 | 2026-10-13 |
| DEC-007 | Auto-sviluppo adattivo con rilevamento dell'ambiente e obiettivi misurabili; soglie iniziali 100% sui test di autorizzazione | implementato | DEC-007 | 2026-10-13 |
| DEC-008 | Prossima fetta: inventario dell'ambiente in sola lettura con confronto tra snapshot, prima di cambiamenti autonomi | implementato | DEC-008 | 2026-10-13 |
| DEC-009 | Prima fetta di inventario: runtime, CPU, dischi, strumenti noti; i valori ignoti restano nulli, mai zero | implementato | DEC-009 | 2026-10-13 |
| DEC-010 | Pannello italiano di osservabilità come finestra principale del proprietario, con spiegazione per ogni campo | implementato | DEC-010 | 2026-10-13 |
| DEC-011 | Storia eventi limitata in memoria (2000 voci) per il pannello; non è un archivio durevole | implementato | DEC-011 | 2026-10-13 |
| DEC-012 | Riparare la baseline di main prima di proseguire con il pannello; un solo client HTTP condiviso | implementato | DEC-012 | 2026-10-13 |
| DEC-013 | Fase 0 di stabilizzazione completata con prove: build Release verde, gate 658/0/29 | verificato | DEC-013 | 2026-10-13 |
| DEC-014 | L'auto-ispezione del repository è un servizio deterministico, in lettura, senza processi esterni né LLM | implementato | DEC-014 | 2026-10-13 |
| DEC-015 | `docs/ROADMAP.json` è la roadmap del proprietario, tenuta dagli agenti; pannello con attività per task, solo metadati | implementato | DEC-015 | 2026-10-13 |
| DEC-016 | TASK-003c: Claude Code gira in clone isolato, consegna solo patch con doppia approvazione, senza auto-merge | implementato | DEC-016 | 2026-10-14 |
| DEC-017 | I cloni dei coding task stanno fuori dalla cartella dati, in `RYZHUK_ASSISTANT_CODING_WORK_DIR` | implementato | DEC-017 | 2026-10-14 |
| DEC-018 | Event log su file JSONL per giorno UTC, conservato 30 giorni, con redazione strutturale dei segreti | implementato | DEC-018 | 2026-10-14 |
| DEC-019 | Le patch approvate si committano su `rz/<task>` con plumbing git su indice privato, senza hook né credenziali | implementato | DEC-019 | 2026-10-14 |
| DEC-020 | I controlli richiesti (build, test, lint) girano solo in sandbox container, mai sull'host | implementato | DEC-020 | 2026-10-14 |
| DEC-021 | Il merge di `rz/<task>` sul ramo scelto richiede una seconda approvazione e usa `git merge-tree` | implementato | DEC-021 | 2026-10-15 |
| DEC-022 | Failure Memory: una riga per repository e codice d'errore; i fallimenti non finiscono nei prompt | implementato | DEC-022 | 2026-10-15 |
| DEC-023 | Il verdetto degli esperimenti è solo consultivo; la promozione richiede sempre il proprietario; la sicurezza non si compensa | implementato | DEC-023 | 2026-10-15 |
| DEC-024 | `docs/ROADMAP.json` è l'unica fonte di stato; niente aggiornamento documenti per ogni task | implementato | DEC-024 | 2026-10-15 |
| DEC-025 | Spesa autonoma solo entro i limiti fissati dal proprietario (per operazione, giorno, mese, progetto) | implementato | DEC-025 | 2026-10-15 |
| DEC-026 | La ricerca web usa SearxNG locale in Docker su 127.0.0.1, senza account né chiavi API | implementato | DEC-026 | 2026-10-16 |
| DEC-027 | Cervello locale (Ollama) per memoria, regole e routing; il lavoro pesante va a esecutori esterni con policy | implementato | DEC-027 | 2026-10-16 |
| DEC-RAMCUT1 | `verify.ps1` usa 2 nodi MSBuild per restore e build: la RAM al picco scende da 840 a 290 MB | implementato | DEC-RAMCUT1 | 2026-10-16 |
| DEC-028 | Il coordinatore definisce «opportunità» e il ciclo prova-e-impara; il proprietario ha tolto i limiti da lui posti | implementato | DEC-028 | 2026-10-16 |
| DEC-029 | Squadra multi-modello con un solo orchestratore Opus; piano `PROC-TEAM-PIANO.md`, regole PROCESSO §13 | proposto | DEC-029 | 2026-10-21 |
| DEC-030 | Livelli ed esperienza per gli agenti, con meccaniche da gioco calcolate dai fatti del registro | proposto | DEC-030 | 2026-10-21 |
| DEC-031 | Modelli più forti per i subagent e rapporto `/resoconto` per confrontare la vecchia e la nuova configurazione | implementato | DEC-031 | 2026-10-22 |
| DEC-032 | Regole e skill apprese dallo sprint: agenti senza report al tetto di turni, nuove regole e strumenti a zero token | implementato | DEC-032 | 2026-10-22 |
| DEC-033 | GitHub Actions solo a mano e nessuna spesa su GitHub, dopo un addebito di 50 USD | implementato | DEC-033 | 2026-10-22 |
| DEC-034 | Processo v2: PROCESSO sez. 15, ritirato `gate-tier.ps1`, `rz` come bot unico | implementato | DEC-034 | 2026-10-23 |
| DEC-035 | Import dell'intervista del 2026-10-25: 6 divergenze e 5 punti ambigui decisi dal proprietario | implementato | DEC-035 | 2026-10-25 |

Confronto dei conteggi: 36 intestazioni nel file, 36 righe in questa tabella (DEC-001…035 = 35 più DEC-RAMCUT1). Le date di DEC-018/019/020/021/022/023 sono quelle scritte nelle rispettive voci; ADR-065 e ADR-077 sono citati altrove e non sono voci DEC (ADR-065 «Android congelato»: fonte originale non trovata in questa revisione).

Aggiorna quando: si aggiunge una DEC in `CHANGELOG-DECISIONS.md` (aggiungere la riga e aggiornare i conteggi).

## C2 Decisioni del proprietario del 2026-10-27 {#c2}

Fonte di verità: `docs/superpowers/specs/2026-10-27-broker-uia-design.md` (branch `task/BROKERUIA-SPEC`), coordinatore. Non ancora registrate come DEC: **proposta** di registrarle.

| ID | Decisione | Stato | Fonte | Data |
|---|---|---|---|---|
| C2-01 | Voce reale (TASK-023) rimandata | decisa | coordinatore | 2026-10-27 |
| C2-02 | Android resta congelato (ADR-065) | decisa | coordinatore | 2026-10-27 |
| C2-03 | Privileged Broker e UI Automation progettati prima del codice; i quattro usi (usare le app, installare software, manutenzione Windows, auto-riparazione) vanno in parallelo | decisa | spec Broker/UIA §1 | 2026-10-27 |
| C2-04 | D1: autonomia predefinita alta; i limiti vengono solo dal registro regole del proprietario e dal pavimento D4 | decisa | spec §2 D1 | 2026-10-27 |
| C2-05 | D2: l'assistente chiede solo per ridurre la sicurezza o cancellare dati personali; spesa e messaggi a persone sono autonomi, con notifica | decisa | spec §2 D2 | 2026-10-27 |
| C2-06 | D3: Broker come servizio LocalSystem su named pipe con shell libera e guardia taint; supera RFC-020 §3 punto 4 | decisa | spec §2 D3 | 2026-10-27 |
| C2-07 | D4: pavimento fisso, niente atti illegali e niente inganno di persone, non configurabile | decisa | spec §2 D4 | 2026-10-27 |
| C2-08 | D5: UIA su tre livelli (UIA, visione di riserva, sola visione), nessuna pausa su UAC, credenziali o pagamenti | decisa | spec §2 D5 | 2026-10-27 |
| C2-09 | D6: fuori dalla v1: macro registrate, controllo remoto, Screenpipe | decisa | spec §2 D6 | 2026-10-27 |
| C2-10 | SECFIX-USE1 non attende più la revisione | decisa | coordinatore | 2026-10-27 |

Nota: l'intestazione della spec dice «bozza approvata a voce per sezioni (sez. 1-3); manca la revisione del testo scritto»: la decisione è presa, il testo non è ancora rivisto.

Aggiorna quando: le decisioni vengono registrate come DEC o la spec viene rivista.

---

# Parte D — Rischi e debito tecnico {#parte-d}

Fonte di verità: A8, B14, `docs/REQUISITI_MATRICE.md`, `NEXT.md`.

| ID | Rischio | Impatto | Fonte | Mitigazione proposta |
|---|---|---|---|---|
| R-01 | Roadmap non allineata al codice | Decisioni prese su uno stato falso | A8-01; gap 15 | Riallineare ROADMAP.json (E-F03) |
| R-02 | RAM bassa (circa 3 GB) e gate uccisi | Gate non conclusi, chiusure lente | LEZIONI 2026-10-24; coordinatore | Gate a stadi; GATERAM2; lock di `ram_trim` (E-F02) |
| R-03 | Merge manuale in pubblicazione | Passi umani, rischio di errore | coordinatore; PROCESSO §6 | CLOSEPUB1 (E-F01) |
| R-04 | MCP non chiuso; il processo figlio eredita l'ambiente | Superficie di attacco degli strumenti esterni | `NEXT.md`; MCP1FIX2 | MCP1b/c, revisione sicurezza, MCPPIN2 (E-A02) |
| R-05 | Contratto di autorizzazione incompleto, con più autonomia in arrivo (D1 del 2026-10-27) | Azioni con denaro o mutazioni non ri-validate | G-01 | SEC-AUTHCONTRACT1 (E-A01) |
| R-06 | Shell SYSTEM con guardia taint nel Broker (D3) | Un errore della guardia dà privilegi massimi | spec Broker/UIA §2 D3 | Revisione di sicurezza per ogni task Broker; test ostili (proposta) |
| R-07 | Stato solo in memoria (TRIFECTA2, richieste OPPLLM) | Perdita al riavvio, mappe che crescono | cloud-reports TRIFECTA2, OPPLLM1FIX1/2 | Persistenza ed eviction (E-A04) |
| R-08 | Ricevute di audit con formato ambiguo | Verifica di integrità debole | cloud-reports RECEIPT1 | Formato canonico (E-A05) |
| R-09 | Stream che sopravvivono a `token rotate` | Accesso residuo dopo la rotazione | `NEXT.md` | Chiudere gli stream (E-A03) |
| R-10 | Test a tempo fragili (FLAKE-LOAD) | Gate rossi falsi sotto carico | `NEXT.md` | Test deterministici (E-A10) |
| R-11 | Update non cablato, Velopack non provato su Windows | Nessun aggiornamento sicuro in produzione | cloud-reports TASK-033/033FIX | Cablaggio e test (E-A08) |
| R-12 | Android senza test e fermo dal 2026-10-08 | Regressioni invisibili | `android/`; git log | Test minimi allo sblocco (E-A11) |
| R-13 | Backup senza rotazione né ripristino verificato | Perdita di dati | gap 5 | BACKUP2 (E-A09) |
| R-14 | Voce e percezione provate solo con motori finti | Comportamento reale ignoto | 024; TASK-025 | TASK-023 e prove runtime (E-A11) |
| R-15 | Squadra multi-modello senza stato certo di SETUP-1 | Regole del processo che descrivono cose non attive | PROCESSO §13; B9-01 | Decidere o ritirare (E-F08) |

Aggiorna quando: nasce un rischio nuovo o ne cambia la mitigazione.

---

# Glossario {#glossario}

Fonte di verità: `docs/process/PROCESSO.md`, `CLAUDE.md`, `AGENTS.md`.

| Termine | Significato |
|---|---|
| ADR | Architecture Decision Record: decisione di architettura (esempi: ADR-065, ADR-077) |
| Assistente | Il prodotto: Ryzhuk Assistant, servizio locale per Windows |
| Bot | Script a zero token che fa il lavoro meccanico: Sentinella, Guardiano RAM, Lanciatore, Pulitore, Cassiere, Postino |
| Brief | Ordine di lavoro scritto per un agente; deve passare `lint-brief.ps1` con `BRIEF OK` |
| Broker (Command Broker) | Componente dell'assistente che esegue comandi solo con regole e sandbox; il Privileged Broker (AS-12) è la versione di sistema, ancora solo progettata |
| Cervello locale | Il modello Ollama che gestisce memoria, regole e routing (DEC-027) |
| Close-task | Script che chiude una task in una chiamata: gate, gitleaks, merge, push, pulizia |
| Cloud (run) | Sessione Claude Code in cloud che esegue una task pesante in RAM; produce un branch `task/<id>` e un rapporto |
| Coordinatore | Sessione Opus unica che parla con il proprietario e dirige i bot e gli agenti |
| DEC | Decisione numerata in `CHANGELOG-DECISIONS.md` (es. DEC-033) |
| DPAPI | Protezione dei segreti di Windows legata all'utente |
| Esecutore | Strumento esterno a cui il cervello locale delega (Claude Code, cloud) |
| Fabbrica | Tutto ciò che serve per costruire l'assistente: regole, agenti, skill, hook, script, bot, cloud |
| Fast | Stadio di `verify.ps1` che esegue i test senza quelli marcati Slow |
| Gate | Controllo finale: restore, build e test con warning come errori, tramite `scripts/verify.ps1` |
| Hook | Script che Claude Code esegue prima o dopo un'azione per bloccarla o controllarla |
| Lease | Blocco con scadenza sul tip verificato di un branch: serve a cancellare un branch solo se non è cambiato (`--force-with-lease`, PROCESSO §6) |
| Loopback | Indirizzo locale 127.0.0.1: il servizio non è raggiungibile da fuori |
| MCP | Model Context Protocol: protocollo per collegare strumenti esterni a un modello |
| `NEXT.md` | File con l'unica prossima task canonica (DEC-003) |
| Pannello | Pagina web `/assistant` dell'assistente |
| PR | Pull request di GitHub; in questo progetto è l'unico modo di entrare in `main` (ruleset `main-protetto`) |
| Rule of Two | Regola per cui una proposta rischiosa richiede due condizioni indipendenti prima di agire |
| `rz` | Demone Python del processo v2: unico scrittore di `STATO.json`, con moduli ancora in prova (PROCESSO §15) |
| Sandbox | Ambiente isolato (container) dove girano i controlli di codice non fidato |
| Slot cloud | Posto disponibile per un run cloud in parallelo; il massimo è 6 (PROCESSO §9) |
| Slow | Etichetta dei test lenti (git, processi, host reali, sicurezza) esclusi da `fast` |
| `STATO.json` | Stato della pipeline delle task; scritto solo da `stato.py` |
| Taint | Marca «contaminato» su dati che vengono da fonti non fidate |
| Tripwire | Prova che fa scattare un allarme se una regola viene aggirata |
| Worktree | Copia di lavoro separata dello stesso repository git, una per task, in `.claude/worktrees/<task>` |

Aggiorna quando: compare un termine usato senza spiegazione.

---

# Come si aggiorna {#z1}

Fonte di verità: `.claude/rules/docs.md`, DEC-024.

| ID | Regola | Fonte |
|---|---|---|
| Z1-01 | A ogni chiusura task, il coordinatore aggiorna: la riga dell'area in A6, i residui in A8, la voce in A9/A10, lo stato in A7, la riga in A2, il registro Z2 e il campo `commit` in testa | questo file |
| Z1-02 | Se cambiano processo, bot, script, hook, agenti, skill o cloud: aggiornare la sezione B corrispondente (B2-B13) e B14/B15 | questo file |
| Z1-03 | Se nasce una DEC: aggiungere la riga in C1 e aggiornare il conteggio | questo file |
| Z1-04 | Se cambia un rischio: aggiornare la Parte D | questo file |
| Z1-05 | Ogni settimana: revisione completa di tutte le sezioni, con rilettura di `CHANGELOG-DECISIONS.md`, `docs/ROADMAP.json`, `docs/process/PROCESSO.md` | questo file |
| Z1-06 | Conflitti: prevale `docs/ROADMAP.json` (DEC-024); si corregge questo file oppure si segnala che la roadmap va riallineata | DEC-024 |
| Z1-07 | Scrittura: ogni riga ha una fonte; «funziona» solo con codice e test; «verificato» solo con un comando osservato (comando, esito, data); «non trovato» se la fonte manca; modifiche mirate | `.claude/rules/docs.md` |
| Z1-08 | Per l'IA: non cambiare gli id delle sezioni né delle righe; le colonne di ogni tipo di tabella restano fisse (ID, cosa, stato, fonte, data); ogni sezione resta con «Fonte di verità» in testa e «Aggiorna quando» in fondo | questo file |
| Z1-09 | Non toccare i file di controllo (`NEXT.md`, `ROADMAP.json`) da questo file: li aggiorna il coordinatore con i propri strumenti | questo file |

Aggiorna quando: cambia il modo di lavorare o la struttura di questo documento.

## Registro aggiornamenti {#z2}

| Data | Modifica | Commit di riferimento |
|---|---|---|
| 2026-10-27, prima versione | Stesura iniziale (STATODOC1) | `9152100e` |
| 2026-10-27, seconda versione | Ristrutturato in Parte A (assistente), B (fabbrica), C (decisioni), D (rischi), glossario; aggiunte specifiche, funzionalità, tutte le DEC, fabbrica e proposte (STATODOC1) | `f6136738` |

Aggiorna quando: ogni modifica a questo file.
