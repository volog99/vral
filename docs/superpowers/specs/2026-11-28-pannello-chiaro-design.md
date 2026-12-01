# Spec PANELCHIARO — pannello chiaro, semplice e interattivo (approvata dal proprietario 2026-11-28, DEC-055)

## In breve (per il proprietario)
Il pannello resta con lo stile «Strumento» (scuro, linee sottili) ma cambia ordine e linguaggio: una «Casa» con la chat e, accanto, quello che ha bisogno di te; parole semplici ovunque, con un «?» sulle parole difficili e i «Dettagli tecnici» da aprire (nessuna funzione tolta); ogni avviso ha il suo pulsante; dopo ogni azione puoi annullare; giro guidato al primo uso; sul telefono una barra in basso con 4 voci più «Altro». Anteprima approvata: `docs/design/pannello-chiaro/anteprima.html` (foto nella stessa cartella).

## Origine e ricerca
- Richiesta del proprietario (2026-11-28): «deve essere ultra interattiva e semplice ma senza togliere funzionalità o capacità; spiegazioni e chiarezza ovunque».
- Analisi del pannello attuale (foto del 2026-11-28, assistente su dati finti): termini tecnici a vista (token, modalità supervised, sandbox, PATH, SSRF, sigle e commit); «Lavori» mostra la tabella di marcia degli sviluppatori; spiegazioni senza azioni («esegui backup create --to …», «cambia livello nella configurazione»); «Mentre dormivi» in un blocco unico con zeri inutili; schermata iniziale vuota; sul telefono barra tagliata e «Ferma tutto» senza scritta.
- Ricerca (fonti nel messaggio del 2026-11-28 e nella chat): prima «cosa serve da me», poi i dettagli (divulgazione progressiva che non nasconde i rischi); approvazioni con contesto (cosa, perché, rischio, annullabile) per evitare il «sì» automatico; piano mostrato prima di eseguire; stati vuoti che invitano a un'azione; aiuto proattivo ma facoltativo (giro guidato breve, saltabile).

## Principi (valgono per ogni pezzo)
1. Due livelli di lettura: sopra frasi semplici in italiano (COM9), sotto «Dettagli tecnici» con tutto quello che c'è oggi (codici, modalità, identificativi, percorsi).
2. Ogni termine non comune ha un «?» con una spiegazione di una o due righe (glossario unico, non testi sparsi).
3. Ogni avviso ha un pulsante che risolve o guida; nessuna istruzione da riga di comando nel testo per il proprietario.
4. Le azioni che cambiano qualcosa: conferma solo per quelle importanti (Ferma tutto, livello di autonomia, permessi), poi «Annulla» per 5 s dove l'azione è reversibile.
5. Ogni scheda usa il kit dei 9 stati (PANELKIT1) e dice cosa fare nello stato vuoto o in errore.
6. Nessuna funzione tolta: la tabella di confronto sotto deve restare completa; ogni sezione di oggi ha un posto.
7. Sicurezza invariata: il pannello non decide nulla, chiama le stesse rotte con le stesse prove; testi del server sempre come `textContent`.

## Nuovo ordine (sezione di oggi → posto nuovo)
| Oggi | Nuovo |
|---|---|
| Filo (chat, Mentre dormivi, Piano da confermare) | Casa: chat con esempi; colonna «Ha bisogno di te», «Mentre dormivi» a righe, «Da sistemare» |
| Adesso (panoramica, schede del mattino, da decidere e missioni) | Casa (stato in alto) + Da decidere (con piano passo per passo) |
| Lavori (roadmap, obiettivi, orchestratore, opportunità, ricerca, commerciale, lavori di codice) | I tuoi lavori (missioni, obiettivi, opportunità, ricerca, lavori di codice) + «Sviluppo» chiuso in fondo (roadmap, orchestratore) |
| Soldi (budget) | Soldi (spesa del mese, previsione, tetti modificabili) |
| Sicurezza (permessi, livelli, limiti livello 4) | Sicurezza (livelli a schede cambiabili, interruttori dei permessi, «Prova un permesso», limiti) |
| Sistema (salute, ambiente, agenti, esecutori, MCP, qualità, benchmark, disponibilità) | Sistema (salute con pulsanti; il resto sotto «Dettagli tecnici» per gruppo) |
| Memoria (galassia, ricerca, pulizia) | Memoria (conflitti in cima, ricerca, «Ricorda qualcosa», «a riposo») |
| Nucleo (grafo, tracce, percezione) | Sistema → «Come lavora l'assistente» (grafo e tracce), invariati |

