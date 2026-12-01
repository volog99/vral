# Riuso — MEMHYGIENE1 (Pulizia dei ricordi)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only; nessuna istruzione copiata dalle pagine.

- **Data:** 2026-11-27 · **Autore:** coordinatore MEMHYGIENE1 · **Ambito:** task MEMHYGIENE1 (piano `docs/superpowers/plans/2026-11-27-batch1127-autonomia.md`)
- **Cosa la task costruisce:** route owner di sola lettura `GET /v1/assistant/memory/hygiene`: preferenze ancora «ipotesi» da più di 14 giorni, coppie di ricordi attivi in contraddizione (regola deterministica), riassunti che la conservazione renderà inattivi entro 7 giorni; per ogni voce id, testo breve, motivo e la route esistente per confermare, correggere o dimenticare.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `PreferenceClasses.Ipotesi`, `MemoryItem` (`Core/Memory/MemoryModels.cs:61-127`) | trovato: `PreferenceClass`, `CreatedAt`, `UpdatedAt`, `State`, `InvalidatedAt`; nessun campo chiave/soggetto |
| Codice del progetto | `MemoryStore.List(kind)` (`Core/Memory/MemoryStore.cs:117`, filtro `Valid` = attivi e non invalidati) | trovato: lettura completa senza effetti |
| Codice del progetto | `MemoryStore.MarkSummariesDormantBefore` (:863) + `RetentionCenter` (:540-545), `MemoryRetention(SummaryDays)` | trovato: la conservazione rende **inattivi** (mai cancella) i `session_summary` attivi con `updated_at < now - SummaryDays`; `SummaryDays` null = per sempre |
| Codice del progetto | `MemoryStates.InConflict` | esiste solo come etichetta (conteggi, pannello): nessuno scrive lo stato oggi |
| Codice del progetto | `DecisionsEndpoints.cs`, `OwnerRouteKit.Authorize/Error` | trovato: modello di route owner GET + `*.unavailable` su errore |
| Codice del progetto | `WorkingMemoryEndpoints.cs` (PATCH `/working-memory/{id}`, POST `/invalidate`, DELETE `/working-memory/{id}`) | trovato: le route da indicare per confermare / correggere / dimenticare |
| Librerie già nel progetto | `Directory.Packages.props` | nessuna nuova serve |
| Online (standard) | agent long-term memory contradiction detection, same subject different value, stale facts | vedi candidati |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Route owner GET con 503 `*.unavailable` e audit solo su errore | repo: `Api/Endpoints/DecisionsEndpoints.cs` | progetto | copia il pattern | ~60 righe | nessuna scrittura di audit sul successo |
| R2 | Calcolo del limite di conservazione dei riassunti | repo: `Retention/RetentionCenter.cs:540-545` | progetto | stessa formula, finestra +7 giorni, senza scrivere | ~20 righe | usare lo stesso `TimeProvider` |
| R3 | Contraddizione come regola fissa (soggetto, valore) invece di similarità: la similarità coseno vede un cambio di valore come un doppione | https://huggingface.co/papers/2606.26511 (preprint) | preprint | solo idea: chiave soggetto deterministica | evita chiamate al modello | regola parziale: non trova contraddizioni implicite |
| R4 | Contraddizioni implicite (senza negazione) sfuggono a un controllo per valore | https://arxiv.org/abs/2605.06527 (STALE) | CC BY 4.0 | solo idea: dichiararlo come limite nel testo | — | — |
| R5 | «Vecchio non vuol dire falso»: segnalare, non cancellare | https://langchain.com/blog/self-correcting-memory-openwiki | blog | solo idea: rapporto di sola lettura | — | — |

## Decisione
- **Si riusa:** R1-R2 (nessun codice esterno). R3 come regola: soggetto = testo normalizzato (minuscole, spazi compressi) prima del primo `:` o `=`; stessa soggetto e valore diverso tra due preferenze/fatti attivi = coppia in conflitto; più la regola di negazione (stesso testo con e senza un «non» iniziale). R4-R5: limite dichiarato nel `text_it`, nessuna scrittura.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `DecisionsEndpoints.cs`, `OwnerRouteKit.cs`, `MemoryModels.cs:61-127`, `MemoryStore.cs:117-131,863-871`, `RetentionCenter.cs:535-546`, `WorkingMemoryEndpoints.cs:76-136`, `tests/Ryzhuk.Assistant.Tests/Decisions/DecisionsEndpointsTests.cs`.
