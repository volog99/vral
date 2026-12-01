# Riuso — WEEKLY1 (riepilogo settimanale e previsione di spesa)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only: URLs, licences, short descriptions in our words and the decision.

- **Data:** 2026-11-27 · **Autore:** agente di ricerca · **Ambito:** task WEEKLY1 (brief body.md)
- **Cosa la task costruisce:** `GET /v1/assistant/summary/week` che riusa il riepilogo del mattino su una finestra di 7 giorni e aggiunge un blocco budget con previsione (data in cui il tetto mensile verrebbe raggiunto al ritmo medio di 7 giorni, importi in centesimi interi) più un testo italiano.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `MorningSummaryService.BuildAsync`, `MorningSummaryRenderer`, `MorningSummaryEndpoints` | servizio, resa e rotta da riusare |
| Codice del progetto | `BudgetService.GetSpendAgainstLimits`, `BudgetModels`, `BudgetStore` | limiti e voci già disponibili |
| Codice del progetto | grep `CultureInfo`, `it-IT` in `Summary/` | il renderer usa `InvariantCulture`; nessun formattatore di euro esistente |
| Test del progetto | `tests/Ryzhuk.Assistant.Tests/Budget/`, `ManualBudgetTimers.cs`, test MorningSummary (grep) | orologio finto `ManualTimeProvider`/`MutableClock` |
| Librerie già nel progetto | `Directory.Packages.props` | nessuna libreria di valuta; non serve |
| Online | formula burn rate; DaysInMonth/DateOnly; formato euro italiano | vedi candidati |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | Rotta, auth, servizio e resa del riepilogo del mattino | `src/Ryzhuk.Assistant.Api/Endpoints/MorningSummaryEndpoints.cs`, `Core/Summary/MorningSummaryService.cs`, `MorningSummaryRenderer.cs` | progetto | copia e adatta (finestra now-7d, stile di frasi) | ~3 h | non duplicare la scansione dell'audit |
| R2 | Previsione: giorni al tetto = (tetto - speso) / media giornaliera; la media è speso / giorni trascorsi; ritmo costante | https://rshade.github.io/finfocus/guides/budget-health e guide generiche di burn rate | n.d. (solo idea) | solo idea; formula in interi: `giorni = ceil(restante_cent / media_cent)` con divisione intera | design | i dati arrivano in ritardo: la previsione è prudente solo se la media non è zero |
| R3 | Fine mese: `DateTime.DaysInMonth(y, m)` tiene conto degli anni bisestili; `AddMonths` si ferma all'ultimo giorno valido, quindi usare il primo del mese come ancora, non il giorno 31 | https://learn.microsoft.com/dotnet/api/system.datetime.daysinmonth | MIT (docs) | solo idea: `new DateOnly(y, m, DaysInMonth)`; test su mesi da 28, 29, 30, 31 giorni | ~1 h | usare data locale del proprietario, non UTC, per il confine di mese |
| R4 | Euro senza cultura: dividere i centesimi interi, costruire la stringa a mano `"{euro},{cent:D2} €"`, separatore delle migliaia opzionale; evitare `ToString("C")` che dipende dalla cultura | https://learn.microsoft.com/globalization/locale/currency-formats | MIT (docs) | scrivere un piccolo helper puro (idea) | ~1 h | negativi e zero centesimi (`-0,50 €`), spazio normale o non separabile: decidere uno e testarlo |

## Decisione
- **Si riusa:** R1 (codice del progetto, nessun avviso esterno). R2-R4 solo come idea; nessun codice esterno copiato.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs`, `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryRenderer.cs`, `src/Ryzhuk.Assistant.Api/Endpoints/MorningSummaryEndpoints.cs`, `src/Ryzhuk.Assistant.Core/Budget/BudgetService.cs`, `src/Ryzhuk.Assistant.Core/Budget/BudgetModels.cs`, `src/Ryzhuk.Assistant.Core/Budget/BudgetStore.cs`, `tests/Ryzhuk.Assistant.Tests/Budget/` (orologi finti), `tests/Ryzhuk.Assistant.Tests/ManualBudgetTimers.cs`.
