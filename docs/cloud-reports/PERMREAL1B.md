# PERMREAL1B — rapporto
Ho costruito il "controllo del permesso" che i prossimi passi useranno davanti a memoria, repository, commit ed esperimenti.
Risponde a una sola domanda: il permesso è acceso e la modalità attuale lo consente?
Ogni rifiuto viene registrato nel registro di controllo; in caso di errore il controllo dice sempre "no".
Per ora nessuna funzione lo usa: il comportamento dell'assistente non cambia.
La revisione di sicurezza ha trovato tre punti, tutti corretti e riapprovati.

- Branch `task/PERMREAL1B` da `task/PERMREAL1A`; codice 4d7233d + correzioni 15ead6f.
- File: Policy/PolicyEngine.cs (passi condivisi + `CheckPermissionPrecondition`, mode non definita → nega), Policy/PermissionCheck.cs (nuovo: `IPermissionCheck`, `PermissionCheck`, `IPermissionPolicy`, `PermissionVerdict`; regex `\A…\z`), Runtime/AssistantService.cs (`CheckPermission`), DependencyInjection.cs, Architecture/ArchitectureTests.cs (Policy→Audit consentito); test PermissionPreconditionTests, AssistantServicePermissionCheckTests, PermissionCheckTests.
- Prove: test di PolicyEngine esistenti invariati 476/0 prima e dopo; mutazioni: precondizione sempre Allow → 122 rossi; paused tolto → 1 rosso; riga OwnerRule tolta → rosso.
- Gate (coordinatore, su 15ead6f): BUILD PASS 0 errori 0 warning; TEST PASS fast Passed 10626, Failed 0, Skipped 34.
- `revisore-sicurezza`: giro 1 REQUEST_CHANGES (F1 medio: modalità non definita lasciata passare; F2/F3 bassi), giro 2 APPROVE (Head 15ead6f).
- Aperto fuori slice: `PatchConfig` accetta un `autonomy_mode` non definito (segnalato dal revisore).
- Classi nuove per RECURRING-FINDINGS: switch di sicurezza che elenca i valori negati e lascia passare il resto; `$` in .NET accetta un a-capo finale (usare `\z`).

## Copia lineare PERMREAL1B2 (2026-11-27)
- Branch `task/PERMREAL1B2` da `task/BATCH1127B` (slice A già inclusa) + cherry-pick dei 5 commit di slice B, senza conflitti.
- Integrazione: il test POLICYSIM1 `PolicySimulate_EveryReasonHasItalianText` (arrivato nella batch) era rosso sulle nuove ragioni di slice B; aggiunte le frasi italiane in `Policy/PolicyReasonText.cs` (5 ragioni + prefisso regola "non si puo' chiedere"). Solo testo per il proprietario, nessuna logica di decisione cambiata.
- Gate: BUILD PASS 0 errori 0 warning; test `Policy|Permission` Passed 960, Failed 0.
