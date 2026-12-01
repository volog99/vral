# Riuso — PROC1128A (load-repro.ps1 su Linux)

- **Data:** 2026-11-28 · **Autore:** coordinatore (sessione figlia BATCH1127) · **Ambito:** `scripts/load-repro.ps1` fallisce su Linux (segnalato da una sessione figlia; `.claude/rules/tests.md` lo indica per i test instabili)
- **Nota di processo:** scritto dopo il fix (correzione di 20 righe fatta in linea dal coordinatore invece che delegata: costo di un implementatore sproporzionato); revisione indipendente comunque obbligatoria.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Test esistente | `scripts/tests/proc6-selftest.ps1:44-72` (runner finto, burner, controllo che i burner spariscano) | si riusa così com'è; reso multipiattaforma il solo controllo dei processi rimasti (CIM solo su Windows PowerShell 5.1) |
| Lezione già nota | `docs/process/RECURRING-FINDINGS.md:109` (PID reuse: tenere l'handle) | rispettata: `Kill($true)` sugli stessi handle |
| Lezione di PROC1127F | lo shim `powershell` dei dotnet tool su Linux lancia un figlio `dotnet ... pwsh.dll` | causa del secondo difetto (il figlio sopravviveva a `Kill()`) |
| Online | `Process.Kill(bool entireProcessTree)` (.NET Core 3.0+), `Start-Process -WindowStyle` solo Windows | API standard, nessuna dipendenza |

## Decisione
- **Si riusa:** il self-test esistente; nessun codice esterno, nessuna dipendenza nuova.
