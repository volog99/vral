# Inventario operativo delle 68 lacune candidate — 2026-11-06

Fonte: `docs/research/reports/Lacune di Carlo spec mancanti.md` (2026-11-02). **68 righe estratte e enumerate**, incluso ID 74; gli ID non sono consecutivi perché il rapporto ha unito alcune voci. Non sono 68 assenze confermate: il rapporto mescola nuove spec, estensioni, allineamento e piani.

## Metodo e regole di stato
- `CANDIDATA`: voce del rapporto storico, non assenza confermata.
- `SPEC ESISTENTE`: file di design reperito su main, anche se il rapporto precedente la chiamava mancante; non equivale a codice funzionante.
- `APPROVAZIONE`: leggere l'intestazione del documento, non dedurre dallo stato di una PR.
- `IMPLEMENTAZIONE`: richiede link a simboli, commit e test; nessuna verifica runtime è stata eseguita in questo inventario.

## 68 voci da riconciliare
| ID | Voce | Tipo secondo il rapporto | Priorità nel rapporto | Stato della verifica attuale |
|---:|---|---|---|---|
| 1 | TACHIGRAFO-56 | estensione di CUR (D2-D3) | alta | Da confrontare con spec e codice attuali |
| 2 | MODALITA-GUIDA | estensione di CAN (D12/FR-15) e VOC | alta | Spec su main: `docs/superpowers/specs/2026-11-02-modalita-guida-design.md` (bozza da approvare); codice/test non verificati |
| 3 | MULTE-ESTERE | spec nuova | alta | Da confrontare con spec e codice attuali |
| 4 | DOCUMENTI-TRASPORTO | spec nuova | media | Da confrontare con spec e codice attuali |
| 5 | PEDAGGI-CARBURANTE | spec nuova | media | Da confrontare con spec e codice attuali |
| 6 | VIAGGIO-FRONTIERE | spec nuova | media | Da confrontare con spec e codice attuali |
| 7 | PAGA-CCNL-DISTACCO | spec nuova | media | Da confrontare con spec e codice attuali |
| 74 | DIVIETI-CIRCOLAZIONE | spec nuova | alta | Da confrontare con spec e codice attuali |
| 8 | CASELLA-PA | spec nuova | alta | Da confrontare con spec e codice attuali |
| 9 | SOGGIORNO | spec nuova, condizionale | condizionale | Da confrontare con spec e codice attuali |
| 10 | PATENTE-ESTERA | spec nuova, condizionale | media | Da confrontare con spec e codice attuali |
| 11 | AIUTO-LEGALE | spec nuova | media | Da confrontare con spec e codice attuali |
| 12 | EMERGENZA-ESTERO | spec nuova | media | Da confrontare con spec e codice attuali |
| 13 | ACQUISTI-RECESSO | spec nuova | bassa | Da confrontare con spec e codice attuali |
| 14 | CASA-FAMIGLIA-PREVIDENZA | spec nuova | bassa | Da confrontare con spec e codice attuali |
| 15 | MANDATO-SPESA | estensione di VER §9.3 ed ECO MandateStore | alta | Spec su main: `docs/superpowers/specs/2026-11-02-mandato-spesa-design.md` (bozza da approvare); codice/test non verificati |
| 16 | RIMESSE | spec nuova | media | Da confrontare con spec e codice attuali |
| 17 | SORVEGLIANZA-SANITARIA | spec nuova | alta | Da confrontare con spec e codice attuali |
| 18 | PROTOCOLLO-CRISI | estensione di EQU (D10, FP3) | alta | Da confrontare con spec e codice attuali |
| 19 | EQUILIBRIO-ESTESO | estensione di EQU (tocca STA, CUR e SPE) | media | Da confrontare con spec e codice attuali |
| 21 | FARMACI-GUIDA | estensione di CUR | bassa | Da confrontare con spec e codice attuali |
| 22 | TRASPARENZA-TERZI | spec nuova | alta | Da confrontare con spec e codice attuali |
| 23 | ANTI-MANIPOLAZIONE | spec nuova | alta | Da confrontare con spec e codice attuali |
| 24 | SENSORI-CABINA | spec nuova | alta | Spec su main: `docs/superpowers/specs/2026-11-02-sensori-cabina-design.md` (bozza da approvare); codice/test non verificati |
| 25 | DATI-TERZI | spec nuova | alta | Spec su main: `docs/superpowers/specs/2026-11-02-dati-terzi-design.md` (bozza da approvare); codice/test non verificati |
| 26 | CONSERVAZIONE-TERZI | estensione di P11 (D6) e di ARC | alta | Da confrontare con spec e codice attuali |
| 27 | RETE-CASA | estensione di RET | bassa | Da confrontare con spec e codice attuali |
| 28 | DATI-LAVORO | spec nuova | media | Da confrontare con spec e codice attuali |
| 29 | EREDITA-DIGITALE | spec nuova | media | Da confrontare con spec e codice attuali |
| 30 | STOP-REMOTO-E-REVOCA | estensione di CON (C5) | alta | Da confrontare con spec e codice attuali |
| 31 | EVAL-GATE | estensione di CER (PC-12) | media | Da confrontare con spec e codice attuali |
| 32 | RESIL-BACKUP | estensione di CON (C7, CC-S9) | bassa | Da confrontare con spec e codice attuali |
| 33 | RESIL-FAILOVER | estensione di CER (PC-06) | bassa | Da confrontare con spec e codice attuali |
| 34 | SEC-MODELLI | estensione di CER (PC-10, PC-S5) | alta | Da confrontare con spec e codice attuali |
| 35 | SEC-MCP | estensione di STR (S7) | alta | Da confrontare con spec e codice attuali |
| 36 | SEC-SEGRETI-BROKER | estensione di ECO (ECO-D4) e STR (ST-S2) | media | Da confrontare con spec e codice attuali |
| 37 | CONTEXT-ENGINE | spec nuova | alta | Spec su main: `docs/superpowers/specs/2026-11-02-context-engine-design.md` (bozza da approvare); codice/test non verificati |
| 38 | OBS-TRACCE | spec nuova | media | Da confrontare con spec e codice attuali |
| 39 | AGGIORNAMENTI-FIRMATI | spec nuova | media | Da confrontare con spec e codice attuali |
| 42 | SELF-CANARY | spec nuova | media | Da confrontare con spec e codice attuali |
| 43 | USCITA-DATI | estensione di STR (ST-S13) | media | Da confrontare con spec e codice attuali |
| 44 | OWNER-EXPORT-RAPPORTO | spec nuova | media | Da confrontare con spec e codice attuali |
| 45 | IMPEGNI-DA-MAIL | estensione di FID (§13) | media | Da confrontare con spec e codice attuali |
| 46 | CANALE-SYNC | spec nuova | media | Da confrontare con spec e codice attuali |
| 48 | FABRIC-PEER-1.2 | spec nuova | media | Da confrontare con spec e codice attuali |
| 49 | PANNELLO-UN-CLIC | spec nuova | media | Da confrontare con spec e codice attuali |
| 50 | CANALE-VOCE-LOCALE | estensione di VOC (VOC9) | bassa | Da confrontare con spec e codice attuali |
| 51 | IDENTITA-WEB | spec nuova | bassa | Da confrontare con spec e codice attuali |
| 52 | APP-TELEFONO | estensione di STR (§8) | bassa | Da confrontare con spec e codice attuali |
| 53 | ARGOMENTO-MANCANTE | estensione di STR (§4) | bassa | Da confrontare con spec e codice attuali |
| 54 | INSTALLAZIONE-COMPLETA | spec nuova | bassa | Da confrontare con spec e codice attuali |
| 55 | GRAFO-PERSISTENTE | spec nuova | bassa | Da confrontare con spec e codice attuali |
| 56 | MODULI-RFC009-RESIDUI | spec nuova | bassa | Da confrontare con spec e codice attuali |
| 57 | CONOSCENZA-DOMINIO | spec nuova (il playbook tocca REG, SPE e Abitudini) | alta | Spec su main: `docs/superpowers/specs/2026-11-02-conoscenza-dominio-design.md` (bozza da approvare); codice/test non verificati |
| 58 | CALCOLO | spec nuova | alta | Spec su main: `docs/superpowers/specs/2026-11-02-calcolo-esatto-design.md` (bozza da approvare); codice/test non verificati |
| 59 | NEGOZIAZIONE | spec nuova | media | Da confrontare con spec e codice attuali |
| 60 | INSEGNARE | spec nuova | media | Da confrontare con spec e codice attuali |
| 61 | SAGGEZZA | spec nuova o estensione di Morale e SPE | media | Da confrontare con spec e codice attuali |
| 62 | INTENZIONI-EVENTO | estensione di RIC (accanto a SPZ C22) | bassa | Da confrontare con spec e codice attuali |
| 65 | IDENTITA-NARRATIVA | estensione di ID ed EPI | bassa | Da confrontare con spec e codice attuali |
| 66 | NOIA | estensione di STA e OBI (D8) | bassa | Da confrontare con spec e codice attuali |
| 67 | FSRS-OWNER | estensione di OBL | bassa | Da confrontare con spec e codice attuali |
| 68 | BENESSERE-MODELLO | estensione di STA | bassa | Da confrontare con spec e codice attuali |
| 69 | SUONI-AMBIENTE | spec nuova | bassa | Da confrontare con spec e codice attuali |
| 70 | PIANI-SPEC-APPROVATE | piani, non spec | alta | Da confrontare con spec e codice attuali |
| 71 | REGISTRO-SPEC | allineamento | alta | Da confrontare con spec e codice attuali |
| 72 | CONFINI-TRA-SPEC | ADR di confine, estende la mappa UMANO | alta | Da confrontare con spec e codice attuali |
| 73 | CONSOLIDA-VERSIONI | allineamento | alta | Da confrontare con spec e codice attuali |

