## ESITO: CON AVVISI
✅ 8  🟡 2  🔴 0 · base 11a6b54 (task/ACTRUN1) → head codice 27a19a4
## SERVE DA TE
Niente da decidere ora. Avviso: diff 948 righe (tetto 500), metà test.
## COSA È CAMBIATO
PlanSummary.cs +298, AutonomyEndpoints.cs +23 (POST /autonomy/plans/{id}/steps/{step}/undo), DependencyInjection.cs +2, PlanSummaryTests.cs +361, PlanSummaryEndpointTests.cs +264 (Slow, Kestrel)
## CRITERI
✅1 Summary_ListsEveryStep ✅2 Undo_* 4 casi; mutazione Undoable → rosso StepWithoutSnapshot ✅3 Undo_ProposesAskRule… (proposed, attiva solo dopo Activate owner) ✅4 Undo_*401/403/404/HostileId/Nul/Overlong ✅5 ConcurrentCalls 20×16 ✅6 stop → rifiuto (lettura prudente), anche stop dopo la claim ✅7 Undo_EveryOutcome (filtro autonomy.undo) ✅8 filtri verdi. Rossi iniziali: CS0246 PlanSummary; rotta assente 8/11 rossi
## VERIFICHE
verify -Stage build exit 0 «BUILD PASS 0 errors, 0 warnings»; -Filter PlanSummary 31/31, Autonomy 323/323, PolicyEngine 246/246, OwnerRule 58/58; -Stage fast exit 0 «Passed 7315, Failed 0, Skipped 34»
## REVISIONE
revisore-codice VERDETTO: APPROVATO; revisore-sicurezza VERDETTO: APPROVATO (agenti del repo eseguiti da general-purpose). Low corretti: audit «cancelled», test stop dopo la claim
## NOTA
Aperti (low): RunAsync non ancora chiamato in produzione (rotta → 404 finché un executor reale non usa PlanSummary.RunAsync); mappa ui_vision duplicata da AutonomyGuard (privata, non modificabile qui); regole ask duplicate non deduplicate. Piano 119-121: file PlanSummary.cs ✅, rotta bearer+gate ✅, pannello fuori scope, test Undoable/regola in attesa/passata ostile ✅. gitleaks: nessuna fuga.
