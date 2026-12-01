# Piano BATCH1127 — giornata in autonomia (owner 2026-11-27)

Richiesta del proprietario (2026-11-27): «analizza il progetto e in totale autonomia ... migliora l'assistente, crea funzionalità nuove o migliora quelle attuali, sistema e ordina tutta la documentazione e le cartelle; sfrutta i sub agenti; prima fai ricerche online». Il proprietario ha delegato al coordinatore anche l'approvazione delle piccole spec di questa giornata (DEC-050). Ogni task segue `ryzhuk-task` (worktree, riuso DEC-049, brief, implementatore, revisore indipendente, integrazione nel ramo `task/BATCH1127`, PR in `main`).

## Ricerca fatta prima del piano (2026-11-27)
- Online: idee da Home Assistant (riassunto del giorno, pannello «Riparazioni»), Goose e AnythingLLM (routine pianificate), Letta e Generative Agents (memoria che si riassume), OpenHands (livelli di rischio), n8n (manca il «perché» delle azioni: è un punto di forza da costruire). Sicurezza: attacco «loopjacking» (arXiv 2609.21081) — un'approvazione deve essere legata all'impronta (hash) esatta del contenuto e ricontrollata nel momento in cui si esegue. Documenti: Diátaxis, ADR immutabili, archivio datato, controllo automatico dei link.
- Progetto: mappa dei moduli e dei pannelli, 23 riferimenti rotti nei documenti vivi, 211 rapporti cloud finiti non archiviati, 33 spec non indicizzate, istantanee vecchie in `docs/`.

## Onde
| Onda | Task | Cosa cambia per il proprietario | Revisore |
|---|---|---|---|
| 1 | TRUST10B2 | Le approvazioni (azioni, missioni, esperimenti) chiedono la prova d'identità e sono legate al contenuto esatto: se il contenuto cambia dopo il controllo, l'approvazione viene rifiutata | revisore-sicurezza |
| 1 | AUDITANCHOR1 | Se qualcuno cancella insieme il registro delle azioni e il suo segnalibro, l'assistente se ne accorge (prima risultava «tutto a posto») | revisore-sicurezza |
| 1 | CMDRISKLOAD1 | Il classificatore dei comandi pericolosi, quando il computer è lento, risponde «pericoloso» invece di sbagliare | revisore-sicurezza |
| 1 | EXPLAIN1 | Nuova funzione «Perché?»: per una missione o un'approvazione l'assistente spiega in italiano cosa ha fatto, chi l'ha approvato e quale regola l'ha permesso | revisore-codice |
| 2 | TRUST11 | Tutte le funzioni del proprietario passano dal filtro di fiducia (non solo alcune) | revisore-sicurezza |
| 2 | LOADFIX1 | Due test che fallivano a caso sotto carico diventano affidabili (SANDBOXLOAD1, ORCHLOAD1) | revisore-sicurezza |
| 2 | DIGEST1 | Nuovo «Riepilogo della sera»: fatto, rifiutato, speso, cosa aspetta te | revisore-codice |
| 2 | AUDITHEALTH1 | Nel pannello Salute compare il controllo del registro delle azioni con il suo rimedio | revisore-codice |
| 2 | APPROVALAGE1 | Le approvazioni ferme da troppe ore vengono segnalate | revisore-codice |
| 2 | DOCS1 | Documentazione riordinata: archivio, indice completo, link sistemati, regole di nome | revisore-codice |
| 2 | DOCLINT1 | Un controllo automatico trova i link rotti e i documenti fuori indice | revisore-codice |
| 3 | POLICYSIM1 | «Prova un permesso»: chiedi se un'azione sarebbe permessa e perché, senza eseguirla | revisore-sicurezza |
| 3 | BUDGETFORECAST1 | Previsione: quando, al ritmo attuale, si raggiunge il tetto di spesa | revisore-codice |

Regole e skill nuove della giornata: regola «parla semplice» per i messaggi al proprietario (`docs/process/COMUNICAZIONE.md`); skill `riordino-doc` (spostare documenti aggiornando i riferimenti) e `batch-cloud` (il giro completo di un lotto nel cloud fino al merge in `main`).

## Vincoli
- Fetta ≤ 300 righe di diff con i test; test rossi prima; nessuna dipendenza nuova; sicurezza fail-closed.
- Gli implementatori non toccano `NEXT.md` e `docs/ROADMAP.json`: li aggiorna il coordinatore all'integrazione (evita conflitti tra task parallele).
- Al massimo 4 implementatori insieme (container a 4 core). Classi Slow solo-Windows restano `not run`.
- Nessun workflow GitHub lanciato (DEC-033).

## Registro
| Tappa | PR | Esito |
|---|---|---|
| Lotto 1: DOCS1, DOCLINT1, TRUST10B2, EXPLAIN1, LOADFIX1, AUDITANCHOR1, CMDRISKLOAD1, EVALS1127, POLICYSIM1, MEMHYGIENE1, STAB3, WEEKLY1, HEALTH2 | #139 | unita il 2026-11-27 (merge 251b38c); gate completo 13652 passati, 0 falliti, 122 saltati |
| Lotto 2: FEATE1, PERMREAL1A, PERMREAL1B, TRUST10B3, TRUST11A, STAB1, STAB5, STAB6, FEATM3A, FEATP1A, PROC1127D | #140 | unita il 2026-11-27 (merge 880b2f8); gate completo 14047 passati, 0 falliti, 122 saltati |

## Sessioni cloud figlie (owner 2026-11-27: «serve un consumo più intenso»)
Ogni sessione lavora su un proprio computer, parte da `task/BATCH1127` e pubblica solo `task/<ID>`; il coordinatore la integra nel lotto dopo la revisione indipendente.
- Processo: GATESTALE1 (prove su programma vecchio), PROC1127A (hook di fine turno e integrazione che rifiuta teste non approvate), PROC1127B (avvertenze per area nei brief, un solo tetto di 400 righe), PROC1127C (prova che i test rossi falliscono davvero), PROC1127D (posti di compilazione, test solo dei file cambiati), EVALS1127 (casi di valutazione per gli errori corretti oggi).
- Stabilità (`docs/audits/2026-11-27-stabilita.md`): STAB1, STAB2, STAB3, STAB5, STAB6 (STAB4 dopo AUDITANCHOR1).
- Sicurezza: TRUST10B3 (approvazioni degli esperimenti), spec PERMREAL1S e AUDITANCHOR2S (da approvare dal proprietario).
- Funzioni (`docs/research/2026-11-27-funzioni-avanzate.md`): MEMHYGIENE1, FEATE1, FEATM4, FEATP1A, FEATM3A, FEATS2, FEATS4.

Continua nel piano della settimana: `docs/superpowers/plans/2026-11-28-settimana-batch.md`.