## Riscontri specifici già verificati su main
- **#30 STOP-REMOTO-E-REVOCA:** `docs/superpowers/specs/2026-11-02-stop-remoto-revoca-design.md` esiste ed è **bozza da approvare**. La voce non va conteggiata come spec del tutto assente.
- **PIANO-B:** `docs/superpowers/specs/2026-11-03-piano-b-design.md` esiste ed è approvata, pur essendo un'estensione successiva al rapporto.
- **EFFETTO-VERIFICATO:** `docs/superpowers/specs/2026-11-03-effetto-verificato-design.md` esiste ed è approvata; non va duplicata.
- **Coordinatore:** `docs/superpowers/specs/2026-10-31-coordinatore-design.md` esiste, ma la sua intestazione segnala attesa revisione e assenza di codice per il ciclo completo.
- `docs/ROADMAP.json` risulta aggiornato al 31 ottobre; il rapporto del 2 novembre e le spec del 3 novembre non possono essere considerati automaticamente sincronizzati con lo stato roadmap.

## Ordine di chiusura
1. Sicurezza, revoca, dati di terzi, modelli e MCP: #22–26, #30, #34–36. Per ogni voce stabilire se esiste la spec, chi deve approvarla, quale test fallisce oggi.
2. Autonomia verificabile, effetto reale, recovery, routing e costi: collegare spec approvate a implementazione e test, senza nuove spec duplicate.
3. Igiene di progetto: #70–73 (piani, registro, confini, versioni), verificando l'eventuale avanzamento successivo al rapporto.
4. Funzioni personali e settoriali: priorità in base ai casi d'uso effettivamente attivati dal proprietario, senza presumere dati personali o obblighi legali non verificati.

## Criterio di completamento del prossimo passaggio
Per ogni riga aggiungere link alla spec attuale o prova di assenza, decisione owner se necessaria, simbolo di codice e test o dicitura esplicita «non verificato». Nessuna voce viene marcata «chiusa» in assenza di queste evidenze.

## Controllo mirato delle spec su main — secondo passaggio

Verificati direttamente gli header di sette documenti: #2, #15, #24, #25, #37, #57, #58. **Tutti e sette esistono su main e sono bozze in attesa di approvazione del proprietario**. Il rapporto del 2 novembre li classificava come lacune candidate; non sono oggi assenze di documentazione, ma decisioni e implementazioni da verificare. Nessun test eseguito.