## Pezzi di lavoro (ognuno ≤ 400 righe con i test, revisione indipendente, smoke del pannello)
| ID | Cosa | Dipende da |
|---|---|---|
| PC1 | Glossario unico e componente «?»; «Dettagli tecnici» richiudibile; testi semplici nelle intestazioni di tutte le lenti | PANELKIT1 |
| PC2 | Navigazione: barra con sottotitoli, stato in alto a parole, livello di autonomia in alto, «Ferma tutto» con finestra di conferma e «Riprendi»; telefono con barra 4 + «Altro» | PC1 |
| PC3 | Casa: chat fissa con esempi da toccare; colonna «Ha bisogno di te», «Mentre dormivi» a righe senza zeri, «Da sistemare» | PC2, PANEL-P2 |
| PC4 | Da decidere con contesto: perché, rischio, annullabile, scadenza, piano passo per passo, «Prova senza eseguire», «Chiedi una modifica», «Annulla» 5 s | PC3, PANEL-P14 |
| PC5 | Ogni avviso ha il pulsante: «Ricontrolla», «Fai il backup ora», guide «Come si fa» (le azioni senza rotta oggi diventano guide finché non esiste una rotta) | PC1 |
| PC6 | Sicurezza modificabile dal pannello: livelli a schede e interruttori dei permessi, con conferma e prova del proprietario dove serve | PC1, PERMREAL1 |
| PC7 | Memoria: conflitti in cima con scelta a un tocco, «Ricorda qualcosa», «a riposo» | PC1, FEATM1C, FEATM3B |
| PC8 | I tuoi lavori e «Sviluppo» chiuso; Nucleo dentro Sistema | PC2 |
| PC9 | Palette con azioni (assorbe PANEL-P4B) e giro guidato di 4 passi | PC2, PANEL-P4A |
| PC10 | Collaudo: smoke, scenari del pannello nel catalogo del collaudo, accessibilità telefono (assorbe PANEL-P13) | tutti |

## Percorsi e consumatori
- PC1–PC4, PC7–PC10 usano solo rotte esistenti già lette dal pannello; nessuna rotta nuova, quindi nessuna riga nuova in `TrustRouteTable`.
- PC5: «Fai il backup ora» oggi esiste solo da riga di comando. Se si aggiunge una rotta del proprietario per il backup, quella rotta riceve la sua riga in TrustRouteTable nello stesso commit e una revisione di sicurezza; finché non c'è, il pulsante apre la guida.
- PC6: il cambio di livello e i permessi passano dalle rotte di configurazione e dei permessi già esistenti, con le stesse prove; nessuna rotta nuova, nessuna riga nuova in TrustRouteTable.
- Consumatori: il glossario è letto solo dal pannello; nessun nuovo tipo, tabella, flag o contatore lato server.

## Fuori ambito
- Cambi di regole o permessi lato server; nuovi modelli; il tema chiaro (si valuta dopo PC10).

## Esito
| Data | Esito |
|---|---|
| 2026-11-28 | Anteprima approvata dal proprietario (DEC-055); costruzione dopo il collaudo sul PC o dopo il rinnovo dell'utilizzo settimanale (venerdì 4/12 16:00). |
