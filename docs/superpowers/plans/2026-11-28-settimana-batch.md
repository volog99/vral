# Piano della settimana 28/11 – 4/12 (lotti cloud, owner 2026-11-27)

Richiesta del proprietario (2026-11-27): «riprendi il lavoro ma organizzati per sfruttare l'utilizzo settimanale terminandolo prima di venerdì». L'utilizzo settimanale si rinnova venerdì 4/12 alle 16:00 (ora italiana). Il lavoro si distribuisce su tutta la settimana con una sessione coordinatrice che riparte da sola (attività programmata) e lancia sessioni figlie; ogni lavoro segue `ryzhuk-task` e la skill `batch-cloud` (ricerca di riuso, test prima, revisore indipendente, unione nel lotto, PR in `main`). DEC-050 resta valida: il coordinatore approva le piccole spec; le decisioni marcate **DT** aspettano il proprietario.

## Regole di passo (per non bruciare tutto in un giorno e non fermarsi al limite delle 5 ore)
- Ogni giro del coordinatore: al massimo **6 sessioni figlie nuove**, solo se le precedenti hanno finito o sono ferme; mai più di 10 figlie attive insieme.
- Se un figlio si ferma per limite di utilizzo, il giro successivo gli manda un solo messaggio «riprendi».
- Correzione 2026-11-28 08:10 UTC: con 10 figlie attive il limite delle 5 ore è scattato dopo circa 5 ore di lavoro (05:20 UTC); da ora al massimo **5 figlie attive** insieme, così l'utilizzo settimanale arriva fino a venerdì.
- Un lotto (`task/BATCH<data><lettera>`) va in `main` con una PR quando ha almeno 4 lavori integrati e il gate completo è verde; il coordinatore unisce la PR (preferenza del proprietario: ogni lavoro finito va in `main`).
- Un ramo figlio che non si integra (conflitto) riceve la richiesta di una copia lineare sul lotto attuale (`task/<ID>B`); i file di registro `LEZIONI.md` e `RECURRING-FINDINGS.md` si uniscono con `merge=union` in `.git/info/attributes` (locale, non nel repository).
- Ogni nuova rotta `/v1/assistant` aggiunge la sua riga in `TrustRouteTable.cs` nello stesso commit (EveryRoute_IsMapped).
- Venerdì 4/12 mattina: nessun lancio nuovo dopo le 10:00; solo integrazione, gate, PR e passaggio di consegne.

## Lavori in corso (rami figli)
TRUST11B (filtro di fiducia), PERMREAL1C→G (permessi reali), AUDITANCHOR2A→ (testimone nel Broker, DEC-052), FEATS2 (fatica da approvazione), STAB2 (test senza attese), FEATM4C (solo modello locale, DEC-053), PROC1127A2 (da integrare per ultimo nel suo lotto: il controllo delle review vuole i file di review locali).

## Ordine del proprietario (2026-11-28 15:25 UTC, sostituisce la coda per giorno)
1. Orchestratore (TASK-046) e ricerca (TASK-045) finiti e portati a funzioni avanzate: sessioni ORCH2 e RICERCA2 (modello Sonnet per consumare meno).
2. Pannello chiaro PC1–PC10 (DEC-055) e schede mancanti di RFC-008 (modelli e instradamento, istantanee e ripristino, abilità, scheda del registro).
3. Voce (TASK-023).
4. Chiusura della sicurezza: PERMREAL1G, collegamento del testimone del registro (W3+), PEER12WIRE1, TRUST10.
5. Collaudo sul PC del proprietario (COLLAUDO1), per ultimo.
Le decisioni DT restano in attesa del proprietario; l'avviso sull'utilizzo settimanale vale ancora: poche sessioni alla volta.

## Coda per giorno (in ordine; si passa al giorno dopo solo se la coda del giorno è avviata)
| Giorno | Lavori (ID) | Fonte |
|---|---|---|
| Sab 28 | PANELNEW1 (pannello: «Perché?», «Prova un permesso», «Settimana», «Pulizia ricordi», carte del mattino), STAB4 (orologio del registro), HEALTH2B (lettore di AnchorLagging), POLICYSIM1L3, TRUST11C (flussi del filtro), FEATP1B (riscontro per tipo delle carte) | audit stabilità, review di oggi, ricerca funzioni |
| Dom 29 | FEATM1 (contraddizioni al salvataggio, stato in_conflict), FEATM3B (spinta nel ranking e proposta mensile «a riposo»), FEATO3 (sentinelle di deriva nel riepilogo), FEATR3 (quante risposte locali si rifanno), STAB7 (attese bloccanti rimaste: OwnerRequest, DeferredResultSink, Promotion, ZoneRuleSetProvider) | ricerca funzioni, audit stabilità |
| Lun 30 | PROC1127E (sezione «Percorsi e consumatori» in spec e brief), PROC1127F (mutazioni solo sui file cambiati, sola lettura), DOCLINT2 (link check bloccante se il proprietario approva; altrimenti solo L3), APPROVECLAIM1 (claim legacy di ApprovalsService consapevole della scadenza), PANEL-P2 | studio delle fasi, review |
| Mar 1 | PANEL-P3, PANEL-P4 (palette comandi), PANEL-P7 (registro degli accessi del titolare), PANEL-P8 (ispettore dei messaggi), EVALS1201 (casi eval per i lavori della settimana) | ROADMAP fase-12 |
| Mer 2 | PANEL-P13 (telefono e accessibilità), PANEL-P14 (prova di ogni decisione, usa POLICYSIM1), AUDIT2 (17 schede RFC-008 contro il codice), SPECNOTES1 | ROADMAP |
| Gio 3 | Code rimaste, correzioni dalle review, gate completo e PR di chiusura della settimana; resoconto `/resoconto` con numeri | — |
| Ven 4 | solo integrazione e consegna (fino alle 10:00 UTC+1) | — |

