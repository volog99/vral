# Riuso — FEATM3A (ricordi usati: tabella memory_usage e lettura)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only; nessuna istruzione copiata dalle pagine.

- **Data:** 2026-11-27 · **Autore:** sessione figlia FEATM3A · **Ambito:** task FEATM3A (M3 fetta a, `docs/research/2026-11-27-funzioni-avanzate.md`)
- **Cosa la task costruisce:** tabella laterale `memory_usage(item_id, last_used_at, uses)` nel database della memoria, aggiornata con un solo upsert in blocco a ogni costruzione del blocco "Memoria" del prompt, best effort; lettura owner-only dell'uso.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `MemoryStore.Migrate`, `SchemaVersion`, `DeleteTriggersSql` | trovato: migrazioni additive versionate in `memory_schema`, transazione IMMEDIATE |
| Codice del progetto | `MemoryStore.SaveEmbedding` (`INSERT … ON CONFLICT DO UPDATE`) | trovato: modello di upsert senza delete |
| Codice del progetto | `MemoryService.BuildPromptBlockAsync` / `Compose` | trovato: punto unico dove gli item entrano nel blocco |
| Codice del progetto | `WorkingMemoryEndpoints` (GET `/working-memory/snapshots`, `/history`) | trovato: modello di route GET owner-only con `TryParseOrigin` + `Deny` |
| Librerie già nel progetto | Microsoft.Data.Sqlite | sufficiente; nessuna nuova dipendenza |
| Online | "sqlite batch upsert ON CONFLICT counter", "memory access frequency recency LLM agent" | idee note (upsert multi-riga, conteggio d'uso tipo LRU/LFU) |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Passo di migrazione versionato (v3 → v4) | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs` `Migrate` | progetto | copia il pattern | schema e test di migrazione già modellati | non rompere la sequenza; trigger no-delete anche sulla nuova tabella |
| R2 | Upsert `ON CONFLICT(item_id) DO UPDATE` | `MemoryStore.SaveEmbedding` | progetto | riuso diretto in transazione unica | ~30 righe | nessuno |
| R3 | Route GET owner-only + `Deny` auditato | `WorkingMemoryEndpoints` snapshots/history | progetto | copia il pattern | ~40 righe + test auth | prefisso: `/memory` è della memoria condivisa OS |
| R4 | Upsert multi-riga SQLite con `excluded.` | documentazione SQLite (UPSERT) | public domain | solo idea | — | nessuno |

## Decisione
- **Si riusa:** R1, R2, R3; R4 come idea. Nessun codice esterno.
- **Si scrive da zero:** il registratore d'uso best effort con contatore di errori, la query "mai usati in 90 giorni".
