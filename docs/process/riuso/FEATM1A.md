# Riuso — FEATM1A (contraddizioni in vista, fetta a: rilevatore e verdetto chiuso)

- **Data:** 2026-11-28 · **Autore:** coordinatore figlio BATCH1127 · **Ambito:** `docs/research/2026-11-27-funzioni-avanzate.md` voce M1, solo fetta (a)
- **Cosa la task costruisce:** alla creazione di un ricordo del titolare, i 5 ricordi attivi più vicini della stessa area e forma; sopra una soglia, un verdetto chiuso del modello LOCALE (`stesso | contraddice | precisa | scollegato`) registrato con una chiave di replay in una tabella senza testo.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `MemoryService.Create/RecordConfirmedProposal/LearnFromOwnerMessage`, `MemoryRanker.RankAsync`, `MemoryStore.SearchText` (FTS bm25), `MemoryStore.Migrate` (schema versionato, v4), `ModelJson.TryParseObject`, `ChatModelInvoker.CompleteStructuredAsync` + `StructuredOutputSchema.FromJson`, `MemoryHygiene.SplitSubject` (MEMHYGIENE1), `ChatSettings.Validate` (Ollama solo loopback) | trovato: tutto il necessario esiste; nessun indice nuovo |
| Librerie già nel progetto | `System.Security.Cryptography.SHA256`, `Microsoft.Data.Sqlite` | bastano |
| Online (2026-11-28, query generica) | "LLM agent memory update contradiction detection ADD UPDATE DELETE NOOP classification" | trovato (sotto) |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Classificazione prima della scrittura: il fatto nuovo con i vicini, un'etichetta chiusa | https://markus-lassfolk.github.io/openclaw-hybrid-memory/CONFLICTING-MEMORIES | solo idea | conferma un verdetto per coppia, un'etichetta chiusa | — | rumore del recupero: soglia alta |
| R2 | Etichette duplicate/refine/contradict/unrelated + vincoli deterministici | https://arxiv.org/pdf/2610.05732 (PACMI) | solo idea | le 4 etichette chiuse coincidono quasi; solo `contraddice` porterà (fetta b) a un'azione | — | — |
| R3 | Aggiornamento senza sovrascrivere, storia conservata | https://arxiv.org/pdf/2608.03137 | solo idea | conferma `Invalidate` per la fetta b | — | — |
| R4 | Memory-R1 / Memory-R2 (ADD/UPDATE/DELETE/NONE) | https://arxiv.org/pdf/2508.19828 | solo idea | nessun uso diretto: qui nessuna scrittura automatica | — | — |

## Decisione
- **Si riusa:** `MemoryRanker` (somiglianza coseno), `MemoryStore.SearchText` + `MemoryFtsQuery` (candidati), `MemoryHygiene.SplitSubject` (pre-filtro economico: stesso soggetto = candidato anche sotto soglia, se adatto), `ChatModelInvoker.CompleteStructuredAsync` + `ModelJson` (verdetto), `Migrate` (versione 5, tabella `memory_conflict_verdicts`).
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** i file sopra con i loro intervalli (`scripts/ref.ps1`), i test vicini in `tests/Ryzhuk.Assistant.Core.Tests/Memory/`.
