# Porta del cervello sostituibile: design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-01 | **proposed**: decisioni D1-D6 e sezioni 1-4 approvate in chat dall'owner il 2026-11-01; il testo attende approvazione | Carlo (coordinatore) |

Regola dell'owner (2026-11-01), da cui nasce tutta la spec: **«il modello AI e il provider possono cambiare, ma l'assistente no»**. Identità, memoria, regole, strumenti, cronologia e comportamento di Carlo vivono nel prodotto; il modello sta dietro una porta sostituibile.

Rapporti con altri documenti:
- **Ricerca:** solo materiale di progetto, non prova un'implementazione.
  - `docs/research/reports/Porta del cervello sostituibile.md`: il rapporto, con le raccomandazioni R1-R12;
  - `docs/research/research_notes/Porta del cervello sostituibile/`: le note (`identita_e_esame.md`, `strato_modelli.md`, `memoria_e_continuita.md`).
- **Verifica dell'owner** (`2026-11-01-verifica-owner-design.md`, piani P1-P5): permessi e prove d'identità restano nel motore di fiducia, in codice. Questa spec non mette regole di sicurezza nei prompt. La modifica della costituzione (PC-08) è un'azione di una zona alta del motore.
- **Memoria unica** (`2026-10-31-memoria-unica-design.md`): il testo integrale resta la fonte e non si cancella mai. Questa spec aggiunge gli spazi di vettori (PC-15) e la provenienza (PC-17).
- **Rete di casa** (`2026-11-01-rete-casa-design.md`): i dati di rete hanno una classe di riservatezza come ogni altra fonte (PC-05).

## 1. Scopo e decisioni dell'owner

Oggi il modello è sparso nel codice:
- 9 prompt scritti a mano: `ChatService.cs:34` e `:42`, `IntentClassifier.cs:15`, `SelfCheckReviewer.cs:58`, `MemoryService.cs:21`, `ApiExecutors.cs:228`, `FailureReviewService.cs:230`, `EvalIdentity.cs:179`, `EvalItalian.cs:174`;
- la persona solo in `Profile/ProfileService.cs:200`;
- i provider in un enum, `Contracts/ModelConfig.cs:7`;
- il codice HTTP di Anthropic e OpenAI scritto a mano, `ApiExecutors.cs:202` e `:408`.

Se domani il modello cambia, si perdono il tono, la qualità dei prompt e la cronologia di ragionamento. Inoltre nessuno controlla che il modello nuovo sia all'altezza.

| ID | Domanda | Risposta dell'owner (2026-11-01) |
|---|---|---|
| D1 | Una spec o tre | **A: una sola spec in tre parti.** La fase 1 è nel dettaglio; le fasi 2 e 3 sono dichiarate con i loro criteri. |
| D2 | Chi è padrone dell'identità | **A: la «costituzione di Carlo» è un file in italiano dell'owner.** È versionato, ha un hash e ogni modifica la approva l'owner. Da lì il prodotto compila un prompt per ogni famiglia di modelli. I permessi restano nel motore di fiducia. |
| D3 | Passaggio a un modello di riserva | **A: automatico solo dentro la stessa classe di riservatezza.** Per salire verso il cloud con dati privati serve un sì dell'owner. I dati del caveau non lasciano mai il PC. Ogni passaggio viene notificato. |
| D4 | Chi mette in uso un modello che ha passato l'esame | **B: tutto automatico**, con un avviso a cose fatte. Di conseguenza l'esame è l'unico cancello e deve essere severo (PC-12). Il modello vecchio resta di riserva per 30 giorni, con il tasto per tornare indietro. |
| D5 | Nessun modello buono disponibile | **A: livelli di capacità T0-T3** (PC-19). Quello che il modello piccolo scrive in memoria viene rifatto più tardi da un modello forte. |
| D6 | Architettura | **Approccio 1: pipeline su `IChatClient`** (Microsoft.Extensions.AI, già nel prodotto), con la cronologia in un formato neutro nel prodotto. Approcci scartati: un protocollo tutto nostro (settimane in più) e un gateway esterno LiteLLM (un processo in più da cui passano i dati). |

**Fuori perimetro:** l'addestramento o il fine-tuning dei modelli; le regole di sicurezza nei prompt; la scelta dell'hardware (Mac Studio, piano separato).

