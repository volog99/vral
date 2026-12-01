# Riuso — PERMREAL1C (permesso `repo_read` applicato davvero)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. La parte web è nella ricerca della spec (`docs/process/riuso/PERMREAL1S.md`: OWASP Authorization, LLM06 Excessive Agency, guardrail "ricontrollo subito prima dell'esecuzione"); qui solo le query della slice.

- **Data:** 2026-11-27 · **Autore:** coordinatore · **Ambito:** PERMREAL1C, spec `docs/superpowers/specs/2026-11-27-permessi-reali-design.md` §4.2 riga `repo_read`, §5
- **Cosa la task costruisce:** controllo `repo_read` ai punti di creazione del clone, nel contesto della missione, prima di ogni turno e di ogni tool della missione, su GET `/self-inspection`.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `IPermissionCheck` (PERMREAL1B), `IsolatedCloneManager.CreateAsync/CreateAtCommitAsync`, `MissionContextProvider.BuildAsync`, `MissionRunner` controllo emergency stop per turno, `PauseForEmergencyStop`, `CodingAgentsEndpoints` `/self-inspection` | trovato: si riusa |
| Test esistenti | `ProcessStartSourceRuleTests` (scansione sorgente dei chiamanti), `NotYetEnforcedPermissionSourceRuleTests` | modello per il test architetturale |
| Librerie già nel progetto | `Directory.Packages.props` | nessuna necessaria |
| Online | coperto dalla spec (R1, R2, R5, R10) | — |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | `IPermissionCheck.Check` | `src/Ryzhuk.Assistant.Core/Policy/PermissionCheck.cs` | progetto | unico controllo per ogni sito, audit `permission.denied` incluso | nessun audit duplicato | — |
| R2 | pausa per emergency stop per turno | `src/Ryzhuk.Assistant.Core/Missions/MissionRunner.cs` (SECFIX1) | progetto | stesso punto e stessa forma per "permesso spento" | nessun nuovo stato missione | missione ripresa dopo riaccensione: comportamento uguale alla pausa |
| R3 | `ProcessStartSourceRuleTests` | `tests/Ryzhuk.Assistant.Tests/Architecture/` | progetto | test chiamanti di `CreateAsync`/`CreateAtCommitAsync` | — | — |

## Decisione
- **Si riusa:** R1-R3.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** R1-R3, spec §4.2 riga `repo_read`.
