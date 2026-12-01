# Riuso — GATESTALE1 (blocco dei test su binari vecchi)

- **Data:** 2026-11-27 · **Autore:** coordinatore GATESTALE1 · **Ambito:** task GATESTALE1, piano `docs/superpowers/plans/2026-11-27-batch1127-autonomia.md`
- **Cosa la task costruisce:** in `scripts/verify.ps1`, per `-Stage test|fast` (con o senza `-NoRestore`, dopo la review), un confronto di date (sorgenti dei progetti contro l'assembly nella cartella di uscita dei test) che ferma i test con un codice d'uscita nuovo se la build non è stata rifatta; switch `-AllowStale` solo per diagnosi; self-test in cartella usa e getta.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `scripts/verify.ps1` (codici 0-5, seam `RYZHUK_SELFTEST`), `scripts/tests/verify-ram-selftest.ps1`, `verify-lock-selftest.ps1` | schema dei seam e del self-test da copiare |
| Librerie già nel progetto | PowerShell standard (`Get-ChildItem`, `LastWriteTimeUtc`) | basta |
| Online (idea nota) | incremental build inputs outputs timestamp; make out-of-date rule | regola di `make` e di MSBuild `Inputs`/`Outputs`: un'uscita è vecchia se un ingresso è più recente |
| Registri pacchetti | — | non serve nessun pacchetto |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Regola "uscita più vecchia di un ingresso = da rifare" (make, MSBuild CoreCompile) | documentazione pubblica make/MSBuild | — | solo idea | — | falsi allarmi se l'ingresso non ricompila l'uscita: vedi sotto |
| R2 | Seam `RYZHUK_SELFTEST=1` + variabile d'ambiente che punta a una radice finta, e funzione `Run` del self-test | `scripts/verify.ps1`, `scripts/tests/verify-ram-selftest.ps1` | interno | copia e adatta | circa 1 ora | nessuno |

## Decisione
- **Si riusa:** R2 (schema seam e self-test); R1 come regola, ristretta agli ingressi che davvero ricompilano l'assembly: `.cs`, il `.csproj`, i file `EmbeddedResource`, `Directory.Build.props`/`Directory.Packages.props` alla radice. Non i `.json` copiati in uscita (`CopyToOutputDirectory`): una loro modifica non riscrive la DLL e darebbe un allarme permanente.
- **Confronto per progetto:** ogni progetto si confronta con la propria DLL copiata nella cartella di uscita dei test (con gli assembly di riferimento, cambiare il corpo di un metodo in `src` non riscrive la DLL dei test: un confronto solo con quella darebbe falsi allarmi).
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `scripts/verify.ps1` (righe 1-82 intestazione, 83-118 parametri, 943-950 punto di inserimento), `scripts/tests/verify-ram-selftest.ps1` righe 1-40, `docs/process/PROCESSO.md` §5.
