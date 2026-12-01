# Inventario interno: spec esistenti e spec mancanti di Carlo (fonti del progetto)

Data: 2026-11-02 · Autore: ricercatore (sottoagente, sola lettura) · Metodo: `git ls-tree`/`git show` su 161 rami remoti, grep sui titoli e sulle intestazioni, letture strette. Nessun file sorgente modificato.

Legenda delle citazioni. `spec/<nome>` = `docs/superpowers/specs/<data>-<nome>-design.md` sul ramo indicato in Tabella A (per le 18 UMANO: `origin/task/UMANO-REV1`; le righe citate sono quelle del ramo remoto, vedi nota su divergenza in sezione 5). `RM` = `docs/ROADMAP.json` su `origin/main` (aggiornato `2026-10-31T13:12`, identico su 34 rami). `NEXT` = `NEXT.md` su `origin/main`. `AUD` = `docs/audits/SPEC-CODE-AUDIT-2026-10-30.md` su `origin/main`. `REP` = `.claude/worktrees/RICERCA-ASSISTENTI1/docs/research/reports/Assistenti migliori e lacune di Carlo.md`. `CAN07`, `RFC-0xx`, `NEXT10` = file in `C:\work\_volo\projects\ryzhukai.net\docs\` (`07_RYZHUK_ASSISTANT_SPEC.md`, `rfcs/RFC-0xx-*.md`, `10_NEXT_TASKS_FOR_CLINE.md`).

## 1. Quali spec esistono, su qualsiasi ramo (Tabella A)

### Takeaway
Esistono **42 spec `*-design.md`** distinte su tutti i rami (più 2 brief UMANO): solo **9 sono su `origin/main`**; le altre 33 vivono solo su rami `task/*-SPEC1` e `task/UMANO-REV1`. 14 sono approvate (in tutto o in parte), 2 attuate, il resto è bozza o «proposed». La mappa UMANO dice «21 spec esistenti» e il rapporto precedente «24»: entrambi i conteggi sono superati.

### Tabella A — Spec esistenti

| # | Nome | File (`docs/superpowers/specs/`) | Ramo (rappresentativo; n. rami) | Stato (intestazione, riga 3-6) | Data |
|---|---|---|---|---|---|
| 1 | Attività degli agenti (ATT) | 2026-10-13-agent-activity-design.md | origin/main (160) | bozza da approvare dal proprietario (TASK-006) | 2026-10-13 |
| 2 | Task approvati per agenti di codice | 2026-10-13-approved-coding-agent-tasks-design.md | origin/main (160) | bozza da approvare dal proprietario (TASK-003c) | 2026-10-13 |
| 3 | RAM Guard | 2026-10-16-ram-guard-design.md | origin/main (160) | approvato e implementato (RAMGUARD1 done) | 2026-10-16 |
| 4 | Processo v2 | 2026-10-22-processo-v2-design.md | origin/main (144) | **attuato** (`process_version: 2`) | 2026-10-22 |
| 5 | Broker UIA (UIA) | 2026-10-27-broker-uia-design.md | origin/main (117) | bozza approvata a voce per sezioni (1-3); testo da rivedere | 2026-10-27 |
| 6 | Pannello «Strumento» (PAN) | 2026-10-29-pannello-strumento-design.md | origin/main (98) | proposto (direzione visiva approvata 2026-10-29) — riga 6 | 2026-10-29 |
| 7 | Coordinatore (COO) | 2026-10-31-coordinatore-design.md | origin/main (35) | «written spec, awaiting owner review. No code yet» | 2026-10-31 |
| 8 | Identità (ID) | 2026-10-31-identita-design.md | origin/main (35) | «proposed», in attesa di revisione dell'owner | 2026-10-31 |
| 9 | Memoria P11 | 2026-10-31-memoria-design.md | origin/main (35) | «spec, waiting for owner review» | 2026-10-31 |
| 10 | Archivio memoria (ARC) | 2026-10-31-archivio-memoria-design.md | task/CASA-SPEC1 (1) | **approvata** 2026-10-31 (tranne 11.4) | 2026-10-31 |
| 11 | Memoria unica (MU) | 2026-10-31-memoria-unica-design.md | task/CASA-SPEC1 (1) | proposta; E1-E3 decisi dall'owner | 2026-10-31 |
| 12 | Registro azioni ed errori (REG) | 2026-10-31-registro-azioni-errori-design.md | task/CASA-SPEC1 (1) | **approvata** 2026-10-31 («Si a tutte») | 2026-10-31 |
| 13 | Continuità del corpo (CON) | 2026-11-01-continuita-corpo-design.md | task/CONTINUITA-SPEC1 (8) | **approvata** 2026-11-01 | 2026-11-01 |
| 14 | Mente di Carlo (MEN) | 2026-11-01-mente-carlo-design.md | task/MENTE-SPEC1 (9) | proposed: DM1-DM16 approvate in chat, testo da approvare | 2026-11-01 |
| 15 | Porta del cervello (CER) | 2026-11-01-porta-cervello-design.md | task/CERVELLO-SPEC1 (10; 3 versioni) | proposed: D1-D6 approvate in chat | 2026-11-01 |
| 16 | Rete di casa (RET) | 2026-11-01-rete-casa-design.md | task/RETE-SPEC1 (1) | proposed; D7-D8 decise 2026-11-02 | 2026-11-01 |
| 17 | Verifica owner e caveau (VER) | 2026-11-01-verifica-owner-design.md | task/CASA-SPEC1 (1) | **approvata** 2026-11-01 («A») | 2026-11-01 |
| 18 | Canali (CAN) | 2026-11-02-canali-design.md | task/CANALI-SPEC1 (1) | **approvata** 2026-11-02 | 2026-11-02 |
| 19 | Economia di Carlo (ECO) | 2026-11-02-economia-carlo-design.md | task/ECONOMIA-SPEC1 (1) | **approvata** 2026-11-02 | 2026-11-02 |
| 20 | Fiducia e rispetto (FID) | 2026-11-02-fiducia-rispetto-design.md | task/FIDUCIA-SPEC1 (6) | **approvata** 2026-11-02 («A») | 2026-11-02 |
| 21 | Obiettivi e autonomia (OBI) | 2026-11-02-obiettivi-autonomia-design.md | task/OBIETTIVI-SPEC1 (1) | **approvata** 2026-11-02 | 2026-11-02 |
| 22 | Strumenti e azioni (STR) | 2026-11-02-strumenti-azioni-design.md | task/STRUMENTI-SPEC1 (7) | **approvata** 2026-11-02 («A») | 2026-11-02 |
| 23 | Trasloco di Carlo (TRA) | 2026-11-02-trasloco-carlo-design.md | task/TRASLOCO-SPEC1 (1) | **approvata** 2026-11-02 | 2026-11-02 |
| 24 | Voce e percezione (VOC) | 2026-11-02-voce-percezione-design.md | task/VOCE-SPEC1 (1) | **approvata** 2026-11-02 | 2026-11-02 |
| 25 | Mappa capacità umane (MP) | 2026-11-02-mappa-capacita-umane-design.md | task/UMANO-REV1 (11) | bozza, da approvare | 2026-11-02 |
| 26 | Abitudini e procedure | 2026-11-02-abitudini-procedure-design.md | task/UMANO-REV1 (2) | bozza | 2026-11-02 |
| 27 | Attenzione | 2026-11-02-attenzione-design.md | task/UMANO-REV1 (2) | bozza | 2026-11-02 |
| 28 | Creatività | 2026-11-02-creativita-design.md | task/UMANO-REV1 (2) | bozza | 2026-11-02 |
| 29 | Cura del benessere (CUR) | 2026-11-02-cura-benessere-design.md | task/UMANO-REV1 (11) | bozza | 2026-11-02 |
| 30 | Episodi (EPI) | 2026-11-02-episodi-design.md | task/UMANO-REV1 (11) | bozza | 2026-11-02 |
| 31 | Equilibrio del rapporto (EQU) | 2026-11-02-equilibrio-rapporto-design.md | task/UMANO-REV1 (11) | bozza | 2026-11-02 |
| 32 | Gusto ed estetica | 2026-11-02-gusto-estetica-design.md | task/UMANO-REV1 (2) | bozza | 2026-11-02 |
| 33 | Oblio come salienza (OBL) | 2026-11-02-oblio-salienza-design.md | task/UMANO-REV1 (11) | bozza | 2026-11-02 |
| 34 | Presenza spontanea (PRE) | 2026-11-02-presenza-design.md | task/UMANO-REV1 (11) | bozza | 2026-11-02 |
| 35 | Prospezione | 2026-11-02-prospezione-design.md | task/UMANO-REV1 (2) | bozza | 2026-11-02 |
| 36 | Ragionamento morale | 2026-11-02-ragionamento-morale-design.md | task/UMANO-REV1 (2) | bozza | 2026-11-02 |
| 37 | Ricorrenze (RIC) | 2026-11-02-ricorrenze-design.md | task/UMANO-REV1 (11) | bozza | 2026-11-02 |
| 38 | Spazio e luoghi | 2026-11-02-spazio-luoghi-design.md | task/UMANO-REV1 (2) | bozza | 2026-11-02 |
| 39 | Specchio, metacognizione (SPE) | 2026-11-02-specchio-metacognizione-design.md | task/UMANO-REV1 (11) | bozza | 2026-11-02 |
| 40 | Stati interni (STA) | 2026-11-02-stati-interni-design.md | task/UMANO-REV1 (11) | bozza | 2026-11-02 |
| 41 | Teoria della mente dell'owner | 2026-11-02-teoria-mente-owner-design.md | task/UMANO-REV1 (2) | bozza | 2026-11-02 |
| 42 | Umorismo e gioco (UMO) | 2026-11-02-umorismo-design.md | task/UMANO-REV1 (11) | bozza | 2026-11-02 |
| b1 | Brief comune UMANO | docs/research/briefs/UMANO-comune.md | task/UMANO-REV1 (21) | attivo (input per 10 run cloud) | 2026-11-02 |
| b2 | Confini tra spec UMANO | docs/research/briefs/UMANO-confini.md | task/UMANO-REV1 (1) | attivo (input per UMANO-REV1) | 2026-11-02 |

`docs/design/` su main contiene solo il prototipo del pannello (`pannello-strumento/`, unico .md `fonts/PROVENIENZA.md`): nessuna spec di design aggiuntiva.

### Cited Findings
- 42 file `*-design.md` distinti e 2 brief trovati con `git ls-tree` su tutti i 161 rami remoti; 9 sono su `origin/main` (righe 1-9 della tabella) — `git ls-tree -r origin/<ramo> -- docs/superpowers/specs`.
- La mappa UMANO conta «21 spec esistenti», «conteggio mio, da confermare dal coordinatore» — spec/mappa-capacita-umane:35 e :272.
- Il rapporto precedente confronta «24 spec uniche» — REP:85.
- Piani di implementazione esistenti su tutti i rami: solo agent-activity, approved-coding-agent-tasks, ram-guard, processo-v2, broker-uia, pannello P1, coordinatore-fase1, identita-fase1, memoria-fase1 e verifica-owner P1-P5 — `git ls-tree docs/superpowers/plans` su tutti i rami.
- `NEXT.md` titola «specs approved 2026-10-31» per 046 coordinatore, 048 identità, P11 memoria — NEXT:1; ma le intestazioni di quelle tre spec dicono ancora «awaiting/waiting for owner review» — spec/coordinatore:3, spec/identita:3, spec/memoria:3 (origin/main). Contraddizione da sanare.

### Inferences
- Le 10 spec approvate il 2026-11-01/02 (ARC, REG, CON, VER, CAN, ECO, FID, OBI, STR, TRA, VOC) non hanno piano tranne VER: il collo di bottiglia dopo le spec è il piano, non la spec.
- Le 33 spec fuori da `main` non sono visibili a chi legge solo `main` (es. `scripts/status.ps1`, `DOCUMENTATION_INDEX.md`).

### Gaps
- Non ho letto `DOCUMENTATION_INDEX.md` per vedere se elenca le spec dei rami (da verificare).

## 2. Voci della ROADMAP senza spec

### Takeaway
`docs/ROADMAP.json` (aggiornato 2026-10-31, 85 task, 27 aperti) **non contiene nessun task per le 33 spec del 2026-10-31/11-02** (nessun ID STRUM/CAN/ECO/OBI/FID/VOC/TRA/UMANO su nessun ramo), anche se STR dichiara di aver messo «STRUM1…STRUM14 in `docs/ROADMAP.json` come proposte». Tra i task aperti, quasi tutti hanno una spec (pannello, RFC canoniche, P11, ID, COO); restano senza spec di repo PEER12WIRE1 e USE1.

### Cited Findings
- 27 task aperti: PEER12WIRE1, 023, USE1, 045, 046, 047, 048, MEMFORGET1, AUDIT2, SPECNOTES1, PANEL-P1…P17 — NEXT:10; RM:246, 266, 313, 354, 373-382, 391-407.
- PANEL-P1…P17 puntano alla spec del pannello — RM:389.
- STR: «Prossimi passi: STRUM1…STRUM14 in `docs/ROADMAP.json` come proposte» — spec/strumenti-azioni:315 (origin/task/STRUMENTI-SPEC1); il ROADMAP di quel ramo è ancora quello del 2026-10-31 senza ID STRUM (grep sugli ID su 4 rami).
- PEER12WIRE1 «envelope firmato 1.2 … revisione di sicurezza» — RM:246; progettato solo nel canone: RFC-022:15 (§3 Fabric comune, T-070) e NEXT10 (T-070, sezione «T-060…T-079»). Nessuna spec di repo (grep «peer 1.2|Fabric» solo in spec/identita come riuso di chiavi).
- USE1 «codice monouso (60 s) dà un cookie di sessione (HttpOnly, SameSite=Strict, 12 h)» — RM:313; grep «cookie|monouso» sulla spec del pannello: 0 risultati pertinenti.
- TASK-023 spike voce: coperto da spec/voce-percezione e RFC-021 — RM:266.
- AUDIT2 e SPECNOTES1 sono lavori di documentazione — RM:381-382 (nessuna spec necessaria).
- Nessuna voce DEC dopo DEC-040 nel registro decisioni, nonostante le approvazioni dell'owner del 2026-11-01/02 — CHANGELOG-DECISIONS.md:314-317 (origin/main e task/CASA-SPEC1, task/UMANO-REV1).

### Inferences
- Serve un riallineamento ROADMAP ↔ spec (fase/epica «Carlo» con i task di piano per ciascuna spec approvata), prima ancora di nuove spec.

### Gaps
- Non verificato se USE1 ha un piano o un brief fuori da `docs/superpowers` (da verificare in `~/.claude/tools/sessions/briefs/`).

## 3. Sezioni del canone (ryzhukai.net) senza spec nel repo

### Takeaway
Il canone è in gran parte già implementato (fasi 0-11) o è di Ryzhuk OS/sito. Restano senza spec di repo: Context Engine per le missioni (RFC-024/T-087), Evaluation Center e Observability (RFC-009 #5-#6), grafo persistente (RFC-008 §6), Fabric peer 1.2 (RFC-022 §3), installer completo/disinstallazione con export (RFC-020 §7), e parzialmente i moduli RFC-009 #9, #11, #14, #15 e RFC-033.

### Cited Findings
- Backlog prodotto dell'audit: «eval_type + /eval/* + 8 dataset (RFC-009); osservabilità span/OTLP/route /observability, /context/preview, /models/compare (RFC-009); grafo: 9 tipi nodo, 7 archi, store persistente (RFC-008); disinstallazione con export (RFC-020 R34); pannello: 66 requisiti MISS, 12 senza voce in roadmap» — AUD:43.
- RFC-009 gap: Evaluation (RFC-009:20), Observability (:21), Prompt & Policy Versioning (:24), Skill Marketplace (:26), Cost/Performance Optimizer (:29), Privacy & Retention Center (:30).
- RFC-024 Context Engine: mascheramento osservazioni + pulizia nativa Anthropic + LLMLingua-2, approvato nei principi 2026-09-28 — RFC-024:10-15; task T-085…T-089, T-087 «memoria di missione, Assistant» — NEXT10:764. Grep «Context Engine|LLMLingua|finestra di contesto» nelle 42 spec: solo il pannello (vista, non motore).
- RFC-020: «Installer, update atomico, recovery, safe mode, disinstallazione, export | no» — RFC-020:29, §7 a :84; TASK-033 chiuso «ridotto» — RM:340.
- RFC-033 (scoperta capacità e auto-miglioramento, «proposta, nessun codice») — RFC-033:10-15; coperto in parte da STR S7 (server MCP «ricercare, trovare, provare … installare») — spec/strumenti-azioni:51.
- RFC-008 punti aperti: `confirm_irreversible_external` e soglia ASR — RFC-008:238-241; il primo è GAP-S6 «decisione owner» — AUD:14.
- Gap di sicurezza senza spec: modi di presenza private/silent/focus salvati ma non applicati — AUD:15 (GAP-S7), NEXT:69 (TASK-022a); grep «presence_mode|PresenceMode» nelle 42 spec: 0. Emergenza non propagata a Ryzhuk OS — AUD:16 (GAP-S8).
- RFC di Ryzhuk OS/sito, fuori dal perimetro di Carlo: RFC-010, 023, 026, 027, 030, 031, 032 (0 citazioni nelle 42 spec; 0 occorrenze di «assistant» in RFC-027 e RFC-032).

### Inferences
- RFC-024 è il più costoso da lasciare senza spec: tocca token e costo di ogni missione (vedi regole owner sul consumo).

### Gaps
- GAP-S8 (emergenza verso Ryzhuk OS): non ho fatto grep mirato nelle spec CAN/STR per «emergency_stop» propagato; da verificare.

## 4. Lacune del rapporto precedente ancora senza spec

### Takeaway
Le 18 spec UMANO hanno chiuso gran parte delle righe «Umano» del rapporto (episodi, cura, crisi, umorismo, ricorrenze, oblio, stati, teoria della mente) e parte del lavoro su strada (ore di guida, scadenze, parcheggi). **Restano senza spec**: lavoro su strada parte 2 (eCMR/eFTI, pedaggi, carburante, paga, distacco), vita amministrativa italiana (SEND/PEC/IO/pagoPA/cassetto, acquisti e recesso, utenze/salute/assicurazioni/pensione), GDPR uso misto, identità sul web; più alcune estensioni di spec approvate (uscita dati, argomenti mancanti, prove continue, mandati AP2). Il rapporto sulla memoria è coperto da ARC/P11.

### Cited Findings
- Ore di guida Reg. 561/2006 e lettura `.ddd` ora in CUR D2-D3 — spec/cura-benessere:58-59; fatica D5 — :61.
- Scadenze patente/CQC/carta/visita/730 in RIC `DeadlineRegister` — spec/ricorrenze:9, :129; CUR delega a RIC — spec/cura-benessere:41.
- Parcheggio legato al tempo rimasto — spec/spazio-luoghi:53.
- Crisi verso 112 e Telefono Amico — spec/equilibrio-rapporto:85 (D10), :154.
- Grep nelle 42 spec, 0 risultati: «eCMR|eFTI», «pedagg|EETS», «AdBlue|carburant», «busta paga|CCNL», «pagoPA», «App IO», «cassetto», «backchannel|code-switching», «AgentAbstain|argomento mancante», «uso misto|esenzione domestica». «recesso|garanzi», «Web Bot Auth|KYA», «farmac|assicuraz|pension|utenz» danno solo falsi positivi (es. spec/fiducia-rispetto:120 «garanzie di terzi» sul Sybil).
- Righe del rapporto ancora aperte: REP:89 e :94 (lavoro su strada), :91 (casella PA), :95 (mandati AP2), :96 (trigger), :97 (chiedere o agire), :98 (prove continue), :99 (uscita dati), :100 (impegni), :101 (soste/paga), :106 (app del telefono), :108 (identità web), :109 (acquisti/recesso), :110 (utenze/casa/salute), :111 (GDPR uso misto), :112 (cabina Android Auto), :113 (voce full-duplex).
- Code-switching escluso dall'owner: «Solo in italiano e alcuni termini ok inglese» — REP:81.
- Memoria a lungo termine: «La spec `2026-10-31-memoria-design.md` … è già lo strato 4» — `reports/Memoria a lungo termine assistente.md`:55; fasi 0-3 a :63-72 coincidono con ARC (approvata).

### Inferences
- Il rapporto precedente va aggiornato: molte righe «nessuna» sono ora coperte dalle spec UMANO (bozze), ma le sue proposte «sezione X in identità» sono diventate spec proprie.

### Gaps
- Non ho riletto le spec UMANO per intero: «coperto» qui vuol dire «la spec ha una decisione esplicita», non verificato riga per riga.

## 5. Punti aperti e «spec separata» nelle fonti interne (Tabella B e sovrapposizioni)

### Takeaway
Le spec stesse rimandano a 4 spec future esplicite (redazione d'emergenza, FSRS per l'owner, benessere del modello, calcolo numerico esatto/intenzioni legate a eventi). NEXT, AI-HANDOFF (ultima sezione DOCSYNC6) e `docs/process` non contengono richieste di spec nuove; il debito lì è di stato (ROADMAP, DEC).

### Cited Findings
- «la procedura richiede una spec propria approvata» (redazione d'emergenza) — spec/archivio-memoria:355, :412.
- FSRS per gli obiettivi di studio dell'owner «in una spec a parte» (previsione A 0,75) — spec/oblio-salienza:251.
- Benessere del modello: opzione «sì, una spec separata» (previsione A = no, 0,70) — spec/stati-interni:299.
- «Riga 31: chi progetta il calcolo esatto deterministico (oggi nessuna spec). Riga 6: intenzioni legate a un evento» — spec/mappa-capacita-umane:274; righe matrice :120, :145.
- Riferimento superato: CREATIVITÀ dice PROSPEZIONE «spec non scritta» — spec/creativita:50, ma la spec esiste (Tabella A #35).
- AI-HANDOFF ultima sezione (DOCSYNC6, 2026-10-31): solo stato dei merge, nessun punto su spec — docs/AI-HANDOFF.md:17-27.
- `docs/process`: nessuna menzione di «spec da scrivere/futura spec» (grep su tutti i .md di `docs/process` su origin/main).

### Tabella B — Spec mancanti (fonti interne)

Priorità: **alta** = owner reale/sicurezza/denaro o blocca altre spec; **media** = valore chiaro, non bloccante; **bassa** = estensione o condizionata a una risposta dell'owner. «Est.» = meglio come estensione di una spec esistente che come spec nuova.

| # | Nome proposto | Cosa coprirebbe | Fonte (file:riga) | Perché serve | Priorità (motivo) | Dipendenze |
|---|---|---|---|---|---|---|
| B1 | Lavoro su strada (documenti, pedaggi, carburante) | eCMR/eFTI, pedaggi EETS, carburante e AdBlue, percorso mezzi pesanti, documenti di cabina 28 giorni, stima sanzioni | REP:89, :94; grep 0 nelle 42 spec | è il mestiere dell'owner; CUR/SPAZIO coprono solo ore, fatica, soste | alta (eCMR obbligatoria dal 9/7/2027 secondo REP:94; dominio principale dell'owner) | CUR D2-D3, SPAZIO D5, RIC `DeadlineRegister`, CAN D12/FR-15 (guida) |
| B2 | Paga, CCNL e distacco | controllo busta paga, CCNL, trasferte, verifica del distacco su IMI | REP:101; grep «busta paga|CCNL» 0 | soldi dell'owner, nessuna copertura | media (valore alto, ma dati e regole da verificare) | B1, CUR (ore guidate), caveau VER §8.1 |
| B3 | Vita amministrativa italiana: casella PA | SEND, PEC, App IO, cassetto fiscale e 730, pagoPA come scadenze e azioni | REP:91; grep «pagoPA|App IO|cassetto» 0 | scadenze legali reali; MU legge solo IMAP e notifiche | alta (scadenze con sanzioni; P1 nel rapporto) | MU-109/114/140/141 (CASA), RIC (scadenze, 730 a spec/ricorrenze:9), STR (azioni), VER (identità SPID: da verificare) |
| B4 | Vita amministrativa italiana: acquisti e recesso | registro acquisti, garanzie, recesso (pulsante dal 19/6/2026) | REP:109; grep 0 pertinenti | ECO copre solo le spese di Carlo | bassa (P3 nel rapporto) | ECO `SubscriptionBook`, FID §5, B3 |
| B5 | Vita amministrativa italiana: casa, salute, assicurazioni, pensione | utenze, farmaci, assicurazioni, pensione | REP:110; grep 0 pertinenti | nessuna spec | bassa (P3, dati sensibili da caveau) | B3, CUR, caveau C11 (UMANO-confini:27) |
| B6 | GDPR uso misto professionale | perdita dell'esenzione domestica quando Carlo serve anche il lavoro; informativa | REP:111; grep «uso misto|esenzione domestica» 0 (L. 132/2025 citata solo per trasparenza) | rischio legale se B1/B2 partono | media (precondizione legale di B1) | FID FID9/FP7, ECO-D14 e §7, B1 |
| B7 | Identità di Carlo sul web | Web Bot Auth, Cloudflare Verified bots, KYA | REP:108; grep 0 | Carlo naviga e compra (STR §8.1, ECO) senza identità verificabile | bassa (P3) | ID (IDENT5B Agent Card), RET, STR §8 |
| B8 | Redazione d'emergenza | procedura owner-only per oscurare dati nell'archivio integrale | spec/archivio-memoria:355, :412 | ARC la rimanda esplicitamente a «spec propria approvata» | media (privacy; solo fondamenta implementate) | ARC, VER (prova d'identità), caveau |
| B9 | Calcolo esatto deterministico | numeri, importi, ore calcolati in codice e non dal modello | spec/mappa-capacita-umane:145, :274 | «oggi nessuna spec»; CUR lo fa solo per le ore (spec/cura-benessere:58) | media (soldi e ore dipendono da numeri giusti) | STR (strumento di calcolo), SPE D6, ECO |
| B10 | Intenzioni legate a un evento (memoria prospettica) | «quando succede X ricordami Y», trigger da evento | spec/mappa-capacita-umane:120, :274; REP:96 | RIC copre il tempo, SPAZIO il luogo, l'evento no | media | RIC D4/D6, OBI D1/D4/FR-8, PRE (momento) |
| B11 | Context Engine delle missioni | mascheramento osservazioni, pulizia nativa, LLMLingua-2, stato di missione | RFC-024:10-15; NEXT10:764 (T-085…T-089) | costo token di ogni missione; nessuna spec di repo | media-alta (costo e troncamento silenzioso nei modelli locali, RFC-024:10) | CER (router), MEN (lavagna), PAN P17 (vista, RM:407) |
| B12 | Valutazione e qualità | eval per tipo (RAG, tool, memoria, voce, autonomia), dataset interni | AUD:43; RFC-009:20 | CER PC-12 e TRA D7 valutano solo il cambio di modello (REP:98) | media | CER §4 PC-11/PC-12, TRA D7, SPE |
| B13 | Osservabilità AI | span/OTLP, `/observability`, `/context/preview`, `/models/compare` | AUD:43; RFC-009:21 | nessuna spec; il pannello mostra ma non definisce i dati | media | PAN (P6, P17), ATT (agent-activity) |
| B14 | Fabric peer 1.2 sul filo | envelope firmato 1.2 Assistant ↔ Ryzhuk OS | RM:246; RFC-022:15 | task aperto con revisione di sicurezza, spec solo nel canone | media (sicurezza; può bastare il canone, da decidere) | ID (chiavi Ed25519, spec/identita:115) |
| B15 | Pannello in un clic (sessione) | scambio codice monouso → cookie di sessione loopback | RM:313; grep spec pannello 0 | credenziali del pannello senza spec di design | media (sicurezza; da verificare se basta il brief) | PAN, VER |
| B16 | Modi di presenza applicati | private/silent/focus che fermano voce, percezione, cloud | AUD:15 (GAP-S7); NEXT:69 | gap MEDIUM di sicurezza, grep 0 nelle spec | media (MEDIUM nell'audit) | VOC, CAN (modalità guida), PRE (`StopPolicy`) |
| B17 | Installazione completa | update atomico, recovery, safe mode, disinstallazione con export | RFC-020:29, :84; AUD:43; RM:340 | TASK-033 chiuso ridotto | bassa (owner-only, NEXT:53) | CON (continuità), TRA (export) |
| B18 | Grafo persistente | 9 tipi di nodo, 7 archi, store persistente | AUD:43; RFC-008:151 | PAN mostra il grafo, nessuna spec del modello dati di repo | bassa | PAN P6, MU (grafo memoria) |
| B19 | Uscita dei dati (Est. STR) | requisito ST-S13: ricontrollo domini, blocco immagini markdown e DNS in uscita | REP:99; «immagini markdown» solo in ARC (ingresso) | esfiltrazione (casi ForcedLeak/EchoLeak in REP:99) | media (sicurezza) | STR §2, §7; CAN `EgressSanitizer` |
| B20 | Argomento mancante (Est. STR) | «chiedi o astieniti», mai inventare un argomento | REP:97; grep 0 | errori silenziosi nelle azioni | bassa (sforzo S) | STR §4, §6.6 |
| B21 | Prove continue (Est. CER) | suite di regressione permanente con scenari realistici | REP:98 | oggi solo al cambio di modello | media | CER §4, TRA D7, ID §5.10 |
| B22 | Mandati AP2 v0.2 (Est. VER/ECO) | riallineare il formato dei mandati di pagamento | REP:95; spec/economia-carlo:87 | formato superato, denaro | media (correzione, non spec nuova) | VER §9.3, ECO §3, §5 |
| B23 | Impegni da mail e messaggi (Est. FID) | estrazione di promesse e debiti, con solleciti | REP:100; spec/fiducia-rispetto:205; spec/ricorrenze:51 | il fascicolo ha il campo ma non l'estrazione | media | FID §13, RIC, MU-109 |
| B24 | Cabina e Android Auto (Est. VOC/CAN) | voce legata allo stato del tachigrafo, Android Auto, offline | REP:112; spec/canali:119; spec/cura-benessere:249 (CURA7) | parziale | bassa (P3) | CAN FR-15, VOC D10, CUR |
| B25 | Voce full-duplex (Est. VOC) | backchannel e prosodia (code-switching escluso, REP:81) | REP:113; grep «backchannel» 0 | parziale (VOC9 in fase 3) | bassa | VOC D1, VOC9 |
| B26 | App del telefono (Est. STR) | agente GUI su app qualsiasi (IO, banca) | REP:106 | «quasi coperta» | bassa | STR §8.1-§8.6, UIA, VOC D8 |
| B27 | FSRS per l'owner | ripasso spaziato per ciò che l'owner studia | spec/oblio-salienza:251 | rimandata «a parte» | bassa (condizionata a FP3) | OBL, RIC, CUR |
| B28 | Benessere del modello | oltre il limite di durata del blocco | spec/stati-interni:299 | solo se l'owner sceglie B | bassa (previsione A = nessuna spec) | STA D8-D9 |
| B29 | Moduli RFC-009 residui | versioni di prompt/policy (#9), skill (#11), ottimizzatore costi (#14), centro privacy e retention (#15) | RFC-009:24, :26, :29, :30 | oggi sparsi o assenti | bassa (in parte coperti da CER, ABITUDINI, ECO, MU/OBL: da verificare) | CER, ABITUDINI, ECO, MU, OBL |

### Sovrapposizioni e duplicati tra spec esistenti
- **Memoria in cinque spec**: P11 `memoria` (main), MU `memoria-unica` (CASA, 91 KB), ARC `archivio-memoria` (CASA), EPI `episodi`, OBL `oblio-salienza`. I confini C2, C3, C14 ne risolvono una parte — `docs/research/briefs/UMANO-confini.md`:18-19, :30; il rapporto sulla memoria pone P11 come «strato 4» sopra ARC — `reports/Memoria a lungo termine assistente.md`:55.
- **Scadenze in tre posti**: MU-140 (REP:90), RIC `DeadlineRegister` (spec/ricorrenze:129), CUR che delega a RIC (spec/cura-benessere:41).
- **Mandati di pagamento doppi**: VER §9.3 e ECO `MandateStore`, entrambi in formato AP2 superato — REP:95; spec/economia-carlo:87.
- **Modello dell'owner**: FID §13 `EntityDossier` con previsioni (spec/fiducia-rispetto:205), TEORIA-MENTE (mappa riga 32, spec/mappa-capacita-umane:146), GUSTO, TRA D7(C) e «registro delle previsioni» (spec/trasloco-carlo:36).
- **Routine e procedure**: OBI D7 e ABITUDINI — confine scritto in spec/mappa-capacita-umane:173.
- **Budget dei messaggi spontanei e dell'attenzione**: PRE C5, ATTENZIONE, STR §6.6, CAN digest — UMANO-confini:21; spec/mappa-capacita-umane:123.
- **Errori**: REG, SPE `IncidentLog`, ID `ErrorEntry` — risolto da C1 (UMANO-confini:17).
- **Benessere e crisi**: CUR, EQU D10 (spec/equilibrio-rapporto:85), ID §5.10 sentinelle, STA.
- **Spostare Carlo**: CON `continuita-corpo`, TRA `trasloco-carlo`, CER `porta-cervello` — spec/trasloco-carlo:36, :42.
- **Lavagna e spazio globale**: MEN MC-01 e ATTENZIONE — spec/mappa-capacita-umane:125.
- **Versioni divergenti**: 14 spec UMANO nel worktree locale `.claude/worktrees/UMANO-REV1` hanno modifiche non committate rispetto a `origin/task/UMANO-REV1` (es. attenzione 330 righe in locale contro 285 sul remoto; teoria-mente 311 contro 289); `porta-cervello` ha 3 versioni sui rami, le 11 UMANO comuni 2 versioni (ramo della spec contro UMANO-REV1) — `git hash-object` contro `git rev-parse`.

### Inferences
- Le spec nuove con più valore per l'owner reale sono B1, B3 e B11; B19, B16 e B15 sono le più urgenti per la sicurezza.
- Prima di B1-B6 conviene una spec ombrello «Vita dell'owner in Italia» o due spec («Lavoro su strada», «Vita amministrativa italiana»), come propone REP:89-91.

### Gaps
- Le righe delle spec UMANO citate sono quelle del ramo remoto; nel worktree locale (in revisione) possono essere spostate di alcune righe (es. OBL FP3 a :255 in locale, STA FP4 a :300).
- Non ho letto `docs/superpowers/specs` delle bozze UMANO per intero: possibili coperture parziali non viste per B9, B10 e B29 (da verificare).
