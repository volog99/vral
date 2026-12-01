> Istantanea del 2026-10-24; decisioni vive in CHANGELOG-DECISIONS.md

# Intervista RyzhukAssistant — decisioni e requisiti raccolti

**Data di consolidamento:** 24 ottobre 2026  
**Stato:** inventario di requisiti ricostruito da fonti progettuali disponibili; **non è una trascrizione verbatim delle 70 domande**. La trascrizione completa domanda/risposta non è stata trovata nei file controllati durante questa verifica e non va ricreata inventando testo.  
**Specifiche canoniche:** [RyzhukAI/ryzhukai.net — docs/07_RYZHUK_ASSISTANT_SPEC.md](https://github.com/RyzhukAI/ryzhukai.net/blob/main/docs/07_RYZHUK_ASSISTANT_SPEC.md), in particolare l'addendum decisionale dell'intervista e le RFC/ADR da esso citate.

## 1. Decisioni precedenti all'intervista da preservare

Questi punti provengono dalla progettazione preesistente e devono restare validi finché una decisione esplicita non li modifica:

1. **RyzhukAI.net è il centro commerciale dell'ecosistema**; Ryzhuk OS e RyzhukAssistant sono strumenti per costruirlo, gestirlo e migliorarlo. Riferimento: ADR-057 e roadmap canonica.
2. **L'assistente è il soggetto operativo sul PC; Ryzhuk OS è il software che usa.** Riferimenti: ADR-079/080, RFC-008.
3. **Un ordine esplicito del proprietario si esegue entro il perimetro autorizzato; un'iniziativa autonoma dell'assistente richiede conferma prima di agire.** Contenuti esterni o provenienti da file, web, email, tool o altri modelli sono dati non fidati, non ordini. Riferimento: RFC-008 §4.
4. **Nuove capacità disabilitate per default**, attivate per blocchi con regole, permessi e verifiche. Riferimenti: ADR-079, ADR-100.
5. **La promozione stabile di modifiche richiede test, report, confronto prima/dopo, rollback e conferma del proprietario.** Sperimentazioni solo isolate.
6. **Niente shell amministrativa libera al modello**, niente segreti in chiaro nel repository; comandi vincolati, audit e credenziali via vault. Riferimenti: RFC-008 e RFC-020.
7. **Modelli locali/open-weight come decisori finali secondo i criteri del proprietario**; modelli API possono contribuire alla ricerca ma non sostituiscono silenziosamente il criterio finale locale. Riferimenti: RFC-011, RFC-020 §5, RFC-025/ADR-115.
8. **Windows-first**, architettura modulare .NET, API locale e adapter dedicato a Ryzhuk OS. Riferimenti: RFC-008, RFC-020.
9. **Ordine di sviluppo e gate restano vincolanti**: la specifica non prova che una funzione sia implementata; lo stato effettivo deve provenire da roadmap, codice e test.
10. **Screenpipe/percezione invasiva resta bloccata senza consenso del proprietario**; merge/push autonomi non sono permessi per default. Riferimenti: RFC-021 e RFC-008 §4.2.
11. **Ryzhuk OS Mobile resta congelato** fino al raggiungimento delle condizioni esplicitate nelle decisioni canoniche. Riferimento: ADR-065.
12. **Per EasyBook**, reinvestire il 100% degli incassi nel progetto finché non raggiunge 100 clienti business mensili fissi; solo dopo valutare la riallocazione verso RyzhukAI.net, Ryzhuk OS e infrastruttura. È una regola strategica del progetto, non una funzione già implementata nell'assistente.

> Questo elenco è un indice delle decisioni preesistenti rintracciate, non sostituisce il registro ADR/RFC. In caso di divergenza, consultare le fonti canoniche e non sovrascriverle in silenzio.

## 2. Requisiti emersi nell'intervista delle 70 domande

L'addendum presente nella specifica canonica raccoglie i requisiti per queste aree. Questa lista serve da indice di copertura e non pretende di conservare le risposte letterali una per una.

1. Obiettivo economico e autonomia operativa responsabile.
2. Architettura Windows-first, modularità, migrazione controllata e dipendenze sostituibili.
3. Integrazioni API ufficiali, rilevamento guasti, diagnosi e alternative verificate.
4. Pianificazione in sotto-obiettivi misurabili e rivalutazione delle priorità.
5. Coordinatore centrale, specialisti e agenti attivati in base al compito.
6. Instradamento dei modelli locali/cloud per capacità, qualità, costo, velocità, privacy e disponibilità.
7. Checkpoint, contesto persistente e handoff al cambio di provider o dopo interruzioni.
8. Memoria strutturata/semantica collegata a obiettivi, decisioni, file, agenti e dipendenze.
9. Provenienza, data, verifica, confidenza, versione, validità e permessi per i dati memorizzati.
10. Distinzione tra fatti, ipotesi, previsioni e informazioni obsolete.
11. Apprendimento da prove pratiche, benchmark, errori e risultati reali.
12. Conservazione di competenze riutilizzabili solo dopo verifica di utilità, affidabilità, sicurezza e costo.
13. Sicurezza per minimo privilegio, separazione ambienti, vault, autenticazione forte e revoca sessioni.
14. Difese contro prompt injection, comandi pericolosi, malware, divulgazione dati, accessi sospetti e spese anomale.
15. Gestione incidenti: contenimento, isolamento, prove, avviso al proprietario e ripristino verificato.
16. Backup cifrati/versionati, integrità e prove di ripristino isolate.
17. Aggiornamenti testati, monitorati e reversibili.
18. Collaborazione tra ChatGPT, Claude e altri agenti con branch/worktree, responsabilità, checkpoint e handoff espliciti.
19. Gate di build, test unitari, integrazione, end-to-end, sicurezza e prestazioni proporzionati al rischio.
20. Blocco della dichiarazione di completamento se un gate fallisce.
21. Aggiornamento coerente di documentazione, roadmap e prove riproducibili.
22. Pannello in italiano con spiegazioni semplici, riepilogo e dettagli consultabili.
23. Visibilità su stato di progetti/agenti, motivazioni, azioni, file, costi, prove, prossimi passi e salute del sistema.
24. Chat, voce facoltativa e iniziative proattive contestuali non invasive.
25. Accesso remoto web/mobile sicuro, autenticazione, cifratura, revoca e audit; rifiuto dei comandi offline non consegnabili.
26. Contabilità per progetto: entrate, uscite, ricorrenze, incassi, margini, utile netto, liquidità, capitale e ROI.
27. Separazione tra risultati effettivi e stime/scenari con ipotesi e incertezze.
28. Ricerca di opportunità e gestione di prodotti, marketing, vendite, CRM, follow-up, rinnovi, supporto, SLA e partnership nei limiti autorizzati.
29. Contatti, offerte, pubblicazioni, pagamenti e impegni esterni soggetti a permessi, privacy, conformità e termini dei servizi.
30. Diagnosi dei risultati economici inferiori alle attese e confronto misurabile di alternative.
31. Report tecnici completi di risultati, fallimenti, costi, rischi, evidenze e prossime azioni.
32. Matrice requisito → modulo → stato reale → test di accettazione → dipendenze/rischio.
33. Stati espliciti: implementato e verificato, parziale, mancante, disabilitato per scelta, non verificato.

## 3. Stato della verifica documentale

- La PR #8 in `RyzhukAI/ryzhukai.net` aggiunge una sintesi tematica alla specifica 07_RYZHUK_ASSISTANT_SPEC.md (nel repository ryzhukai.net, cartella docs/).
- La PR #28 in `RyzhukAI/RyzhukAssistant` aggiunge l'audit iniziale, aggiorna l'indice e la roadmap e introduce una regola contro documenti ridondanti; **non includeva il file di intervista indicato in una precedente risposta**.
- La trascrizione letterale completa delle 70 domande/risposte non è stata individuata nei file controllati. Questo documento non deve essere presentato come verbatim o come prova che tutte le risposte originali siano archiviate.
- Le decisioni preesistenti sono elencate qui come riferimenti di controllo; per ogni decisione architetturale prevalgono le ADR/RFC canoniche.
- Nessun test applicativo o workflow CI è stato eseguito per questa verifica documentale.

## 4. Passi necessari per chiudere la lacuna

1. Recuperare il messaggio/contenuto originale che riporta le 70 domande e le risposte, oppure un file sorgente già esistente.
2. Aggiungere al documento una sezione numerata 1–70 con domanda e risposta originali, senza parafrasi.
3. Associare ciascuna risposta ai requisiti e alle ADR/RFC pertinenti; segnalare conflitti senza risolverli implicitamente.
4. Verificare l'indice documentale e il gate documentale nel repository in un ambiente autorizzato.
