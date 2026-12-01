# Contraddizioni in vista — fetta b (FEATM1B)

Stato: proposta (coordinatore BATCH1128B, delega DEC-050). Fonte: `docs/research/2026-11-27-funzioni-avanzate.md` voce M1;
fetta a: `docs/cloud-reports/FEATM1A.md`.

## Cosa cambia per il titolare
- Quando il modello locale giudica «contraddice» due ricordi, entrambi passano allo stato «In conflitto». Non entrano più nel
  blocco «Memoria» delle risposte (l'assistente non usa due verità opposte) e si vedono nella lista dei ricordi filtrata per stato
  e nel conteggio di stato, che esistono già.
- Per risolvere: invalidi il ricordo sbagliato (comando già esistente). L'altro torna attivo da solo. Il perdente resta nella storia.
- La carta in «Da decidere» e il pulsante «quale vale?» sono la fetta c.

## Regole
1. Solo `contraddice` cambia lo stato; `stesso`, `precisa`, `scollegato` restano solo registrati.
2. La transizione vale solo se entrambi i ricordi sono attivi, validi e non di origine non fidata (`MemoryTrust.IsUntrusted`):
   un testo esterno non può mettere in conflitto i ricordi del titolare.
3. Audit prima del cambio: `memory.conflict_detected` (solo id, verdetto, modello). Se l'audit fallisce, nessun cambio di stato.
   I due ricordi cambiano insieme in una transazione (`prior_state` = stato precedente), o nessuno dei due.
4. Risoluzione: dopo un `Invalidate` riuscito di un ricordo `in_conflict`, ogni controparte `contraddice` ancora `in_conflict` e
   valida che non abbia altri conflitti aperti torna allo stato precedente; audit `memory.conflict_resolved` (solo id).
5. Rilievo LOW 5 di FEATM1A: «più vecchio» = `rowid` minore di `memory_items` (ordine di inserimento), non l'ora stampata prima
   dell'insert.

## Percorsi e consumatori
- Stato `in_conflict` (scritto da `MemoryStore`, nuovo metodo di transizione): letto da `MemoryStore.CountByState` (stato della
  memoria), dalla lista per stato del servizio memoria (route esistente, nessuna route nuova) e dall'etichetta già presente in
  `MemoryPanel`; escluso dal blocco «Memoria» del prompt perché i lettori del prompt prendono solo lo stato `active`.
- Verdetti `contraddice` in `memory_conflict_verdicts` (FEATM1A): letti dal nuovo cercatore di controparti usato da
  `MemoryService.Invalidate` per la risoluzione.
- Azioni di audit nuove `memory.conflict_detected` e `memory.conflict_resolved`: lette dal registro di audit esistente e dalla
  sua vista; nessun contatore o flag nuovo.
- Nessuna route nuova in questa fetta, quindi nessuna riga di tabella delle route di fiducia.

## Fuori fetta
- Carta in «Da decidere», endpoint dedicato, pulsante «tieni entrambi» (fetta c).
- Da fare nella fetta c (revisione FEATM1B, rilievi 3-4): archiviare un ricordo in conflitto deve risolvere il conflitto come
  l'invalidazione (oggi la controparte resta «In conflitto»); l'audit `memory.conflict_detected` registra «ok» anche quando la
  marcatura non avviene, e con un ricordo che ne contraddice due solo la prima coppia viene marcata; i ricordi già in conflitto non
  vengono confrontati con quelli nuovi.
- Da fare nella fetta c (ri-revisione FEATM1B, L1-L2): se l'audit della risoluzione fallisce, la controparte resta «In conflitto»
  senza strada di ritorno (il perdente è già invalidato); serve un percorso di risoluzione ripetibile (la carta della fetta c).
  `memory.conflict_resolved` registra «ok» anche se il cambio di stato poi non avviene.
