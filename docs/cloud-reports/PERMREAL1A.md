# PERMREAL1A — rapporto
I permessi che non funzionano ancora non appaiono più "accesi".
Nella lista dei permessi, nella mappa e verso Ryzhuk OS ora risultano "non ancora applicati" o spenti.
Anche il permesso del governor è ora nell'elenco dei "non ancora applicati" (nessuno lo usava).
Nessun'altra decisione dell'assistente cambia.
Restano due letture tecniche (/config e /nodes) che mostrano ancora lo stato salvato: da sistemare dopo.

- Branch `task/PERMREAL1A` da `task/PERMREAL1S`; codice in 907e339, più commento ristretto e rapporto.
- File: PermissionCatalog.cs (marcatore + governor_manage), PermissionView.cs (nuovo DTO di lettura), PermissionsEndpoints.cs (GET `enforced`/`effective_state`, PATCH `not_enforced`), GraphService.cs (`blocked`), PermissionSyncService.cs (`"off"`); test PermissionsReadViewTests, GraphPermissionNodeEnforcementTests, PermissionSyncRaceTests (+NotEnforced), NotYetEnforcedPermission*Tests (esenzione per nome tolta). 359+/19-.
- Gate: `verify.ps1 -Stage build` BUILD PASS 0 errori 0 warning; `-Stage fast -NoRestore` TEST PASS, Passed 10461, Failed 0, Skipped 34 (su 907e339; poi solo un commento cambiato). Classi Slow non toccate.
- Rapporto dell'implementatore non consegnato (testo vuoto): criteri e mutazioni verificati dal revisore sul diff.
- `revisore-sicurezza`: APPROVE (Head 907e339), un LOW: /nodes e /config mostrano ancora lo stato salvato; commento ristretto qui, correzione rimandata (candidata RECURRING-FINDINGS classe GAP-S2).
