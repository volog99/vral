# Contraddizioni in vista — fetta c (FEATM1C): chiusura dei rilievi rimandati

Stato: proposta (coordinatore BATCH1128C, delega DEC-050). Base: fetta b
`docs/superpowers/specs/2026-11-28-contraddizioni-fetta-b-design.md` (sezione «Fuori fetta», rilievi 3, 4, L1, L2).
Ramo impilato su `task/FEATM1B` (non ancora nel lotto BATCH1128C). Carta «Da decidere» ed endpoint dedicato: fetta successiva.

## Cosa cambia per il titolare
- Archiviare (dimenticare) un ricordo in conflitto risolve il conflitto come l'invalidazione: l'altro torna attivo.
- Un ricordo rimasto «In conflitto» da solo (controparte già invalidata, archiviata o tornata attiva, oppure un audit
  fallito durante la risoluzione) torna attivo alla prossima occasione: niente più ricordi bloccati senza strada di ritorno.
- Il registro di audit dice il vero: se dopo «conflitto rilevato» o «conflitto risolto» il cambio di stato non avviene, lo
  registra con un secondo record.

## Regole
1. Riconciliazione unica (sostituisce la risoluzione per controparte della fetta b): ogni ricordo `in_conflict` e valido
   che non ha nessuna controparte `contraddice` ancora `in_conflict` e valida torna allo stato precedente. Audit
   `memory.conflict_resolved` (solo id) PRIMA del cambio; audit che fallisce = si ferma, nessun cambio, si riprova alla
   prossima occasione.
2. Occasioni (tutte già esistenti, nessuna route nuova): dopo un `Invalidate` riuscito, dopo un `Archive` riuscito
   (anche via `ArchiveConfirmed`), dopo un `RestoreArchived` riuscito (un ricordo ripristinato torna allo stato che aveva,
   anche `in_conflict`), e all'inizio di ogni controllo in sottofondo dopo un salvataggio del titolare. Mai sul percorso
   sincrono del salvataggio; mai un errore verso il titolare (la sua operazione è già salvata e registrata).
3. Verità dell'audit: se `TryMarkConflict` o il ripristino restituiscono false dopo l'audit «ok», si scrive
   `memory.conflict_mark_skipped` o `memory.conflict_resolve_skipped` (solo id); un audit di questi che fallisce non cambia nulla.

## Percorsi e consumatori
- Riconciliazione (nuovo metodo privato di `MemoryService`): chiamata da `Invalidate`, `Archive`, `RestoreArchived` e dal
  controllo in sottofondo di `StartConflictCheck`; legge i verdetti `contraddice` di `memory_conflict_verdicts` e un nuovo
  elenco degli id `in_conflict` validi di `MemoryStore` (letto solo dalla riconciliazione).
- Azioni di audit nuove `memory.conflict_mark_skipped` e `memory.conflict_resolve_skipped`: lette dal registro di audit
  esistente e dalla sua vista; nessun contatore o flag nuovo.
- Nessuna route nuova, quindi nessuna riga di tabella delle route di fiducia.

## Fuori fetta
- Carta in «Da decidere» con «quale vale?» e «tieni entrambi», endpoint dedicato.
- Un ricordo che ne contraddice due: oggi ogni coppia `contraddice` si marca da sola (fetta b); i ricordi già in conflitto
  non sono candidati dei controlli nuovi (restano fuori dalla ricerca FTS degli attivi). Da rivedere con la carta.
