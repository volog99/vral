# FEATM4 — Risposte «prima / ora» (rapporto, bozza)

In breve: quando un ricordo è cambiato nel tempo, l'assistente vede anche il valore di prima con le date.
Così a «cosa preferivo prima?» può rispondere «fino al 3/10/2026: X; da allora: Y» invece di dire solo l'ultimo valore.
Si mostra al massimo una versione precedente per ricordo, e solo se c'è spazio: il limite di lunghezza del blocco resta lo stesso.
I testi dei ricordi restano dati: non possono rompere la struttura del blocco né diventare istruzioni.
Per i ricordi di provenienza non fidata o con dati riservati (verso modelli esterni) la versione precedente non viene mostrata.

## Spec (approvata dal coordinatore BATCH1127, DEC-050)
- Dove: `MemoryService.Compose` (usato da `BuildPromptBlock` e `BuildPromptBlockAsync`). Solo per voci fidate (regole, preferenze, ipotesi, decisioni) con almeno una riga in `MemoryStore.History(id)`: si prende l'ultima (la versione appena precedente).
- Riga aggiunta, sotto la stessa intestazione e subito dopo la voce: `Prima: fino al <d/M/yyyy di ValidTo>: <testo precedente>; da allora: <testo attuale>`. Date dall'istante salvato (UTC, come il resto del codice), formato numerico invariante.
- Testo: `Flatten` (niente a capo, quindi nessuna intestazione o voce falsa); testo precedente tagliato a 200 caratteri.
- Esclusioni: voce o versione precedente di provenienza non fidata (`MemoryTrust.IsUntrusted`); per `forExternal` versione precedente con un testo riservato, o frammenti sconosciuti.
- Budget: senza storia il blocco è identico byte per byte. Con storia, le righe aggiunte valgono al più `PromptMaxChars / 4` in totale; se il blocco con le righe non entra per intero in `PromptMaxChars`, si tolgono prima le righe di storia (dall'ultima), poi si torna al blocco normale.
- Dopo la revisione: nessuna riga «Prima:» se il testo precedente è uguale all'attuale (cambio solo di classe o motivo); una lettura della storia che fallisce toglie solo quella riga.

## Esito
- Commit su `task/FEATM4`: `4b12556` riuso, `23a9fd3` test rossi (6 rossi per asserzione), `ef371e1` codice, `daa5401` bozza rapporto, `4b5b43c` + `24c89af` giro di correzione 1. Diff: 5 file, +547/-29 (sopra il tetto di 400 per i test aggiunti in revisione).
- File: `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs` (Compose, PreviousVersionLine, HistoryTextAllowedFor), `tests/.../Memory/MemoryPromptHistoryTests.cs` (nuovo), `tests/.../Memory/MemorySnapshotTests.cs` (asserzione adattata: il valore vecchio ora compare solo nella riga «Prima:»).
- Revisione: `revisore-sicurezza` (da `pick-reviewer.ps1 -FromGit`). Giro 1 REQUEST_CHANGES (B1 ordine di scarto senza test, B2 ipotesi/decisione senza test; O1-O3 minori); giro 2 **APPROVE**, Head `24c89af`.
- Verifica (2026-11-27, Linux): gate completo `scripts/verify.ps1` → LINT/RESTORE/BUILD PASS, `TEST FAIL` con 1 solo rosso: `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings` (13532 verdi). È preesistente: fallisce uguale sulla base `task/BATCH1127` e `docs/ROADMAP.json` non è toccato. Test `~Memory`: 735 verdi, 0 rossi. `scripts/eval.ps1`: `EVAL PASS 142/142`, nessuna cassetta da registrare.

## Copia lineare FEATM4B (richiesta del coordinatore)
- Il lotto si è spostato (base `origin/task/BATCH1127B` = `49cf295`, con FEATM3A che registra l'uso dei ricordi nel blocco). Commit FEATM4 riportati in ordine su `task/FEATM4B`; un solo conflitto in `MemoryService.cs` (Compose / BuildPromptBlockAsync), risolto tenendo entrambe le intenzioni: `Compose` restituisce blocco e id usati, le righe «Prima:» non aggiungono id.
- Revisione mirata della risoluzione: `revisore-sicurezza` **APPROVE**, Head `125c57f`.
- Verifica su FEATM4B (2026-11-27): `BUILD PASS` 0 avvisi; `-Filter ~Memory` 771 verdi, 0 rossi; `-Stage fast -NoRestore` `TEST PASS fast`, 10658 verdi, 0 rossi (il rosso di ROADMAP non c'è più sulla nuova base).

## Decisione del titolare su M1 (FEATM4C)
- Decisione del 2026-11-27 (riportata dal coordinatore): le righe «Prima:» vanno solo al modello locale del titolare; verso ogni modello esterno (cloud, esecutori) esce solo il valore attuale; località sconosciuta = niente storia.
- Fatto su `task/FEATM4C` (da `task/FEATM4B`, perché `task/BATCH1127C` non esisteva): `HistoryTextAllowedFor` usa solo il flag `forExternal` già esistente (ChatService: risposta locale `false`, via cloud ed esecutori `true`; l'URL del modello locale deve essere loopback, `ChatSettings`). Commit `953115a` (test rosso) e `4c1c88b`.
- Test nuovi: blocco esterno identico byte per byte a quello senza storia, percorso di ripiego con la stessa regola, modello locale con le righe.
- Revisione mirata `revisore-sicurezza`: **APPROVE**, Head `4c1c88b`, nessun rilievo; M1 chiuso.
- Verifica su FEATM4C (2026-11-27): `BUILD PASS` 0 avvisi; `TEST PASS fast` 10661 verdi, 0 rossi (implementatore); `-Filter ~Memory|~ChatIdentityPromptTests` `TEST PASS` 808 verdi, 0 rossi; `PREPR OK`.

## Lezioni
- Nuova classe di rilievo ricorrente: «asserzione negativa a vuoto» (DoesNotContain su una riga che il codice non può mai produrre).
- Gli hook di commit in `scripts/hooks/` non sono eseguibili nel contenitore cloud (avviso a ogni commit): da controllare.
