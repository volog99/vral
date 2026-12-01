# PERMREAL1S — rapporto
Ho scritto il progetto (la "spec") per far funzionare davvero i permessi che oggi sono solo etichette.
Nessun codice è stato cambiato: è un documento da approvare da te.
Sei permessi avranno un controllo vero (lettura repository, commit, memoria lettura/scrittura/archivio, esperimenti).
Cancellazione file, browser e governor restano "non ancora disponibili" finché non esiste lo strumento.
Il pannello smetterà di mostrarli accesi; ti servono 7 decisioni (D1-D7), con la mia proposta per ciascuna.

- Spec: `docs/superpowers/specs/2026-11-27-permessi-reali-design.md` (rev 3, stato "proposta: da approvare dal proprietario").
- Riuso: `docs/process/riuso/PERMREAL1S.md` (solo codice del progetto, nessuna dipendenza nuova).
- Indice: una riga in `docs/DOCUMENTATION_INDEX.md`; `scripts/check-docs.ps1`: DOCS PASS.
- Revisione `revisore-sicurezza`: round 1 REQUEST_CHANGES (H1-H3, M1-M4), round 2 REQUEST_CHANGES (N1, N2), round 3 APPROVE (head 84e9688); i LOW L5-L7 del round 3 sono stati incorporati dopo (controllo nel bundle verificato, ricontrollo per chiamata di tool).
- Idea chiave: una "precondizione del permesso" (acceso + modalità) separata da "chi decide"; il controllo del commit delle missioni sta all'uscita fidata (consegna in quarantena), non nel clone.
- Slice: PERMREAL1A-G, ciascuna ≤300 righe, tutte con `revisore-sicurezza`.
- Nuove classi per RECURRING-FINDINGS proposte dai revisori: controllo su un ingresso mentre altri accessi allo stesso deposito lo aggirano; controllo messo nello spazio non fidato invece che sulla sua uscita fidata; controllo d'uscita basato su un nome che il lato non fidato risolve.