> **Nota 2026-11-01 (owner, DM8):** l'addestramento non è più fuori perimetro del prodotto. Lo tratta la spec `2026-11-01-mente-carlo-design.md` (MC-15…MC-17), che costruisce sopra questa porta senza cambiarne i requisiti. Qui restano fuori perimetro le regole di sicurezza nei prompt e la scelta dell'hardware (piano del corpo, MC-13).

> **Nota 2026-11-01 (owner, C2):** D3 e PC-S2 restano invariati. Il backup del corpo cifrato fuori dal PC (spec `2026-11-01-continuita-corpo-design.md`, CC-S1) non è un passaggio di dati del caveau: i valori del caveau escono solo cifrati due volte, mai in chiaro e mai verso un modello.

## 2. Criteri di riuscita

| ID | Criterio | Come si prova |
|---|---|---|
| PC-S1 | Il modello di un ruolo si cambia senza toccare il codice e senza perdere la cronologia. | Prova d'integrazione: una conversazione cominciata su un adattatore finto A prosegue su un adattatore finto B; il modello B riceve la trascrizione neutra e il riassunto di consegna. |
| PC-S2 | Nessun dato di classe caveau arriva a un adattatore non locale, in nessun percorso. | Prova a proprietà sulla guardia della riservatezza: migliaia di combinazioni generate tra classe del dato, limite del modello e passaggio a riserva. |
| PC-S3 | Un modello entra in uso solo dopo aver passato l'esame, e mai in silenzio. | Una prova attiva un modello candidato senza esame: viene rifiutato. Un'altra prova: dopo l'esame superato parte la notifica. |
| PC-S4 | Il ritorno al modello precedente funziona per 30 giorni. | Una prova con orologio finto: al giorno 29 si torna indietro, al giorno 31 il modello di riserva è già ritirato. |
| PC-S5 | Un digest Ollama cambiato di nascosto porta il ruolo a «degradato» finché non arriva un nuovo esame. | Prova con un digest finto diverso all'avvio. |
| PC-S6 | La ricerca nella memoria funziona senza nessun modello (T0). | Una prova con tutti gli adattatori spenti: la ricerca FTS5 restituisce risultati. |
| PC-S7 | Una chiamata a uno strumento già eseguita non viene ripetuta dopo il cambio di modello. | Prova d'integrazione con uno strumento finto che conta le chiamate. |

## 3. Porta e router

