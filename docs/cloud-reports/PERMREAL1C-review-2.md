# PERMREAL1C — revisione di sicurezza 2 (mirata sulle correzioni B1-B3, sola lettura)

Verdict: APPROVE
Head: 33e15d7

Diff esaminato: f3b9cff..33e15d7 (6 file, solo aggiunte o sostituzioni mirate; nessuna asserzione esistente tolta o indebolita, il test
architetturale rinominato conserva tutte le asserzioni precedenti).

## Esito delle correzioni
- B1 CORRETTO. `MissionRunner.cs` `PauseForRepoRead` ora consuma la richiesta pendente come `PauseForEmergencyStop` (annullamento vince,
  pausa assorbita) su entrambi i percorsi (per turno e per chiamata di tool). Test `Owner_cancel_wins_over_repo_read_pause`: sul codice
  precedente il risultato era Paused e la richiesta restava nel registro, quindi rosso prima della correzione.
- B2 CORRETTO. `ExperimentMeasurer.cs:103-105` mappa `CloneAtCommitErrors.PermissionDenied` su `ExperimentMeasureReasons.PermissionDenied`
  (arriva in `ExperimentService.cs:266` come dettaglio visibile); test `Measure_reports_permission_denied_when_repo_read_off` (prima: CloneFailed).
  Testo di pausa e 403 distinti per motivo (`RepoReadGate.MissionPauseText`/`InspectionForbiddenText`); test
  `Pause_reason_is_mode_text_when_denied_by_mode` (prima conteneva "Riaccendilo"). Nessun testo del chiamante: i motivi del motore sono
  fissi e quelli con regola citata passano da `PolicyReasonText.Italian` (prefissi mappati su frasi fisse). Nota: per un codice sconosciuto
  `Italian` restituisce il motivo invariato (non un testo generico), ma tutti i motivi possibili qui sono testo fisso del motore o di
  PermissionCheck/RepoReadGate: nessuna fuga.
- B3 CORRETTO IN PARTE (bassa, non bloccante). `RepoReadSourceRuleTests.cs` aggiunge `ContextBuildCall`, ma la regex dipende dai nomi degli
  argomenti (`\w*[mM]ission\w*` come primo argomento di BuildAsync, `[\w.]*[gG]oal` come secondo di Build). Scenario: un nuovo chiamante
  scrive `provider.Build(repo.SourcePath, text)` sul metodo pubblico non protetto (`MissionContextProvider.cs:97`) e il test resta verde.
  BuildAsync resta protetto dal controllo interno del provider, quindi il buco residuo riguarda solo Build. Correzione suggerita: rendere
  Build internal (i test hanno InternalsVisibleTo) oppure vietare ogni riferimento a `RepositoryMapContextProvider` fuori da provider,
  DependencyInjection.cs e test.

## Nuovo, non bloccante
- N1 (bassa) Il ramo "spento" dipende dal letterale del motore (`RepoReadGate.cs:18` = `PolicyEngine.cs:155`) e nessun test lo fissa: i
  test del caso spento verificano solo "lettura dei repository", presente in entrambi i testi. Scenario: il motivo del motore viene
  riformulato, una missione con permesso spento riceve "Riaccendere il permesso non basta" (istruzione sbagliata) e la suite resta verde.
  Il diniego resta corretto (fail-closed). Correzione: nel test del caso spento `Assert.Equal(RepoReadGate.MissionPausedReason, result.PauseReason)`
  e lo stesso per il messaggio del 403.
