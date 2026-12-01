# RyzhukAssistant — Matrice requisito → codice → test → gap

**Task:** DOC-MATRIX1 (sez. 22 punto 3 e sez. 24 «Prossimo passo» di `docs/PROGETTAZIONE_RYZHUKASSISTANT.md`, DEC-035)
**Data:** 2026-10-25
**Metodo:** ispezione statica di `src/` e `tests/` (elenco dei file per modulo, grep mirati). Nessun test e nessun host sono stati eseguiti in questa task: nessuna riga è «verified». I nomi di test sono classi esistenti nel repository, non esiti osservati.
**Stato dei task:** solo da `docs/ROADMAP.json` (aggiornato il 2026-10-22: 48 done, 5 in_progress, 7 todo). Il file è più vecchio del codice: TASK-026/027 (ricerca) risultano `todo` ma `src/Ryzhuk.Assistant.Core/Research/` e i relativi test esistono; la roadmap va riallineata, non questa matrice.
**Rapporto con `.claude/`:** la fabbrica di agenti di Claude non è duplicata né mappata qui; le righe che la toccano (R21-*) indicano solo il confine.

Stati ammessi: **presente** (codice e test trovati), **parziale** (c'è una parte del requisito), **mancante** (nessun codice trovato), **disabilitato** (codice presente ma spento per scelta), **non verificabile** (solo runtime, esterno o non osservabile da codice). Colonne: `ID | requisito | sorgente | implementazione (percorso sotto src/Ryzhuk.Assistant.Core salvo diverso) | test (classi in tests/Ryzhuk.Assistant.Tests) | stato | gap`.

## Sez. 1 — Visione e obiettivo

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R01-1 | Proprietario autorità finale su permessi e risorse; azioni ordinarie senza conferme continue | §1 | `Policy/PolicyEngine`, `Policy/PermissionCatalog`, `Approvals/ApprovalsService`, `Security/OwnerTokenStore` | `PolicyEngineTests`, `ApprovalsServiceStrictTests`, `OwnerTokenStoreTests` | presente | Il livello di approvazione per ogni azione a rischio non è un elenco unico leggibile (vedi R25-12) |
| R01-2 | Segnalare apertamente errori di valutazione, rischi, alternative | §1 | `Chat/SelfCheckReviewer`, `Evals/CompletionVerifier` | `ExecutorSelfCheckTests`, `CompletionVerifierTests` | parziale | Nessun requisito/test sul comportamento «segnala alternative migliori» in generale |
| R01-3 | Regola EasyBook: 100% ricavi reinvestiti fino a 100 clienti aziendali; poi rivalutare | §1 | nessuna | nessuno | mancante | Regola di business non codificata (nessun simbolo EasyBook in `src/`); resta in documento |
| R01-4 | Nessun investitore esterno | §1 | nessuna | nessuno | non verificabile | Vincolo di governance, non software |

## Sez. 2 — Ciclo operativo centrale

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R02-1 | Obiettivi con risultati misurabili, sotto-obiettivi, dipendenze, criteri di successo | §2 | `Goals/GoalService`, `Goals/GoalModels`, `Goals/GoalStore` | `GoalServiceTests`, `GoalCompletionTests`, `GoalsEndpointsTests` | parziale | Dipendenze e scadenze tra obiettivi: da verificare nel modello; nessuna baseline/KPI (vedi R05-2) |
| R02-2 | Esecuzione con software/script/AI e verifica con prove | §2 | `Executors/ExecutionService`, `Evals/CompletionVerifier`, `Missions/MissionRunner` | `ExecutionServiceTests`, `ExecutionVerdictCompletionTests`, `MissionIntegrationTests` | presente | — |
| R02-3 | Distinguere avviato / completato / ottenuto; non dichiarare riuscito ciò che è solo richiesto | §2, §25 | `Evals/CompletionVerifier`, `Executors/StepFacts` | `CompletionVerifierTests`, `GoalCompletionTests` | parziale | Tre stati (completato/parziale/non verificato, §25) non sono un enum unico trasversale |
| R02-4 | Stato riprendibile e comunicazione di progressi/ostacoli | §2 | `Missions/MissionQueueWorker`, `Missions/SqliteMissionQueue`, `Recovery/RecoveryController` | `SqliteMissionQueueTests`, `RecoveryControllerTests`, `MissionRunnerLeaseTests` | presente | — |
| R02-5 | Ambiguità: contesto prima, domanda mirata solo se materiale | §2, §23 | `Chat/IntentClassifier`, `OwnerRequests/OwnerRequestService` | `OwnerRequestServiceTests` | parziale | Nessun test sul criterio «domanda solo se cambia costi/rischio» |

## Sez. 3 — Identità e crescita

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R03-1 | Al primo avvio sceglie nome, identità, personalità e si presenta | §3 | `Profile/ProfileService`, `Profile/AssistantProfile`, `Profile/ProfileRules` | `ProfileServiceTests`, `ProfileValidationTests`, `ChatProfilePromptTests` | parziale | TASK-048 `in_progress`; nessuna presentazione automatica al primo avvio verificata |
| R03-2 | Cronologia dei cambiamenti di identità con motivazioni | §3 | `Profile/ProfileStore` | `ProfileStoreTests` | parziale | Cronologia delle motivazioni da verificare nello store |
| R03-3 | Identità = comportamento progettato, nessuna affermazione di coscienza reale | §3, §24.1 | `Profile/ProfileRules` | `ProfileValidationTests` | parziale | Nessun test che vieti affermazioni di coscienza reale |
| R03-4 | Apprendimento continuo; teoria ≠ capacità collaudata | §3, §24 | `Benchmarks/SelfAssessment`, `Benchmarks/CoreSafetyBenchmarks`, `Memory/PreferenceLearner` | `SelfAssessmentRunnerTests`, `CoreSafetyBenchmarkTests`, `PreferenceLearnerTests` | parziale | Distinzione teoria/procedura/capacità testata non modellata; nessun apprendimento autonomo fuori dai progetti |
| R03-5 | Conoscere l'utente senza domande ripetitive | §3 | `Memory/PreferenceLearner`, `Memory/MemoryService.LearnFromOwnerMessage` | `PreferenceLearnerTests`, `MemoryLearningTests` | presente | — |

## Sez. 4 — Memoria persistente

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R04-1 | DB strutturato + ricerca semantica + archivio documentale | §4 | `Memory/MemoryStore`, `Memory/MemoryEmbedding`, `Memory/MemoryRanker`, `Storage/SqliteAssistantStore` | `MemorySearchTests`, `MemoryServiceTests` | parziale | Nessun archivio documentale dedicato; la ricerca semantica dipende dall'embedder configurato |
| R04-2 | Categorie minime di memoria (10) | §4 | `Memory/MemoryModels` (kind), `Goals`, `Budget`, `Audit`, `Profile` | `MemoryServiceTests` | parziale | Mappatura delle 10 categorie a tipi di record non completa (competenze, agenti/relazioni, presenza pubblica) |
| R04-3 | Metadati record: id, timestamp, origine, confidenza, verifica, relazioni, validità, versione, accesso | §4 | `Memory/MemoryModels`, `Safety/UntrustedText` | `MemoryUntrustedTests` | parziale | Confidenza/validità temporale/livello di accesso da verificare per record |
| R04-4 | Deduplicazione, contraddizioni, obsolescenza | §4 | `Memory/MemoryStore` (dedup parziale) | `MemorySearchTests` | parziale | Nessun rilevamento di contraddizioni (grep «contradict» = 0 file) |
| R04-5 | Migrazioni, backup, ripristino | §4, §15 | `Storage/SqliteColumnMigration`, `Backup/BackupService` | `OwnerRequestStoreMigrationTests`, `BackupServiceTests` | presente | — |
| R04-6 | Log consultabile e correggibile di ogni modifica della memoria | §25 | `Audit/AuditLedger`, `Memory/MemoryService` (Create/Update/Delete) | `MemoryServiceTests`, `AuditLedgerTests` | parziale | Correzione/annullo dal log non trovato |
| R04-7 | Grafo di decisioni, file, attività, dipendenze | §25 | `Graph/GraphService` | `GraphSchemaConformanceTests`, `GraphSseTests` | parziale | Il grafo è la vista del pannello; nodi decisione/file non confermati |
| R04-8 | Contesto dei modelli ottimizzato per ridurre i token | §25 | `Cache/CallCache`, `Missions/ToolSelector`, `Missions/MissionContextProvider` | `CallCacheTests`, `ToolSelectionTests` | parziale | Nessuna misura di riduzione token a livello di sistema |
| R04-9 | Dati e eventi tecnici conservati senza scadenza, organizzati | §24.2 | `Retention/RetentionService`, `Runtime/EventLogStore` | `RetentionCenterTests`, `EventLogStoreTests` | parziale | Contrasto: il codice applica retention con giorni/limiti (`RetentionSettings`), mentre §24.2 chiede nessuna scadenza |

## Sez. 5 — Pianificazione, priorità e KPI

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R05-1 | Rivalutazione continua di priorità; sospendere/riprendere/abbandonare conservando lo stato | §5 | `Missions/MissionService`, `OwnerRequests/MissionServicePauser`, `Missions/MissionQueue` | `MissionServicePauserTests`, `SqliteMissionQueueTests` | parziale | Nessuna rivalutazione automatica di urgenza/valore/costo di interruzione |
| R05-2 | KPI per progetto con baseline, obiettivi, frequenza, criteri | §5 | nessuna (grep «KPI» = 0 file) | nessuno | mancante | Alto impatto sulla misurazione (roadmap fase 9) |
| R05-3 | Previsioni registrate prima degli esperimenti e confronto con i risultati | §5, §24 | `SelfImprovement/ExperimentService`, `SelfImprovement/ExperimentVerdict`, `OpportunityExperiments/OpportunityExperimentService` | `ExperimentVerdictTests`, `OpportunityExperimentServiceTests` | parziale | Previsione ex ante da verificare nel modello; vale per esperimenti, non per i progetti |
| R05-4 | Analisi cause dei fallimenti, non ripetere errori | §5 | `FailureMemory/FailureMemoryStore`, `Evals/FailureReviewService` | `FailureMemoryStoreTests`, `FailureReviewTests` | presente | — |
| R05-5 | Notifiche solo per cambiamenti significativi | §5, §20 | `Summary/MorningSummaryService` | `MorningSummaryServiceTests` | parziale | Nessun filtro per categoria configurabile (vedi R25-14) |

## Sez. 6 — Motore economico e finanziario

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R06-1 | Distinguere fatturato, incassi, costi, profitto, liquidità | §6 | `Budget/BudgetModels`, `Budget/BudgetService.GetSummary` | `BudgetServiceTests` | parziale | Il modello è budget/spese; ricavi, incassi e liquidità non distinti |
| R06-2 | Budget disponibile, spesa impegnata, pagamenti pendenti, ricorrenti | §6 | `Budget/BudgetService.EvaluateSpend`, `Budget/BudgetStore` | `BudgetServiceTests`, `BudgetEndpointsTests` | parziale | Pagamenti pendenti e rinnovi ricorrenti non modellati |
| R06-3 | Crediti API ≠ abbonamenti consumer | §6, §24 | `Budget/BudgetModels`, `AgentActivity/AgentPriceList` | `AgentPriceListTests`, `NonPaidTokenUsageTests` | parziale | Distinzione presente nell'attività agenti, non nel budget |
| R06-4 | Spesa entro budget, tetti d'uso | §6 | `Budget/UsageGuard`, `Budget/BudgetService.EvaluateSpend` | `UsageGuardTests`, `UsageCapsEndpointsTests`, `MissionRunnerUsageCapsTests` | presente | — |
| R06-5 | Un budget globale; l'assistente ripartisce | §24.2 | `Budget/BudgetService` (limiti per progetto, `MaxProjectLimits`) | `BudgetServiceTests` | parziale | Esiste il limite per progetto; la ripartizione decisa dall'assistente non è implementata |
| R06-6 | Fino all'ultimo centesimo; riserva = avviso, mai blocco | §6, §24.1 | `Budget/BudgetService.EvaluateSpend` | `BudgetServiceTests` | non verificabile | Da leggere `SpendEvaluation` per confermare che la riserva non blocchi |
| R06-7 | Budget esaurito: cessa le attività a pagamento e segnala | §25 | `Budget/UsageGuard` | `UsageGuardTests` | parziale | Segnalazione al proprietario e sospensione di tutte le attività a pagamento non provate end-to-end |
| R06-8 | Registrare motivazione, costo, rinnovi, utilità attesa/reale | §6 | `Budget/BudgetService.AddEntry` (descrizione, progetto) | `BudgetServiceTests` | parziale | Mancano rinnovi e utilità attesa/reale |
| R06-9 | Nessun saldo, pagamento, vendita o contratto inventato | §24 | `Commercial/CommercialService` (non invia, non marca inviato) | `CommercialSourceScanTests`, `CommercialServiceTests` | presente | Vale solo per il modulo commerciale |
| R06-10 | Budget API iniziale non confermato (OpenRouter 50, DeepSeek 30), verifica saldo | §6, §24 | nessuna (nessun controllo saldo provider) | nessuno | mancante | Nessuna lettura saldo/prezzi dei provider |
| R06-11 | Pagamenti ricorrenti: automatici entro limiti, previsioni di liquidità, soglie | §25 | nessuna | nessuno | mancante | Motore di previsione e rinnovi assente |
| R06-12 | Prezzi dinamici, sconti autonomi entro margini | §25 | `Commercial/CommercialModels` (`Offer.PriceEur`) | `CommercialServiceTests` | parziale | Solo prezzo di offerta; nessuna strategia o margine minimo |

## Sez. 7 — Ricerca di mercato e portafoglio idee

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R07-1 | Monitorare domanda, concorrenti, prezzi, tendenze | §7 | `Research/ResearchRunner`, `Opportunities/OpportunityScoutService` | `ResearchRunnerTests`, `OpportunityScoutServiceTests` | parziale | TASK-045 `in_progress`; monitoraggio continuo non provato |
| R07-2 | Portafoglio idee: registra, raggruppa, classifica per valore | §7 | `Opportunities/OpportunityService`, `Opportunities/OpportunityScore`, `Opportunities/OpportunityStore` | `OpportunityServiceTests`, `OpportunityScoreTests` | presente | — |
| R07-3 | Esperimenti sulle idee, evitare duplicati | §7 | `OpportunityExperiments/ExperimentRunner`, `Opportunities/CandidateCard` | `ExperimentRunnerTests`, `CandidateCardTests` | parziale | Anti-duplicazione dei progetti da verificare |
| R07-4 | Avvia in autonomia entro budget; OK solo oltre | §24.2 | `Opportunities/OpportunityService`, `Budget/BudgetService` | `OpportunityServiceTests` | parziale | Il collegamento esplicito budget→avvio automatico non è provato |
| R07-5 | Fonti lecite, protezione SSRF | §7, §8 | `Research/SafeWebFetcher`, `Research/SsrfGuard`, `Research/ResearchWebSwitch` | `SafeWebFetcherTests`, `SsrfGuardTests` | presente | Il web è dietro un interruttore del proprietario (vedi R17-6) |

## Sez. 8 — Processo commerciale autonomo

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R08-1 | Identificare segmenti e potenziali clienti, qualificare | §8 | `Commercial/CommercialService`, `Opportunities/OpportunityScoutAnalyzer` | `CommercialServiceTests`, `OpportunityScoutAnalyzerTests` | parziale | Nessun segmento/qualifica distinti; TASK-047 `in_progress` |
| R08-2 | CRM con 9 stati (da ricercare … non contattare) | §8 | `Commercial/CommercialModels.ProspectStatuses` (5 stati: new, contacted, replied, converted, lost) | `CommercialStoreTests`, `CommercialServiceTests` | parziale | Mancano «qualificato», «in trattativa», «da ricontattare», «non contattare» |
| R08-3 | Bozze personalizzate; un messaggio preparato non è inviato | §8 | `Commercial/CommercialModels.DraftStatuses`, `CommercialService` | `CommercialReviewFixTests`, `CommercialSourceScanTests` | presente | — |
| R08-4 | Contatto tramite canali autorizzati con prova dell'esito | §8 | nessun client di invio (nessun HTTP/mail/Telegram nel modulo, imposto da un test di scansione) | `CommercialSourceScanTests` | disabilitato | Per scelta il sistema non invia: manca l'invio verificato e l'esito del servizio |
| R08-5 | Offerte e trattative entro prezzi minimi e poteri | §8 | `Commercial/CommercialModels.Offer` | `CommercialServiceTests` | parziale | Nessun prezzo minimo/poteri concessi |
| R08-6 | Registrare esiti, conversioni, pagamenti, motivi di perdita | §8 | `Commercial/CommercialStore` (converted/lost) | `CommercialStoreTests` | parziale | Pagamenti e motivo di perdita non confermati |
| R08-7 | Privacy, consensi, antispam, no relazioni inventate | §8 | `Commercial/CommercialService` (dati personali solo nella riga, mai in audit) | `CommercialSourceScanTests` | parziale | Consensi e preferenze di contatto assenti |
| R08-8 | Marketing e contatti preliminari autonomi entro regole | §24.2 | nessuna esecuzione autonoma di invio | nessuno | mancante | Dipende da R08-4 |

## Sez. 9 — Collaboratori, fornitori e agenti

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R09-1 | Coordinare agenti, assegnare compiti, controllare risultati | §9 | `Orchestration/Orchestrator`, `Orchestration/AgentMessageStore`, `CodingAgents/CodingAgentStatusService` | `OrchestratorTests`, `AgentMessageStoreTests` | parziale | TASK-046 `in_progress`; solo agenti AI, non collaboratori umani/fornitori |
| R09-2 | Storico prestazioni e qualità/tempo/costo | §9 | `AgentActivity/SqliteAgentActivityStore`, `AgentActivity/AgentPriceList` | `SqliteAgentActivityStoreTests`, `AgentActivityEndpointTests` | parziale | Qualità non misurata per agente |
| R09-3 | Selezione/confronto tra esecutori con fallback | §9, §13 | `Executors/ExecutorRegistry`, `Executors/ExecutionService` | `ExecutorRegistryTests`, `ExecutorFallbackTests` | parziale | EXEC2 (fallback e confronto qualità/costo) `todo` in roadmap |
| R09-4 | Pagamenti a fornitori entro budget | §9 | nessuna | nessuno | mancante | Nessun modulo pagamenti |

## Sez. 10 — Contenuti, marchi e presenza pubblica

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R10-1 | Creare e pubblicare articoli, siti, immagini, video, campagne | §10 | nessuna (bozze solo nel modulo commerciale) | nessuno | mancante | Nessun motore di pubblicazione |
| R10-2 | Verifica diritti, plagio, accuratezza prima della pubblicazione | §10, §25 | nessuna | nessuno | mancante | Nessun controllo di licenze/diritti |
| R10-3 | Gestire account, profili, community, recensioni | §10, §24.2 | nessuna | nessuno | mancante | Assente |
| R10-4 | Trasparenza sulla natura AI, non impersonare | §10 | `Profile/ProfileRules` | `ProfileValidationTests` | non verificabile | Non provato nel testo in uscita |

## Sez. 11 — Sviluppo e auto-miglioramento

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R11-1 | Analizzare repo, sviluppare, testare, commit, PR | §11 | `CodingAgents/CodingAgentCliAdapter`, `Worktree/IsolatedCloneManager`, `Executors/CodingCliExecutors` | `CodingAgentCliAdapterTests`, `CodingTaskVerticalSliceTests`, `IsolatedCloneManagerTests` | presente | Merge automatico non abilitato (vedi R11-4) |
| R11-2 | Ciclo di auto-modifica: backup, test, controlli, attivazione a criteri, rollback, registro | §11, §24.1 | `SelfImprovement/ExperimentService`, `SelfImprovement/ExperimentService.Promotion`, `SelfImprovement/ExperimentHarness` | `ExperimentPromotionTests`, `ExperimentHarnessTests`, `ExperimentTransitionsTests` | parziale | Rollback automatico dopo attivazione non provato |
| R11-3 | Esperimenti: diretti se non critici; controllati per sicurezza/denaro/dati/produzione | §24.1 | `Policy/PolicyEngine`, `SelfImprovement/ExperimentService` | `PolicyEngineTests`, `ExperimentStoreTests` | parziale | La classificazione critico/non critico non è codificata |
| R11-4 | Merge automatico | §21 | nessuna (vincolo README) | nessuno | disabilitato | Per scelta; integrazione richiede build+test+sicurezza (R25-16) |
| R11-5 | Autoispezione del repository | §11 | `CodingAgents/RepositorySelfInspection` | `RepositorySelfInspectionTests`, `SelfInspectionEndpointTests` | presente | — |
| R11-6 | Procedure operative: ordinarie in autonomia, critiche con approvazione, archivio versionato | §25 | nessuna | nessuno | mancante | Nessun registro di procedure |

## Sez. 12 — Architettura logica

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R12-1 | Moduli separabili e testabili | §12 | progetti `Contracts`, `Core`, `Api`, `Host`, `Tray` | `ArchitectureTests`, `CoreCompositionTests` | presente | — |
| R12-2 | Gateway modelli locali/cloud, selezione per compito, fallback | §12, §13 | `Chat/ModelRouter`, `Chat/TaskRouter`, `Registries/ModelRegistry`, `Chat/StrongModelGateway` | `ModelRouterTests`, `TaskRouterTests`, `ChatModelRoutingTests` | presente | — |
| R12-3 | Registro strumenti, skill, plugin, connettori | §12 | `Registries/ToolRegistry`, `Mcp/McpServerRegistry`, `Capabilities/CapabilityRegistry` | `RegistryIntegrationTests`, `McpRegistryFixBTests` | parziale | Skill/plugin non gestiti; MCP1 `todo` in roadmap |
| R12-4 | Esecutori deterministici (script, terminale, file, Git, API) | §12 | `Broker/CommandBroker`, `Broker/SafeProcessRunner`, `Executors/ApiExecutors` | `CommandBrokerTests`, `SafeProcessRunnerHardeningTests` | presente | — |
| R12-5 | Controllo browser e GUI | §12, §14 | `Perception/PerceptionService`, `Perception/SystemPerceptionProviders` | `PerceptionServiceTests` | parziale | Percezione di processi/finestre (TASK-025) `todo`; nessun controllo browser/GUI |
| R12-6 | Motore commerciale/CRM e analisi mercato | §12 | `Commercial/`, `Research/` | vedi sez. 7-8 | parziale | vedi sez. 7-8 |
| R12-7 | Motore economico e rendicontazione | §12 | `Budget/` | vedi sez. 6 | parziale | vedi sez. 6 |
| R12-8 | Notifiche, report, ponte remoto | §12, §20 | `Summary/MorningSummaryService`, `RyzhukOs/` | `MorningSummaryServiceTests` | parziale | vedi sez. 20 |

## Sez. 13 — Modelli, agenti e automazione

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R13-1 | Coordinatore decide se agire da solo o con specialisti | §13 | `Chat/TaskRouter`, `Orchestration/Orchestrator` | `TaskRouterTests`, `OrchestratorTests` | parziale | Criteri di delega non misurati |
| R13-2 | Cercare, valutare, testare nuovi modelli/provider | §13 | `ModelProposals/ModelProposalService`, `ModelProposals/ModelParameterProposer` | `ModelProposalServiceTests`, `ModelParameterProposerTests` | parziale | Proposta di parametri, non scoperta di provider nuovi |
| R13-3 | Mantenere contesto al cambio di provider | §13 | `Chat/ConversationStore`, `Chat/ChatModelInvoker` | `ChatServiceTests` | parziale | Non provato nel cambio provider |
| R13-4 | Script prima dell'AI per operazioni deterministiche | §13 | `Executors/`, `Broker/` | `ExecutionServiceTests` | parziale | Principio di processo; nessun controllo automatico nel prodotto |
| R13-5 | Misurare prestazioni reali dei modelli | §13 | `Evals/EvalRunner`, `Observability/SpanRecorder` | `EvalHarnessTests`, `TracingTests` | presente | — |

## Sez. 14 — Controllo del PC e background

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R14-1 | Terminale/script, file, Git, API sotto controllo | §14 | `Broker/CommandBroker`, `Capabilities/CapabilityGateway`, `Capabilities/WindowsCapabilities` | `CommandBrokerTests`, `CapabilityGatewayTests`, `WindowsCapabilityTests` | presente | Operazioni Windows privilegiate non abilitate (README) |
| R14-2 | Lavoro in background con log e stato riprendibile | §14 | `Runtime/SupervisedLoop`, `Missions/MissionQueueWorker` | `SupervisedLoopTests`, `MissionQueueWorkerResilienceTests` | presente | — |
| R14-3 | Non assumere il successo di un comando | §14 | `Executors/StepFacts`, `Evals/CompletionVerifier` | `ExecutionVerdictCompletionTests` | presente | — |
| R14-4 | Browser e GUI per app senza API | §14 | nessuna | nessuno | mancante | Nessun adapter browser/GUI |

## Sez. 15 — Continuità, resilienza e backup

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R15-1 | Riavvio e arresto anomalo: riprendere | §15 | `Recovery/RecoveryController`, `Recovery/RecoveryHostedService` | `RecoveryControllerTests`, `RecoveryHostedServiceTests`, `RecoverySafeModeHostTests` | presente | — |
| R15-2 | Backup cifrati con verifica e ripristino | §15 | `Backup/BackupService` (Create, Verify, Restore), `Backup/BackupFormat` | `BackupServiceTests`, `BackupFormatTests`, `BackupCliTests` | presente | — |
| R15-3 | Backup versionati su più destinazioni | §15 | `Backup/BackupService.Create` (una cartella di destinazione) | `BackupServiceContractTests` | parziale | Una sola destinazione; nessuna copia remota |
| R15-4 | Conservazione giornaliera/settimanale/mensile | §25 | nessuna (nessun simbolo di potatura GFS) | nessuno | mancante | Politica di rotazione assente |
| R15-5 | Protezione da ransomware/cancellazioni, test periodici di ripristino | §15 | `Backup/BackupContentPolicy` | `BackupContentPolicyTests` | parziale | Nessun test periodico automatico di ripristino; nessuna copia immutabile |
| R15-6 | Trasferire attività su altri dispositivi se il PC non è disponibile | §15, §25 | `Nodes/NodeService`, `RyzhukOs/` | `RyzhukOsGraphIntegrationTests` | parziale | Trasferimento delle attività non dimostrato |
| R15-7 | Monitorare la propria disponibilità | §15 | `Health/HealthDoctor`, `Health/HealthReportCache` | `HealthDoctorTests`, `HealthEndpointTests` | presente | — |
| R15-8 | Continuità minima e ottimizzazione CPU/RAM/GPU | §25 | `Benchmarks/HardwareProfileService` | `HardwareProfileTests` | parziale | Solo profilo hardware; livello minimo non definito |
| R15-9 | Prima versione solo Windows; migrazione su nuovo ambiente | §25 | `Capabilities/WindowsCapabilities` (controllo `OperatingSystem.IsWindows`) | `WindowsCapabilityTests` | parziale | Migrazione verso altro ambiente assente |

## Sez. 16 — Aggiornamenti e strumenti

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R16-1 | Verificare aggiornamenti e installare dopo i controlli | §16 | `Install/UpdateService` (stage, `VerifyStaged`), `Install/UpdateHashList` | `InstallUpdateTests`, `InstallUpdateFixTests` | parziale | TASK-033 (installer e aggiornamento automatico) `todo`; solo aggiornamento da cartella locale |
| R16-2 | Backup prima, rollback se serve, documentare | §16 | `Install/UpdateService` | `InstallUpdateTests` | parziale | Rollback post-installazione non trovato |
| R16-3 | Aggiornamenti di dipendenze, modelli e strumenti | §16 | nessuna | nessuno | mancante | Solo l'app è coperta |
| R16-4 | Catalogo strumenti; nuove dipendenze valutate per licenza, sicurezza, manutenzione | §16, §25 | `Registries/ToolRegistry`; `docs/process/STRUMENTI.md` (processo di sviluppo) | `RegistryIntegrationTests` | parziale | Valutazione licenza/sostituibilità non automatizzata nel prodotto |
| R16-5 | Installazione guidata con rilevamento hardware, in italiano | §25 | `Benchmarks/HardwareProbe`, `Benchmarks/EnvironmentInventory` | `EnvironmentInventoryTests`, `HardwareProfileTests` | parziale | Nessuna procedura guidata di installazione; vedi TASK-033 |

## Sez. 17 — Sicurezza, privacy e incidenti

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R17-1 | Minimo privilegio e profili per ruolo/progetto/ambiente | §17, §25 | `Capabilities/CapabilityScope`, `Policy/PermissionCatalog`, `Security/Grants` | `CapabilityScopeTests`, `ActionGrantServiceTests` | parziale | Profili per ruolo/progetto/ambiente non trovati |
| R17-2 | Cifratura dei dati sensibili e gestione dei segreti | §17 | `Security/LocalSecretBox`, `Infrastructure/InfrastructureCredentialStore`, `Broker/SecretRedactor` | `SecretsNeverLeakTests`, `InfrastructureCredentialStoreTests`, `SecretRedactorChunkBoundaryTests` | presente | Segreti remoti non abilitati per scelta |
| R17-3 | Audit consultabile e registro operazioni | §17, §25 | `Audit/AuditLedger`, `Audit/AuditReplicationService` | `AuditLedgerTests`, `AuditReplicationResilienceTests` | presente | — |
| R17-4 | Arresto d'emergenza | §17 | `Capabilities/CapabilityEmergencyStop` | `EmergencyStopEndpointsTests`, `BrokerEmergencyStopTests`, `MissionEmergencyStopTests` | presente | — |
| R17-5 | Isolare, revocare credenziali, preservare prove, ripristinare dopo verifica | §17, §25 | `Capabilities/CapabilityEmergencyStop`, `Security/PanelSessionStore` (revoca sessioni) | `PanelSessionRevocationTests` | parziale | Nessuna procedura di incidente: revoca credenziali di terzi e raccolta prove non automatizzate |
| R17-6 | Istruzioni da fonti esterne = dati, mai comandi | §25 | `Safety/UntrustedText`, `Policy/TrustLabels`, `Security/Quarantine`, `Quarantine/MissionQuarantine` | `UntrustedTextTests`, `LethalTrifectaTests`, `QuarantinedExtractorTests` | presente | — |
| R17-7 | Separare dati/credenziali di progetti diversi | §17, §25 | `Budget` (per progetto) | `BudgetServiceTests` | parziale | Separazione di dati e ambienti non applicata nei moduli |
| R17-8 | Retention e cancellazione appropriate | §17 | `Retention/RetentionService` | `RetentionCenterTests`, `RetentionSettingsTests` | presente | Contrasto con §24.2 (vedi R04-9) |
| R17-9 | Verifiche proporzionali al rischio | §25 | `Policy/PolicyEngine`, `Capabilities/CapabilityRisk` | `PolicyEngineTests` | parziale | Livelli di verifica non legati al rischio in modo esplicito |
| R17-10 | Credenziali e pagamenti dell'utente: area dedicata, auth forte, accessi registrati | §25 | `Security/PanelSessionStore`, `Audit/AuditLedger` | `PanelSessionStoreTests` | parziale | Nessuna area dedicata né conferma aggiuntiva |
| R17-11 | Contratto di autorizzazione (principal…audit_id), valutato prima e subito prima della mutazione | §24 | `Approvals/ApprovalsService`, `Policy/PolicyEvaluationRequest`, `Capabilities/CapabilityRequest` | `ApprovalsServiceHashTests`, `ApprovalsServiceStrictTests` | parziale | Campi `allowed_amount`, `frequency`, `approval_mode` non tutti presenti; rivalutazione finale da verificare |
| R17-12 | Flusso `task→policy→executor→evidence→verifier→audit→checkpoint` con chiavi di idempotenza | §24 | `Executors/ExecutionService`, `Executors/ExecutorRegistry` | `IdempotentExecutorRoutingTests`, `ExecutionServiceTests` | parziale | Checkpoint dopo ogni passo e chiavi per tutte le azioni esterne da verificare |

## Sez. 18 — Amministrazione, legale e fiscale

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R18-1 | Documentazione, scadenze, fatturazione, contabilità gestionale | §18 | `Budget/` (solo spese) | `BudgetServiceTests` | mancante | Nessuna fatturazione né contabilità |
| R18-2 | Contratti standard e rischi; coinvolgere professionisti | §18 | nessuna | nessuno | mancante | Assente |
| R18-3 | Non sostituire il titolare per atti riservati | §18, §25 | `Approvals/ApprovalsService` | `ApprovalsServiceStrictTests` | parziale | Nessun elenco di atti riservati nel codice |
| R18-4 | Dispute: prove, proposta, decisione al proprietario | §25 | nessuna | nessuno | mancante | Assente |

## Sez. 19 — Account e infrastruttura

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R19-1 | Account GitHub operativo distinto, permessi minimi, revocabili, log | §19 | `Infrastructure/GitHubAdapter`, `Infrastructure/InfrastructureCredentialStore` | `InfrastructureCredentialStoreTests` | parziale | Solo adapter in sola lettura; nessun test dedicato per `GitHubAdapter` |
| R19-2 | Adapter Hetzner / Cloudflare autorizzati | §24 | `Infrastructure/HetznerSshAdapter`, `Infrastructure/CloudflareAdapter`, `Infrastructure/InfrastructurePreflight` | `InfrastructurePreflightTests`, `InfrastructureReadCapabilityTests` | parziale | Nessun adapter va dato per collegato senza verifica runtime |
| R19-3 | Creare account/servizi: traccia di proprietario, scopo, costi, rinnovi | §19 | nessuna | nessuno | mancante | Nessun registro account/servizi |
| R19-4 | Acquisto hardware/infrastruttura con proposta | §25 | nessuna | nessuno | mancante | Assente |
| R19-5 | Integrazioni esterne: rilevare modifiche, riparare, alternativa | §25 | `Health/HealthProbes` | `HealthDoctorTests` | parziale | Nessun rilevamento di cambi di API |

## Sez. 20 — Ponte remoto e comunicazione

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R20-1 | Ponte sicuro verso smartphone e Ryzhuk OS | §20 | `RyzhukOs/RyzhukOsAdapterClient`, `Fabric/PeerEnvelopeSigner`, `Security/OwnerTokenStore`, `android/` | `PeerEnvelopeTests`, `RyzhukOsProtocolNegotiationTests`, `OwnerBearerAuthMiddlewareDashboardTests` | parziale | App Android presente come progetto; nessun test Kotlin esaminato qui |
| R20-2 | Notifiche per categorie configurabili | §20, §25 | `Summary/MorningSummaryService`, `Chat/ChatTurnOrigin` (origine Telegram) | `MorningSummaryServiceTests` | parziale | Nessuna configurazione per categoria |
| R20-3 | Pannello in italiano con obiettivi, agenti, costi, sicurezza, salute | §20, §25 | `src/Ryzhuk.Assistant.Api/Panels/*Panel.cs` (Goals, Budget, Health, Permessi…) | `PanelBrowserTests`, `OpportunitiesPanelTests` | parziale | Widget personalizzabili assenti; motivi delle attività non confermati |
| R20-4 | Dettagli tecnici apribili con link alle prove | §25 | `src/Ryzhuk.Assistant.Api/Panels/TracesPanel.cs`, `Observability/SpanStore` | `TracesEndpointsTests` | parziale | Link alle prove non esteso a tutte le viste |
| R20-5 | Voce facoltativa e attivabile | §25 | `Voice/VoiceMicrophoneSwitch`, `Voice/VoiceSession` | `VoiceMicrophoneSwitchTests`, `VoiceSessionTests` | disabilitato | Spenta di default; spike TASK-023 `todo`; nessuna prova con microfono reale |
| R20-6 | Comandi offline rifiutati e rinviati online | §24.2 | nessuna (nessuna coda di comandi offline in `Chat/`, `Executors/`, `Missions/`) | nessuno | mancante | Comportamento non implementato |
| R20-7 | Domande raggruppate, handoff con stato e prove | §25 | `OwnerRequests/OwnerRequestService` | `OwnerRequestServiceTests` | parziale | Raggruppamento non provato |

## Sez. 21 — Contesto tecnico e coordinamento

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R21-1 | Soluzione .NET 10 Windows-first (Contracts, Core, Host, Tests) | §21 | `src/` (6 progetti), `tests/` (2 progetti) | `SmokeTests`, `CoreCompositionTests` | presente | — |
| R21-2 | Non duplicare la fabbrica di Claude; chiarire chi lavora su cosa | §21, §24 | `.claude/` (fuori perimetro) | `CodingAgentCliAdapterTests` | non verificabile | Confine documentale (`AGENTS.md`); la matrice non mappa `.claude/` |
| R21-3 | Verificare stato effettivo di codice e test prima di considerare disponibile | §21, §23 | `Roadmap/RoadmapReader`, `docs/ROADMAP.json` | `RoadmapReaderTests`, `RepositoryRoadmapFileTests` | parziale | Roadmap in ritardo sul codice (ricerca); questa matrice è la prima mappa completa |
| R21-4 | Modalità sicura, diagnostica, sincronizzazione Git via PR | §21 | `Recovery/RecoveryController`, `Health/HealthDoctor`, `scripts/publish-main-pr.ps1` | `RecoverySafeModeHostTests`, `HealthDoctorTests` | presente | Script di processo; non è funzione del prodotto |
| R21-5 | Screenpipe non abilitato | §21 | nessuna (nessun riferimento in `src/`) | nessuno | disabilitato | Per scelta |

## Sez. 22 — Roadmap di progettazione

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R22-1 | Audit tecnico | §22.1 | `docs/archive/AUDIT_TECNICO_2026-10-23.md` | — | presente | Documento, non codice |
| R22-2 | Consolidamento specifiche | §22.2 | `docs/PROGETTAZIONE_RYZHUKASSISTANT.md` (§24-25) | — | parziale | Allineamento a `CHANGELOG-DECISIONS.md` da rifare dopo DEC-035 |
| R22-3 | Matrice requisito-stato-test | §22.3 | questo file | — | presente | Statica; da riverificare con esecuzione |
| R22-4 | Roadmap per attività con dipendenze, test, costo | §22 | `Roadmap/RoadmapModels`, `docs/ROADMAP.json` | `RoadmapReaderTests` | parziale | Costi una tantum/ricorrenti per task non presenti |
| R22-5 | Fasi 5-9 (base operativa, autonomia commerciale, sviluppo, resilienza, misurazione) | §22.5-9 | vedi sez. 2-20 | vedi sopra | parziale | In corso (fase 11 della roadmap) |

## Sez. 23 — Regole per riprendere il lavoro

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R23-1 | Documentazione, roadmap e stato coerenti con il reale | §23, §25 | `scripts/check-docs.ps1`, `scripts/status.ps1` | `RepositoryRoadmapFileTests` | parziale | Controllo di link/decisioni/coerenza «con il codice» non automatico |
| R23-2 | Non dichiarare testato senza prova | §23, §25 | `Evals/CompletionVerifier` | `CompletionVerifierTests` | parziale | Regola di processo; copre il prodotto solo in parte |

## Sez. 24 — Intervista del 25/10/2026 (24, 24.1, 24.2)

Le righe di §24 sono assorbite nelle sezioni tematiche: contratto di autorizzazione e flusso di esecuzione (R17-11, R17-12), economia (R06-5…R06-10), apprendimento (R03-4), collaborazione (R19-2, R21-2), approvazioni (R24-1), verifica e aggiornamenti (R24-2), esperimenti e auto-miglioramento (R11-3).

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R24-1 | OK preventivo per spese oltre budget, contratti, credenziali, produzione | §24.1 | `Approvals/ApprovalsService`, `Budget/BudgetService.EvaluateSpend`, `Policy/PolicyEngine` | `ApprovalsServiceStrictTests`, `PolicyEngineTests`, `ProcessStartRequiresApprovalTests` | parziale | «Contratti e impegni verso clienti» e «modifiche in produzione» non sono categorie del catalogo permessi |
| R24-2 | Prova in ambiente isolato per componenti importanti/sicurezza; test diretto per i non critici | §24.1 | `Broker/DockerSandbox`, `Worktree/IsolatedCloneManager` | `DockerSandboxTests`, `IsolatedCloneManagerTests` | parziale | Selezione isolato/diretto per criticità non codificata |
| R24-3 | Coscienza progettata, non garantita | §24.1 | vedi R03-3 | vedi R03-3 | parziale | vedi R03-3 |
| R24-4 | Conflitto «fino all'ultimo centesimo» registrato; soglia di guardia solo se scelta dal proprietario | §24 | vedi R06-6 | vedi R06-6 | non verificabile | Come R06-6 |
| R24-5 | Precedenza: sicurezza/permessi > decisione proprietario > CHANGELOG > specifiche > piani | §24 | `OwnerRules/OwnerRuleEvaluator`, `Policy/OwnerRuleVerdict` | `PolicyEngineOwnerRuleTests`, `OwnerRuleServiceTests` | parziale | Le regole del proprietario esistono; la precedenza fra documenti è regola di documentazione |
| R24-6 | Limiti di spesa globali, ripartiti dall'assistente | §24.2 | vedi R06-5 | vedi R06-5 | parziale | vedi R06-5 |

## Sez. 25 — Altre decisioni dell'intervista

Righe già trattate nelle sezioni tematiche: obiettivo primario e priorità del proprietario (R25-1), budget esaurito (R06-7), azioni rischiose (R25-2), credenziali utente (R17-10), verifiche (R17-9), separazione progetti (R17-7), dispute (R18-4), hardware (R19-4), documentazione viva (R23-1), memoria (R04-6…R04-8), tracciamento (R17-3), permessi (R17-1), voce e notifiche (R20-2, R20-5), stati di lavoro (R02-3), domande e handoff (R20-7), backup (R15-4), produzione (R25-3), emergenze (R17-5), fonti esterne (R17-6), checkpoint (R25-4), dipendenze (R16-4), continuità (R15-8), prezzi (R06-12), procedure (R11-6), pannello (R20-3), piattaforma (R15-9), integrazioni (R19-5).

| ID | Requisito | Sorgente | Implementazione | Test | Stato | Gap |
|---|---|---|---|---|---|---|
| R25-1 | Obiettivo primario: crescita e sopravvivenza economica; obiettivi del proprietario hanno precedenza | §25 | `Goals/GoalService`, `Profile/ProfileRules` | `GoalServiceTests` | non verificabile | Priorità fra obiettivi non codificata |
| R25-2 | Azioni rischiose richieste: sospendere con rischio e alternative, attendere conferma | §25 | `Approvals/ApprovalsService`, `OwnerRequests/OwnerRequestService` | `ApprovalsServiceStrictTests`, `OwnerRequestServiceTests` | parziale | Spiegazione di rischio/alternative non verificata nel testo |
| R25-3 | Modifiche in produzione con approvazione preventiva, salvo contenimento di emergenza | §25 | `Capabilities/CapabilityEmergencyStop`, `Approvals/ApprovalsService` | `EmergencyStopEndpointsTests` | parziale | Categoria «produzione» non definita (vedi R24-1) |
| R25-4 | Checkpoint prima di modifiche estese; ripristino o dichiarazione di modifica parziale | §25 | `Snapshots/SnapshotService`, `Storage/SnapshotStore`, `Missions/MissionStore` | `MissionRunnerLeaseTests`, `CodingTaskLifecycleRestartTripwireTests` | parziale | Snapshot prima di modifiche estese non imposto in generale |
| R25-5 | Sperimentazione con quota di tempo e risorse | §25 | `Autonomy/MissionLimits`, `Autonomy/MissionLimitsEvaluator` | `MissionLimitsEvaluatorTests`, `MissionLimitsRunnerTests` | presente | — |
| R25-6 | Diritti, licenze e contributi documentati | §25 | nessuna | nessuno | mancante | Assente |
| R25-7 | Assistenza clienti con SLA, escalation, reclami | §25 | nessuna (grep «SLA» = 0 file) | nessuno | mancante | Assente |
| R25-8 | Roadmap valutata per impatto cliente, ricavi, rischi | §25 | `Roadmap/RoadmapReader` | `RoadmapReaderTests` | parziale | Solo lettura della roadmap, nessuna valutazione |
| R25-9 | Versioni, migrazioni graduali, dismissioni con avviso | §25 | nessuna (grep «dismiss/decommission» = 0 file) | nessuno | mancante | Assente |
| R25-10 | Attivazione clienti automatizzata, rapporto di avvio | §25 | nessuna | nessuno | mancante | Assente |
| R25-11 | Comunicazione proattiva ai clienti sugli interventi | §25 | nessuna | nessuno | mancante | Assente |
| R25-12 | Assenza del proprietario: prosegue, sviluppo notturno con checkpoint | §25 | `Missions/MissionQueueWorker`, `Autonomy/AutonomyLevels` | `AutonomyLevelsTests`, `PresenceModeTests` | parziale | Sviluppo notturno e adattamento del carico non provati |
| R25-13 | Clienti da privilegiare per potenziale, margini, abbandono | §25 | nessuna | nessuno | mancante | Assente |
| R25-14 | Dati clienti separati, minimo privilegio, registro accessi | §25 | `Audit/AuditLedger` | `AuditLedgerTests` | parziale | Archivi per cliente non presenti |
| R25-15 | Primo avvio: intervista iniziale al proprietario | §25 | nessuna (grep «interview» = 0 file) | nessuno | mancante | Assente |
| R25-16 | Integrazione nel ramo principale solo con build, test e sicurezza superati | §25 | `scripts/verify.ps1`, `scripts/close-task.ps1` | `scripts/tests/*-selftest.ps1` | presente | Processo di sviluppo (non prodotto) |

## Gap per rischio (sicurezza e denaro prima)

Ordinati per rischio. Le proposte sono solo proposte: nessuna è stata aggiunta a `docs/ROADMAP.json`.

| # | Gap | Righe | Rischio | Task proposta |
|---|---|---|---|---|
| 1 | Contratto di autorizzazione incompleto (`allowed_amount`, `frequency`, `approval_mode`, rivalutazione subito prima della mutazione) | R17-11, R24-1 | sicurezza/denaro | SEC-AUTHCONTRACT1: allineare `PolicyEvaluationRequest` al contratto di §24 con test di rivalutazione finale |
| 2 | Nessun motore di pagamenti, rinnovi, liquidità né controllo dei saldi provider; ricavi/incassi non distinti | R06-1, R06-2, R06-8, R06-10, R06-11, R09-4 | denaro | ECON1: modello ricavi/rinnovi/pagamenti pendenti, previsione di liquidità, lettura saldo provider in sola lettura |
| 3 | Riserva «ultimo centesimo» non verificata come avviso e non come blocco; ripartizione del budget globale non implementata | R06-5, R06-6, R24-4 | denaro | ECON2: test su `EvaluateSpend` per la regola §24.1; ripartizione proposta dall'assistente |
| 4 | Procedura di incidente assente (revoca credenziali, raccolta prove, ripristino dopo verifica) | R17-5, R25-3 | sicurezza | SEC-INCIDENT1: runbook eseguibile con audit |
| 5 | Backup: nessuna rotazione giornaliera/settimanale/mensile, una sola destinazione, nessun test periodico di ripristino | R15-3, R15-4, R15-5 | sicurezza dei dati | BACKUP2: rotazione GFS, seconda destinazione, verifica periodica |
| 6 | Conflitto retention: il codice scade i dati, §24.2 chiede nessuna scadenza | R04-9, R17-8 | conformità | DEC-RETENTION1: decisione del proprietario, poi allineare `RetentionSettings` |
| 7 | Area credenziali/pagamenti dell'utente con autenticazione forte e conferma aggiuntiva | R17-10 | sicurezza | SEC-VAULTUI1 |
| 8 | Categorie «contratti», «produzione», «critico/non critico» non codificate nel catalogo permessi | R24-1, R24-2, R11-3 | sicurezza | POLICY-CATEGORIES1 |
| 9 | Invio commerciale verificato assente (per scelta); CRM a 5 stati su 9; consensi e antispam assenti | R08-2, R08-4, R08-7, R08-8 | legale/reputazione | COMM2: stati mancanti e consensi; invio solo dietro approvazione e prova di esito |
| 10 | KPI e baseline per progetto assenti | R05-2 | misurazione | KPI1 |
| 11 | Comandi offline: rifiutati e rinviati | R20-6 | affidabilità | OFFLINE1 |
| 12 | Contraddizioni di memoria, grafo con nodi decisione/file, log di memoria correggibile | R04-4, R04-6, R04-7 | qualità | MEM2 |
| 13 | Aggiornamenti: rollback post-installazione e installatore (TASK-033) | R16-1, R16-2 | sicurezza/affidabilità | già in roadmap: TASK-033 |
| 14 | Funzioni assenti lato clienti e contenuti: assistenza/SLA, attivazione, dismissioni, contenuti, diritti, interviste di primo avvio | R10-1…R10-3, R25-6…R25-15 | funzionale | Backlog di fase 11; da pianificare dopo ECON1 |
| 15 | Roadmap in ritardo sul codice (ricerca TASK-026/027) | R21-3 | tracciamento | Realineare `docs/ROADMAP.json` (coordinatore, non qui) |

## Limiti di questa matrice

- Ispezione statica: nomi di classi e file verificati dall'elenco di `src/` e `tests/`; i metodi di test non sono stati elencati uno per uno.
- Nessun test eseguito, nessun host avviato: nessuna riga è «verified».
- Le righe «non verificabile» richiedono lettura del codice o prova runtime prima di diventare presente/parziale.
- Alcune celle «da verificare» (es. confidenza per record di memoria) indicano un controllo mirato a livello di campo non ancora fatto.
