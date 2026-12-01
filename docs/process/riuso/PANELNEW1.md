# Riuso — PANELNEW1 (pannello: Perché?, Prova un permesso, Settimana, Pulizia ricordi, schede del mattino)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`.

- **Data:** 2026-11-27 · **Autore:** coordinatore (sessione figlia BATCH1127) · **Ambito:** task PANELNEW1 (BATCH1127)
- **Cosa la task costruisce:** cinque pezzi di sola lettura nel pannello `/assistant` (`src/Ryzhuk.Assistant.Api/Panels/*Panel.cs`) sulle rotte già esistenti `GET /explain/{kind}/{id}`, `GET /policies/simulate`, `GET /summary/week`, `GET /memory/hygiene`, `GET /summary/morning` (`cards`, `altre`).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `Panels/OrchestratorPanel.cs`, `Panels/PermessiPanel.cs`, `Panels/CodingTasksPanel.cs` | trovati helper di rendering solo-testo (`permEl`, `ctButton`), gestione 401/back-off, `api()` |
| Codice del progetto | `Endpoints/DashboardEndpoints.cs` | segnaposto `<!--X_SECTION-->` / `/*X_SCRIPT*/` per lente: il nuovo pannello si aggancia come gli altri |
| Test del progetto | `tests/Ryzhuk.Assistant.Tests/Panel/OrchestratorPanelTests.cs`, `PanelHtml.cs`, `PanelBrowser.cs` | modello dei test: nessun sink di markup, 401 ferma, testo limitato |
| Librerie già nel progetto | `Directory.Packages.props` | niente di nuovo serve (Playwright già usato dai test browser) |
| Online (standard) | explainable decision UI "why" button pattern | idea: spiegazione locale vicina alla riga, a strati (sommario, poi passi) |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | Struttura modulo pannello (SectionHtml + Script, segnaposto) | `src/Ryzhuk.Assistant.Api/Panels/OrchestratorPanel.cs` | progetto | copia e adatta | ~2 h | nessuno |
| R2 | Errori 401 / 5xx distinti con `fetch` proprio | `.claude/rules/panel-js.md` (api() nasconde lo stato), `OrchestratorPanel.cs` | progetto | copia e adatta | ~1 h | nessuno |
| R3 | Test di contenuto del pannello | `tests/Ryzhuk.Assistant.Tests/Panel/OrchestratorPanelTests.cs` | progetto | copia e adatta | ~1 h | nessuno |
| R4 | Spiegazione locale vicina alla riga, a strati | https://www.microsoft.com/en-us/haxtoolkit/pattern/g11-a-local-explanations/ ; SAP Fiori "Explainable AI – Building Explanations" | documentazione, nessun codice | solo idea | — | nessuno |

## Decisione
- **Si riusa:** R1, R2, R3 (codice del progetto); R4 solo come idea (sommario `summary_it` subito, passi sotto).
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `OrchestratorPanel.cs` e i suoi test, `PermessiPanel.cs` (elementi solo testo), `DashboardEndpoints.cs` righe dei segnaposto, gli endpoint delle cinque rotte.
