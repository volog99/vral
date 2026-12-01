# FEATS2 — report (ricerca S2 «Contro l'approvazione automatica», solo misura)
Ora l'assistente annota quanti secondi passano tra il momento in cui ti mostra una richiesta (approvazione o missione) e la tua decisione.
Con questi tempi calcola un segnale di «fatica» sugli ultimi 7 giorni: quante decisioni hai preso in meno di 3 secondi, quante serie di almeno 5 approvazioni rapide di fila, che quota delle richieste più rischiose (G3 e oltre) hai approvato in fretta.
Il segnale si vede nella cronologia dell'autonomia e nel riepilogo del mattino, solo come numeri. Non blocca niente e non aggiunge passi.
Il secondo passo per le richieste rischiose resta una tua decisione (non fatto qui).
SERVE DA TE: decidere se e quando aggiungere quel secondo passo; controllare su Windows il gate completo.

## Spec (approvata dal coordinatore, DEC-050)
- Scrittura: gli audit `approval_approve`/`approval_deny` (decisione del titolare) hanno il detail `id=<id> decide_ms=<n|unknown> resource=<ref>`. Il tempo sta subito dopo l'id generato dal server, prima di qualsiasi testo esterno, quindi il taglio a 600 caratteri non lo raggiunge. Per `mission.approve`/`mission.reject` il detail è `decide_ms=<n>`. Il momento di presentazione è `created_at` della voce, oppure `updated_at` della missione quando entra in `awaiting_approval`. Il momento della decisione si legge una sola volta all'ingresso di approve/deny, con il `TimeProvider` iniettato. Il formato sta in `Core/Runtime/DecisionTiming.cs`.
- Rischio: nuova colonna additiva `risk_class` in `approvals` (NULL = sconosciuto); `ControlPlaneGate` passa `request.RiskClass`. L'etichetta enum va nel campo `riskClass` già esistente nell'audit, mai nel detail.
- Lettura: `Core/Autonomy/DecisionFatigueService.cs` (sola lettura, al massimo 4096 record recenti, insieme chiuso di azioni e attori, fail closed su ledger rotto). Le soglie sono in `DecisionFatigueThresholds`: 3 s, serie da 5, 7 giorni, G3. Esposto come `fatigue` in `GET /v1/assistant/autonomy/history` e nel JSON di `/summary/morning`. L'audit `summary.morning.sent` non cambia ed è testato. `partial` vale true quando la finestra di 4096 record si riempie prima dei 7 giorni.

## Esito
- Commit: fa59217 riuso, 888941c/0feed6c fetta A (test rossi, poi codice), 4048f1f/35ea41d fetta B, 8dad08f/07eb702 correzioni della revisione.
- Verifica fetta A: build PASS 0 avvisi; prima rosso "Failed: 9, Passed: 0", poi filtrati "Passed: 144".
- Verifica fetta B: TEST PASS filtrati; fast "Failed 1, Passed 10520".
- Verifica correzioni: build PASS; filtrati "Passed: 229, Failed: 0"; fast "Failed: 1, Passed: 10553".
- L'unico rosso del fast è `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings`. Legge `docs/ROADMAP.json`, cambiato solo sul ramo base (ae53b48), mai da questa task: con ogni probabilità è già rosso sulla base, ma non l'ho rieseguito lì.
- Gate completo (una volta, su 07eb702): BUILD PASS 0 avvisi; TEST FAIL "Failed: 4, Passed: 13604": `MissionLimitsRunnerTests.ApprovalDoesNotRaiseLimit` era nostro (scadenza col clock reale contro `expires_at` del clock iniettato) e l'ha corretto c952547; `EventsSseHeadersTests` (2 casi, timeout 15 s sotto carico) passa da solo; il roadmap è quello già noto. Dopo c952547: filtrati "Passed: 476, Failed: 0"; fast "Failed: 1, Passed: 10553" (solo il roadmap).
- Revisione revisore-sicurezza: primo giro REQUEST_CHANGES, con 2 MEDIUM e 1 LOW:
  - MEDIUM: un token posizionale veniva tagliato e poteva essere falsificato con un `resource_ref` lungo.
  - MEDIUM: il tempo veniva letto dopo l'handler.
  - LOW: la finestra tagliata non era segnalata.
  - Tutti corretti; nuovo giro: APPROVE, Head 07eb702; terzo giro su c952547: APPROVE, Head c952547.
- Nuova classe in `docs/process/RECURRING-FINDINGS.md`: token posizionale in un campo di audit tagliato.

## Deviazioni e rischi
- Diff più grande del tetto: circa 1000 righe, di cui circa 250 di produzione e il resto test. Le due fette e la correzione sono in commit separati.
- Le decisioni non misurate (`unknown`) non contano e non interrompono una serie. Le voci senza rischio registrato (code create prima della colonna, o da `Enqueue` che non passa il rischio) non contano come alto rischio: per ora il rischio arriva solo da `ControlPlaneGate`.
- La scadenza delle voci ora usa lo stesso orologio iniettato della creazione (in produzione è `TimeProvider.System`: nulla cambia). Seguito LOW aperto: `ExecutionService.cs:361` `IsExpired` usa ancora l'ora reale (conta solo negli host di test con orologio finto).
- ERRORE: un `rm -rf` dell'implementatore su una cartella di test esistente, ripristinata prima del commit -> controllare `git status` prima di cancellare. ERRORE: un brief con un tetto di diff irrealistico -> stimare il peso dei test (circa 3x il codice) nei brief di sicurezza.
- Perché non nel bot: nessuno script nuovo.

## Copia lineare su BATCH1128A (task/FEATS2B, 2026-11-28)
- Il ramo base aveva già cambiato le stesse righe: la scadenza STAB3, le scritture best-effort con etichetta e conteggio dei buchi di audit, `MissionService.ApproveAsync` asincrono con controllo di zona e CAS sul contenuto (TRUST10B2/B3), le card del mattino. Il lavoro è applicato in un solo commit (cb241b9) dopo il commit dei test rossi.
- La risoluzione tiene tutto il comportamento della base e aggiunge `riskClass` e `id=<id> decide_ms=<n> resource=<ref>` agli stessi audit. Il riepilogo tiene `cards`/`altre` e aggiunge `fatigue`. La correzione FIX2 era già sulla base. Nessuna route nuova, quindi nessuna riga in TrustRouteTable.
- Verifica: build PASS con 0 avvisi; filtrati Approval|Mission|Autonomy|MorningSummary|TrustRouteMap|DecisionTiming|DecisionFatigue|Explanation|Architecture "Passed: 1956, Failed: 0"; fast "Passed: 11052, Failed: 0". Il test della roadmap è verde sulla nuova base.
- Revisione mirata della risoluzione (revisore-sicurezza): APPROVE, Head cb241b9. Resta aperto il LOW `ExecutionService.cs:361`, che riguarda solo gli host di test.
