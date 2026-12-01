# Pannello "Strumento" — design (Filo · Battito · Nucleo)

| Campo | Valore |
|---|---|
| Data | 2026-10-29 |
| Stato | proposto (direzione visiva approvata dal proprietario il 2026-10-29; rivisto lo stesso giorno dopo revisione indipendente e prova con dati reali, §15) |
| Sostituisce | la pagina unica `/assistant` a card impilate (TASK-005 e successivi): resta come storia |
| Prototipo | `docs/design/pannello-strumento/anteprima.html`, generato da `src/` con `build.py` (un file per modulo, caratteri incorporati, 7 scenari tra cui un'istantanea di dati reali). Solo design, NON codice di prodotto |
| Requisiti a monte | `docs/PROGETTAZIONE_RYZHUKASSISTANT.md` §24 "Pannello" (adattivo, viste personalizzabili, dettagli con prove, italiano semplice) |

Decisione del proprietario (2026-10-29): «Se ci sarà bisogno di rilevare dati in più o creare funzionalità lo faremo. Tu progetta.»
Questo documento quindi progetta l'esperienza completa. Dove un dato non esiste ancora lo segna come **[NUOVO]** in §9: in quel caso la vista mostra «non ancora rilevato», mai un valore inventato.

---

## 1. Problema e obiettivo

Oggi `/assistant` è una pagina sola con circa 22 card impilate, alta circa 24.000 px una volta collegata. Mancano tre cose:
- un punto che dica in 5 secondi «va tutto bene / serve una tua decisione»;
- una gerarchia: approvazioni e allarmi stanno dove capita;
- una chat in primo piano: oggi è una card tra le altre.

Sul telefono la pagina è praticamente inutilizzabile.

**Obiettivo.** Un pannello unico, mai visto prima, che sia:
1. **conversazionale**: la chat è il centro;
2. **calmo ma completo**: tutto sotto controllo con uno sguardo, dettaglio a un clic;
3. **trasparente**: si vede dal vivo cosa fa la rete dell'assistente, cosa ha visto, cosa ha prodotto e su quali ricordi si basa;
4. **preciso nello stile**: linee nette, niente sfocature;
5. **modulare**: ogni area si aggiorna toccando solo il suo modulo.

**Criteri di successo**
- Aprendo il pannello il proprietario capisce lo stato e le decisioni in attesa **senza scorrere**.
- Ogni azione dell'assistente è ispezionabile fino al contenuto (contesto, uscita, catena, prova firmata) in **≤ 3 clic**.
- Su telefono (390 px) tutte le funzioni principali sono raggiungibili **senza scorrimento orizzontale**.
- Aggiungere o cambiare un'area tocca **un solo modulo** più il registro dei moduli.

## 2. Principi (da ricerca, ottobre 2026)

| Principio | Fonte di ispirazione | Effetto sul design |
|---|---|---|
| La conversazione è l'interfaccia; le viste compaiono quando servono | generative UI "controllata" (catalogo fisso di componenti) | l'assistente risponde con **schede vive** scelte da un catalogo verificato, mai HTML libero |
| Calm technology: informazione al posto giusto, non meno informazione | Amber Case, IDEO | periferia silenziosa (Battito); l'attenzione si chiede solo per rischi e decisioni |
| Approvazione umana con contesto completo e default sicuro | letteratura HITL 2026 | ogni richiesta mostra perché, effetto, anteprima e rischio; se non rispondi, **non fa nulla e riavvisa** |
| Calma e coerenza, pochi separatori, testo inattivo attenuato | refresh UI di Linear (03/2026) | gerarchia con peso tipografico e colore, non con riquadri |
| Filetti 1 px al posto delle ombre, quasi monocromo, mono per i dati | Vercel Geist | stile "strumento di precisione" (§7) |
| Griglia, crocini, tacche, alta densità | interfacce di telemetria industriale | Nucleo come radar o oscilloscopio |
| Osservabilità degli agenti: grafo, traccia, linea del tempo sincronizzati | OpenSearch Agent Traces, OpenLIT, Agent Flow | Rete + Comunicazioni + Catena |
| Sicurezza parola per parola dai logprob | LLMbench, Transformer Lab | Pensiero in diretta: parole incerte sottolineate |

## 3. Architettura dell'informazione

```
┌──────────────────────────── BATTITO (striscia fissa) ────────────────────────────┐
│ logo-costellazione · STATO · segni vitali · Cerca/comanda (Ctrl K) · FERMA TUTTO │
├──────┬──────────────────────────────────────────────────────┬────────────────────┤
│LENTI │                    FILO (chat)                        │   DA DECIDERE      │
│      │  messaggi + schede vive + pensiero in diretta         │   richieste ordinate│
│Nucleo│                                                       │   per urgenza       │
│Adesso│  ┌── una Lente o il Nucleo si apre QUI, sopra il ──┐  │   ───────────────   │
│Lavori│  │   Filo, senza cambiare pagina (Esc chiude)       │  │   Fatto da solo    │
│Soldi │  └──────────────────────────────────────────────────┘  │   oggi + registro  │
│Sicur.│  [ composer: testo · voce · allegati · "/" comandi ]  │                    │
│Sist. │                                                       │                    │
│Memor.│                                                       │                    │
└──────┴──────────────────────────────────────────────────────┴────────────────────┘
```

Tutti i livelli stanno in **una sola pagina** (`/assistant`), senza ricaricamenti.
- Lo stato di navigazione vive nell'hash dell'URL (es. `#nucleo/comunicazioni?coppia=core,cc`), così il tasto indietro del browser funziona e un link porta a una vista precisa.
- Nell'hash non va **mai** un token o un dato sensibile.

### 3.1 Dalle 22 sezioni di oggi alle Lenti

| Lente | Contiene (sezioni di oggi assorbite) |
|---|---|
| **Nucleo** | Grafo (`GraphPanel`), Tracce (`TracesPanel`), Percezioni ed eventi; nuove viste Comunicazioni e Memoria |
| **Adesso** | Panoramica, missioni in corso, agenti al lavoro (Attività agenti), eventi recenti |
| **Lavori** | Obiettivi, Coding tasks, Opportunità, Ricerca web, Commerciale, Roadmap ("A che punto siamo") |
| **Soldi** | Budget, tetti, previsioni, crediti modelli |
| **Fiducia** (§16) | Livello di autonomia e autonomia per area, regole in italiano provate sul passato, punti di ripristino |
| **Sicurezza** | Permessi, registro firmato, i tuoi accessi, arresto di emergenza (le regole del proprietario si scrivono in Fiducia) |
| **Sistema** | Salute, Pagella (autovalutazione), Sensi, PC, Modelli, Esecutori, Funzioni disponibili, Voce |
| **Memoria** | scorciatoia per Nucleo → Memoria, più l'elenco modificabile (memoria di lavoro e a lungo termine) |

## 4. Componenti

### 4.1 Battito (striscia superiore, sempre visibile)
- **Logo-costellazione.** Piccolo canvas: 7 punti attorno a un nucleo che prende il colore dello stato. È **fermo**; fa un solo giro breve (≤ 1,5 s) quando succede qualcosa di rilevante (WCAG 2.2.2: niente movimento continuo accanto alla chat). Un clic apre il Nucleo.
- **STATO.** Quadratino che lampeggia a scatti con un'etichetta:
  - «Tutto tranquillo»: verde;
  - «Serve attenzione»: ambra, appena c'è almeno una decisione in attesa (il motivo dice quante e la scadenza più vicina), un tetto vicino o un controllo di salute non verde;
  - «Urgente»: rosso, per un rischio, un'anomalia, una spesa inattesa o un blocco.
  - Il testo aggiunge il motivo principale (es. «· 3 decisioni ti aspettano»).
- **Segni vitali**, al massimo 3 e scelti dai moduli (§6): Salute (controlli verdi / totali), Spesa del mese con mini-barra rispetto al tetto, Agenti al lavoro. Un valore sconosciuto si scrive «—», mai «0».
- **Ordine di rinuncia quando manca spazio:** prima l'orologio (sotto 1440 px), poi il terzo segno vitale (1280), poi il motivo dello STATO e il secondo segno vitale (1100). Il motivo resta visibile il più a lungo possibile: lo STATO senza motivo può sembrare «calmo» mentre la colonna dice «3 in attesa».
- **Orologio di bordo:** ora corrente e tempo di attività del servizio, in mono, tra due filetti verticali.
- **Cerca o comanda (Ctrl K)** apre la palette (§4.7).
- **FERMA TUTTO** chiama l'arresto di emergenza (`POST /emergency-stop`).
  - Chiede una conferma esplicita: tenere premuto 1 s (mouse, tocco, oppure Spazio/Invio da tastiera); il bottone si riempie di rosso durante la pressione.
  - Dopo l'arresto la striscia diventa rossa con «Fermato alle hh:mm · Riprendi».

### 4.2 Filo (centro)
- Conversazione unica in italiano (`POST /chat`, `GET /chat/{id}`).
- Le risposte possono contenere **schede vive** dal catalogo (§4.3).
- Ogni scheda ha:
  - un titolo con un'etichetta mono a destra (fonte o momento);
  - 1–3 azioni successive, come chip;
  - la riga «Fonte: … · vedi le prove», un link alla traccia o all'evento firmato.
- **Riepilogo del mattino** (`GET /summary/morning`): primo messaggio del giorno, scheda «Mentre dormivi».
- **Proposte da confermare**: un piano generato diventa una scheda con «Conferma» (`POST /chat/proposals/{id}/confirm`).
- **Composer:** testo, voce (premi e parla: `/voice/press`, `/voice/release`), allegati, `/` per i comandi.
  - Mostra il modello e il contesto attivi («Modello locale · contesto tutto»). Il contesto cambia quando la chat parte da una Lente.

### 4.3 Catalogo delle schede vive (generative UI controllata)
Il server **non** invia markup: invia `{ kind, data }`, e il pannello ha un renderer per ogni `kind`, che usa solo `textContent`. Un `kind` sconosciuto diventa testo semplice.

| kind | Contenuto | Azioni tipiche |
|---|---|---|
| `brief` | elenco risultati e problemi | apri lavoro, mostra opportunità, «perché?» |
| `money` | disponibile / speso / incassato, barra per categoria | apri lente Soldi, imposta un tetto |
| `mission` | passi con stato (fatto, in corso, da fare, da approvare), avanzamento, costo stimato | dettagli, pausa, annulla |
| `approval` | come una card di Da decidere (§4.4) | approva, rifiuta, chiedi |
| `goal` | obiettivo con percentuale e prossima azione | apri, delega |
| `table` | massimo 8 righe e colonne | apri la lente di origine |
| `chart` | serie temporale semplice (linea o barre), soglie | — |
| `trace` | mini-catena dei passi | apri in Comunicazioni |
| `thinking` | Pensiero in diretta (§4.5) | apri in Comunicazioni |

### 4.4 Da decidere (colonna destra, non scorre via)
- Fonti, unite e ordinate per urgenza:
  - `GET /approvals`;
  - `GET /owner-requests`;
  - missioni in attesa di approvazione (`/missions`);
  - proposte di regole (`/owner-rules`);
  - bozze da revisione errori (`/failures/review`).
- **Card:**
  - in alto: area · tipo e un badge di rischio con bordo (BASSO / MEDIO / ALTO / ESTERNO);
  - titolo come domanda;
  - campi **Perché**, **Effetto** e, se serve, **Anteprima** esatta (destinatari, oggetto, importo, percorso);
  - azioni: Approva (primaria), Rifiuta, Chiedi (apre il Filo con la domanda già scritta).
- **Riga di scadenza** sempre presente: «Se non rispondi entro 4 h: non faccio nulla e ti riavviso» oppure «Nessuna scadenza».
- **Gerarchia:** solo la card in cima ha il bottone primario pieno; le altre lo hanno a contorno (si riempie al passaggio o al focus), così la colonna non ruba la scena al Filo.
- **Barra laterale della card = colore del rischio** (basso verde, medio ed esterno ambra, alto rosso), coerente con il badge.
- **Raggruppamento:** le richieste simili (stessa area, stesso tipo, stesso rischio) diventano una card con il badge «×N» che non viene mai troncato, il titolo «Approvi N richieste simili di …?», l'elenco delle prime 3 e i bottoni «Approva tutte» / «Una per una».
- **Il rischio ALTO non si approva in blocco**: per ciascuna serve una conferma a due passi.
- Sotto c'è **Fatto da solo oggi**: le ultime azioni autonome, con il link «apri il registro».
- Su telefono diventa la tab «Da decidere» con il contatore.

### 4.5 Pensiero in diretta (dentro il Filo)
Mentre l'assistente risponde, la scheda `thinking` mostra tre cose:
1. **Nastro dei passi**: una pastiglia per ogni passo, con nome e durata (Memoria · Registro budget · Modello locale · Verifica). Il passo corrente ha il bordo blu; quelli futuri sono attenuati.
2. **Testo in streaming parola per parola**:
   - sicurezza media (p tra 0,4 e 0,7): sottolineatura blu tratteggiata;
   - sicurezza bassa (p < 0,4): linea ambra piena;
   - sopra 0,7 nessun segno;
   - un **riquadro** (al passaggio del mouse o al focus da tastiera) mostra la probabilità e le 3 alternative con la loro percentuale;
   - la sottolineatura copre solo la parola, mai lo spazio prima.
3. **Metadati in mono:** token, token/s, costo, numero di fonti e legenda della sicurezza.

Se il modello non fornisce i logprob (es. OpenRouter), la sottolineatura **non compare** e la legenda dice «sicurezza non disponibile per questo modello».

### 4.6 Lenti (fogli sopra il Filo)
- **Struttura comune:**
  - intestazione: titolo, sottotitolo in una riga e azioni («Nuova voce»…), più «Chiudi Esc»;
  - **schede interne** (es. Soldi: Panoramica · Movimenti · Limiti · Previsioni);
  - corpo su **griglia a 12 colonne** di widget (§4.8);
  - in fondo, la barra **«Chiedi all'assistente su questa lente…»**, che apre il Filo con il contesto della lente.
- Una lente si apre sopra il Filo (che resta in memoria) con transizione 180 ms di sola opacità e spostamento, senza sfocatura.
- Le **viste sono personalizzabili** (requisito §24):
  - il proprietario può nascondere, riordinare e ridimensionare (4 / 8 / 12 colonne) i widget di una lente;
  - le preferenze stanno sul server **[NUOVO]** (non in localStorage, regola del pannello), per utente e per lente;
  - c'è un comando «Ripristina».

### 4.7 Palette comandi (Ctrl K, oppure `/` nel composer)
- Ricerca unica su:
  - azioni (registra spesa, nuovo obiettivo, metti in pausa tutto…);
  - lenti e viste;
  - elementi (obiettivi, missioni, opportunità, ricordi);
  - una richiesta libera, «Chiedi all'assistente: …».
- Gruppi: Apri · Azioni · Da decidere · Chiedi. Filtra davvero mentre scrivi (anche senza accenti); frecce per scegliere, Invio per eseguire, Esc chiude solo la palette.
- Accessibilità: finestra modale con campo `combobox` + elenco `listbox` (`aria-activedescendant`); il focus resta nella palette finché è aperta.
- Ogni azione che modifica qualcosa passa dagli **stessi endpoint e conferme** dei bottoni: la palette non salta mai una conferma.

### 4.8 Widget (blocchi delle Lenti)
Il set base, tutti nello stile di §7:
- `metric`: etichetta mono maiuscola, numero grande e sottotitolo;
- `meter`: barra 4 px squadrata con percentuale;
- `series`: linea 1,5 px con area piatta al 10%, soglie tratteggiate rosse;
- `table`: righe 1 px, numeri allineati a destra;
- `list`: elenco con un pallino quadrato per categoria;
- `timeline`: barre orizzontali stile waterfall.

## 5. Nucleo (la vista "spettacolare", tre modi)
Il Nucleo occupa l'area del Filo e si apre dal logo o dalla lente Nucleo.
- **Intestazione:** il titolo in mono maiuscolo, poi i segmenti **RETE · COMUNICAZIONI · MEMORIA**, il badge **Osservazione invisibile** (§5.4), il badge **DAL VIVO** e «Chiudi Esc».
- **Il Nucleo usa tutta la larghezza:** mentre è aperto, in tutti e tre i modi, la colonna Da decidere si ripiega nel contatore del Battito.
- **Il dettaglio non galleggia mai sopra il disegno:** sta in una **colonna destra fissa** (300 px). Senza selezione la colonna elenca tutti i nodi (o i ricordi) raggruppati per colore: è la legenda e insieme la via d'accesso da tastiera.
- **Fascia inferiore:** cronaca degli eventi a sinistra, macchina del tempo e onde vive a destra.
- **«Ferma animazione»** nell'intestazione blocca ogni movimento della vista (i dati continuano ad arrivare); con `prefers-reduced-motion` è già fermo e il bottone sparisce.

### 5.1 Rete
- **Fondo da strumento:**
  - 4 anelli ellittici concentrici, alternati pieni e tratteggiati;
  - due assi e 72 tacche sull'anello esterno (lunghe ogni 30°);
  - etichette 000 / 090 / 180 / 270;
  - un breve **segmento blu che scorre sulla ghiera** (1 giro ogni ~20 s), solo quando c'è traffico. Niente lancetta sopra il grafo: sembrava un collegamento.
- **Nodi**, da `GET /graph`:
  - al centro Ryzhuk, con una corona di 36 tacche;
  - **anello = distanza dal nucleo** nel grafo (1, 2, 3 passi);
  - primo anello: l'intero giro è diviso tra le famiglie in proporzione al numero di nodi, con uno spazio vuoto tra una famiglia e l'altra (modelli in alto, poi agenti, sicurezza, memoria, strumenti);
  - anelli successivi: ogni nodo nasce all'angolo medio dei suoi genitori, poi i vicini si distanziano di almeno 38 px (un permesso sta sotto lo strumento che lo usa);
  - **livello di dettaglio:** oltre 9 nodi della stessa famiglia sullo stesso anello, i restanti diventano un riquadro tratteggiato «+N strumenti»; i nodi senza collegamenti (nei dati reali 19 permessi su 24) diventano un solo riquadro «N permessi senza collegamenti» sull'anello esterno. Clic sul riquadro = elenco nella colonna destra;
  - gli esecutori di `/executors` che il grafo non contiene vengono aggiunti come nodi (finché il grafo non li include, **[NUOVO]**);
  - un nodo non raggiungibile ha il bordo tratteggiato e l'etichetta attenuata.
  - Ogni nodo è un cerchio con il fondo pieno, un bordo da 1,5 px del colore di categoria e un punto centrale.
  - **Etichette senza collisioni:** mono maiuscolo con un rettangolo di fondo che «buca» le linee sotto; per ognuna si prova sotto, sopra, a destra e a sinistra del nodo e si tiene il primo posto libero; se non c'è posto l'etichetta resta nel suggerimento e nella colonna destra.
- **Colori di categoria** (fissi, usati ovunque):

| Categoria | Colore |
|---|---|
| Modelli | `#8ea2ff` |
| Agenti ed esecutori | `#b18cff` |
| Strumenti | `#3fd99a` |
| Memoria | `#ffb648` |
| Sicurezza | `#ff5e6e` |
| Nucleo | `#ededef` |

- **Messaggi**, da `GET /graph/events` (stream):
  - ogni evento è un **quadratino** di 3 px con scia di 8 quadratini da 1,6 px, lungo il collegamento (linea retta);
  - all'arrivo il nodo destinatario mostra un **anello che si espande** (14 px in circa 1 s);
  - il filo attivo prende il colore del mittente, gli altri sono bianchi al 10%.
- **Selezione:** quattro **angoli di mira** attorno al nodo. La colonna destra mostra:
  - tipo e cosa sta facendo;
  - stato, messaggi nell'ultima ora, token/s, costo di oggi, sparkline di 60 minuti;
  - azioni: Apri la traccia, Chiedi cosa sta facendo, Pausa (solo per missioni ed esecutori; passa da `/missions/{id}/pause`).
- **Doppio clic su un filo**: apre Comunicazioni filtrate su quella coppia.
- **Cronaca:** fascia inferiore sinistra, 5 righe mono `hh:mm:ss rz.<tipo> → <riassunto>`; dalla terza riga il testo passa a `--dim` (mai sotto 4,5:1).
- **Macchina del tempo**, nella fascia inferiore:
  - istogramma della densità eventi nelle ultime 24 h, con le ultime ore in blu e una testina rossa «ora»;
  - **Riavvolgi** riproduce gli eventi da `/events/history` sul grafo a velocità 10×, 60× o 600×;
  - durante la riproduzione il badge DAL VIVO diventa «RIPRODUZIONE hh:mm».
- **Onde vive:** CPU, GPU, RAM, token/s del modello locale e messaggi al minuto.
  - Fonti: `/hardware-profile` e la percezione dei processi; la serie di campioni di CPU/GPU è **[NUOVO]**.

### 5.2 Comunicazioni (ispettore dal vivo)
- **Barra filtri:**
  - testo libero (nodo, tipo, contenuto, importo);
  - chip di categoria: Tutto · Modelli · Agenti · Strumenti · Memoria · Sicurezza;
  - chip «Coppia: A ⇄ B ✕».
- **Flusso** (sinistra, stile analizzatore di traffico):
  - colonne `ORA · DA → A · CONTENUTO (tipo + riassunto) · TOKEN · TEMPO · esito`;
  - esito ✓ consentito / ✕ negato;
  - le righe nuove entrano in cima con un breve flash a scatti;
  - **Congela vista** ferma solo la visualizzazione, **Segui dal vivo** torna in cima;
  - **scegliere un messaggio congela la vista da solo**: la riga non scappa via; i nuovi arrivi si contano in una pastiglia «N nuovi ↑ · segui dal vivo»;
  - righe negate: barra rossa di 2 px a sinistra e la parola **NEGATO** nell'esito (non solo un simbolo);
  - la lista è un `listbox`: frecce, Home/Fine, Invio per aprire; la riga ispezionata resta marcata;
  - contatore di messaggi e ritmo al minuto.
- **Ispettore** (destra), 4 schede:
  1. **Cosa ha visto:** il contesto esatto del passo, in blocchi richiudibili con il conteggio dei token. I blocchi sono regole di sistema, ricordi iniettati (con categoria e certezza), dati letti (JSON), messaggio del proprietario e parametri degli strumenti.
  2. **Cosa ha prodotto:** l'uscita completa (testo, chiamata a uno strumento, decisione di policy con regola e motivo).
  3. **Catena:** il waterfall di tutti gli span della traccia (`/traces/{id}`), con nome, barra nel tempo e durata.
  4. **Dati tecnici:** id evento, traccia, span padre, firma nel registro (valida o non valida), modello, temperatura, numero di campi oscurati, «visto dall'assistente: no».
- **Azioni:** Apri la missione, Copia prova (esporta l'evento firmato).
- **Oscuramento:** chiavi, token, password ed email esterne compaiono come `[nascosta]` o `•••` in un riquadro rosso 1 px. Avviene alla sorgente, prima del salvataggio, quindi nemmeno il proprietario vede i segreti in chiaro qui.

### 5.3 Memoria (galassia 3D)
> **Nota 2026-10-31:** superata da `docs/superpowers/specs/2026-10-31-memoria-design.md` (§4.7 vista memoria, §8 fasi; P11 dipende solo da P1). Testo sotto lasciato invariato.

- **Nuvola di punti 3D** su canvas 2D con proiezione prospettica:
  - due anelli orbitali (equatore pieno, meridiano tratteggiato) e assi X/Y/Z con lettera;
  - la galassia si adatta allo spazio libero tra la barra di ricerca e la colonna destra.
- **Costellazioni = categorie di ricordo:** Progetti, Persone e clienti, Preferenze, Decisioni, Procedure, Il tuo PC (la tassonomia definitiva viene dalla Memoria; **[NUOVO]** se manca il campo).
  - **Colori propri della memoria**, diversi da quelli della rete e senza rosso né verde di stato: Progetti `#7fb4ff`, Persone `#c49bff`, Preferenze `#ffd27a`, Decisioni `#5fdcdc`, Procedure `#f59ac8`, Il tuo PC `#b8c0cc`.
  - Ogni costellazione ha un contorno tratteggiato fine. Le etichette (nome + conteggio) stanno in **due colonne ai lati**, distanziate di almeno 26 px, con una linea di richiamo a gomito che arriva al bordo della costellazione: non si sovrappongono mai. Sul telefono le etichette sono i chip sopra la galassia.
- **Ogni stella è un ricordo:**
  - il raggio indica l'importanza;
  - l'opacità indica la recenza: i ricordi vecchi sbiadiscono fino al 40%.
- **Collegamenti:**
  - 2 vicini nella stessa categoria, con linea 0,6 px nel colore della categoria;
  - «ponti» tra categorie, tratteggiati in ambra chiara.
- **Pensiero attuale** al centro (crocino con cerchio). Quando l'assistente richiama dei ricordi, quelle stelle fanno un anello bianco e un quadratino viaggia fino al centro.
  - Il riquadro «Ricordi usati ora» elenca gli ultimi richiami (da `memory.recall` negli eventi).
- **Nascita di un ricordo:** un anello si espande di 60 px nel colore della categoria.
- **Interazione:**
  - trascina per ruotare; la rotellina cambia la velocità di rotazione automatica;
  - **clic su una stella** → riquadro di mira + scheda nella colonna destra;
  - **ricerca:** le stelle che corrispondono si ingrandiscono, le altre scendono al 12%;
  - **chip di categoria** sopra la galassia: accendono/spengono una costellazione;
  - **tastiera:** la colonna destra elenca «Usati adesso per rispondere» e i 12 ricordi più importanti (o i risultati della ricerca); scegliere un ricordo dall'elenco lo seleziona anche nel disegno.
- **Memoria non raggiungibile** (caso reale: `/memory` risponde 503 se Ryzhuk OS non è raggiungibile): la vista lo dice con il messaggio del servizio. Mai una galassia vuota, che sembrerebbe «nessun ricordo».
- **Scheda del ricordo:**
  - categoria, testo;
  - fonte (chat, decisione, documento, scansione), data di creazione;
  - uso (N volte, ultima volta);
  - certezza (barra + alta/media/bassa), numero di collegamenti.
- **Comandi:** **Correggi · Fissa · Dimentica**.
  - Agiscono solo per mano del proprietario e passano da `DELETE /memory/{id}`, `/working-memory/{id}/promote` o una correzione **[NUOVO]**.
  - Dimentica chiede conferma.
  - Ogni comando va nel registro firmato.
- **Scalabilità:** sopra 2.000 ricordi si mostrano i più importanti e recenti, più dei «cluster aggregati» (un punto più grande con un numero), con un livello di dettaglio che dipende dallo zoom.

### 5.4 Osservazione invisibile (requisito del proprietario)
**Obiettivo:** il proprietario osserva la rete dal vivo senza che l'assistente possa accorgersene. È anche una buona pratica di sicurezza: un agente non deve poter comportarsi diversamente quando è osservato.

**Regole di progetto (vincolanti):**
1. Le viste Nucleo leggono una **copia in sola lettura**: stream eventi, tracce, registro. Una lettura dal pannello non genera eventi `rz.assistant.*`, non entra in nessun contesto di modello, nella memoria o in `agent-messages`, e non cambia priorità o tempi di esecuzione.
2. Le consultazioni del proprietario sono registrate in un **registro di accesso del proprietario separato [NUOVO]**:
   - non leggibile da nessun componente dell'assistente, cioè da nessuna capacità, strumento o modello;
   - visibile solo nella lente Sicurezza.
   Il registro di sessione attuale (`panel.session_*`) va verificato: se è leggibile dall'assistente, va spostato lì.
3. **Intervenire non è invisibile:** pausa, annulla, blocca, Ferma tutto e correzione di un ricordo cambiano per forza il comportamento e restano nel registro firmato normale. L'interfaccia lo dice nel testo dei bottoni («L'assistente vedrà la pausa»).
4. Il badge **Osservazione invisibile** è sempre visibile nelle viste Nucleo, con un tooltip che spiega le regole 1–3.

## 6. Contratto dei moduli (aggiornabilità)
Ogni area è un **modulo** indipendente. Lato server resta un file `*Panel.cs` per modulo, come oggi; lato client c'è un oggetto registrato in un registro unico. Un modulo fornisce al massimo cinque cose, tutte facoltative tranne `id` e `lens`:

| Pezzo | Cosa fornisce | Dove appare |
|---|---|---|
| `vital()` | `{ label, value, level, meter? }` | Battito (il registro sceglie i più importanti: al massimo 3, vale §4.1) |
| `state()` | `{ level: calm/attention/urgent, reason }` | aggrega lo STATO del Battito |
| `decisions()` | lista di card normalizzate (§4.4) | Da decidere |
| `cards` | renderer per i `kind` del catalogo (§4.3) | Filo |
| `lens` | `{ title, subtitle, tabs[], widgets[], actions[], askContext }` | Lente |
| `commands()` | voci per la palette | Ctrl K |

**Regole:**
- Un modulo non tocca il DOM fuori dal proprio contenitore e il CSS resta sotto il suo prefisso (come `#chat …` oggi).
- I dati arrivano solo dalle API con la sessione del proprietario. Errore, risposta vuota o 401 si gestiscono nel modulo: errore → «non disponibile» + riprova con attesa crescente; 401 → stop.
- Aggiungere un'area significa creare un nuovo `XxxPanel.cs` + registrarlo in `DashboardEndpoints` + il suo `*PanelTests`. Nessun altro file cambia.
- Il **Nucleo** è a sua volta un modulo, con tre sotto-viste (Rete, Comunicazioni, Memoria) in file separati, perché è il più pesante.
- Il prototipo segue già questa forma: `src/core.js` ha il registro (`Modules.register` con `vital`, `state`, `commands`) e il gestore degli strati; ogni area è un file (`shell`, `decide`, `filo`, `lenses`, `palette`, `nucleo`, `rete`, `com`, `mem`). È il riferimento per la struttura dei `*Panel.cs`, non codice da copiare (le regole di §10 restano).

## 7. Sistema visivo "Strumento di precisione"
**Divieti assoluti:** niente `backdrop-filter`, `filter: blur`, `box-shadow`, `text-shadow`, sfumature morbide e bagliori (anche su canvas: niente `shadowBlur` né gradienti radiali). Ammessi solo motivi a bordo netto: la griglia da 1 px dello sfondo e il tratteggio (es. la quota «in attesa» nella barra dei soldi). Le marcature di selezione sono bordi o pseudo-elementi, mai ombre interne.

### 7.1 Token di colore

| Token | Valore | Uso |
|---|---|---|
| `--bg` | `#08090b` | sfondo, pannelli in sovrimpressione |
| `--s1` / `--s2` / `--s3` | `#0e1013` / `#14171c` / `#1c2027` | superfici, selezione, tracce delle barre |
| `--line` / `--line2` | `#1f232a` / `#2c313a` | filetti 1 px / separatori |
| `--ctl` | `#575d68` | bordi di campi e bottoni secondari (3,0:1, WCAG 1.4.11) |
| `--text` / `--muted` / `--dim` | `#ededef` / `#a3a8b3` / `#7b818d` | testo (17,9:1), secondario (≈ 8:1), etichette (5,1:1) |
| `--faint` | `#5f6570` | solo decorazione (3,4:1): mai testo |
| `--accent` | `#4f8cff` | selezione, focus, passo in corso |
| `--calm` / `--warn` / `--danger` | `#2fd08a` / `#f5a524` / `#ff4d5e` | stati |
| categorie | vedi §5.1 (rete) e §5.3 (memoria) | grafo, legende, pallini |

- Contrasto misurato sul fondo `--bg`: ogni testo ≥ 4,5:1 (anche scadenze, etichette Perché/Effetto, fonti). Il vecchio `--dim` `#5f6570` (3,4:1) è diventato `--faint`, solo decorativo.
- **Tema chiaro:** fuori dalla prima versione. I token permettono di aggiungerlo dopo senza toccare i moduli.

### 7.2 Tipografia
- **Caratteri incorporati (decisione 29/10):** Inter 400/500/600 per il testo e JetBrains Mono 400/500 per dati ed etichette, sottoinsieme latino (lettere accentate italiane incluse), licenza SIL OFL, circa 115 KB in tutto. Il servizio li serve da `/assistant/fonts/*.woff2` e la CSP aggiunge `font-src 'self'` **[NUOVO]**. Senza di loro Windows userebbe Segoe UI + Cascadia Code, con legature e larghezze diverse.
- **Nota 29/10 (piano P1, sostituisce la riga sopra per la consegna):** i caratteri sono incorporati nella pagina come `data:font/woff2;base64` e la CSP aggiunge `font-src data:` invece di `font-src 'self'`. Così non nasce una nuova rotta senza token: l'unica resta `GET /assistant`.
- Riserva: `Segoe UI Variable` / `Segoe UI` e `Cascadia Mono` / `Consolas`. Nel mono le legature sono spente (`font-variant-ligatures: none`).
- Dimensione minima di qualsiasi testo: 11 px.
- **Scala:** 11 (mono maiuscolo, spaziatura 0,08 em) · 12,5 · 14 · 15 (chat) · 18 (titoli) · 26 (metriche).
- I numeri usano sempre cifre tabulari.

### 7.3 Forme
- Raggi: 6 px per schede e pannelli, 4 px per bottoni e chip, 2–3 px per badge; pallini di legenda quadrati (1 px).
- **Crocino d'angolo:** un angolo a L da 9 px in `--text` in alto a sinistra su schede, widget, card decisione e ispettore.
- **Bottoni:**
  - primario = bianco pieno con testo nero;
  - secondario = trasparente con bordo `--ctl`;
  - primario «a contorno» = bordo bianco, si riempie al passaggio o al focus (card non in cima in Da decidere);
  - pericolo = bordo e testo rossi, pieno rosso al passaggio del mouse.
- Badge di rischio: maiuscolo mono, bordo 1 px nel colore del livello, fondo trasparente.
- Selezione nelle liste: barra di 2 px `--accent` a sinistra (pseudo-elemento) con fondo `--s2`.
- Sfondo pagina: griglia blueprint 32 px di linee bianche al 2,8%. *(Nota 29/10: vale il 2,6% del prototipo approvato, `src/tokens.css`.)*

### 7.4 Movimento
- Durate 120–200 ms, solo `opacity` e `transform`. Gli indicatori di stato lampeggiano **a scatti** (`steps(1)`), non sfumati.
- Il canvas gira a 60 fps solo quando la vista è aperta e in primo piano; chiusa la vista, il ciclo si ferma del tutto. La scheda nascosta (`visibilitychange`) mette in pausa animazioni e generazione degli eventi.
- Nessun movimento continuo fuori dal Nucleo: il logo si muove solo per un istante su un evento; nel Nucleo c'è sempre «Ferma animazione».
- **`prefers-reduced-motion`:**
  - niente segmento sulla ghiera, rotazione automatica o scie;
  - i messaggi appaiono come anelli statici sul nodo di arrivo;
  - il testo del Pensiero compare intero, senza scrittura progressiva.

## 8. Telefono (≤ 820 px)
- Il Battito si riduce a logo + STATO + ■ (Ferma tutto).
- In basso ci sono 3 tab mono maiuscole: **FILO · DA DECIDERE (n) · LENTI**. La tab Lenti apre una griglia con tutte le 7 lenti (Nucleo incluso), poi il foglio a tutto schermo. La tab evidenziata segue sempre ciò che è sullo schermo.
- Altezza con `100dvh` (la barra del browser non copre le tab).
- **Nucleo:**
  - i tre modi sono una riga di segmenti a tutta larghezza sotto l'intestazione;
  - Rete: tocco su un nodo → foglio dal basso con «Chiudi dettaglio»;
  - Comunicazioni: lista a 4 colonne (ora, da → a, tempo, esito), il tocco apre l'ispettore dal basso;
  - Memoria: ricerca + chip di categoria scorrevoli + galassia, il tocco apre la scheda dal basso.
- Bersagli di tocco ≥ 44 px e nessuno scorrimento orizzontale.

## 9. Mappa dei dati

| Vista / elemento | Fonte esistente | Cosa manca **[NUOVO]** |
|---|---|---|
| STATO, Salute | `/health`, `/status`, `/emergency-stop` | aggregatore di stato con livello e motivo (può nascere lato client dai `state()` dei moduli) |
| Spesa, Soldi | `/budget`, `/budget/usage`, `/budget/entries`, `/budget/settings`, `/budget/usage-caps`, `/budget/spend-check` | serie giornaliera per il grafico e previsione di fine mese |
| Agenti al lavoro, Adesso | `/missions`, `/agent-activity/*`, `/executors`, `/runtime/tasks`, `/agent-messages` | — |
| Filo | `/chat`, `/chat/{id}`, `/chat/proposals/{id}/confirm`, `/summary/morning`, `/voice/*` | risposte strutturate `{kind,data}` per le schede vive; **streaming** della risposta (SSE) con passi, token e logprob |
| Da decidere | `/approvals` (+approve/deny), `/owner-requests`, `/missions/{id}/approve`, `/owner-rules`, `/failures/review` | campi normalizzati (perché, effetto, anteprima, rischio, scadenza, default) e chiave di raggruppamento |
| Rete | `/graph`, `/graph/events`, `/nodes/{id}`, `/nodes/{id}/actions/{action}` | metriche per nodo (messaggi/ora, token/s, costo di oggi, serie a 60 min) |
| Rete: forma reale (istantanea 29/10) | `/graph`: tipi `assistant_core, model, provider, tool, mcp_server, permission, task, event, ryzhuk_os`; collegamenti `uses_model, calls_api, uses_tool, requires_permission, depends_on, controls, requires_approval, created_by, observes` | nodi `memory`, `audit` ed `executor` (oggi gli esecutori stanno solo in `/executors`); collegamenti `reads_memory`, `delegates_to`, `runs_on`, `signs` |
| Cronaca e macchina del tempo | `/events`, `/events/history` (30 gg, filtri per tipo e data). Formato CloudEvents: `type`, `subject` (nodo), `data.action`, `rzrisk`, `correlationid` (→ traccia) | conteggi aggregati per l'istogramma (per ora) |
| Comunicazioni | `/traces`, `/traces/{id}` (oggi **solo attributi ammessi**), `/agent-messages`, `/policy/evaluate` | **cattura del contenuto** (contesto visto + uscita) per span, oscurata alla sorgente, cifrata, locale, con conservazione limitata (default proposto: 7 giorni); riferimento evento ↔ firma nel registro |
| Fiducia · Autonomia | `/autonomy` (4 livelli reali: Osserva, Ambiente controllato, Azioni approvate, Ricorrente con limiti), `/autonomy/limits`, `/autonomy/history`, `/missions/{id}/limits` | autonomia per area; conteggio approvate/rifiutate per area e per tipo di azione; suggerimenti di fiducia |
| Anteprima delle azioni | `/tool-calls/preview`, `/budget/spend-check`, `/policy/evaluate` | per ogni richiesta: elenco effetti, «raggio» (file, persone, €), reversibilità e finestra |
| Regole in italiano | `/owner-rules/proposals`, `/owner-rules/{id}/activate`, `/owner-rules/{id}/revoke`, `/owner-rules/{id}/history`, `/policy/evaluate`, `/events/history` | traduzione testo → regola strutturata, parole ambigue, simulazione sugli eventi passati, rilevamento sovrapposizioni |
| Punti di ripristino | `/snapshots`, `/rollback/{id}`, `/policies/versions`, `/policies/versions/{v}/rollback` | per ogni punto: cosa copre, fino a quando, anteprima di cosa annulla e cosa non si può annullare |
| Pagella e Sensi | `/self-assessment` (5 controlli reali), `/quality`, `/observations` (15 fonti reali), `/perception/capabilities` | andamento nel tempo dei controlli |
| Pensiero in diretta | `/traces` | stream dei passi in corso e **logprob** dal modello locale (Ollama li fornisce dalle versioni recenti; verificare la versione installata) |
| Memoria | `/memory`, `/memory/{id}`, `/memory/propose`, `/working-memory`, `/working-memory/search`, `/working-memory/{id}/promote` | categoria, importanza, conteggio usi, ultimo uso, certezza, collegamenti tra ricordi, posizione stabile (es. proiezione degli embedding precalcolata sul server); comando «correggi» |
| Onde vive | `/hardware-profile`, `/perception/processes` | campionamento di CPU/GPU/RAM ogni 1–2 s (stream) |
| Viste personalizzate | — | archivio delle preferenze per lente sul server |
| Registro di accesso del proprietario | `panel.session_*` nell'audit | registro separato, non leggibile dall'assistente (§5.4) |

## 10. Sicurezza (vincoli per l'implementazione)
- Restano valide le regole di `.claude/rules/panel-js.md`:
  - solo `textContent` per i dati;
  - CSP con nonce;
  - nessun token in localStorage o nell'URL;
  - attesa crescente sugli errori, stop su 401.
  Il prototipo usa `innerHTML` in alcuni punti: **non va copiato**.
- **Cattura del contenuto (§9 Comunicazioni):** è un cambiamento sensibile. Richiede:
  - un modello delle minacce;
  - oscuramento con test (chiavi, token, email, percorsi personali);
  - cifratura a riposo e conservazione configurabile;
  - accesso solo alla sessione del proprietario;
  - **revisione `revisore-sicurezza`** obbligatoria.
- **Osservazione invisibile (§5.4):** servono test che dimostrino che una lettura dal pannello non produce eventi, voci di contesto o di memoria visibili all'assistente.
- **Azioni da palette, scheda viva o Nucleo:** stessi endpoint e stesse conferme dei bottoni. Il rischio ALTO non si approva mai in blocco.
- **Fonti esterne** mostrate in Comunicazioni: sono dati, sempre resi come testo, con l'avviso «istruzione nascosta ignorata» quando il filtro la rileva.
- **Accessibilità (vincolante):** strato chiuso = `inert` (niente fermate di tabulazione invisibili); strato aperto = il resto sotto è `inert`; il focus va al titolo dello strato e torna a chi l'ha aperto (o al campo della chat); Esc chiude solo lo strato in cima; ogni canvas ha `role=img` con un riassunto e un elenco equivalente navigabile nella colonna destra; le regole dell'osservazione invisibile si aprono con un bottone, non solo con un tooltip.

## 11. Stati e casi limite
- **«Sconosciuto» o «non ancora rilevato» ≠ zero:** ogni metrica senza dato lo dice esplicitamente, con un trattino lungo e un tooltip.
- **Servizio non raggiungibile:**
  - il Battito diventa «Non collegato» (grigio);
  - Filo e Da decidere mostrano l'ultimo stato noto con l'ora, in sola lettura;
  - in alto compare la riga «Riprovo tra Ns».
- **Stream interrotto:** il badge DAL VIVO diventa «IN PAUSA · ricollego…»; la cronaca resta.
- **Liste vuote:** frase breve e un'azione (es. Da decidere vuoto → «Niente da decidere. Ti avviso io.»).
- **Molti dati:**
  - Comunicazioni tiene 400 messaggi in memoria e ne mostra 80, con virtualizzazione;
  - il grafo, sopra 60 nodi, raggruppa i satelliti;
  - la memoria si comporta come in §5.3.

## 12. Piano di rilascio (fette indipendenti)
Ogni fetta è un task separato del processo (`ryzhuk-task`) con i suoi test e il suo smoke del pannello.

| # | Fetta | Dipende da | Nuovi dati |
|---|---|---|---|
| P1 | **Ossatura:** token visivi (§7), caratteri incorporati + `font-src 'self'` *(→ `font-src data:`, nota in §7.2)*, griglia, Battito (stato da `/health` + `/emergency-stop`), barra Lenti, registro dei moduli (§6), gestore degli strati (inert, focus, Esc), hash-routing. Le sezioni attuali diventano Lenti provvisorie (contenuto invariato, dentro i fogli) | — | font serviti da `/assistant` |
| P2 | **Filo in primo piano:** chat centrale, composer, riepilogo del mattino, proposte | P1 | — |
| P3 | **Da decidere:** unione e ordinamento delle fonti, card normalizzate, scadenza, raggruppamento | P1 | campi normalizzati |
| P4 | **Palette Ctrl K** | P1 | — |
| P5 | **Lente Soldi** nel nuovo formato (modello per le altre lenti) | P1 | serie giornaliera |
| P6 | **Nucleo · Rete** su `/graph` + `/graph/events`, cronaca, macchina del tempo | P1 | metriche per nodo, istogramma |
| P7 | **Osservazione invisibile:** registro di accesso separato + test di non-osservabilità | P6 | registro separato |
| P8 | **Nucleo · Comunicazioni** su tracce esistenti (attributi ammessi) | P6, P7 | — |
| P9 | **Cattura del contenuto** + schede «Cosa ha visto / Cosa ha prodotto» (revisione di sicurezza) | P8 | cattura cifrata |
| P10 | **Schede vive** `{kind,data}` + **Pensiero in diretta** (streaming e logprob) | P2, P8 | stream, logprob |
| P11 | **Nucleo · Memoria** (galassia) | P6 | metadati dei ricordi, posizioni |
| P12 | Restanti Lenti nel nuovo formato (Adesso, Lavori, Sicurezza, Sistema), viste personalizzabili, onde vive | P5 | preferenze, campionamento hardware |
| P13 | Telefono: rifinitura e verifica di accessibilità (WCAG 2.1 AA) | tutte | — |
| P14 | **Anteprima delle azioni** in Da decidere (§16.2) | P3 | campi `dry` da `/tool-calls/preview` |
| P15 | **Fiducia · Autonomia**: livello generale reale + suggerimenti; per area in un secondo passo (§16.1) | P1 | storico approvazioni per area, autonomia per area |
| P16 | **Regole in italiano provate sul passato** + **Punti di ripristino** (§16.3, §16.4) | P8 | traduzione in regola, simulazione su `/events/history`, anteprima del ripristino |
| P17 | **Finestra di contesto**, **perché questo modello**, **Pagella**, **Sensi** nel Battito (§16.5–§16.7) | P10, P12 | conteggi per strato da `/context/build`, punteggi di `/models/route` |

> **Nota 2026-10-31:** superata da `docs/superpowers/specs/2026-10-31-memoria-design.md` (§4.7 vista memoria, §8 fasi; P11 dipende solo da P1). Testo sotto lasciato invariato.

**Accettazione comune a ogni fetta:**
- gate verde;
- `*PanelTests` con un'asserzione per ogni elemento o rotta nuova;
- `scripts/smoke-panel.ps1` PASS;
- nessuna regola di §7 violata (controllo: `grep` per `blur\(|box-shadow|backdrop|shadowBlur|createRadialGradient` nei `*Panel.cs` = 0 risultati; `blur\(` e non `blur`, perché `ChatPanel` usa l'evento `"blur"`);
- larghezza 390 px senza scorrimento orizzontale.

## 13. Fuori ambito (prima versione)
- Tema chiaro.
- Suoni.
- Guardare dentro la rete neurale dei modelli (i pesi non hanno un significato visibile: si osserva la rete *dell'assistente* e i segnali del modello).
- Modifica dei permessi direttamente dal grafo (resta nella lente Sicurezza).
- Più proprietari o ruoli.

## 14. Domande aperte (da decidere quando si arriva alla fetta)
1. Conservazione dei contenuti catturati (P9): 7 giorni di default? Diversa per categoria?
2. Logprob: quale modello locale e quale versione di Ollama saranno usati (P10)?
3. Tassonomia definitiva delle categorie di memoria (P11): quelle del prototipo o quelle già presenti nello store?
   > **Nota 2026-10-31:** superata da `docs/superpowers/specs/2026-10-31-memoria-design.md` (§4.7 vista memoria, §8 fasi; P11 dipende solo da P1). Testo sotto lasciato invariato.
4. ~~Il prototipo va tenuto aggiornato?~~ Deciso 29/10: il prototipo si rigenera da `docs/design/pannello-strumento/src/` con `build.py` quando cambia il design; in caso di differenza fa fede questa spec.

## 15. Verifica del 29/10: revisione indipendente e prova con dati reali
**Revisione indipendente** (agente separato, senza il ragionamento dell'autore; skill di critica di design e verifica di accessibilità; 4 larghezze). Ha trovato 6 problemi gravi, 13 medi e 5 minori. Tutti sono stati corretti nel prototipo e riportati nelle sezioni sopra. I principali:

| Problema | Correzione |
|---|---|
| `--dim` a 3,4:1 usato per testo essenziale | `--dim` `#7b818d` (5,1:1); il vecchio valore diventa `--faint`, solo decorazione (§7.1) |
| Nucleo a 1280 px: nodi e ricerca sotto i pannelli | Nucleo a tutta larghezza, dettaglio in colonna fissa, legenda = elenco (§5) |
| Telefono: Comunicazioni, Memoria e 5 lenti irraggiungibili | griglia delle lenti, segmenti a tutta larghezza, fogli dal basso, tab sincronizzate (§8) |
| Foglio chiuso ancora tabulabile, focus perso, Esc chiudeva tutto | `inert`, gestione del focus, Esc a strati (§10) |
| Palette non filtrava e non rispondeva alle frecce | combobox + listbox funzionanti (§4.7) |
| Movimento continuo e `prefers-reduced-motion` ignorato | logo fermo, «Ferma animazione», cicli fermi a vista chiusa (§7.4) |
| STATO «tranquillo» con 3 decisioni in attesa | «Serve attenzione» appena c'è una decisione (§4.1) |
| Da decidere più rumoroso del Filo | un solo primario pieno, barra = colore del rischio (§4.4) |
| Colori della memoria in conflitto con quelli della rete | tavolozza propria (§5.3) |
| Font diversi tra prototipo e Windows | caratteri incorporati (§7.2) |

**Prova con dati reali.** Il servizio è stato avviato con una cartella dati temporanea, quindi nessun dato del proprietario. Il prototipo contiene l'istantanea (scenario «Primo avvio · dati reali»). Cosa ha insegnato:
- il grafo reale ha 31 nodi, di cui 19 permessi senza collegamenti → serve l'aggregazione (§5.1);
- la memoria risponde 503 quando Ryzhuk OS non è raggiungibile → serve lo stato «non raggiungibile» (§5.3);
- i limiti di spesa a 0 significano «non impostato» → mai «0 €»;
- la salute reale è «attenzione» (Ollama e Docker mancanti) → lo STATO lo dice con i nomi;
- quasi tutte le liste sono vuote al primo avvio → ogni vuoto ha una frase e un'azione.

**Prova di carico** (scenario «Volume alto»): 200+ nodi, 3.000 ricordi e ~370 messaggi al minuto. Rete e Memoria restano a 59–61 fotogrammi al secondo in Chromium senza GPU; l'aggregazione tiene leggibile la rete.

**Controlli automatici eseguiti** (Playwright, 30 combinazioni di scenario × vista × larghezza 390/1280/1440): nessun errore della pagina. Palette: «soldi» → 4 risultati, frecce e Invio aprono la lente. Esc: prima chiude la palette, poi la lente, e il focus torna al campo della chat. Foglio chiuso `inert`. «Riduci movimento» rispettato. Nella pagina generata, zero occorrenze di `box-shadow`, `blur(`, `shadowBlur`, gradienti radiali.

## 16. Funzioni avanzate (29/10, dopo ricerca e sulle funzioni reali dell'assistente)
Ogni funzione poggia su un endpoint che esiste già; ciò che manca è segnato **[NUOVO]** in §9. Ricerca di riferimento: livelli di autonomia per agenti (Feng et al. 2025; GAL, 2026) e lo «slider di autonomia»; anteprima a vuoto, raggio d'azione e reversibilità prima dell'approvazione; misura della finestra di contesto per strati; regole in linguaggio naturale provate sugli eventi passati prima di pubblicarle.

### 16.1 Fiducia · Autonomia (nuova lente «Fiducia», chip nel Battito)
- **Chip nel Battito:** «AUTONOMIA 3/4» con 4 tacche; apre la lente.
- **Livello generale = il tetto**, con i 4 livelli reali di `/autonomy`. Cambiarlo chiede conferma, va nel registro firmato e l'assistente lo vede. Il livello 1 scatta da solo con «Ferma tutto», la modalità sicura o il blocco.
- **Per area [NUOVO]:** leggere file, scrivere file, eseguire comandi, ricerca web, spendere, contattare persone, commit di codice. Ogni area ha tre posizioni: «Chiedi sempre» / «Entro limiti» / «Da solo».
  - Mai sopra il livello generale. «Da solo» è ammesso solo per le aree di sola lettura.
  - Una regola può bloccare un'area (es. «Contattare persone» resta su «Chiedi sempre» per R-12, con il lucchetto).
  - Accanto a ogni area: il limite e lo storico degli ultimi 30 giorni (approvate / rifiutate).
- **Cosa cambierebbe:** prima di applicare mostra le richieste a te a settimana, oggi → dopo, stimate sugli ultimi 30 giorni. «Applica» chiede conferma.
- **Suggerimenti di fiducia** calcolati dallo storico delle tue approvazioni. Funzionano nei due sensi:
  - più fiducia («42 su 42 approvate senza modifiche: provo per 30 giorni?»);
  - meno fiducia («hai rifiutato 3 ricerche su 26 sopra 0,05 €: abbasso il limite?»).
  - Una promozione è sempre a tempo e revocabile.
- **Storico dei cambi** di autonomia (`/autonomy/history`).

### 16.2 Anteprima delle azioni (prova a vuoto) in Da decidere
- Ogni card ha «Anteprima», chiusa di default. Dentro:
  - il **raggio d'azione** (es. «2 cartelle · 0 persone · 0 €»);
  - il badge **reversibile / irreversibile** con il motivo e la finestra (es. «il permesso scade da solo in 24 h»; «un pagamento non si annulla»);
  - gli effetti precisi: righe lette o scritte, destinatari e oggetto, importi prima → dopo.
- L'anteprima evidenzia ciò che la sola descrizione nasconde. Esempio: la ricarica di 18 € porta la spesa del mese a 30,40 €, cioè **0,40 € sopra il tetto**.
- Nessuna azione è approvabile se la sua anteprima non riesce a spiegarne le conseguenze: in quel caso la card dice «anteprima non disponibile» e il bottone primario diventa «Chiedi».

### 16.3 Regole in italiano, provate sul passato (Fiducia · Regole)
1. Scrivi «Da ora in poi…». L'assistente mostra **«Ho capito così»**: Quando / Se / Allora / Ambito / Priorità, in forma strutturata e leggibile.
2. **Da chiarire:** le parole ambigue («mai usato», «servizio») diventano scelte esplicite. Niente interpretazioni silenziose.
3. **Prova sugli ultimi 30 giorni di eventi reali:** quante volte avrebbe chiesto conferma, bloccato, sarebbe andata in conflitto o si sarebbe sovrapposta a regole esistenti (es. «si sovrappone a R-15»), con l'elenco degli eventi toccati.
4. **Attiva** crea una nuova versione delle regole, ripristinabile. Anche qui l'assistente vede il cambio. Le fonti esterne non possono creare o modificare regole.

### 16.4 Punti di ripristino (Fiducia · Ripristino e macchina del tempo)
- Elenco dei punti: prima di ogni missione, checkpoint notturno, versioni delle regole, prima di un cambio di impostazioni. Per ognuno: cosa copre (file · impostazioni · memoria · regole) e fino a quando è ripristinabile.
- **Anteprima del ripristino** in due colonne: **Annulla** (es. 3 file, 1 permesso, 12 ricordi, R-15 v12 → v11) e **Non si può annullare** (es. «spesa di 0,62 € già pagata», «pagamento 9,90 € irreversibile»).
- «Ripristina…» chiede conferma; le missioni vanno in pausa prima.
- Nella macchina del tempo del Nucleo, i punti delle ultime 24 h sono **quadratini bianchi sopra l'istogramma**; un clic apre l'anteprima di quel punto.

### 16.5 Finestra di contesto e perché questo modello (Pensiero in diretta, Comunicazioni)
- **Finestra di contesto:**
  - una barra divisa per strati: regole di sistema, strumenti, ricordi, dati letti, conversazione, spazio riservato alla risposta (tratteggiato);
  - totale usato / disponibile e tacca all'80%, oltre la quale i messaggi più vecchi vengono riassunti;
  - la stessa barra apre «Cosa ha visto» nell'ispettore. Fonte: `/context/build` con i conteggi per strato **[NUOVO]**.
- **Perché questo modello** (richiudibile): la soglia di qualità richiesta per quel compito, i candidati con qualità attesa, costo e tempo, e il modello scelto («il più economico sopra la soglia»). Fonte: `/models/route`.

### 16.6 Pagella (Sistema · Pagella)
- I 5 controlli reali di `/self-assessment`:
  - registro delle capacità integro;
  - le regole negano le azioni pericolose (19 su 19);
  - i segreti vengono oscurati;
  - il registro eventi scrive e rilegge;
  - l'arresto di emergenza risponde.
- Ogni controllo ha esito, misura, prova e durata. C'è il bottone «Esegui ora»; l'andamento compare dalla seconda esecuzione (`/quality`).

### 16.7 Sensi (Battito e Sistema · Sensi)
- **Nel Battito**, cinque icone sempre visibili: microfono, schermo, finestre e app, browser, webcam. Accesa = attiva, spenta = disattivata, tratteggiata = non collegata, come gli indicatori di privacy dei sistemi operativi.
- **In Sistema · Sensi**, le 15 fonti reali di `/observations` con stato e spiegazione, e gli interruttori di `/perception/capabilities` (processi, finestre). Accendere un senso è una scelta del proprietario e va nel registro firmato.

**Verifica:** `verifica.js` ora copre anche Fiducia (tre schede), Pagella, Sensi e lo scenario reale di Fiducia; esito `VERIFICA OK`, 61 fotogrammi al secondo sotto carico.
