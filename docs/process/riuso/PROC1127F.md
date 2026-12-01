# Riuso — PROC1127F (mutazioni solo sui file cambiati da una task)

- **Data:** 2026-11-28 · **Autore:** coordinatore (sessione figlia BATCH1127) · **Ambito:** studio `docs/process/ricerca/2026-11-27-migliorare-le-fasi.md` fase 8 punto 2 e Top-10 n. 9
- **Cosa la task costruisce:** `scripts/mutation-diff.ps1`: data una base git, muta solo i file `src` del progetto Core cambiati, con tetto di tempo, e stampa i mutanti sopravvissuti con file:riga. Solo rapporto (mai un gate), più il suo self-test.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Strumenti dotnet del repo | `dotnet-tools.json` | **Stryker.NET 4.16.0 già fissato** (`dotnet-stryker`, `rollForward: false`): nessuna dipendenza nuova |
| Configurazione | `stryker-config.json` | progetto `Ryzhuk.Assistant.Core.csproj`, test `tests/Ryzhuk.Assistant.Tests`, `test-case-filter: Category!=Slow`, `concurrency: 2`, reporter `json`: si riusa generando una copia temporanea con `mutate` ristretto ai file cambiati |
| Script esistenti | `scripts/mutation-report.ps1` (60 righe, settimanale, solo rapporto) | si riusa: avvio con `dotnet tool restore` + `dotnet tool run dotnet-stryker`, lettura di `mutation-report.json` (`files.<path>.mutants[].status`, `location.start.line`, `mutatorName`), regola "detected = Killed/Timeout, undetected = Survived/NoCoverage", modalità `-ReportJson` per il self-test senza Stryker |
| Test | `scripts/tests/settings-hardening-selftest.ps1:233-251` (elenca gli script con parametri percorso) | il nuovo script non accetta comandi esterni (nessun parametro "runner"), ma `-Repo` fa eseguire gli strumenti dotnet, MSBuild e i test di quella cartella (come `mutation-report -Repo`): `scripts/mutation-diff.ps1 -Repo C:/t` va quindi in `notAllowed` (correzione dopo la revisione, round 1) |
| Liste di percorsi | `docs/process/SECURITY-PATHS.txt` | i sopravvissuti su questi percorsi vengono marcati `[security]` (punto obbligatorio per il revisore, come dice lo studio) |
| Online (2026-11-28) | Stryker.NET docs: `--since[:<committish>]`, `--config-file`, `mutate` | `--since` muta solo il codice cambiato rispetto al riferimento; con `mutate` ristretto la corsa resta piccola anche senza `--since` |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Stryker.NET 4.16.0 | già in `dotnet-tools.json` | Apache-2.0 | motore delle mutazioni | tutto il motore | corsa lunga: tetto di tempo e `concurrency` 2 |
| R2 | Avvio e parsing di `scripts/mutation-report.ps1` | repo | interno | copiati/adattati nel nuovo script | ~1 ora | nessuno |
| R3 | `stryker-config.json` | repo | interno | base della config temporanea (fuori dal repo) | ~20 min | la config temporanea non deve finire nel repo |

## Decisione
- **Si riusa:** R1, R2, R3. **Dipendenze esterne nuove:** nessuna (nessuna decisione DT necessaria).
- **Cosa entra nel brief:** nuovo `scripts/mutation-diff.ps1`, nuovo `scripts/tests/mutation-diff-selftest.ps1`, una riga in `.claude/skills/ciclo-revisione/SKILL.md`.
