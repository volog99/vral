# PROC1127F — mutazioni solo sui file cambiati da una task (2026-11-28)

In parole semplici: un nuovo comando `scripts/mutation-diff.ps1 -Base <ramo>` rompe apposta, in molti piccoli modi, solo il codice di Core cambiato da una task e guarda se i test se ne accorgono.
Stampa ogni "rottura" non scoperta dai test come `SURVIVED file:riga tipo`, marcata `[security]` sui percorsi di sicurezza: è un consiglio per il revisore, mai un blocco.
Usa Stryker.NET già presente nel progetto: nessuna dipendenza nuova, nessuna decisione DT necessaria; ha un tetto di tempo (20 minuti di default) e chiude da solo i processi che ha avviato.
Prova reale su due file di audit (base `78e49ff`): 126 mutazioni, 101 scoperte, 25 sopravvissute, tutte in `AuditChainHead.cs` e `AuditCheckpointNote.cs` (spunto per test nuovi, vedi sotto).
La revisione indipendente ha chiesto un giro di correzioni (test più forti, parametro sconosciuto rifiutato), poi ha approvato con deroga sul tetto di righe.

Verdict: APPROVE (revisore-sicurezza, 2 giri; file `docs/cloud-reports/PROC1127F-review.md`)

## Cosa è cambiato (branch `task/PROC1127F`, base `a3593ab`)
| File | Cambio |
|---|---|
| `scripts/mutation-diff.ps1` (nuovo) | file Core cambiati in `<Base>...HEAD`, config Stryker temporanea fuori dal repo, tetto di tempo con chiusura dell'albero dei processi, sopravvissuti `file:riga`, `[security]` dalla lista di `<Base>:docs/process/SECURITY-PATHS.txt`; exit 0 rapporto, 1 non disponibile, 2 uso errato |
| `scripts/tests/mutation-diff-selftest.ps1` (nuovo) | casi rossi prima; ogni riga critica provata con una mutazione; caso reale di timeout di 60 s (`-SkipSlow` lo salta) |
| `scripts/tests/settings-hardening-selftest.ps1` | `mutation-diff.ps1 -Repo` tra i comandi non consentiti senza richiesta |
| `.claude/skills/ciclo-revisione/SKILL.md` | una riga: il revisore può allegare il rapporto; un sopravvissuto `[security]` è un punto obbligatorio |

## Verifica
- `mutation-diff-selftest.ps1`: ALL PASS (anche c7, timeout reale). `settings-hardening-selftest.ps1`: 7 FAIL già presenti sulla base `a3593ab` (verificato dal revisore su un worktree della base), nessuno legato a questa task.
- Corsa reale: `mutation-diff.ps1 -Base 78e49ff -TimeoutMinutes 75` → `MUTATION DIFF SUMMARY killed 101 survived 25`; con 15 minuti era andata in timeout. La mappatura delle chiavi del rapporto Stryker 4.16 sui percorsi del repo è quindi confermata su un rapporto vero (Linux).
- Non verificato: il ramo Windows del caso c7 (`dotnet.cmd`, `taskkill /T`).
- Deroga sul tetto: 487 righe senza riuso (tetto 400), accettata dal revisore: le righe in più sono i casi chiesti dalla revisione.

## Spunti per altre task
- 25 sopravvissuti nei file di audit (righe 29-78 di `AuditChainHead.cs`, 39-171 di `AuditCheckpointNote.cs`): test mancanti su stringhe e confronti del checkpoint.
- Nuova classe in RECURRING-FINDINGS: test negativo che passa per il motivo sbagliato (script senza `CmdletBinding` che ignora un parametro sconosciuto e fa l'azione vera).
