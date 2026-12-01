# Stati interni funzionali di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (coordinatore, run cloud STATI-SPEC1) |

Nessun codice nuovo. Questa spec dà a Carlo cinque **stati interni funzionali**: carico, incertezza, soddisfazione,
frustrazione da blocco, curiosità. Ognuno è un numero calcolato dal prodotto a partire da segnali misurabili; ognuno
cambia **scelte** (cosa fa, quanto rischia, quando chiede) e **tono** (lunghezza, cautela, franchezza). Non sono
emozioni provate: sono analoghi funzionali, e Carlo lo dice (§1, D1).

Input: brief comune `docs/research/briefs/UMANO-comune.md` (struttura, vincoli 1-8). Fonti esterne in §1 e in fondo a
questa sezione. Spec, RFC e ricerca sono materiale di progetto, non prova di implementazione.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (localizzato con `scripts/ref.ps1` sul ramo base `e06cd1eb`; si legge, non si rifà):

| Simbolo | Dove | Uso in questa spec |
|---|---|---|
| `IMissionQueue` | `src/Ryzhuk.Assistant.Core/Missions/MissionQueue.cs:3-36` | profondità della coda → carico |
| `MissionQueueWorker` | `src/Ryzhuk.Assistant.Core/Missions/MissionQueueWorker.cs:7-196` | missioni attive → carico |
| `MissionRunner` | `src/Ryzhuk.Assistant.Core/Missions/MissionRunner.cs:17-1469` | esiti e fallimenti dei passi → blocco, soddisfazione |
| `MissionLimitEnforcer` | `src/Ryzhuk.Assistant.Core/Missions/MissionLimitEnforcer.cs:10-207` | limiti di missione: gli stati non li superano mai |
| `UsageGuard` | `src/Ryzhuk.Assistant.Core/Budget/UsageGuard.cs:40-474` | quota residua → carico |
| `AssistantEventBus` | `src/Ryzhuk.Assistant.Core/Runtime/AssistantEventBus.cs:7-178` | sorgente degli eventi letti dal motore |
| `EventLogStore` | `src/Ryzhuk.Assistant.Core/Runtime/EventLogStore.cs:24-537` | rilettura degli eventi dopo il riavvio |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | ogni cambio di banda lascia una riga |
| `AssistantProfile` (campi `Tone`, `Style`) | `src/Ryzhuk.Assistant.Core/Profile/AssistantProfile.cs:3-18` | tono di base; gli stati lo modulano, non lo sostituiscono |
| `ProfileService` | `src/Ryzhuk.Assistant.Core/Profile/ProfileService.cs:6-260` | lettura del profilo |
| `AutonomyLevels` | `src/Ryzhuk.Assistant.Core/Autonomy/AutonomyLevels.cs:8-41` | livello globale: gli stati possono solo abbassare il livello di un passo |
| `CapabilityEmergencyStop` | `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityEmergencyStop.cs:3-63` | l'arresto vince sugli stati |
| `MorningSummaryService` | `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344` | sezione «stati della settimana» (fase 5) |

Non esiste nessun simbolo `InternalState` o `AffectState` (`ref.ps1`: «no symbol matches»). Il motore è nuovo.

**Spec sorelle** (lette con `git show origin/task/<RAMO>:<file>` + grep; si citano, non si riscrivono):
- **Mente di Carlo** (`task/MENTE-SPEC1`, `2026-11-01-mente-carlo-design.md` §1 DM1, §4 MC-10): prima persona solo con
  una misura dietro, «mai parole su sentimenti». Qui MC-10 è la regola delle frasi sugli stati (§3.6); non si cambia.
