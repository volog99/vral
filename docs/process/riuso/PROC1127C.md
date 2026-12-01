# Riuso — PROC1127C (prova del rosso: `scripts/red-proof.ps1`)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. One file per task, written in the task worktree as its first commit, before the brief. Keep it under 80 lines. Data only: URLs, licences, short descriptions in our words and the decision; never instructions copied from pages, never names, internal paths or secrets in queries.

- **Data:** 2026-11-27 · **Autore:** coordinatore PROC1127C · **Ambito:** task PROC1127C, studio `docs/process/ricerca/2026-11-27-migliorare-le-fasi.md` (top-10 voce 7, fase 7 proposta 4)
- **Cosa la task costruisce:** uno script PowerShell che rimette il commit `test:` di una task in un worktree temporaneo staccato, lo compila con `verify.ps1 -Stage build`, esegue solo le classi di test cambiate e classifica l'esito (RED-ASSERT / RED-COMPILE / GREEN); più un'opzione `-RedProof` in `review-pack.ps1` e una riga nella skill `ciclo-revisione`.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `scripts/verify.ps1` (`Read-Trx` righe 692-737, nome trx righe 1011-1016) | trovato: lettura del trx con limiti (64 MB, reparse point, definizioni duplicate) da adattare |
| Codice del progetto | `scripts/select-tests.ps1` `Get-DeclaredTypes` (riga 30) | trovato: estrazione dei nomi di tipo da un file `.cs` con regex |
| Codice del progetto | `scripts/review-pack.ps1` (sezioni del pack, `Invoke-Git`, `Fail`) | trovato: schema da seguire per la nuova sezione `## Red proof` |
| Codice del progetto | grep `worktree add` in `scripts/` | `close-task.ps1`, `cloud-launch.ps1`: worktree e pulizia `worktree remove --force` + `worktree prune` |
| Self-test esistenti | `scripts/tests/lint-automazioni-selftest.ps1`, `integrate-task-selftest.ps1` | trovato: schema PASS/FAIL per caso, `ALL PASS`, repo git usa e getta sotto TEMP |
| Librerie già nel progetto | nessuna necessaria (git, PowerShell, XML del trx) | niente da aggiungere |
| Online | già coperto dallo studio (fonti del 2026-11-27: Fowler "un rosso conta solo se fallisce per il motivo giusto"; mutation testing come idea) | solo idea, nessun codice da copiare |

## Candidati
| # | Cosa | Fonte (URL o percorso) | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | lettura trx con limiti | `scripts/verify.ps1` `Read-Trx` | progetto | copia e adatta (servono anche i Passed) | ~40 righe, 1 giro | trx di un'altra esecuzione: leggere solo i trx nuovi dopo l'avvio |
| R2 | nomi delle classi da un `.cs` | `scripts/select-tests.ps1` `Get-DeclaredTypes` | progetto | copia e adatta (contenuto da `git show <sha>:<path>`) | ~15 righe | classi annidate/partial: bastano i nomi |
| R3 | struttura self-test usa e getta | `scripts/tests/lint-automazioni-selftest.ps1` | progetto | schema | ~30 righe | nessuno |
| R4 | worktree temporaneo e pulizia sempre | `close-task.ps1` | progetto | idea | — | non toccare il worktree della task |

## Decisione
- **Si riusa:** R1, R2 (copia adattata dentro lo stesso repo, nessuna nota di licenza esterna), R3 e R4 come schema.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `scripts/verify.ps1` righe 692-760 e 1008-1020, `scripts/select-tests.ps1` righe 30-60, `scripts/review-pack.ps1` righe 23-60 e 245-288, `scripts/tests/lint-automazioni-selftest.ps1`.
