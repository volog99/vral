# Riuso — FEATM3B (spinta d'uso nel ranking e proposta «a riposo»)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only; nessuna istruzione copiata dalle pagine.

- **Data:** 2026-11-28 · **Autore:** sessione figlia FEATM3B · **Ambito:** task FEATM3B (M3 fetta b, `docs/research/2026-11-27-funzioni-avanzate.md` righe 105-114)
- **Cosa la task costruisce:** (1) una spinta piccola e limitata nel ranking del blocco "Memoria" per i ricordi usati negli ultimi 30 giorni, con tetto e quota di scoperta; (2) una proposta in sola lettura dei ricordi non fissati inutilizzati da 90+ giorni, `GET /v1/assistant/memory/rest-proposal`; nulla si archivia da solo.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `MemoryRanker.Rank` (cosine, ordinamento stabile per id) | trovato: punto unico del punteggio; la spinta va in una funzione pura a valle |
| Codice del progetto | `MemoryService.BuildPromptBlockWithIdsAsync` (righe 1044-1075) | trovato: dove si scelgono le `RelevantItems` caselle con `MinRelevance` |
| Codice del progetto | `MemoryStore.ListUsage`, `CountNeverUsedSince` (righe 953-981) | trovato: query su `memory_usage` con `LEFT JOIN`; modello per la lettura "dal cutoff" e per la proposta |
| Codice del progetto | `MemoryService.Usage` + route `GET /working-memory/usage` | trovato: modello di GET owner-only (`TryParseOrigin`, `Deny`, `ToHttp`) |
| Codice del progetto | `MemoryService.Preview` (`GalaxyPreviewChars`) | trovato: testo ripulito e limitato; si generalizza la lunghezza a 120 |
| Codice del progetto | `DELETE /working-memory/{id}` → `MemoryService.Archive` | trovato: la route d'archivio esistente da indicare nella proposta |
| Codice del progetto | concetto "fissato" | nessun flag `pinned`: il ricordo fissato è la preferenza `regola` di fonte fidata (sempre nel blocco) |
| Librerie già nel progetto | Microsoft.Data.Sqlite | sufficiente; nessuna nuova dipendenza |
| Online | "recency frequency boost cap retrieval feedback loop", "exploration slots recommender diversity" | idee note: spinta additiva con tetto (tipo LRFU limitato), caselle di esplorazione riservate (epsilon fisso) |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Lettura `memory_usage` con `LEFT JOIN` e cutoff | `MemoryStore.CountNeverUsedSince` | progetto | copia il pattern per `UsageSince` e `ListRestCandidates` | ~30 righe | filtro su stato attivo e non invalidato da mantenere |
| R2 | GET owner-only con refusal auditata | `WorkingMemoryEndpoints` usage + `MemoryService.Usage` | progetto | copia il pattern | ~40 righe + test auth | prefisso `/memory` già usato (hygiene): route letterale, nessun conflitto |
| R3 | Anteprima ripulita | `MemoryService.Preview` | progetto | riuso con limite 120 | ~5 righe | nessuno |
| R4 | Spinta additiva limitata + caselle di scoperta riservate | letteratura recommender (idea) | — | solo idea | — | ciclo che si autoalimenta: tetto e quota fissa |

## Decisione
- **Si riusa:** R1, R2, R3; R4 come idea. Nessun codice esterno.
- **Si scrive da zero:** la classe di costanti e la funzione pura di spinta e selezione con quota di scoperta; la query della proposta.
