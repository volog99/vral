# PERMREAL1F - revisione di sicurezza 2 (solo le correzioni, revisore-sicurezza)

Verdict: APPROVE
Head: a572a36

Ambito: `a572a36` sopra la copia lineare su `task/PERMREAL1F2` (base BATCH1128F `a91fd98`). Test non rieseguiti dal revisore (sola lettura):
evidenza di implementatore e coordinatore (fast Passed 11348 Failed 0; rosso per mutazione su entrambe le correzioni).

## Finding 1 (review 1, medio) - CHIUSO
- `src/Ryzhuk.Assistant.Core/Quarantine/MissionQuarantine.cs:209`: il `detail` di `quarantine.git_commit_refused` contiene solo
  `headsStarted`/`headsExitCode`, nessun percorso; `actor`/`nodeId` portano solo id di missione e repository.
- `GitCommitPermissionTests.Mission_delivery_with_new_commits_refused_before_fetch_when_git_commit_off`: per ogni record
  `quarantine.git_commit_refused` e `permission.denied` asserisce che `Detail|Reason|NodeId` non contiene `_root`, il suo nome (GUID univoco,
  senza separatore finale, quindi `GetFileName` non è vuoto) né `.bundle`. Rosso con il percorso rimesso (3 casi rifiutati): non vacuo.

## Finding 2 (review 1, basso) - CHIUSO
- `GitCommitIlRuleTests`: allow-list per METODO logico (`CodingTaskService.PromoteApprovedAsync`, `CodingTaskService.MergeApprovedAsync`,
  `ExperimentService.PromoteApprovedAsync`); lambda, funzioni locali e macchina a stati ripiegate sul metodo scritto (`LogicalName`).
  Ogni metodo ammesso deve raggiungere `GitCommitGate` direttamente o tramite helper dello stesso tipo (punto fisso sugli archi stesso-tipo,
  archi verso mover e gate esclusi). Controllo stale per metodo. Nuovo caso piantato `PlantedCheckedMerge` (Run via helper riconosciuto,
  Skips no) e nomi logici nei piantati. Rosso con `MergeClosedReason` riportato a `_gate.ClosedReason()`.

## Rischio residuo (non bloccante, nessun percorso di attacco oggi)
- Raggiungibilità per nome e non per flusso dei dati: overload omonimi si fondono, e un metodo che referenzia il gate in un punto qualsiasi resta
  verde anche se passa al mover una funzione diversa (es. il ricontrollo del committer in `PromoteApprovedAsync` sostituito da `static () => null`:
  la regola IL resta verde per il controllo preliminare). Coperto dai test di comportamento
  `Recheck_before_ref_move_stops_a_commit_turned_off_meanwhile` e `Forward_merge_leaves_target_unchanged_when_git_commit_off`.

## Base BATCH1128F
- `1a7bd4a..a91fd98` (PERMREAL1N1, PERMREAL1E3, AUDITANCHOR2C, TRUST11B2 e altri): nessun file in CodingAgents, SelfImprovement, Quarantine,
  Missions, Worktree, Policy, Broker; nessuna aggiunta di update-ref, commit-tree, merge, fetch, CompleteAsync o CommitAsync. Nessun nuovo
  movimento di ref che F debba coprire.

Classe nuova per RECURRING-FINDINGS: nessuna.
