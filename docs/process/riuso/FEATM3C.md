# Riuso — FEATM3C (caselle di scoperta solo ai ricordi mai usati)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** sessione figlia FEATM3B/C · **Ambito:** task FEATM3C, decisione del coordinatore (DEC-050) sulla decisione aperta di FEATM3B.
- **Cosa la task costruisce:** le caselle di scoperta del blocco "Memoria" vanno solo a ricordi pertinenti mai usati (nessuna riga d'uso o `uses = 0`), per coseno e sopra `MinRelevance`; se non ce ne sono restano vuote (nessun riempimento con ricordi spinti).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `MemoryUsageRules.Select`, `DiscoverySlots` (FEATM3B) | trovato: unico punto da cambiare |
| Codice del progetto | `MemoryService.ReadRecentUsageBestEffort` + `MemoryStore.UsageSince` | trovato: legge solo la finestra di 30 giorni; per sapere "mai usato" serve tutta la tabella (una riga per item, piccola) |
| Test del progetto | `MemoryUsageBoostTests` (helper `Scored`, `Used`, `Usage`, `Ids`) | trovato: riuso diretto per i nuovi casi |
| Online | — | non serve: cambio di regola interna di poche righe |

## Decisione
- **Si riusa:** `Select`, `UsageSince` (cutoff minimo), helper di test. Nessun codice esterno.
- **Si scrive da zero:** il criterio "mai usato" nella selezione delle caselle di scoperta e i due test (caselle riempite / vuote).