## Decisioni per il proprietario (DT, non si costruiscono senza risposta)
AUDITVIEW2 quali voci «trust.*» innocue mostrare nel registro (oggi tutte nascoste per la regola della frase sotto costrizione, DEC-047); MEMFORGET1 commissionare il contratto archivio/correzione RFC-009 dal lato Ryzhuk OS; ryzhukai.net: aggiornare secret-patterns.json del sito (mancano private-key-full-block e bearer-token); P2 notifiche raggruppate a orari fissi; V2 prima voce = voce di Windows; V1 prova di trascrizione sul PC; K1 «Ricorda questo» dal vassoio; M2 proposte notturne della memoria; R1 rispondere in locale, controllare, passare a un modello esterno se il controllo fallisce; DOCLINT2 rendere bloccante il controllo dei link; tetto delle righe per lavoro (oggi 400, PROC1127B).

## Registro
| Giro | Data e ora | Lotto / PR | Integrati | Lanciati | Note |
|---|---|---|---|---|---|
| 0 | 2026-11-27 20:00 UTC | task/BATCH1127C (PR in preparazione) | FEATM4B, GATESTALE1B, PROC1127B2, AUDITANCHOR2S2 | PANELNEW1, STAB4, HEALTH2B, FEATP1B, STAB7 | promemoria di giro ogni 4 ore con send_later (l'attività ricorrente non è stata permessa) |
| 0b | 2026-11-27 21:00 UTC | task/BATCH1127C → PR #141 (in attesa di SSELOAD1); task/BATCH1127D | FEATM4C, PROC1127C2, FEATS4C, FEATP1B | SSELOAD1 | gate completo di #141: 1 prova di sicurezza fallita sotto carico (EventsSseHeadersTests 401), già vista prima; PR ferma fino alla correzione |
| 0c | 2026-11-27 22:45 UTC | #141 + #142 unite (merge b177659); gate completo 14215 passati, 0 falliti | FEATM4B/C, GATESTALE1B, PROC1127B2, AUDITANCHOR2S2, PROC1127C2, FEATS4C, FEATP1B, STAB4, PANELNEW1, HEALTH2B2, STAB7, SSELOAD1 | — | prossimo lotto task/BATCH1128A da main |
| 1 | 2026-11-28 00:25 UTC | task/BATCH1128A (PR quando ci sono 4 lavori) | STAB2, FEATS2B | FEATM1A, FEATM3B, FEATO3, FEATR3, APPROVECLAIM1, PROC1127E; ripresi dopo il limite di utilizzo: TRUST11B, PERMREAL1C, AUDITANCHOR2A | FEATS2: rimane un controllo di scadenza con l'orologio reale (ExecutionService, solo test) |
| 2 | 2026-11-28 01:45 UTC | #143 unita (merge 32480fa; gate completo 14361 passati, 0 falliti); nuovo lotto task/BATCH1128B | PROC1127E, FEATR3 (in #143); FEATM3B+C, FEATO3, FEATM1A, PERMREAL1C, AUDITANCHOR2A (in BATCH1128B) | FEATM3C (decisione del coordinatore sui posti per la scoperta) | PERMREAL1D sopra C; AUDITANCHOR2B sopra A |
| 3 | 2026-11-28 04:20 UTC | #144 unita (merge 36073fa; gate 14501/0); #145 unita (merge 8549902; gate 14579/0); nuovo lotto task/BATCH1128D | in #145: APPROVECLAIM1, DOCLINT1L3, STAB8, STAB9, STAB11, DOCS2, DOCS2B, FEATO3B, AUDIT2, AUDITANCHOR2B, PROC1127F, FEATM1B, PERMREAL1D; in BATCH1128D: PANEL-P2 (A+B+C), PANELKIT1+2, EVALS1128 (B+C), STAB10+STAB12, AUDITMUT1, FEATM1C, PROC1128A | PANEL-P2 (sessione nuova); proseguimenti nelle sessioni libere: STAB10, STAB11, STAB12, DOCS2B, AUDIT2, PANELKIT1/2, PROC1127F, AUDITMUT1, PROC1128A, PANELFLAKE1/2, EVALS1128B/C, MEMARCH1 (già fatto), AUDITVIEW1, PANEL-P4 | fase 13 piena (50 righe): righe della settimana in fase-14; un errore di compilazione all'unione di PERMREAL1D sistemato dal coordinatore; MEMFORGET1 aspetta RFC-009 (proprietario) |