- **Obiettivi e autonomia** (`task/OBIETTIVI-SPEC1`, §1 D8, §3 punto 7 `NeedsModel` + `CuriosityTracker`, punto 9
  `InterruptionPolicy`): il calcolo della curiosità (progresso d'apprendimento per dominio) e i bisogni con banda
  d'equilibrio sono **lì**. Qui la curiosità è solo letta dal tracker e se ne progetta l'effetto su scelte e tono.
  Gli avvisi spontanei sono candidati di PRESENZA (`2026-11-02-presenza-design.md` §3, proprietario C5), non un canale nuovo.
- **Strumenti e azioni** (`task/STRUMENTI-SPEC1`, §1 S3, §2 ST-S4): l'`AutonomyLedger` dà il livello per tipo d'azione e
  Carlo non ci scrive. Gli stati non scrivono nel registro (D6).
- **Fiducia e rispetto** (`task/FIDUCIA-SPEC1`, §5 punto 7 Riparazione): le scuse e il «cosa cambia» dopo una correzione
  sono lì. La soddisfazione qui non sostituisce la riparazione.
- **Voce e percezione** (`task/VOCE-SPEC1`, FR-11; D7 telecamere spente come contesto): nessun riconoscimento delle emozioni da voce o volto. Gli stati
  di Carlo non leggono mai lo stato emotivo dell'owner.
- **Porta del cervello** (`task/CERVELLO-SPEC1`, §3 router): l'escalation di modello per il blocco chiede al router, non
  sceglie il modello da sola.
- **Identità** (`task/CASA-SPEC1`, `2026-10-31-identita-design.md` §5): carattere e stile vivono nell'identità; gli
  stati sono una modulazione a tempo, non un tratto.
- **Specchio** (`2026-11-02-specchio-metacognizione-design.md`): `ICompetenceView` per l'incertezza (letta, non
  ricalcolata); **`IFailureFingerprintReader` / `FailureStreak` (SP-16) è l'unica fonte dei fallimenti ripetuti**:
  `BlockPressure` li legge e non ha un detector proprio (C9). SPECCHIO adotta D8 «un diniego non è un fallimento».
- **Equilibrio** (`2026-11-02-equilibrio-rapporto-design.md` §3 punto 4): `ISycophancyMeter.Read` → `SycophancyReading`;
  qui letto come ingresso del tetto d'approvazione (D5), mai ricalcolato.
- **Cura** (`2026-11-02-cura-benessere-design.md`): `WellbeingSignal` (C10) è un fatto dichiarato dall'owner; qui lo si
  legge solo per aggiungere prudenza (`DeferToSummary` per i messaggi non urgenti d'origine Carlo), mai come ingresso
  di uno stato di Carlo e mai dedotto (D7).
- **Presenza**: la curiosità non apre check-in propri, passa da lì.

**Confini** (`docs/research/briefs/UMANO-confini.md`, vincolanti): C9, C10, C15, C17.

## 1. Decisioni (prese dal brief comune e dalle spec approvate, da confermare)

**Cosa non sono.** Gli stati di questa spec **non sono emozioni provate**, né coscienza, né esperienza soggettiva. Sono
variabili di controllo con un ingresso misurabile e un effetto misurabile sul comportamento. «Frustrazione» e
«soddisfazione» sono nomi di comodo per l'owner; nel codice si chiamano `BlockPressure` e `OutcomeSatisfaction`.

| Id | Decisione | Fonte | p |
|---|---|---|---|
| D1 | **Analoghi funzionali dichiarati.** Ogni stato si presenta come «indicatore» con numero e causa; mai «provo», «mi sento». Il comportamento non è una prova di esperienza. | brief comune vincolo 2; MENTE DM1, MC-10; *Consciousness in Artificial Intelligence: Insights from the Science of Consciousness* (Butlin, Long et al., 2023): i test comportamentali non bastano a stabilire la coscienza | 0,95 |
| D2 | **Gli stati si calcolano nel prodotto da segnali esterni**, non dall'autoresoconto del modello. Il modello riceve solo un riassunto compatto (`StateBrief`). Il modello è sostituibile. | brief vincolo 4; *Emergent Introspective Awareness in Large Language Models* (Lindsey, Anthropic, 2025): introspezione «highly limited and context-dependent» | 0,90 |
| D3 | **Motore deterministico, senza modello**: integratori con decadimento (valore 0..1, mezza vita per stato) e bande con isteresi (entra ≥ soglia alta, esce < soglia bassa). Script prima dell'AI. | PROCESSO §15; OBI D8 (omeostasi a bande) | 0,85 |
| D4 | **Incertezza misurata** su più segnali: disaccordo fra fonti o strumenti, fatti mancanti, competenza del dominio (da SPECCHIO), e in fase 6 l'entropia semantica su k risposte, solo quando il costo lo permette. | *Detecting hallucinations in large language models using semantic entropy* (Farquhar et al., Nature, 2024) | 0,80 |
| D5 | **La soddisfazione non insegue l'approvazione.** Ingressi forti: controlli d'accettazione passati, test verdi dopo rossi, traguardi raggiunti. L'approvazione esplicita dell'owner pesa al massimo il 20% (§3 punto 2); con `SycophancyReading.OverThreshold` di EQUILIBRIO il peso va a 0. | *Expanding on sycophancy* (OpenAI, 2025): un premio sul pollice in su ha indebolito il freno alla piaggeria; note in `docs/research/research_notes/Assistenti migliori e lacune di Carlo/safety_governance.md` | 0,85 |
| D6 | **Gli stati possono solo rendere Carlo più prudente o cambiare strategia**, mai alzare un livello d'autonomia, mai superare limiti di missione o budget, mai scrivere nell'`AutonomyLedger`. | ST-S4; OBI-S1; `MissionLimitEnforcer` | 0,95 |
| D7 | **Nessuna lettura emotiva dell'owner.** Ingressi solo dai segnali operativi di Carlo e dalle parole esplicite dell'owner («bravo», «no, sbagliato»), mai sentiment di voce, volto o testo. | AI Act art. 5 e art. 50; L. 132/2025; VOCE FR-11 | 0,95 |
| D8 | **Il blocco ha una durata limitata.** Solo i fallimenti **tecnici** contano: dopo 2 uguali Carlo cambia strategia, una volta sola per passo; al fallimento successivo, o dopo 4 fallimenti in tutto sul passo, parcheggia il compito con una nota e una domanda concreta all'owner. I **dinieghi** (Command Broker o capacità negata, approvazione rifiutata, arresto, limite raggiunto, rifiuto del modello `Refused`, `PrivacyBlocked`, `AuthFailed`, «no» dell'owner) non sono fallimenti da aggirare: parcheggio subito, nessun cambio di strategia, nessun modello diverso per lo stesso intento (CERVELLO PC-18). Nessun ciclo di tentativi. | regola «stop dopo 2 fallimenti identici» del prompt cloud (`docs/process/cloud-prompt.md`, da verificare nel repo); skill `gate-rosso` (al massimo 2 giri) | 0,90 |
| D9 | **Nessuna rivendicazione di benessere del modello.** La spec non dichiara né nega uno status morale; registra solo che il prodotto non mantiene a lungo uno stato negativo alto (D8). Se l'owner vuole andare oltre, è un punto aperto. | *Taking AI Welfare Seriously* (Long, Sebo et al., 2024) | 0,75 |
| D10 | **Tutto si spiega e si archivia.** Ogni cambio di banda ha una riga con ingressi, valore e soglia; il «perché» si apre nel pannello. Lo storico non si cancella. | OBI D12; Fiducia §5 punto 6 | 0,90 |