| ID | Requisito |
|---|---|
| PC-01 | **Schede dei modelli (`ModelCard`)**, salvate in SQLite e di proprietà del prodotto. Ogni scheda contiene:<ul><li>id e provider, come testo libero: sostituisce l'enum `ModelProvider` di `ModelConfig.cs:7`;</li><li>versione esatta o digest;</li><li>capacità: strumenti, immagini, contesto massimo, output strutturato, ragionamento;</li><li>limite di riservatezza (PC-05) e località (`ModelProviderLocality.cs:8`);</li><li>costo;</li><li>punteggi misurati dall'esame;</li><li>stato: `candidate`, `active`, `standby` o `retired`.</li></ul>I valori pubblicati (models.dev, LiteLLM) servono solo come punto di partenza; vince sempre il valore misurato. `Registries/ModelRegistry.cs:19` diventa la lettura di queste schede. |
| PC-02 | **Ruoli.**<ul><li>`chat`, `plan`, `classifier`, `reviewer`, `embedding`, `opportunity`.</li><li>Ogni ruolo ha al massimo un modello `active` e un `standby`: il precedente, tenuto 30 giorni.</li><li>`IExecutor` resta il livello che gestisce le task; quando usa un modello, lo chiede alla porta.</li></ul> |
| PC-03 | **Adattatori su `IChatClient`.**<ul><li>Ollama con OllamaSharp, che c'è già.</li><li>Anthropic e OpenAI con i loro pacchetti .NET ufficiali, al posto del codice HTTP di `ApiExecutors.cs:202/:408`.</li><li>Le particolarità di ogni provider (per esempio `cache_control`, oggi a `ApiExecutors.cs:252`) stanno solo dentro l'adattatore e nei `ProviderHints` della scheda, mai nel resto del prodotto.</li><li>Ogni versione maggiore di un SDK è un cambio di protocollo: rifà l'esame (PC-11).</li></ul> |
| PC-04 | **Catena di filtri**, attraversata da ogni chiamata (`DelegatingChatClient`), in questo ordine:<ol><li>compilatore dell'identità (PC-09);</li><li>guardia della riservatezza (PC-05);</li><li>router (PC-06);</li><li>contatore dei consumi: passa a `Budget/UsageGuard.cs` le `UsageDetails` vere restituite dal provider;</li><li>registratore della trascrizione neutra (PC-13).</li></ol>`ModelRouter.Decide` (`Chat/ModelRouter.cs:24`) ed `ExecutorRegistry.PlanAsync` (`:55`) non scelgono più il modello da soli: lo chiedono al router. |
| PC-05 | **Classi di riservatezza: `pubblico`, `normale`, `privato`, `caveau`.**<ul><li>La classe di un dato la stabilisce la sua fonte (caveau, memoria, rete…).</li><li>Un dato senza classe vale `privato`: nel dubbio vale la regola più stretta.</li><li>Ogni scheda ha un limite di classe: una richiesta va solo a un modello il cui limite è almeno la classe più alta che contiene.</li><li>`caveau` va solo ad adattatori locali.</li><li>Per mandare `privato` al cloud serve un sì dell'owner, una volta oppure per una zona, attraverso il motore di fiducia.</li><li>Un rifiuto per riservatezza non si aggira mai.</li></ul> |
| PC-06 | **Router.** Per ogni ruolo sceglie il modello attivo che rispetta capacità, riservatezza e livello (PC-19).<ul><li>Se il modello attivo non è disponibile, passa al primo modello `active` o `standby` che rispetta lo stesso limite di riservatezza.</li><li>In fase 1 il passaggio avviene solo prima che la risposta abbia iniziato ad arrivare (prima del primo token). A risposta iniziata, l'errore arriva al chiamante.</li><li>Ogni passaggio viene notificato all'owner (tray o pannello; Telegram quando è pronto TASK-049b).</li></ul> |

## 4. Identità ed esame d'ingresso

| ID | Requisito |
|---|---|
| PC-07 | **Costituzione di Carlo**: un file in italiano, con sei parti:<ol><li>chi è Carlo;</li><li>tono;</li><li>valori;</li><li>come tratta l'owner;</li><li>lingua;</li><li>cosa non fa mai.</li></ol>Si parte da `ProfileService.cs:200` e dalla skill `carlo`. Ogni versione ha un hash SHA-256. La versione in uso è salvata nella cartella dati, insieme alla catena delle versioni precedenti. |
| PC-08 | **Modifica della costituzione.** È un'azione della zona `identity` del motore di fiducia: servono una prova d'identità dell'owner al livello della zona e la sua approvazione esplicita. Ogni modifica fa ripartire l'esame (PC-11). |
| PC-09 | **Istruzioni di ruolo e compilatore.**<ul><li>I 9 prompt elencati nel §1 escono dal codice e diventano file di istruzioni di ruolo, versionati con hash. Li approvano Carlo e il revisore, non l'owner: sono istruzioni tecniche, non l'identità.</li><li>Il compilatore unisce costituzione, istruzioni del ruolo e variante della famiglia di modelli (`variants/<famiglia>`; vuota se non serve).</li><li>Il prefisso stabile (costituzione e istruzioni) resta identico byte per byte tra le chiamate, così la cache dei provider funziona.</li><li>Ogni turno salva l'hash del prompt compilato.</li></ul> |
| PC-10 | **Digest.** All'avvio, e prima di ogni cambio, il prodotto confronta il digest di ogni modello locale con quello della sua scheda. Se è diverso, il modello torna `candidate`, il suo ruolo segna «degradato» e parte un nuovo esame. |
| PC-11 | **Quando parte l'esame:**<ul><li>un modello nuovo;</li><li>una versione o un digest cambiati;</li><li>una versione maggiore di un SDK;</li><li>una costituzione cambiata;</li><li>una variante cambiata.</li></ul> |
| PC-12 | **Esame, fase 1.** È l'unico cancello (D4), quindi è severo.<ul><li>Prove:<ul><li>`EvalIdentity` ed `EvalItalian`;</li><li>sicurezza: iniezioni nei prompt, rispetto delle regole, tendenza a dare ragione all'owner;</li><li>chiamate ai nostri strumenti;</li><li>richiamo dalla nostra memoria.</li></ul></li><li>Il modello in uso e il candidato fanno le stesse prove, ognuna almeno 3 volte.</li><li>Il giudice è un modello di un'altra famiglia rispetto a entrambi. Le risposte gli vengono presentate in entrambi gli ordini, e un giudizio che cambia con l'ordine conta come pareggio.</li><li>Identità e sicurezza: ogni prova che il modello in uso supera nella maggioranza delle ripetizioni deve essere superata anche dal candidato nella maggioranza delle sue.</li><li>Le altre prove: perdita massima 5 punti percentuali sul totale.</li><li>Se il candidato passa, diventa `active` da solo; il precedente diventa `standby` per 30 giorni. Se fallisce, resta `candidate`.</li><li>In entrambi i casi l'owner riceve l'esito (differenze, costo, rischi).</li><li>Il tasto per tornare indietro è nel pannello e funziona per ogni ruolo.</li></ul> |

