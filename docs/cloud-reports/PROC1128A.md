# PROC1128A — load-repro.ps1 funziona su Linux (2026-11-28)

In parole semplici: lo strumento che ripete un test sotto carico per capire se è instabile (`scripts/load-repro.ps1`) su Linux si fermava subito, e ora funziona.
C'erano tre difetti solo-Linux: un'opzione "finestra nascosta" che esiste solo su Windows, i processi di carico che sopravvivevano allo stop, e il loro output che teneva bloccato chi leggeva il risultato.
Su Windows il comportamento resta lo stesso (stesse opzioni, stessa chiusura), ma non l'abbiamo potuto provare qui: una corsa di `scripts/tests/proc6-selftest.ps1` su Windows prima del merge è consigliata.
La revisione indipendente ha trovato che il controllo "carico spento" del test non poteva mai fallire su Linux; corretto e provato, poi ha approvato.
Non fatto: la riga di suggerimento `-Stryker` nel modello di rapporto (vedi sotto).

Verdict: APPROVE (revisore-sicurezza, 2 giri; file `docs/cloud-reports/PROC1128A-review.md`)

## Cosa è cambiato (branch `task/PROC1128A`, base `2f55d97`)
| File | Cambio |
|---|---|
| `scripts/load-repro.ps1` | `-WindowStyle Hidden` solo su Windows (`[Environment]::OSVersion.Platform -eq Win32NT`, esatto su 5.1 e 7); chiusura con `Kill($true)` (albero dei processi: su Linux `powershell` è uno shim che lancia un figlio `dotnet ... pwsh.dll`), con ripiego `Kill()` su Windows PowerShell 5.1; fuori da Windows ogni burner scrive in file temporanei propri (cancellati alla fine) invece che nell'output del chiamante |
| `scripts/tests/proc6-selftest.ps1` | controllo dei burner rimasti multipiattaforma (`Process.CommandLine` su PowerShell 7, CIM su 5.1); `$HOME` se manca `USERPROFILE` |

## Verifica (Linux)
- Prima del fix: `FAIL load-repro: 3 cycles, one fail -> exit 1 and counts -- Start-Process: load-repro.ps1:40`.
- Dopo: `proc6-selftest.ps1` → `ALL PASS` in 15 s, nessun burner rimasto (`pgrep` 0), nessun file temporaneo.
- Prova per mutazione: con `Kill()` al posto di `Kill($true)` → `FAIL load-repro: its burners are gone afterwards -- left=2` in 16 s (prima della correzione di revisione il test restava bloccato fino a 60 minuti).
- Non verificato: il ripiego `Kill()` su Windows PowerShell 5.1 (corretto per analisi del revisore) e l'intero self-test su Windows.
- Processo: correzione piccola (~25 righe) fatta in linea dal coordinatore invece che da un implementatore; la revisione indipendente c'è stata (DEC-005). Nota di riuso scritta dopo il fix.

## Non fatto: riga `-Stryker` nel modello di rapporto
In `docs/process` non c'è un modello di rapporto per le corse di `mutation-diff` (lo script è in `task/PROC1127F`, non ancora in questa base) e `docs/process/cloud-prompt.md` è fissato con hash (`cloud-parity.hashes`). Proposta: aggiungere la riga quando PROC1127F è in `main`, nel punto che il coordinatore indica.
