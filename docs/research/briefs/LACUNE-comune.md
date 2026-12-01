# Brief comune — spec mancanti della serie LACUNE

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | attivo, rev. 1.7.1 (input per i run cloud della serie LACUNE) | Carlo (coordinatore) |

Richiesta dell'owner, 2026-11-02: «Voglio che facciamo tutte le 68 spec che mancano», sul rapporto
`docs/research/reports/Lacune di Carlo spec mancanti.md` (rev. 2). Le 68 righe sono 64 spec (questa tabella)
e 4 lavori d'ordine: #72 = `LACUNE-confini.md`, #73 un run di consolidamento, #70 dieci piani, #71 allineamento finale.
Ogni run scrive **una** spec. Questo file e `LACUNE-confini.md` valgono per tutte; il brief del run aggiunge solo il suo.

## Le 64 spec

File: `docs/superpowers/specs/2026-11-02-<slug>-design.md`. Task: `<NOME>-SPEC1`. Prefisso dei requisiti `XXX-01`,
decisioni `XXX-D1`, sicurezza `XXX-S1`, punti per l'owner `XXX-Q1`. Le decisioni dell'owner sono `OD1`-`OD13` (L28). «Madre» = spec che l'estensione cita (L27).

| W | # | NOME | Prefisso | slug | Madre / nota |
|---|---|---|---|---|---|
| 1 | 1 | TACHIGRAFO-56 | TAC | tachigrafo-56 | CUR D2-D3 |
| 1 | 2 | MODALITA-GUIDA | GUI | modalita-guida | CAN D12/FR-15, VOC; ex #47 modi di presenza; OD5 |
| 1 | 74 | DIVIETI-CIRCOLAZIONE | DIV | divieti-circolazione | nuova |
| 1 | 57 | CONOSCENZA-DOMINIO | DOM | conoscenza-dominio | nuova; ex #64 playbook (L33) |
| 1 | 58 | CALCOLO | CAL | calcolo-esatto | nuova; MEN MC-07 resta |
| 1 | 8 | CASELLA-PA | CPA | casella-pa | nuova; OD2 |
| 1 | 15 | MANDATO-SPESA | MAN | mandato-spesa | VER §9.3, ECO MandateStore |
| 1 | 25 | DATI-TERZI | DTZ | dati-terzi | nuova; OD3 |
| 1 | 30 | STOP-REMOTO-E-REVOCA | STP | stop-remoto-revoca | CON C5; ex #41 runbook; registro L32 |
| 1 | 37 | CONTEXT-ENGINE | CTX | context-engine | nuova |
| 2 | 3 | MULTE-ESTERE | MUL | multe-estere | nuova |
| 2 | 24 | SENSORI-CABINA | SEN | sensori-cabina | nuova; OD13 |
| 2 | 17 | SORVEGLIANZA-SANITARIA | SAN | sorveglianza-sanitaria | nuova |
| 2 | 18 | PROTOCOLLO-CRISI | CRI | protocollo-crisi | EQU D10, FP3; OD6 |
| 2 | 22 | TRASPARENZA-TERZI | TRZ | trasparenza-terzi | nuova |
| 2 | 23 | ANTI-MANIPOLAZIONE | AMA | anti-manipolazione | nuova |
| 2 | 26 | CONSERVAZIONE-TERZI | CTZ | conservazione-terzi | P11 D6, ARC; OD1 |
| 2 | 34 | SEC-MODELLI | SMO | sec-modelli | CER PC-10, PC-S5 |
| 2 | 35 | SEC-MCP | SMC | sec-mcp | STR S7 |
| 3 | 9 | SOGGIORNO | SOG | soggiorno | nuova; spenta di default (OD4) |
| 3 | 4 | DOCUMENTI-TRASPORTO | DOC | documenti-trasporto | nuova |
| 3 | 5 | PEDAGGI-CARBURANTE | PED | pedaggi-carburante | nuova |
| 3 | 6 | VIAGGIO-FRONTIERE | FRO | viaggio-frontiere | nuova; proprietario di L31 |
| 3 | 7 | PAGA-CCNL-DISTACCO | PAG | paga-ccnl-distacco | nuova; OD3 |
| 3 | 10 | PATENTE-ESTERA | PAT | patente-estera | nuova; spenta di default (OD4) |
| 3 | 11 | AIUTO-LEGALE | LEG | aiuto-legale | nuova |
| 3 | 12 | EMERGENZA-ESTERO | EME | emergenza-estero | nuova |
| 3 | 16 | RIMESSE | RIM | rimesse | nuova |
| 3 | 19 | EQUILIBRIO-ESTESO | EQX | equilibrio-esteso | EQU (ex #19, #20, #63) |
| 4 | 28 | DATI-LAVORO | LAV | dati-lavoro | nuova; OD3 |
| 4 | 29 | EREDITA-DIGITALE | ERE | eredita-digitale | nuova; OD7 |
| 4 | 31 | EVAL-GATE | EVA | eval-gate | CER PC-12 |
| 4 | 36 | SEC-SEGRETI-BROKER | SSB | sec-segreti-broker | ECO-D4, STR ST-S2 |
| 4 | 38 | OBS-TRACCE | OBS | obs-tracce | nuova |
| 4 | 39 | AGGIORNAMENTI-FIRMATI | AGG | aggiornamenti-firmati | nuova |
| 4 | 42 | SELF-CANARY | SCN | self-canary | nuova; dipende da EVA |
| 4 | 43 | USCITA-DATI | USC | uscita-dati | STR ST-S13 |
| 4 | 44 | OWNER-EXPORT-RAPPORTO | EXP | owner-export-rapporto | nuova |
| 4 | 45 | IMPEGNI-DA-MAIL | IMP | impegni-da-mail | FID §13 |
| 5 | 46 | CANALE-SYNC | SYN | canale-sync | nuova |
| 5 | 48 | FABRIC-PEER-1.2 | FAB | fabric-peer-12 | nuova; prima di PEER12WIRE1 (OD12) |
| 5 | 49 | PANNELLO-UN-CLIC | CLK | pannello-un-clic | nuova |
| 5 | 59 | NEGOZIAZIONE | NEG | negoziazione | nuova |
| 5 | 60 | INSEGNARE | INS | insegnare | nuova |
| 5 | 61 | SAGGEZZA | SAG | saggezza | nuova e completa (OD8) |
| 5 | 13 | ACQUISTI-RECESSO | ACQ | acquisti-recesso | nuova |
| 5 | 14 | CASA-FAMIGLIA-PREVIDENZA | CFP | casa-famiglia-previdenza | nuova |
| 5 | 21 | FARMACI-GUIDA | FAR | farmaci-guida | CUR |
| 5 | 27 | RETE-TERZI | TRT | rete-terzi | RET (RC-16, RC-23, RC-25, RET D8); ex #27 RETE-CASA, residuo terzi |
| 6 | 32 | RESIL-BACKUP | RBK | resil-backup | CON C7, CC-S9 |
| 6 | 33 | RESIL-FAILOVER | RFO | resil-failover | CER PC-06, PC-18, PC-19 |
| 6 | 50 | CANALE-VOCE-LOCALE | VCL | canale-voce-locale | VOC VOC9 |
| 6 | 51 | IDENTITA-WEB | IDW | identita-web | nuova |
| 6 | 52 | APP-TELEFONO | APP | app-telefono | STR §8 |
| 6 | 53 | ARGOMENTO-MANCANTE | ARG | argomento-mancante | STR §4 |
| 6 | 54 | INSTALLAZIONE-COMPLETA | INC | installazione-completa | nuova |
| 6 | 55 | GRAFO-PERSISTENTE | GRF | grafo-persistente | nuova; indice su P11 (L23) |
| 6 | 56 | MODULI-RFC009-RESIDUI | MRF | moduli-rfc009-residui | nuova |
| 6 | 62 | INTENZIONI-EVENTO | INT | intenzioni-evento | RIC, accanto a SPZ C22 |
| 7 | 65 | IDENTITA-NARRATIVA | NAR | identita-narrativa | ID, EPI |
| 7 | 66 | NOIA | NOI | noia | STA, OBI D8 |
| 7 | 67 | FSRS-OWNER | FSR | fsrs-owner | OBL; OD10 |
| 7 | 68 | STATO-MODELLO | BEM | stato-modello | STA; ex #68 BENESSERE-MODELLO; ora media (OD9) |
| 7 | 69 | SUONI-AMBIENTE | SUO | suoni-ambiente | nuova; fase 2 dichiarata (OD11) |

Sigle delle spec esistenti: quelle della legenda del rapporto (CUR, CAN, VOC, VER, ECO, EQU, ARC, P11, MU, MEN, COO,
RET, STR, FID, RIC, STA, OBI, OBL, REG, SPE, SPZ, ID, EPI, TRA, CON, CER) più PRE presenza, MOR ragionamento morale.

## Fonti (strette: grep e intervalli, mai file interi sopra 30 KB)

- Il rapporto: la riga della propria spec, le sezioni «Decisioni per l'owner» e «Da verificare». Dove la riga
  contraddice OD1-OD13 o L1-L39 vale il confine (es. SPID/CIE: OD2; sensori: OD13): segnalalo nel rapporto finale.
- RFC-008/009/020/022/024 e NEXT10 stanno fuori dal repo (`C:\work\_volo\...`): il run usa ciò che ne dice il
  rapporto e scrive «RFC non letta» in §10.
- Note di ricerca: `docs/research/research_notes/Lacune di Carlo spec mancanti/` (`ambiti_vita.md`,
  `capacita_cognitive.md`, `infrastruttura.md`, `inventario_interno.md`, `norme_etica.md`).
- Le 18 spec UMANO sono già sulla base (`docs/superpowers/specs/2026-11-02-*`), con `UMANO-confini.md` (righe C1-C26).
- Spec sorelle sui rami remoti, con `git show origin/task/<RAMO>:docs/superpowers/specs/<file>` più grep:
  CASA-SPEC1 (`2026-10-31-memoria-design.md`, `2026-10-31-archivio-memoria-design.md`, `2026-10-31-identita-design.md`,
  `2026-10-31-registro-azioni-errori-design.md`, `2026-11-01-verifica-owner-design.md`), CANALI-SPEC1, CERVELLO-SPEC1,
  CONTINUITA-SPEC1, ECONOMIA-SPEC1, FIDUCIA-SPEC1, MENTE-SPEC1, OBIETTIVI-SPEC1, RETE-SPEC1, STRUMENTI-SPEC1,
  TRASLOCO-SPEC1, VOCE-SPEC1 (nome del file: `git ls-tree --name-only origin/task/<RAMO> docs/superpowers/specs/`).
- Codice: `powershell -NoProfile -File scripts/ref.ps1 <Simbolo>` prima di dire che qualcosa esiste o manca.
  Spec, RFC e vecchi piani sono progetto, non prova di implementazione.

## Struttura obbligatoria (come le spec UMANO)

Titolo `# <NOME> — <argomento in italiano>`; tabella Data/Stato/Autore (Stato «bozza, da approvare dall'owner»);
«Rapporti con codice e spec esistenti» (riuso e non-duplicati, con sezione o ID della sorella, riga Lnn dei confini);
1 Decisioni; 2 Requisiti numerati col prefisso; 3 Pezzi (tipi e interfacce C#, nomi in inglese); 4 Flusso; 5 Difese;
6 Errori; 7 Test (nomi, in `tests/Ryzhuk.Assistant.Tests/<Area>/`); 8 Rischi noti; 9 Fasi (la fase 1 dichiarata come
fase 1); 10 Da verificare prima del piano; 11 Punti aperti per l'owner (A/B scritte per intero + risposta prevista
con p); 12 Approvazione (vuota); Storico datato, voce più vecchia per prima. Italiano, identificatori in inglese.
**Massimo 30720 byte.** Le fonti stanno in `### Fonti` in fondo a §10, oppure in `## Fonti` fra §12 e lo Storico.
Requisiti, S, Q, D e punti di §10 numerati in ordine e senza buchi; ogni nome di test compare una sola volta in §7.

## Vincoli per tutte

1. **Avanguardia**: stato dell'arte 2024-2026 con fonti primarie (norme UE/IT, documentazione ufficiale, paper);
   la soluzione semplice solo come fase 1 dichiarata. Almeno 3 fonti 2024-2026 legate a un ID (R07, CEX-09, WARN; decisione 25).
2. **Norme**: dire «rischia» e citare le eccezioni; una regola non verificata va in §10, mai come fatto. Valori legali
   (soglie, importi, giorni) mai scritti nel codice: vanno nel corpus DOM (L3). Per ogni norma dire se si applica a
   Carlo (uso personale dell'owner, non alto rischio, non immesso sul mercato): se no, «buona pratica», e se il
   prodotto venisse distribuito «rischia», da verificare in §10. AI Act: l'art. 2(10) esenta solo gli obblighi del
   deployer persona fisica; chi mette in servizio per uso proprio (art. 3(11)) resta fornitore per gli artt. 5 e 50(1)-(2),
   quindi verso i terzi «rischia» anche in uso personale; verso l'owner l'art. 50(1) non serve quando è ovvio, e la
   dichiarazione resta buona pratica. La giurisdizione la sceglie la `CompetenceRule` DOM della voce (L3);
   `ITripContext.Current.CurrentCountry` (L31) dà solo il territorio del fatto; con `Current` nullo la spec scrive il proprio ripiego prudente.
3. **Legge**: AI Act art. 50 e art. 5, L. 132/2025, GDPR; Codice della strada sul telefono alla guida (L29).
4. **Onestà sugli analoghi**: nessuna coscienza o emozione provata dichiarata; stati = analoghi funzionali misurabili.
5. **Indipendenza dal modello**: regole, memoria e dati nel prodotto, dietro interfacce; il modello si sostituisce.
6. **Niente duplicati**: il proprietario di ogni pezzo condiviso è in `LACUNE-confini.md` (L1-L39, con le firme minime delle interfacce) e in
   `UMANO-confini.md` (C1-C26). Un'estensione non ridefinisce le interfacce della madre: le modifiche necessarie
   alla madre vanno in §10.
7. **Autonomia** (C25): nessuna zona «chiede sempre»; si cresce con la fiducia (FID).
8. **Dati sensibili** solo nel caveau (C11). Il nome del datore di lavoro dell'owner non compare mai: si scrive
   «dipendente a tempo indeterminato» (OD3).
9. **Messaggi all'owner**: ognuno nomina un Kind di L24 con il suo `Access` (C19), oppure è un `SafetyAlert` L35 a
   testo fisso; con il mezzo in marcia vale `IDrivingState.AllowsChannel` (L1), e lo stato sconosciuto vale `Driving`.
   L'`Access` è il più alto dei suoi input. La corsia L35 porta solo testo fisso informativo: domande, proposte e
   approvazioni passano da PRE o dalla conversazione e, in marcia, si rimandano (OD5). Ogni testo per un terzo
   comincia dalla frase di `DisclosurePolicy.For(...)` di TRZ (L12): intera al primo messaggio e a intervallo
   scaduto, altrimenti la forma breve («Carlo, assistente AI di …:»), sempre in apertura, mai solo in firma.
10. **Decisioni dell'owner OD1-OD13** (L28) sono prese: si applicano, non si riaprono in §11.
11. **Solo documenti**: non toccare `src/`, `tests/`, `docs/process/`, `CHANGELOG-DECISIONS.md`, ROADMAP,
    `docs/DOCUMENTATION_INDEX.md` (64 run sullo stesso file = conflitti): la riga d'indice proposta va nel rapporto
    finale e la inserisce il coordinatore.

## Istruzioni operative del run

- Ramo `task/<NOME>-SPEC1` dalla base del brief; commit e push solo lì. Niente PR, merge o `close-task`: chiude il
  coordinatore. Mai avviare o rilanciare GitHub Actions (DEC-033).
- Misura con `wc -c <spec>`: massimo 30720. Se non ci sta, i dettagli vanno in §9 (fase 2) o in §10, mai un allegato o un secondo file della stessa spec; se §9/§10 non bastano, due spec complete gemelle, ognuna con §7, §11, Fonti e Storico propri, collegate per ID con una riga «Spec gemella» (2026-11-03, AES; decisione 20 di `LACUNE-decisioni-rev17.md`): stesso prefisso, una sola riga nella tabella delle 64 spec, ID unici fra le due gemelle, rimandi nella forma «AES-nn (spec banco)».
- Un pezzo condiviso che manca nei confini: proponilo in §10 e nel rapporto, non definirlo in §3.
- **Controllo meccanico prima di ogni commit**: `python -I scripts/lint-spec.py <spec> --base <SHA della base>
  --owns <righe Lnn tue> --uses <righe Lnn che leggi>` stampa `SPEC OK` (le righe sono nel brief). Ogni `WARN` si
  controlla: una decisione dell'owner si scrive `OD<n>`, una della madre `<SIGLA> D<n>`.
- **Autocritica prima del rapporto**, con il metro del critico che giudica dopo: (a) richiesta della riga coperta;
  (b) ogni riga Lnn tua definita con la firma minima completa, ogni riga che leggi usata col suo nome; (c) coerenza
  con le sorelle che leggono le stesse interfacce; (d) norme con «rischia» e fonti 2024-2026 primarie, legate a una
  decisione; (e) avanguardia, la soluzione da manuale solo come fase 1; (f) §11 con A/B per esteso e p, nessuna OD
  riaperta; (g) nessun dato sensibile. Ogni punto non soddisfatto si corregge prima del commit, non si segnala.

## Rapporto finale (massimo 15 righe)

FATTO / RESTA; percorso e SHA; byte della spec; riga d'indice proposta; 3 decisioni principali; punti §11; fonti esterne (titolo + anno);
conflitti con i confini o con le sorelle (riga Lnn o Cnn).

## Storico

- 2026-11-02 — creato dal coordinatore per la serie LACUNE (64 spec in 7 ondate), con le decisioni D1-D13 dell'owner.
- 2026-11-02 — rev. 1 dopo il critico fresco: decisioni dell'owner OD1-OD13, nomi RETE-TERZI e STATO-MODELLO,
  confini L1-L35, istruzioni operative, riga d'indice al coordinatore, fonti che contraddicono i confini.
- 2026-11-02 — rev. 1.2 dopo il critico del gruppo 1: controllo `scripts/lint-spec.py` obbligatorio prima del commit e
  autocritica con il metro del critico (a)-(g), per arrivare al voto alto con meno giri.
- 2026-11-02 — rev. 1.4 dopo il critico del gruppo 2: applicabilità di ogni norma a Carlo; ogni messaggio all'owner
  con Kind L24 e `Access` oppure `SafetyAlert` L35. Numero di revisione allineato ai confini.
- 2026-11-02 — rev. 1.5 dopo il critico del gruppo 3: fonti in `### Fonti` in fondo a §10, numerazione in ordine e
  test unici (controllati da `lint-spec.py`); giurisdizione da `ITripContext`; `Access` più alto degli input, L35 solo
  informativa, testi per terzi con la frase TRZ. Corretto il doppio punto 9 della rev. 1.4 (ora 9, 10, 11).
- 2026-11-02 — rev. 1.6 dopo il critico del gruppo 4: AI Act art. 2(10) solo per il deployer (verso i terzi «rischia»
  anche in uso personale); frase TRZ intera o breve, sempre in apertura.
- 2026-11-03 — rev. 1.7 allineata ai confini: giurisdizione scelta dalla `CompetenceRule` DOM (L3), confini L1-L39, spec troppo lunga divisa in due spec gemelle (AES).
- 2026-11-03 — rev. 1.7.1: correzioni del critico fresco (spec gemelle: stesso prefisso, una riga nella tabella, ID unici, rimandi «AES-nn (spec banco)») e decisioni 19-23; file decisioni `LACUNE-decisioni-rev17.md` portato nel repo.
