Cosa cambia per te: un canale di aggiornamenti aperto dal pannello (eventi, grafo, ricerca, voce) ora viene ricontrollato ogni 5 secondi, non solo all'apertura.
Quando la fiducia è accesa, il canale si chiude da solo se la sessione scade, se scatta un sospetto, un allarme, un duress, una revoca o un cambio delle regole.
Il pannello riapre il canale e, se serve, chiede di nuovo la prova: niente resta aperto con un permesso che non vale più.
Oggi la fiducia è in prova silenziosa (Shadow): i canali non si chiudono, ma ogni motivo di chiusura viene annotato una volta.
Da controllare su Windows: il gate completo; nel cloud è verde.

TRUST11C base task/TRUST11B2 5990cff (TRUST11B riapplicato su BATCH1128E), head del codice d176ac9
verdetto: APPROVE (revisore-sicurezza su C1 a 67378a0 e su C2 a d176ac9)
fette:
- C1 `StreamGrant`/`StreamBasis`/`TrustStreamOptions`, ciclo `TrustStreamWatch` (un `PeriodicTimer` per stream, epoche lette prima di Authorize, chiusura con `Abort()` poi audit `trust.stream.closed`): APPROVE (LOW: test che il dettaglio dell'audit non porti segreti, chiuso in C2)
- C2 Shadow (una voce `trust.shadow` per stream e motivo, `phase=recheck`), giri mai sovrapposti, gestore che lancia, audit rotto, `check_failed`: APPROVE
criteri e test:
- chiusure in Enforce: `EventStream_ClosesOnGrantChange` (orologio, sospetto, allarme rosso, revoca di fattore, regole attivate, livello 1, sessione revocata, duress), `EventStream_ProofBasis_LivesUntilDeadline`, `..._ClosesAtOnceOnSecurityEpochChange`, `..._ClosesOnDuress_ButAStreamOpenedAfterItStaysOpen`, `EventStream_ShadowThenEnforce_ClosesNotEnforced`, `EventStream_Shadow_NeverCloses`, `StreamEpoch_ReadBeforeAuthorize`, `EventStream_ProductionDefaults_CheckEveryFiveSeconds`
- robustezza: `StreamShadow_OneAuditPerReason`, `StreamCheck_SlowRound_NeverOverlaps`, `StreamCheck_HandlerThrows_NoRoundAfterExit`, `EventStream_AuditWriteFails_StillClosesTheStream` (+ `GET /health` 200), `StreamCheck_Exception_ClosesCheckFailed`, `StreamClosedAudit_HasNoSecrets`
deviazioni accettate dal revisore: `StreamEpoch_ReadBeforeAuthorize` e la riga «regole attivate» usano un aumento diretto dell'epoca (il sospetto abbassa il livello a L1 e la richiesta prende 428 da sola); livello/sessione revocata con un decoratore di `Peek`; in Shadow `not_enforced` non si annota più (ogni stream aperto in Shadow lo sarebbe e nasconderebbe gli altri motivi): **da registrare come decisione dal coordinatore** (questa sessione non tocca CHANGELOG-DECISIONS.md)
finding aperti (non bloccanti): LOW `StreamCheck_SlowRound_NeverOverlaps` non controlla le voci `trust.shadow` con `reason=check_failed`
seguito TrayStop_EnforceAndTrustDown (mancata a freddo del gate di TRUST11B): non si è ripresentato nei gate successivi; nessuna modifica
cmd: C1 -Stage fast -NoRestore Passed 11354, Failed 0; C2 -Stage build PASS 0 warnings, OwnerRouteTrustFilterTests Passed 134, Failed 0, -Stage fast -NoRestore Passed 11354, Failed 0, PREPR OK
errori registrati: vedi LEZIONI.md (Suspect abbassa il livello: usare un aumento d'epoca nei test di epoca; un test «nulla dopo l'uscita» va provato con la mutazione)
perché non nel bot: nessuno script nuovo
cmd: gate completo scripts/verify.ps1 a d176ac9: BUILD PASS 0 warnings; TEST PASS Passed 14854, Failed 0, Skipped 122 (2026-11-28)
TRUST11C2 (copia lineare, 2026-11-28): gli 8 commit di TRUST11C riapplicati senza conflitti su origin/task/BATCH1128F a91fd98 (main con TRUST11B #147). Diff di C identico byte per byte; la base non tocca filtro, mappa degli stream, DI, ITrustEngine. revisore-sicurezza APPROVE a 33e8f36.
cmd: -Stage build PASS 0 warnings; Trust|Events Passed 1424, Failed 0; -Stage fast -NoRestore Passed 11407, Failed 0 (gate completo non rilanciato su questa base)