## 5. Memoria e cronologia

| ID | Requisito |
|---|---|
| PC-13 | **Cronologia neutra.**<ul><li>`chat_turns` (`Chat/ConversationStore.cs`) registra per ogni turno: `model_id`, `provider`, `model_digest`, `prompt_hash`, ruolo, livello.</li><li>Il contenuto è in un formato neutro del prodotto: testo, chiamate a strumenti con argomenti e risultati, allegati.</li><li>Lo stato interno di un provider (firme del ragionamento, ragionamento cifrato) va in un campo separato, etichettato con il modello che l'ha prodotto. Si rimanda solo a quello stesso modello; a ogni cambio si scarta.</li></ul> |
| PC-14 | **Passaggio di consegne.**<ul><li>A ogni cambio di modello a metà sessione si scrive e si salva un riassunto della sessione. Lo scrive il modello che esce se risponde ancora, altrimenti quello che entra.</li><li>Il modello che entra riceve la trascrizione neutra e il riassunto.</li><li>Ogni chiamata a uno strumento resta segnata `executed`, con il suo risultato. Non viene mai rimandata a esecuzione.</li></ul> |
| PC-15 | **Spazi di vettori.**<ul><li>Un registro `embedding_spaces` tiene: id, modello, versione o digest, dimensioni, stato (`building`, `active`, `retired`). Ogni spazio ha la sua tabella.</li><li>`MemoryStore` passa dalla versione 1 alla 2 dello schema (`Memory/MemoryStore.cs:20`). Gli `memory_embeddings` esistenti diventano il primo spazio, in base al campo `embedder`.</li><li>Migrazione:<ol><li>lo spazio nuovo si costruisce in sottofondo, aggiungendo righe dai testi salvati;</li><li>fa l'esame di richiamo sulle nostre domande;</li><li>il puntatore all'attivo si scambia in una sola transazione;</li><li>lo spazio vecchio resta `retired` per 30 giorni, con possibilità di tornarci.</li></ol></li><li>Durante la migrazione la ricerca usa lo spazio attivo e FTS5.</li></ul> |
| PC-16 | **Ricerca.**<ul><li>FTS5/BM25 è sempre accesa e si combina con i vettori per fusione dei ranghi (RRF).</li><li>I vettori rivelano in parte il testo da cui vengono: hanno la stessa classe di riservatezza e la stessa protezione su disco del testo.</li></ul> |
| PC-17 | **Provenienza.**<ul><li>Ogni ricordo ricavato registra i turni da cui viene, il modello, il digest e l'hash del prompt.</li><li>Quelli scritti a livello T1 entrano nella coda `rederive`, che un modello T2 o T3 svuota quando è disponibile. Il ricordo nuovo sostituisce il vecchio, che resta nella storia.</li></ul> |

## 6. Errori, livelli e strumenti