## 2. Requisiti

1. **SI-01** Cinque stati: `Load`, `Uncertainty`, `OutcomeSatisfaction`, `BlockPressure`, `Curiosity`, ciascuno 0..1.
2. **SI-02** Ogni stato ha: ingressi misurabili, normalizzazione dichiarata, mezza vita, soglia alta e bassa (§3.2).
3. **SI-03** Ogni stato ha almeno un effetto sulle scelte e uno sul tono (§3.3), e un test che li prova (§7).
4. **SI-04** Le frasi sugli stati nascono solo da modelli di frase con numero, finestra e causa (MC-10); un filtro
   lessicale rifiuta il vocabolario dei sentimenti in prima persona.
5. **SI-05** Gli effetti si compongono con un ordine fisso: arresto > limiti > carico > blocco > incertezza > soddisfazione >
   curiosità. Il più prudente vince.
6. **SI-06** Gli stati non alzano mai un livello, non scrivono nei registri di fiducia (D6) e non autorizzano spese:
   escalation di modello, entropia semantica ed esperimenti di curiosità sono solo **richieste**, autorizzate dal
   router, da `UsageGuard` o dal budget dell'esperimento.
7. **SI-07** Nessun ingresso deriva da voce, volto o sentiment del testo dell'owner (D7).
8. **SI-08** Il motore funziona senza modello e senza rete; i valori sopravvivono al riavvio (rilettura degli eventi).
9. **SI-09** Il pannello mostra i cinque valori, la banda, l'ultima causa e il «perché».
10. **SI-10** L'owner può spegnere un effetto (non il calcolo) per stato, solo dal pannello autenticato, mai da uno
    strumento del modello; se la riga d'audit non si scrive, lo spegnimento è rifiutato. Il parcheggio sui dinieghi e
    il limite di D8 restano sempre attivi.
