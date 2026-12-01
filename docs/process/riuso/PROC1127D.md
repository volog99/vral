# Riuso — PROC1127D (posti di build e fast -Changed)

Rule: PROCESSO.md §16 step 2 (DEC-049); method: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-27 · **Autore:** coordinatore PROC1127D · **Ambito:** studio `docs/process/ricerca/2026-11-27-migliorare-le-fasi.md`, top-10 voci 5 e 6
- **Cosa la task costruisce:** (A) un semaforo di macchina a N posti per gli stage `build`/`fast`/`test` di `verify.ps1`; (B) `-Stage fast -Changed` che ripiega sul fast completo quando cambia un percorso di sicurezza, con righe `FAST CHANGED: ...`.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `scripts/verify.ps1` (Enter-TestLock, Wait-GateIdle, Get-LockHolder, Get-ChangedSelection) | lock di gate (mutex + file `pid|time|root` in `GetTempPath()`), attesa con timeout, `-Changed` già presente |
| Codice del progetto | `scripts/select-tests.ps1` | mappa file cambiati → filtro di classi (`FILTER`/`NONE`/`FULL`), già usata da `-Changed` |
| Codice del progetto | `scripts/pick-reviewer.ps1` | legge `docs/process/SECURITY-PATHS.txt` (dirs/files/prefixes), prima riga `revisore-sicurezza`/`both` = percorso di sicurezza, exit 2 = fail closed |
| Codice del progetto | `scripts/tests/verify-lock-selftest.ps1` | modello di selftest: repo usa e getta, `dotnet.ps1` finto nel PATH, TEMP privato (solo Windows: usa `SystemRoot`) |
| Librerie | `Directory.Packages.props` | niente di pertinente (script PowerShell) |
| Online | "file lock semaphore N slots stale pid", "test impact analysis changed files fallback" | idea nota: semaforo a file con `CreateNew` atomico; TIA con ripiego completo su file non mappati (dati, nessun codice copiato) |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | file di lock `pid|time|root`, lettura limitata a 256 byte, timeout `-LockTimeoutMinutes` | `scripts/verify.ps1` | progetto | stesso formato e stessa cartella per i file di posto | ~40 righe | pid riusato: un posto resta occupato fino al timeout (mai kill) |
| R2 | `select-tests.ps1` | progetto | progetto | invariato, già mappa file → classi | intero mapping | mapping testuale: resta solo iterazione |
| R3 | `pick-reviewer.ps1` con percorsi espliciti | progetto | progetto | decide "percorso di sicurezza cambiato" senza un secondo parser | ~40 righe, una sola lista | exit≠0 → ripiego completo |
| R4 | harness di `verify-lock-selftest.ps1` | progetto | progetto | copia adattata, portabile Linux/Windows | ~100 righe | nessuno |

## Decisione
- **Si riusa:** R1, R2, R3, R4 (codice del progetto). Niente codice esterno.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `scripts/verify.ps1` righe 330-380 e 555-615 (A), 890-920 e 1033-1045 (B); `scripts/select-tests.ps1`; `scripts/pick-reviewer.ps1` righe 1-48; `scripts/tests/verify-lock-selftest.ps1` righe 1-120.