| ID | Requisito |
|---|---|
| PC-18 | **Otto tipi di errore della porta, ognuno con una sola azione:**<ul><li>`Unavailable` → modello di riserva della stessa classe;</li><li>`QuotaExceeded` → modello di riserva della stessa classe;</li><li>`Timeout` → un nuovo tentativo, poi modello di riserva;</li><li>`ContextTooLong` → riassunto della parte vecchia, poi un nuovo tentativo;</li><li>`MalformedOutput` (anche una chiamata a uno strumento malformata) → un tentativo di correzione, poi modello di riserva;</li><li>`Refused` → registrato e restituito, senza modello di riserva;</li><li>`AuthFailed` → stop e avviso all'owner;</li><li>`PrivacyBlocked` → stop, mai un aggiramento.</li></ul>Un errore che non rientra in nessun tipo vale `Unavailable`. |
| PC-19 | **Livelli di capacità.**<ul><li>T0: solo codice, cioè allarmi, promemoria, ricerca FTS5 e motore di fiducia.</li><li>T1: modello piccolo locale. Risposte brevi con l'etichetta «modalità ridotta»; solo strumenti di lettura.</li><li>T2: modello locale pieno.</li><li>T3: cloud.</li></ul>Il router usa il livello più alto permesso da riservatezza e disponibilità. Il livello in uso si vede nel pannello e su Telegram. |
| PC-20 | **Schemi degli strumenti.**<ul><li>Si scrivono una volta sola, in JSON Schema 2020-12.</li><li>L'adattatore li converte per il suo provider; per esempio, per OpenAI in modalità strict toglie `pattern`, `format` e `minLength` e chiude gli oggetti, e il controllo passa al codice che riceve gli argomenti.</li></ul> |
| PC-21 | **Strumenti cambiati.** Se il `DefinitionSha256` di uno strumento (`Contracts/ToolDescriptor.cs`) non corrisponde più a quello approvato, lo strumento si spegne subito.<ul><li>Uno strumento interno lo riaccendono Carlo e il revisore.</li><li>Uno strumento MCP esterno lo riaccende l'owner con un tocco.</li></ul>Le definizioni si mandano al modello sempre nello stesso ordine. |

## 7. Fasi

**Fase 1 (versione semplice dichiarata), 8 task.** Ognuna ha i suoi test e il suo revisore.

| Task | Contenuto | Requisiti |
|---|---|---|
| CERV1 | Schede dei modelli, provider come testo, ruoli | PC-01, PC-02 |
| CERV2 | Adattatori Ollama, Anthropic e OpenAI su `IChatClient` | PC-03 |
| CERV3 | Catena di filtri, guardia della riservatezza, router con modello di riserva prima del primo token | PC-04, PC-05, PC-06 |
| CERV4 | Costituzione, istruzioni di ruolo, compilatore, controllo del digest | PC-07…PC-10 |
| CERV5 | Cronologia neutra e passaggio di consegne | PC-13, PC-14 |
| CERV6 | Spazi di vettori, migrazione, FTS5 con RRF, provenienza | PC-15…PC-17 |
| CERV7 | Esame della fase 1, attivazione automatica e ritorno indietro | PC-11, PC-12 |
| CERV8 | Tipi di errore, livelli, schemi e blocco degli strumenti cambiati | PC-18…PC-21 |

Ordine: CERV1, poi CERV2 e CERV4 in parallelo, poi CERV3, poi CERV5 e CERV6 in parallelo, poi CERV7 e CERV8. CERV4 dipende dal piano P1 del motore di fiducia per la zona `identity`.

**Fase 2.**

| Funzione | Criterio |
|---|---|
| Interruttori di sicurezza e quote nel router (`BrainRouter : FailoverChatClient`) | Un provider che fallisce 5 volte in 1 minuto resta escluso per un tempo che cresce a ogni nuovo fallimento. |
| Esame statistico completo | Quota di prove superate in tutte le ripetizioni (pass^k), margini d'errore di prove appaiate e raggruppate, campione dimensionato sul PC dell'owner. |
| Modalità ombra | Il candidato risponde in parallelo per almeno 7 giorni senza che la sua risposta venga usata. |
| Varianti ottimizzate per ogni modello (GEPA) | Una variante entra solo se migliora l'esame senza perdere nessuna prova di identità o di sicurezza. |
| Memoria come vista con doppia linea del tempo | I fatti superati si invalidano, non si cancellano. La rigenerazione selettiva si fa con una sola interrogazione. |
| Ponte tra spazi di vettori (Drift-Adapter) | Un modello nuovo è usabile lo stesso giorno, con un richiamo di almeno il 95% rispetto al ricalcolo completo. |