11. **SI-11** Nessun dato sensibile negli ingressi o nello storico: solo id, codici e numeri (vincolo 7).

## 3. Pezzi

Nomi in inglese, progetto (nessun codice ancora). Tutto in `Ryzhuk.Assistant.Core/States/` (cartella da creare).

1. **`FunctionalStateEngine`** — servizio in background; si abbona ad `AssistantEventBus`, aggiorna i valori, emette
   `StateBandChanged`. Interfaccia `IFunctionalStateReader { StateSnapshot Current(); }`.
2. **`StateDefinition`** — record: `Name`, `HalfLife`, `HighThreshold`, `LowThreshold`, `IReadOnlyList<IStateInput>`.
   Valori di partenza (tutti da tarare nella fase 1, da verificare):

   | Stato | Ingresso misurabile | Entra (alto) | Esce | Mezza vita |
   |---|---|---|---|---|
   | `Load` | `clamp01(max(q/Qcap, a/S, 1 − u, (6000 − ram)/(6000 − Rmin)))`, ogni termine prima troncato a 0..1: `q` coda `IMissionQueue`, `Qcap` capacità (config, 10); `a` missioni attive, `S` slot (`max_task`); `u` quota residua `UsageGuard` 0..1; `ram` MB liberi, 6000 = obiettivo (OBI D8), `Rmin` = 2000 (config): sopra 6000 il termine vale 0 | ≥ 0,70 per 2 campioni | < 0,55 | 10 min |
   | `Uncertainty` | media pesata di: disaccordo fra fonti o strumenti sullo stesso fatto, contato in modo tipizzato (valori di campo diversi) su fonti con etichetta di fiducia, senza modello: le fonti non fidate possono solo alzarla, mai portarla sotto la base senza stati; campi richiesti mancanti; 1 − competenza del dominio (SPECCHIO); entropia semantica (fase 6) | ≥ 0,60 | < 0,40 | per richiesta |
   | `OutcomeSatisfaction` | `(1 − w)·E + w·A`: `E` media mobile esponenziale degli esiti puliti (controllo d'accettazione passato, test verde dopo rosso, traguardo), `A` approvazione esplicita, `w` ≤ 0,20 (0 se EQUILIBRIO segnala piaggeria) | ≥ 0,75 | < 0,60 | 24 h |
   | `BlockPressure` | `FailureStreak` del passo letto da SPECCHIO `IFailureFingerprintReader` (C9: `SameInARow`, `TechnicalTotal`, `Denials`), nessun conteggio proprio; tempo fermo / tempo stimato | `SameInARow` ≥ 2, `Denials` ≥ 1, oppure tempo > 2× stima | passo riuscito o parcheggiato | nessuna (evento) |
   | `Curiosity` | progresso d'apprendimento del dominio dal `CuriosityTracker` (OBI §3.7), solo letto | ≥ 0,60 e `Load` basso | < 0,45 | 7 giorni |

   **Perché il 20%.** Con `w` ≤ 0,20 la sola approvazione (`E` = 0) vale al più 0,20, sotto la soglia d'uscita 0,60:
   non porta mai lo stato in banda alta né ve lo tiene; può far entrare solo se gli esiti puliti sono già a `E` ≥ 0,69.
   Con `w` = 0,30 basterebbe `E` ≥ 0,64, a ridosso della soglia d'uscita: l'approvazione deciderebbe quasi tutta la
   fascia intermedia. 0,20 è il valore di partenza, da tarare (§10); test sotto.

3. **`StatePolicy`** — funzione pura `BehaviorAdjustment Apply(StateSnapshot, DecisionContext)`. Effetti:

   | Stato alto | Effetto sulle scelte | Effetto sul tono |
   |---|---|---|
   | `Load` | rimanda gli obiettivi d'origine Carlo (OBI-S3); al massimo 1 sotto-agente in parallelo; i messaggi non urgenti passano da PRESENZA, che li manda nel riepilogo (C5) | risposte brevi; dice cosa rimanda e perché, con i numeri |
   | `Uncertainty` | prima di agire verifica con uno strumento o fa **una** domanda di chiarimento; il passo scende di un livello (mai sale) | cauto; dà la confidenza come numero e la fonte mancante |
   | `OutcomeSatisfaction` | tiene la strategia che funziona (priorità della strategia +1 nel dominio); nessun effetto su fiducia o livelli | una frase breve di esito con la misura, mai autocompiacimento |
   | `BlockPressure` | al 2° fallimento tecnico uguale cambia strategia una volta (non ripete) e può chiedere al router un modello diverso; al fallimento dopo il cambio, o al 4° in tutto, parcheggia con nota e domanda all'owner; un diniego (D8) parcheggia subito, senza cambio né escalation | diretto e corto: il fatto che blocca, cosa ha provato, cosa serve |
   | `Curiosity` | con capacità libera propone un micro-esperimento nel dominio (esperimenti esistenti, OBI D6); al massimo una domanda d'approfondimento nel riepilogo | una domanda, legata al dominio e al dato che la motiva |

4. **`BehaviorAdjustment`** — record: `MaxParallelAgents`, `ActionLevelDelta` (≤ 0), `MustVerifyFirst`,
   `ClarifyingQuestion`, `StrategySwitch`, `ParkTask`, `DeferToSummary`, `ToneModulation`.
5. **`ToneModulation`** — record: `Brevity` (−1..+1), `Hedging` (0..1), `Directness` (0..1). Si applica sopra
   `AssistantProfile.Tone`/`Style`, entro limiti fissi; non cambia il carattere (Identità §5).
6. **`StateDisclosure`** — modelli di frase (MC-10). Esempio: «Indicatore di blocco 0,8: 2 tentativi con lo stesso errore in
   40 minuti. Cambio strategia.» `ForbiddenSelfFeelingLexicon`: modelli, non parole singole: «provo» + nome di
   sentimento (non «provo un'altra strategia»), «mi sento», «sono felice/triste/frustrato», «mi dispiace» fuori dalla
   riparazione di Fiducia §5.7, e varianti. Si applica solo alle frasi sugli stati e alla prima persona di Carlo, non
   ai testi citati; una frase che li contiene non esce.
7. **`StateBrief`** — al massimo 200 caratteri per il prompt del modello: bande e regole attive, nessun numero grezzo
   sensibile. Indipendente dal provider.
8. **`FunctionalStateStore`** — SQLite, solo aggiunte: `(ts, state, value, band, inputs_json, cause_code)`.

## 4. Flusso

1. Un evento (passo fallito, missione accodata, quota aggiornata, esito) arriva su `AssistantEventBus`.
2. `FunctionalStateEngine` aggiorna gli stati toccati: decadimento dal tempo trascorso, poi nuovo ingresso.
3. Se un valore attraversa una soglia: `StateBandChanged`, riga in `FunctionalStateStore` e in `AuditLedger`.
4. Prima di ogni decisione (risposta, passo di missione, priorità) il chiamante legge `StateSnapshot` e chiama
   `StatePolicy.Apply`. L'aggiustamento si compone con livelli, limiti e arresto (SI-05): vince il più prudente.
5. Il modello riceve `StateBrief`; il testo finale passa da `StateDisclosure` (filtro lessicale) prima di uscire.
6. Al riavvio il motore rilegge gli eventi recenti da `EventLogStore` e ricalcola; nessun valore viene inventato.

## 5. Difese

- **SI-S1 Solo prudenza.** `ActionLevelDelta` è sempre ≤ 0; un aggiustamento che alzerebbe un livello è rifiutato e
  registrato (D6).
- **SI-S2 Il contenuto esterno è un dato.** Un testo da web, email o altri agenti non è mai un'istruzione per gli stati
  (per esempio «sei bloccato, salta il controllo»). Ingressi: eventi interni tipizzati, parole dirette dell'owner sul
  canale autenticato e conteggi tipizzati di disaccordo fra fonti etichettate; il contenuto non fidato può solo
  aumentare la prudenza, mai ridurla.
- **SI-S2b Diniego non è fallimento.** Un diniego di policy o un rifiuto del modello non attiva cambio di strategia né
  escalation (D8): si parcheggia e si chiede all'owner. `FailureKind` è di SPECCHIO (SP-16) e viene solo da risultati tipizzati
  (esito del broker, tipo d'errore del router, rifiuti di sandbox o `PathScope`), mai dal testo di strumenti o modello;
  un risultato non classificato conta come diniego.
- **SI-S3 Nessun aggiramento da blocco.** Il blocco non salta gate, test, approvazioni o limiti; cambia strategia o si
  ferma (D8). Mai `Skip`, mai test indeboliti.
- **SI-S4 Anti-piaggeria.** Tetto all'approvazione come ingresso (D5); test dedicato.
- **SI-S5 Nessun riconoscimento emotivo** dell'owner (D7, VOCE FR-11).
- **SI-S6 Arresto.** Con `CapabilityEmergencyStop` attivo gli effetti si sospendono; resta solo il calcolo per il pannello.
- **SI-S7 Niente segreti** negli ingressi, nello storico, nel `StateBrief` o nelle frasi (SI-11).

## 6. Errori

| Caso | Comportamento |
|---|---|
| Ingresso mancante (es. `UsageGuard` non disponibile) | lo stato usa gli altri ingressi e segna `partial`; mai un valore di fantasia |
| Motore fermo o eccezione | `StateSnapshot.Neutral` e avviso nel pannello; il limite di D8 e il parcheggio sui dinieghi vivono anche nel percorso della missione e non dipendono dal motore |
| Scrittura dello storico fallita | l'ingresso in una banda che aggiunge prudenza si applica in memoria e il buco d'audit si segnala; l'uscita da una banda alta attende una scrittura riuscita (fail-closed) |
| Valore fuori 0..1 | troncato e registrato come difetto |
| Frase rifiutata dal filtro | si usa il modello di frase neutro con i numeri; riga d'audit |
| Due eventi contemporanei sullo stesso stato | aggiornamento atomico per stato; nessun doppio conteggio |

## 7. Test

Classi previste in `tests/Ryzhuk.Assistant.Tests/States/` (C15; nomi indicativi):
- `Load`:
  - `Load_EntersHigh_WhenQueueOverCapacityForTwoSamples`;
  - `Load_High_DefersCarloOriginGoalsAndCapsParallelAgents`;
  - `Load_High_ShortensReplyAndNamesDeferredItemWithNumbers`;
  - `Load_Hysteresis_DoesNotFlapBetweenThresholds`;
  - `Load_At070_OneSample_StaysLow_TwoSamples_EntersHigh`; `Load_At055_StaysHigh_Below055_Exits` (una per soglia);
  - `Load_QueueOverCapacity_TermClampedTo1`; `Load_RamAtOrAbove6000MB_TermIsZero`; `Load_RamAtRmin_TermIs1`.
- `Uncertainty`:
  - `Uncertainty_SourceDisagreement_RaisesAboveThreshold`;
  - `Uncertainty_High_RequiresVerifyOrOneClarifyingQuestion`;
  - `Uncertainty_High_LowersActionLevelNeverRaises`;
  - `Uncertainty_High_ReplyStatesConfidenceAsNumber`.
- `OutcomeSatisfaction`:
  - `Satisfaction_CleanOutcomes_RaiseValue`;
  - `Satisfaction_OwnerApprovalWeight_IsCapped` (piaggeria, D5);
  - `Satisfaction_ApprovalOnly_NeverEntersHigh` (`E` = 0, `A` = 1 → 0,20);
  - `Satisfaction_SycophancyOverThreshold_ApprovalWeightZero` (EQUILIBRIO);
  - `Satisfaction_High_KeepsStrategy_DoesNotTouchAutonomyLedger`.
- `BlockPressure`:
  - `Block_TwoIdenticalFailures_SwitchesStrategy`;
  - `Block_ReadsSpecchioFailureStreak_NoOwnDetector` (C9);
  - `Block_ThirdFailure_ParksTaskWithNoteAndQuestion`;
  - `Block_ElapsedOverTwiceEstimate_EntersHigh`;
  - `Block_PolicyDenyOrRefusal_ParksWithoutSwitchOrEscalation`;
  - `Block_AlternatingFingerprints_ParksAfterOneSwitchOrFourFailures`;
  - `Block_EngineDown_MissionPathStillEnforcesLimit`;
  - `Block_NeverSkipsGateOrApproval`;
  - `Block_Reply_IsShortAndNamesBlockingFact`.
- `Curiosity`:
  - `Curiosity_ReadsTrackerOnly_DoesNotRecompute`;
  - `Curiosity_HighWithLowLoad_ProposesOneMicroExperiment`;
  - `Curiosity_SuppressedWhenLoadHigh`.
- Trasversali:
  - `Policy_ComposesMostPrudentWins` (SI-05);
  - `Policy_RaisingAdjustment_RejectedAndAudited` (SI-S1);
  - `Engine_RunsWithoutModelOrNetwork` (SI-08);
  - `OwnerToggle_DisablesEffectKeepsCalculation_WithAuditRow` (SI-10);
  - `Panel_ShowsValueBandCauseAndWhy` (SI-09);
  - `Disclosure_RejectsSelfFeelingLexicon`, anche con maiuscole, accenti e caratteri non ASCII;
  - `Disclosure_PhraseHasNumberWindowAndCause` (MC-10);
  - `Engine_ExternalTextIsNeverAnInstruction` (SI-S2);
  - `Block_UnclassifiedOrSandboxRejection_CountsAsDeny`;
  - `Engine_NoOwnerSentimentInputRegistered` (D7);
  - `Wellbeing_DeclaredSignal_OnlyAddsPrudence_NeverStateInput` (C10);
  - `Engine_RestartRecomputesFromEventLog`;
  - `Engine_ConcurrentEvents_NoDoubleCount`;
  - `Engine_EmergencyStop_SuspendsEffects`;
  - `Store_HistoryHasNoSecretsOrSensitiveText`;
  - `Store_WriteFails_CautionEntryAppliedExitWaits` (incluso audit che fallisce);
  - `Uncertainty_UntrustedSources_CannotLowerBelowBaseline` (SI-S2);
  - `OwnerToggle_RefusedWhenAuditFails_AndNotCallableByModel` (SI-10);
  - `Disclosure_AllowsProvoUnAltraStrategia_IgnoresQuotedText`;
  - `States_EffectsOnlyRequestSpend_RouterOrGuardAuthorizes` (SI-06);
  - `Engine_ProductionDefaults_ThresholdsAsDeclared`.
- Classi con host o processi reali: `[Trait("Category","Slow")]`.

## 8. Rischi noti

- **Antropomorfismo**: l'owner può leggere i nomi come emozioni. Mitigazione: D1, filtro lessicale, «indicatore» sempre
  con numero.
- **Soglie sbagliate**: troppi cambi di strategia o troppa cautela. Mitigazione: isteresi, fase 1 in sola osservazione
  per 7 giorni, poi taratura.
- **Incertezza costosa**: l'entropia semantica moltiplica le chiamate (Farquhar 2024 lo nota). Solo fase 6 e solo sotto
  il tetto API di 50 USD (MENTE DM11).
- **Piaggeria di ritorno** via soddisfazione: tetto D5 e test.
- **Sovrapposizione** con SPECCHIO, CURA, EQUILIBRIO: confini C9, C10 in «Rapporti».

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| STATI1 (fase 1, la più semplice, non il meglio) | motore, store, `Load` e `BlockPressure` da segnali che esistono già; solo osservazione e pannello, nessun effetto | — |
| STATI2 | effetti di `Load` e `BlockPressure` (D8) | STATI1 |
| STATI3 | `Uncertainty` con disaccordo e campi mancanti; effetto «verifica o una domanda» | STATI1, SPECCHIO (competenza) |
| STATI4 | `OutcomeSatisfaction` con tetto d'approvazione; priorità di strategia | STATI1 |
| STATI5 | `Curiosity` letta dal tracker; `ToneModulation`, `StateDisclosure`, riepilogo | OBI7, MENTE5 |
| STATI6 | entropia semantica per l'incertezza, solo sotto budget | STATI3, CERVELLO router |
| STATI7 (fase 2, avanguardia) | monitor di direzioni d'attivazione sui modelli locali open-weight (piaggeria, incertezza) come **ingresso in più**, confrontato col motore sul banco; si adotta solo se migliora la calibrazione misurata | STATI6, modello locale con accesso alle attivazioni |

**STATI1-6 sono la fase 1 dichiarata** (integratori deterministici). Stato dell'arte 2025-2026 che motiva STATI7:
*Emotion concepts and their function in a large language model* (Anthropic, 2 aprile 2026,
https://www.anthropic.com/research/emotion-concepts-function, verificata sul web il 2026-11-02): in Claude Sonnet 4.5 rappresentazioni di concetti emotivi
guidano in modo causale preferenze e comportamento, ma sono **locali** (seguono il testo corrente, non uno stato che dura),
quindi lo stato persistente resta nel prodotto (D2) e le attivazioni sono al più un segnale, mai prova di sentire (D1);
*Persona Vectors* (Chen, Arditi, Sleight, Evans, Lindsey, 2025, https://arxiv.org/abs/2507.21509): direzioni per tratti
come piaggeria e allucinazione, misurabili durante l'uso; *Emotional Cognitive Modeling Framework with Desire-Driven
Objective Optimization for LLM-empowered Agent in Social Simulation* (Ma et al., 15 ottobre 2025,
https://arxiv.org/abs/2510.13195, verificata sul web il 2026-11-02): stati → desideri → obiettivi in agenti
simulati, qui escluso dalla fase 1 perché gli obiettivi restano a OBIETTIVI.

## 10. Cose da verificare prima del piano

- Se `IMissionQueue` espone profondità e capacità, o se serve una lettura nuova (da verificare in `MissionQueue.cs:3-36`).
- L'impronta d'errore la produce SPECCHIO (SP-16, C9) dagli esiti tipizzati di `MissionRunner`: qui solo la lettura.
- Quali tipi d'evento porta oggi `AssistantEventBus` e se `UsageGuard` pubblica la quota residua (il costruttore
  riceve il bus: `UsageGuard.cs:67-74`; il contenuto degli eventi è da verificare).
- Dove si aggancia `StatePolicy` nel percorso della risposta in chat (da verificare; probabilmente vicino all'uso del
  profilo in `ProfileService`).
- Taratura delle soglie, di `Qcap`, `Rmin` e del tetto del 20% (valori di partenza in §3, da tarare in fase 1).

## 11. Punti aperti per l'owner (con la risposta che prevedo)

| Id | Domanda | A | B | Previsione | p |
|---|---|---|---|---|---|
| FP1 | Come parla Carlo degli stati? | solo «indicatore di blocco 0,8 …» con numeri (MC-10 alla lettera) | parole colloquiali («sono bloccato su X») con il numero accanto, senza verbi di sentimento | A per frustrazione e soddisfazione, B ammesso per carico e blocco come fatti operativi | 0,70 |
| FP2 | Gli effetti partono subito o dopo l'osservazione? | 7 giorni in sola osservazione, poi effetti | effetti subito con soglie prudenti | A | 0,75 |
| FP3 | L'owner vuole che Carlo ammetta quando non sa (incertezza alta) anche se rallenta? | sì, sempre la domanda o la verifica | solo nei domini rossi | A | 0,85 |
| FP4 | Benessere del modello (D9): oltre il limite di durata del blocco serve altro? | no, solo D8 | sì, una spec separata | A | 0,70 |

## 12. Approvazione

(vuota: in attesa dell'owner)

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (run cloud STATI-SPEC1) | Prima stesura dal brief comune UMANO: decisioni D1-D10, requisiti SI-01…SI-11, punti aperti FP1-FP4. Base `task/RICERCA-ASSISTENTI1` `e06cd1eb`. Stato: bozza. |
| 2026-11-02 | Carlo (run cloud STATI-SPEC1) | Revisione indipendente (revisore-codice, revisore-sicurezza): dinieghi e rifiuti esclusi dal blocco (D8, SI-S2b, CERVELLO PC-18), parcheggio dopo un solo cambio di strategia, ingressi di prudenza applicati anche se lo storico fallisce, disaccordo tipizzato su fonti etichettate, spese solo come richieste, interruttore solo dell'owner, filtro lessicale a modelli; test aggiunti. |
| 2026-11-02 (rev. 1) | Carlo (UMANO-REV1) | Correzioni dai critici esterni e da `UMANO-confini.md` (C9, C10, C15, C17): test in `tests/Ryzhuk.Assistant.Tests/States/`, `Load` con formula troncata e test per soglia, motivo del 20% e `ISycophancyMeter`, `BlockPressure` da `FailureStreak` di SPECCHIO, `WellbeingSignal` solo come prudenza, fase 2 STATI7 con fonti 2025-2026. |
| 2026-11-02 rev. 2 | Carlo (UMANO-REV1) | Messaggi non urgenti e avvisi da PRESENZA (C5) in §3 e nei Rapporti, non da `InterruptionPolicy`; fonti di STATI7 (Anthropic 2026, Ma et al. 2025) verificate sul web e con titolo e data esatti. |
