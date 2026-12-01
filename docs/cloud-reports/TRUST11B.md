Cosa cambia per te: ora ogni comando inviato all'assistente passa da un controllo di fiducia unico, prima di essere eseguito.
Le azioni che allargano quello che l'assistente può fare chiedono una prova (telefono, chiave) quando la fiducia sarà accesa; oggi resta in prova silenziosa (Shadow) e annota soltanto.
Lo stop di emergenza funziona sempre, anche col sistema di fiducia guasto; il pulsante del tray ora usa questa strada sicura.
Una sola prova basta anche dove prima ne sarebbero servite due; una prova vale solo per la richiesta esatta approvata (stessi dati, stessa ricerca).
Da controllare su Windows: il gate completo; nel cloud è verde (un test dello stop andato lento una volta sotto carico è stato corretto: da tenere d'occhio).

TRUST11B base origin/task/BATCH1128C 2f55d97 (rebase dopo il merge di BATCH1128A), head del codice ec68c06; 33 file, +2153/-64 (codice ~670, test ~1480)
verdetto: APPROVE (revisore-sicurezza su ogni fetta, dopo i giri di correzione)
fette:
- B1 concessione per richiesta (`GrantCoverage.Request`, `ZoneAuthorizer.TryReuse/Covers`): APPROVE WITH FIXES (M1 lockdown, L1 versione regole, L2 test) poi APPROVE a 169d290 (ora c8858f7)
- B2 filtro `OwnerRouteTrustFilter` sul gruppo `/v1/assistant` dopo il filtro Content-Type: APPROVE WITH FIXES (HIGH-1 stop del tray su PATCH /config, MEDIUM-1 audit inondato, LOW-1 catch non provato) poi APPROVE a 7d4302f; tetti dei corpi dei gestori ripristinati (`OwnerRouteKit.ApplyBodyCap`)
- B3 insieme chiuso `TrustRouteMap.GateCovered` (7 route, una prova sola), marcatore, test di legame e passata ostile: APPROVE WITH FIXES (MEDIUM chiavi JSON duplicate) → FIX (MEDIUM charset non UTF-8, LOW surrogato) → FIX2 (MEDIUM-2 scansione ferma su nome illeggibile) → APPROVE a 94bdcfa
criteri del compito:
- regola dalla RoutePattern dell'endpoint, mai dall'URL: `RoutePatternFromEndpoint_NotFromRawUrl`, `EveryZoneRoute_PassesThroughFilter` (oltre 100 route, 503 col motore giù)
- TrustRequestTextException → 400 col suo Code prima di Authorize: `NonAsciiQueryKey_Enforce_Is400`; eccezione → 503 mai next: `FilterException_Is503NotExecuted`, `FilterOwnCatch_Is503NotExecuted`, `TrustUnavailable_Enforce_Is503`
- Shadow come oggi con `trust.shadow` limitato (1/min per route e motivo): `Shadow_OwnerRoutesBehaveAsToday`, `Shadow_TenEqualRequests_AuditOnce`
- nota (1) O1: `Widening_Routes_AreControlWrite` legge `TrustRouteMap.Routes[...]` e ha `PUT /orchestrator/settings`
- nota (2) L3: `EveryGroupEndpoint_HasFilterMarker` (metadati dell'endpoint) più `EveryZoneRoute_PassesThroughFilter` (comportamento)
- nota (3) una prova consumata una volta: `GatedRoute_OneProof_ConsumedOnce` (7 route, audit `trust.zone.reused`). Esclusa per costruzione `POST /chat/proposals/{proposalId}/confirm`: il testo del gate porta obiettivo e repository della proposta salvata (ChatActions.cs:140-167), quindi lì il gate chiede la sua prova (`GatedRoute_ServerStateText_NotCovered`, su una route sonda; la route vera è fissata dal test di tabella). Le altre route col gate non esaminate restano a copertura `Operation` (seconda prova, fail-closed).
- nota (4): `EmergencyStopPost_WorksWithoutProofAndWithEngineDown`, `TrayStop_EnforceAndTrustDown_EngagesStop`
- passata ostile (`HostilePass_*`): prova di altra sessione, prova riusata, sfida scaduta, intestazione 257 caratteri o con controllo, corpo non UTF-8, chunked oltre 1 MiB, valore di route con `&`, chiave di query ripetuta con maiuscole, chiavi JSON duplicate (anche annidate, escape, BOM), charset utf-16/latin1, chiave duplicata dopo un nome illeggibile
cmd: scripts/verify.ps1 (gate completo) a 348034c: BUILD PASS 0 warnings; TEST PASS Passed 14340, Failed 0, Skipped 122
cmd: scripts/verify.ps1 -Stage fast -NoRestore a e8e5692: Passed 10984, Failed 0; test Slow toccati (OwnerRouteTrustFilterTests|TrustRouteMapTests|ZoneAuthorizerTests|TrayControllerTests) Passed 276, Failed 0
cmd: gate completo finale a 94bdcfa: BUILD PASS 0 warnings; TEST FAIL Failed 1, Passed 14350, Skipped 122: `TrayStop_EnforceAndTrustDown_EngagesStop` «Esito sconosciuto» (scadenza di 5 s del client del tray, TrayController.cs:249-252; test 11 s compreso l'avvio dell'host)
gate rosso: da solo e sotto carico CPU (2x nproc) passa 3/3 in 3-4 s; correzione solo del test (riscaldamento `RefreshAsync` prima dello stop, scadenza reale di 5 s invariata, asserzioni invariate), revisore-sicurezza CHANGES sulla prima versione (timeout 60 s, ritirata) poi APPROVE; seguito aperto: mancata unica nel gate completo, test di sicurezza mai in FLAKY.txt
cmd: dopo la correzione: -Stage build PASS 0 warnings; -Stage fast -NoRestore Passed 10984, Failed 0; OwnerRouteTrustFilterTests|TrayControllerTests Passed 174, Failed 0 
test modificati ([modifica-test], solo setup o esclusione delle voci di audit `trust.zone.`/`trust.shadow`/`trust.route.`): MissionsOwnerOriginTests, ApiAuditRegressionTests (Reload delle regole), ResearchWebSwitchEndpointsTests, WeeklySummaryEndpointsTests, PolicySimulateTests, TrayControllerTests (metodo e percorso dello stop)
finding aperti (non bloccanti): LOW conteggi di audit saltati solo in memoria (ZoneAuditThrottle, persi al riavvio se non segue una voce); LOW costo di un'eccezione per nome illeggibile su corpi fino a 1 MiB (solo bearer locale)
fuori ambito: ricontrollo periodico degli stream (fetta C: StreamGrant, EventStream_ClosesOnGrantChange, StreamEpoch_ReadBeforeAuthorize); oggi uno stream è controllato solo all'apertura
non verificato: gate su Windows; `GET /memory` arriva a 200 solo con l'adattatore Ryzhuk OS (nei test risponde 503 del gestore dopo la prova)
errori registrati: 6 lezioni (anche: load-repro.ps1 non gira su Linux) in LEZIONI.md, 5 classi in RECURRING-FINDINGS.md
perché non nel bot: nessuno script nuovo
cmd: gate completo finale sulla base BATCH1128C a ec68c06: BUILD PASS 0 warnings; TEST PASS Passed 14714, Failed 0, Skipped 122 (2026-11-28)
cmd: -Stage fast -NoRestore a 7389eba: Failed 1, Passed 11312: `DriftSentinelTests.Latency_threshold` ObjectDisposedException su SQLitePCL.sqlite3 (classe della base, FEATO3/FEATO3B, non toccata da TRUST11B); da sola 3/3 Passed 9/9: instabilità della base, seguito per il coordinatore
TRUST11B2 (copia lineare, 2026-11-28): i commit di TRUST11B riapplicati su origin/task/BATCH1128E 029d3f4. Conflitto risolto nei 3 test che contano l'audit (la base usa ora AuditBaseline): nuovo AuditBaseline.HandlerRecords()/DescribeHandler() che esclude solo trust.zone./trust.shadow/trust.route.; GET /audit della base resta jobs Read e fuori da GateCovered (nessuna GateRequest). revisore-sicurezza APPROVE a 8832f11.
cmd: -Stage build PASS 0 warnings; Trust|Security|AuditView + 3 classi Passed 1607, Failed 0; -Stage fast -NoRestore Passed 11354, Failed 0 (gate completo non rilanciato su questa base)