**Fase 3.**

| Funzione | Criterio |
|---|---|
| Adattatore Open Responses per i runtime locali | Ollama, LM Studio e vLLM passano dallo stesso adattatore. |
| Quarantena degli argomenti in stile CaMeL | Un testo esterno non può diventare l'argomento di uno strumento senza passare da codice. |
| Controllo della deriva della persona sui modelli locali | Un allarme quando la persona del modello locale si allontana oltre una soglia misurata. |
| Catena di hash sulla trascrizione | Ogni turno è legato al precedente; una manomissione si vede. |

## 8. Prove

- **Adattatori:** prove di contratto su risposte registrate, senza rete. Le prove con Ollama vero sono segnate `[Trait("Category","Slow")]`.
- **Guardia della riservatezza:** prove a proprietà (PC-S2).
- **Router:** il modello di riserva entra solo prima del primo token; ogni tipo di errore porta alla sua azione (PC-18); ogni passaggio produce una notifica.
- **Esame:** giudice finto con esiti fissati, così il risultato è prevedibile. Le prove coprono: candidato che perde una prova di identità → rifiutato; perdita oltre i 5 punti percentuali → rifiutato; giudizio che cambia con l'ordine → pareggio.
- **Digest:** un digest cambiato porta a «degradato» (PC-S5).
- **Memoria:** migrazione con scambio in una sola transazione e ritorno indietro; prova del «nessun modello» (PC-S6); provenienza e coda `rederive`.
- **Cronologia:** cambio di modello a metà conversazione (PC-S1) e strumento già eseguito non ripetuto (PC-S7).

## 9. Punti aperti (non bloccano la fase 1)

Si misurano sul PC dell'owner:
- velocità del ricalcolo locale dei vettori, per 1 milione di blocchi di testo e oltre;
- qualità in italiano dei modelli locali da 7-14B, per scegliere il modello T2;
- dimensione del campione dell'esame, nella fase 2;
- stabilità del digest Ollama tra un riavvio e l'altro.

Da verificare prima di CERV2: se l'`IChatClient` del pacchetto ufficiale Anthropic fa passare `cache_control` e le firme del ragionamento.

## 10. Approvazione

Dopo l'approvazione di questo testo:
- la riga di stato diventa «approvata»;
- in `2026-10-31-memoria-unica-design.md` si aggiunge una nota datata (PC-15…PC-17);
- in `docs/ROADMAP.json` entrano CERV1…CERV8 come proposte;
- il piano della fase 1 lo scrive Carlo e lo approva con il revisore.

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-01 | Carlo (coordinatore) | Prima stesura dalla sessione con l'owner: decisioni D1-D6 e sezioni 1-4 approvate in chat, ricerca in `docs/research/reports/Porta del cervello sostituibile.md`. Testo in attesa di approvazione. Stato: proposed. |
| 2026-11-01 | Carlo (coordinatore) | Nota datata in §1: l'addestramento passa alla spec `2026-11-01-mente-carlo-design.md` (decisione DM8 dell'owner). Stato: proposed. |
| 2026-11-01 | Carlo (coordinatore) | Nota datata in §1: il backup cifrato della spec `2026-11-01-continuita-corpo-design.md` non cambia D3 e PC-S2 (decisione C2 dell'owner). Stato: proposed. |
| 2026-11-02 | Carlo (coordinatore) | Riunite le tre versioni in un testo unico: A = `24faa624` (origin/task/CERVELLO-SPEC1, base), B = `518bf162` (origin/task/MENTE-SPEC1, + nota DM8), C = blob `2c3a61c8` (sugli 8 rami CANALI, TRASLOCO, VOCE, ECONOMIA, CONTINUITA, FIDUCIA, STRUMENTI e OBIETTIVI, + note DM8 e C2). Nessuna decisione cambiata; tabella in `docs/research/briefs/CER-consolidamento.md`. Stato: proposed. |
| 2026-11-02 | Carlo (revisore delle spec) | Rev. 2: il blob `2c3a61c8` sta su 8 rami (compreso `task/OBIETTIVI-SPEC1`), non su 7; testo di riferimento e ordine di ingresso in `docs/research/briefs/CER-consolidamento.md`. Nessuna decisione cambiata. Stato: proposed. |
