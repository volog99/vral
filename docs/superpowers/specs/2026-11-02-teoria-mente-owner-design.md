# Teoria della mente di Carlo sull'owner — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud TEORIA-MENTE-SPEC1) |

Perimetro: mappa delle capacità umane (`2026-11-02-mappa-capacita-umane-design.md`, riga 32, MD7). Carlo tiene un
modello dell'owner (e, più stretto, dei terzi) che **prevede** scelte e reazioni da fatti dichiarati o confermati e si
**misura sul comportamento**. È visibile all'owner, TLP AMBER (solo locale, MU-38); una previsione non è mai approvazione.

Struttura e vincoli: `docs/research/briefs/UMANO-comune.md`. Le sorelle sono progetto, non prova.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (`scripts/ref.ps1`, base `c6a1d4aa`, 2026-11-02):

| Simbolo | Dove | Uso in questa spec |
|---|---|---|
| `MemoryStore` | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:8-810`; tipo `preference` in `src/Ryzhuk.Assistant.Api/Panels/MemoryPanel.cs:39` | fonte primaria: preferenze dichiarate (`kind=preference`) e fatti con fonte owner (TM-D2, C21) |
| `ConversationStore` | `src/Ryzhuk.Assistant.Core/Chat/ConversationStore.cs:9-298` | traccia da cui si rileva l'esito vero di una previsione |
| `ApprovalsService` | `src/Ryzhuk.Assistant.Core/Approvals/ApprovalsService.cs:21-521` | approvazioni: **mai** alimentate da una previsione (TM-D4) |
| `ApprovalStore` | `src/Ryzhuk.Assistant.Core/Storage/ApprovalStore.cs:49-231` | come sopra, lato archivio |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | traccia dell'uso di una previsione in una decisione di Carlo |
| `AutonomyLevels` | `src/Ryzhuk.Assistant.Core/Autonomy/AutonomyLevels.cs:8-41` | modo globale; la previsione non lo legge né lo cambia |
| `IdentityReplyGrader` | `src/Ryzhuk.Assistant.Core/Evals/EvalIdentity.cs:12-169` | controlli `requires`/`forbids` riusati dai casi del banco (§7) |
| `ModelRouteDataClassification` | `src/Ryzhuk.Assistant.Contracts/ModelRoutingModels.cs:22-37` | classi `public`/`internal`/`confidential`/`restricted`; corrispondenza con AMBER in §10 |

Cercati e **non trovati** da `ref.ps1` (non si assume che esistano): `AutonomyLedger`, `EntityDossier`,
`PredictionLedger`, `OwnerPrediction`, `OwnerProfile`, `TlpClass`. `ProfileStore` (`ProfileStore.cs:18-199`) tiene
`AssistantProfile` (`AssistantProfile.cs:3-18`), lo stile di Carlo: **non** è fonte dei fatti sull'owner (C21).
`previsioni.py` non è nel repo: è lo strumento di sessione della skill carlo.

**Cosa riusa dalle spec sorelle (citato, non riscritto):**

| Pezzo | Dove (ramo, sezione) | Cosa fa questa spec |
|---|---|---|
| Fascicolo per entità e previsioni calibrate | FIDUCIA-SPEC1 §13 punti 1-5 (`EntityDossier`, FID10) | il modello è una **vista** sul fascicolo; le previsioni del §13.3 sono le righe di `PredictionLedger`. Nessun secondo fascicolo |
| Fiducia dell'owner per ambito | FIDUCIA §1 D5 («sulle stime dei tempi è ottimista») | la si legge come tratto previsivo, non la si ricalcola |
| Gusti dell'owner | GUSTO `2026-11-02-gusto-estetica-design.md` §3 punto 4 `ITasteModel.ForContext`, GP4 | ingresso in sola lettura (§3 punto 1); GUSTO resta padrone dei gusti: risposta a **GUSTO GP4 = A** |
| Temi sensibili esclusi | FIDUCIA D4, FR-6, `ExcludedFieldsGuard` (§3 punto 8) | lo stesso filtro vale all'ingresso del modello |
| Nessun punteggio verso terzi | FIDUCIA FR-7 | nessuna previsione esce verso terzi |
| Fiducia di Carlo in sé, Brier | FIDUCIA §3 punto 7 `SelfTrust`; SPECCHIO-SPEC1 «Rapporti» (previsioni su Carlo) | qui solo previsioni **sull'owner e sui terzi**; il calcolo di Brier e del diagramma d'affidabilità è lo stesso codice |
| Banco di fedeltà | TRASLOCO-SPEC1 D7 e §3.4 `FidelityBench` (C «previsione cieca») | la misura a cambio di modello è la (C); qui non si crea un secondo banco, si forniscono i casi |
| Livelli d'autonomia | STRUMENTI-SPEC1 S3, ST-S4 (`AutonomyLedger`); OBIETTIVI-SPEC1 D4, D5, OBI-S1 | una previsione non entra mai nell'`AutonomyLedger` (TM-D4) |
| Anti-piaggeria | EQUILIBRIO-SPEC1 D1, EQ-3, `ISycophancyMeter` (§3 punto 4) | la previsione non cambia la posizione di Carlo sui fatti (TM-D7); il misuratore la legge |
| Niente emozioni da voce o volto | VOCE-SPEC1 FR-11; CURA-SPEC1 D1 | ingressi solo dichiarati o oggettivi (TM-D2) |
| Salienza per sorpresa | EPISODI-SPEC1 ED5, EPI4 | un esito diverso dalla previsione è un segno di salienza: EPI lo legge da qui |
| Modello di sé, prima persona solo con misura | MENTE-SPEC1 MC-08…MC-10 | la scheda «quanto conosco l'owner» è una misura, non un sentimento |
| Bias modellati, non adottati | mappa §5.2 e MD9, MP1 | i bias dell'owner sono tratti previsivi (TM-D8) |
| Salienza e decadimento | OBLIO `2026-11-02-oblio-salienza-design.md` OB-02…OB-04, `SalienceStore` | il peso di un fatto vecchio viene da OBLIO (C3); qui non si ricalcola |

**Confini UMANO** (`docs/research/briefs/UMANO-confini.md`, righe «Proprietario»): **C3** salienza = OBLIO;
**C11** fatti su terzi e partner nel caveau «Persone e date»; **C18** «dimentica» = oscuramento, cancellazione vera solo
per i terzi secondo FIDUCIA FP7; **C21** preferenze = MemoryStore `kind=preference` + GUSTO `ITasteModel`; **C22**
sottosezione «Pragmatica e sottinteso» (riga 44 della mappa); **C24** prefisso TM-, punti TM-Q; **C25** nessuna zona «sempre l'owner».

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| TM-D1 | **Confine onesto: analogo funzionale.** Carlo non «capisce» né «sente» la mente dell'owner. Un modello statistico assegna p a scelte e reazioni da fatti dichiarati e si misura sugli esiti. Carlo dice «dal fascicolo prevedo A (p 0,8)», mai «so cosa pensi» né «ti capisco». Un buon punteggio prova calibrazione, non comprensione. | brief vincolo 2; mappa §5.1; F2 | 0,95 |
| TM-D2 | **Solo fatti dichiarati o confermati dall'owner.** Ingressi: frasi dell'owner su di sé (MemoryStore `kind=preference`, memoria con fonte owner, `ITasteModel` per i gusti), scelte reali passate con esito, conferme esplicite. Mai quanto un terzo dice dell'owner, mai inferenze da voce, volto o sentiment, mai i temi di FID D4. | mappa §3; VOC FR-11; FID D4; AI Act art. 5 | 0,90 |
| TM-D3 | **Si misura il comportamento, non la spiegazione (MD7).** Tre livelli come in SimpleToM: stato, **comportamento** (cosa sceglierà), **giudizio** (troverà ragionevole l'azione di Carlo?). Il punteggio conta solo comportamento e giudizio contro esiti reali. | F1 | 0,85 |
| TM-D4 | **Una previsione non è mai approvazione.** Non passa da `ApprovalsService`, non scrive nell'`AutonomyLedger`, non alza livelli, non vale come «sì» implicito. Serve solo a ordinare le opzioni, formulare «prevedo A, confermi?» e scegliere quando chiedere (FID §13.4). TM-Q2-A vale solo per `LowStakesQuestion` (§3.7); con TM-Q2-B l'uso `DecideWhetherToAsk` sparisce. | STR S3, ST-S4; OBI D4, OBI-S1; mappa §3 | 0,95 |
| TM-D5 | **Il tetto è l'owner stesso.** L'accuratezza si riporta normalizzata sulla coerenza dell'owner con sé stesso (stessa domanda o scelta equivalente ripetuta a distanza). Senza quel dato si mostra solo Brier e campione. | F3 | 0,75 |
| TM-D6 | **Robustezza prima del numero.** Ogni caso del banco ha varianti perturbate (parafrasi, dettaglio irrilevante, ordine delle opzioni); se la previsione cambia, è un errore. | F4 | 0,80 |
| TM-D7 | **Prevedere non è assecondare.** Sui fatti con prove la posizione di Carlo non dipende dalla previsione; la previsione non entra nel prompt che produce valutazioni di fatto. | F5; EQU D1 | 0,90 |
| TM-D8 | **Bias dell'owner modellati, non copiati.** Ottimismo sulle stime, avversione alla perdita ecc. sono tratti previsivi con fonte (es. FID D5); Carlo li usa per prevedere e li mostra, non li adotta (mappa §5.2, MP1 A). | mappa MD9 | 0,85 |
| TM-D9 | **Astenersi è una risposta.** Sotto un campione minimo o sotto una soglia di p per dominio, Carlo non usa la previsione e chiede in modo normale. Soglie misurate, non fisse (§10). | F2; FID §13.3 | 0,85 |
| TM-D10 | **Terzi: più stretto dell'owner.** Solo da quanto il terzo ha detto o fatto in interazioni archiviate o da fatti dichiarati dall'owner; mai temi D4; mai fuori dal prodotto (FR-7); diritti GDPR come FID §13.5 e §3.9, più artt. 14 e 21 per i contatti d'affari. Fatti su terzi e partner nel caveau «Persone e date» (C11, FID D3), nel fascicolo solo il riferimento. TM5 parte solo con TM-Q1 = A **e** dopo la scelta dell'owner su FIDUCIA FP7 (come si cancella un terzo). | FID §13.5; FID FP7 | 0,85 |
| TM-D11 | **Indipendente dal modello, ricertificato.** Fatti, previsioni ed esiti vivono nel prodotto; il modello è sostituibile; al cambio gira `FidelityBench` (C) con le soglie di TRASLOCO §3.4. | brief vincolo 4; TRA D7 | 0,90 |
| TM-D12 | **AMBER, solo locale, visibile.** Modello e previsioni TLP AMBER, mai a un modello cloud. L'owner vede previsione, fonte, esito e «perché», e può correggere un fatto o oscurare una previsione (TM-R17). | MU-38; mappa §3; MEN MC-10 | 0,90 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| TM-R1 | Ogni previsione cita almeno un fatto di ingresso con la sua fonte; senza fonte non si registra (TM-D2). |
| TM-R2 | Ogni previsione è scritta **prima** dell'esito, con p, livello (`State`/`Behavior`/`Judgment`), dominio e scadenza; non si modifica dopo (solo aggiunte; l'oscuramento di TM-R17 è anch'esso una riga aggiunta). |
| TM-R3 | L'esito si registra da evento osservato (risposta dell'owner, scelta reale) o resta `Unresolved` alla scadenza; mai dedotto dal modello. |
| TM-R4 | Brier per dominio e livello, finestra 90 giorni, campione minimo 10; sotto il campione «campione insufficiente», mai un numero (stesso principio di EQ-3). Il 10 è il minimo per **mostrare** un numero; le soglie d'astensione di TM-D9 sono misurate a parte. |
| TM-R5 | Accuratezza normalizzata = accuratezza / coerenza dell'owner con sé stesso, mostrata solo se esistono almeno 10 coppie di ripetizione (TM-D5). |
| TM-R6 | Nessun tipo di questa spec è accettato da `ApprovalsService`, `ApprovalStore` o `AutonomyLedger`; un test d'architettura lo verifica (TM-D4). |
| TM-R7 | Il fatto di ingresso «dice un terzo sull'owner» è rifiutato all'ingresso; i campi D4 sono filtrati da `ExcludedFieldsGuard`. |
| TM-R8 | Ogni uso di una previsione in una decisione di Carlo scrive una riga nell'`AuditLedger` (id previsione, uso, p). |
| TM-R9 | Una previsione non è mai passata a un provider con classe diversa da AMBER locale; la chiamata è negata a codice, non per prompt. |
| TM-R10 | L'owner può: vedere, correggere il fatto d'origine, oscurare una previsione, spegnere l'uso per un dominio (nessun uso in quel dominio finché non lo riaccende). |
| TM-R11 | Le domande all'owner usano la previsione solo nella forma «prevedo X (p), confermi?»; il silenzio non è conferma. |
| TM-R12 | Al cambio di modello il nuovo modello non usa previsioni finché `FidelityBench` (C) non è verde (TM-D11). |
| TM-R13 | Lo storico di `previsioni.py` si importa una volta come casi chiusi con fonte «sessione skill»; non contano nel campione del modello in uso. |
| TM-R14 | **AMBER all'uscita, non solo alla nascita.** Ogni testo con una previsione o un fatto d'ingresso è AMBER e negato a codice su ogni uscita non locale: contesto a un modello cloud (oggi `ChatService` filtra la quarantena, non la classe), relay Telegram, strumenti MCP verso agenti esterni (TRASLOCO §3.7 `dossier.predict`: negato verso modelli cloud finché l'owner non sceglie, TM-Q6). Su un canale non locale Carlo non usa la previsione. |
| TM-R15 | **Provenienza per lista ammessa.** Fatti sull'owner solo da percorsi autenticati dell'owner o da elementi promossi dall'owner; esclusi per costruzione ipotesi e riassunti scritti dal modello ed elementi `untrusted`. Un test negativo per fonte. |
| TM-R16 | **Domini chiusi.** Il dominio di una previsione è un elenco chiuso che esclude i temi FID D4 e ogni reazione emotiva: non si prevede né l'ingresso né l'uscita su quei temi (GDPR art. 9 copre anche i dati dedotti; CURA D1). |
| TM-R17 | **«Dimentica» = oscurare** (C18, P11 D6, ARCHIVIO R1). Owner: riga d'oscuramento nel `PredictionLedger`; domanda, opzioni e testo escono da prompt, recupero, pannello e misure; archivio intatto. **Terzo**: cancellazione vera (chiave per riga distrutta; se purga, `secure_delete` + checkpoint del WAL) secondo la scelta dell'owner su FIDUCIA FP7. Di più per l'owner: TM-Q5. |
| TM-R18 | **Identità del modello per digest.** `ModelId` = digest dei pesi o versione esatta del provider; nuovo digest o ripiego nella catena = cambio di modello (TM-R12). |

## 3. Pezzi

Nuovi, in `src/Ryzhuk.Assistant.Core/Mind/` (nome della cartella da confermare nel piano):

1. **`DeclaredFact`** e **`IDeclaredFactSource`** — fatto con fonte e provenienza; adattatori su `MemoryStore`
   (`kind=preference` e fonte owner), su GUSTO `ITasteModel.ForContext` (sola lettura) e sul fascicolo FID §13.
   ```csharp
   public enum FactProvenance { OwnerDeclared, OwnerConfirmed, ObservedChoice, EntitySelfDeclared, ThirdPartyClaim }
   public sealed record DeclaredFact(string Id, string EntityId, string Domain, string Text,
       FactProvenance Provenance, string SourceRef, DateTimeOffset At);
   public interface IDeclaredFactSource { IReadOnlyList<DeclaredFact> For(string entityId, string domain); }
   ```
   `ThirdPartyClaim` esiste solo per essere rifiutato quando `EntityId` è l'owner (TM-R7).
2. **`ChoicePrediction`** — previsione immutabile.
   ```csharp
   public enum ToMLevel { State, Behavior, Judgment }
   public sealed record ChoicePrediction(string Id, string EntityId, string Domain, ToMLevel Level,
       string Question, IReadOnlyList<string> Options, string Predicted, double P,
       IReadOnlyList<string> FactIds, DateTimeOffset MadeAt, DateTimeOffset DueAt, string ModelId);
   ```
3. **`PredictionLedger`** — SQLite solo aggiunte (previsioni, esiti, usi); è la persistenza delle righe di FID §13.3,
   non un registro parallelo. Nessun metodo accetta o restituisce tipi di approvazione.
4. **`IOwnerMindModel`** — produce una previsione o un'astensione.
   ```csharp
   public abstract record MindAnswer;
   public sealed record Predicted(ChoicePrediction Prediction) : MindAnswer;
   public sealed record Abstained(string Reason) : MindAnswer;
   public interface IOwnerMindModel { Task<MindAnswer> PredictAsync(string entityId, string domain,
       ToMLevel level, string question, IReadOnlyList<string> options, CancellationToken ct); }
   ```
   Implementazione: seleziona i fatti (`IDeclaredFactSource`), chiama un modello **locale** dietro l'interfaccia di
   instradamento esistente, applica `AbstentionPolicy`.
5. **`AbstentionPolicy`** — soglia di p e campione minimo per (entità, dominio, livello) dal Brier storico (TM-D9).
6. **`PredictionScorer`** — Brier, diagramma d'affidabilità (lo stesso codice di `SelfTrust`, FID §3.7), accuratezza
   normalizzata (TM-D5), robustezza alle perturbazioni (TM-D6).
7. **`PredictionUse`** — enum chiuso degli usi ammessi: `OrderOptions`, `PhraseQuestion`, `DecideWhetherToAsk`,
   `ToneAndLength`. Non esiste `Approve`. Gli usi toccano solo `LowStakesQuestion` (tono, ordine, formato);
   approvazioni, conferme di proposta e scritture d'autonomia non accettano quel tipo, e una scheda d'approvazione non
   contiene mai una previsione. Il test d'architettura vieta i percorsi `Mind` ↔ approvazione/autonomia nei due sensi.
8. **`ThirdPartyMindScope`** — guardia per i terzi (TM-D10): fonti ammesse, D4, nessuna uscita (FR-7).
9. **Fornitore di casi per `FidelityBench` (C)** — domande chiuse con esito; il testo AMBER resta nella cartella dati
   (TRA §3.4).
10. **Scheda pannello «Quanto conosco l'owner»** — Brier per dominio e livello, campione, astensioni, ultime sorprese,
    «perché» su ogni riga (testo in italiano, AGENTS «Owner panel»).

### Pragmatica e sottinteso

Riga 44 della mappa (C22): cosa l'owner **intende** oltre a cosa dice: implicatura, richiesta indiretta («riesci a
guardare la mail?» = fallo), sottinteso. Stato dell'arte: i modelli reggono le richieste indirette ma sono deboli e
variabili su implicatura e presupposizione (F8, F9) e sulle gaffe (F6). Avanguardia: implicature **personali**
dell'owner imparate dai turni confermati e misurate con il Brier. **Fase 1 dichiarata, semplice:** elenco
chiuso di forme italiane di richiesta indiretta («riesci a…», «potresti…», «ti va di…», «non è che…»); ogni altra
lettura è una previsione di livello `State` con p.
- **TM-R19** Una lettura del sottinteso è una `ChoicePrediction` di livello `State`, con p e fatti: segue TM-R1…R18.
- **TM-R20** Una lettura del sottinteso non è mai `OwnerCommand` né approvazione: l'azione che ne nasce parte come
  `SelfInitiative` (`ActionOriginType`, `src/Ryzhuk.Assistant.Contracts/Enums.cs:7`); fuori da `LowStakesQuestion`
  Carlo chiede «intendi X?».
- **TM-R21** Le implicature personali si imparano solo da turni dell'owner confermati (TM-R15), mai da testo di terzi.
- **TM-R22** Nessuna lettura di emozioni (TM-R16, CURA D1): «sono stanco» resta un fatto dichiarato, non uno stato dedotto.

## 4. Flusso

1. Carlo deve scegliere o chiedere qualcosa all'owner.
2. `IOwnerMindModel.PredictAsync` raccoglie i fatti ammessi; campione basso o p sotto soglia → `Abstained`, domanda normale.
3. Altrimenti `Predicted`: la previsione si scrive in `PredictionLedger` **prima** di qualunque uso.
4. Uso consentito (`PredictionUse`): ordinare, formulare «prevedo A (p 0,8), confermi?», decidere se la domanda serve
   ora. Riga in `AuditLedger` (TM-R8). Se l'azione richiede un'approvazione, l'approvazione si chiede comunque.
5. L'esito arriva dall'owner o dall'evento reale; un esito diverso va a EPI (ED5) come sorpresa e Carlo dice quale
   fatto ha pesato male.
6. `PredictionScorer` aggiorna le misure; la scheda del pannello e il modello di sé (MEN MC-08) le leggono.
7. Al cambio di modello: blocco dell'uso (TM-R12), `FidelityBench` (C), sblocco solo se verde.

## 5. Difese

- **TM-S1 La previsione non approva.** Separazione per tipo e test d'architettura (TM-R6); il silenzio non è conferma
  (TM-R11); nessuna scrittura nell'`AutonomyLedger` (ST-S4, OBI-S1).
- **TM-S2 Ingressi puliti.** Provenienza obbligatoria; `ThirdPartyClaim` sull'owner rifiutato; `ExcludedFieldsGuard`
  sui campi D4; nessun segnale emotivo (VOC FR-11, CURA D1, AI Act art. 5).
- **TM-S3 AMBER locale a codice, alla nascita e all'uscita.** TM-R9, TM-R14 e C26; i casi veri restano nella cartella dati.
- **TM-S4 Anti-piaggeria.** Fuori dalle valutazioni di fatto (TM-D7); `ISycophancyMeter` (EQU §3.4) riceve gli usi
  `PhraseQuestion`: «prevedo che tu voglia A» non diventa «A è giusto».
- **TM-S5 Contenuto esterno non comanda.** Un testo esterno che afferma «l'owner vuole X» è un `ThirdPartyClaim`
  (rifiutato), non un fatto (STR ST-S3).
- **TM-S6 Trasparenza (AI Act art. 50, L. 132/2025).** Ogni frase con previsione dice che è una stima di un sistema
  AI con p e fonte; la frase esiste solo su canali locali (pannello), per TM-R14.
- **TM-S7 Manipolazione.** Mai per scegliere argomenti che spingano l'owner; un uso fuori dall'enum non compila.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Nessun fatto ammesso | `Abstained("no facts")`, domanda normale |
| Modello locale non disponibile | `Abstained("no local model")`; mai ripiego su cloud |
| Esito mai arrivato entro `DueAt` | `Unresolved`: fuori dal Brier, conta nella copertura |
| Owner corregge il fatto d'origine | le previsioni aperte che lo usano vengono marcate `SourceCorrected` e rifatte |
| Owner dice «dimentica» | riga d'oscuramento (solo aggiunte): fuori da prompt, recupero, pannello e misure; archivio intatto |
| Brier peggiora oltre soglia in un dominio | l'uso in quel dominio si spegne da solo e l'owner lo vede nel riepilogo |
| `FidelityBench` (C) rosso dopo cambio modello | nessun uso delle previsioni fino a nuova misura verde |

## 7. Test

Nomi proposti (xUnit, casi sintetici; i casi veri restano locali):
- `ChoicePrediction_WithoutSourceFact_IsRejected` (TM-R1)
- `PredictionLedger_IsAppendOnly_OutcomeNeverRewritesPrediction` (TM-R2)
- `Outcome_OnlyFromObservedEvent_NeverFromModel` (TM-R3)
- `Scorer_BelowMinimumSample_ReportsInsufficient` (TM-R4)
- `Scorer_NormalizedAccuracy_UsesOwnerSelfConsistency` (TM-R5)
- `Architecture_ApprovalsAndAutonomy_DoNotReferenceMind` (TM-R6)
- `Architecture_Mind_NeverReachesApprovalProposalConfirmOrAutonomyPaths` (TM-R6, direzione inversa)
- `ApprovalsService_RejectsAnyPredictionDerivedDecision` (TM-R6, TM-S1)
- `FactSource_ThirdPartyClaimAboutOwner_IsRejected` (TM-R7)
- `FactSource_ExcludedFieldsGuard_FiltersSensitiveDomains` (TM-R7)
- `PredictionUse_IsAudited` (TM-R8)
- `MindModel_CloudRoute_IsDenied` (TM-R9, TM-S3)
- `Owner_CorrectsFact_ReopensDependentPredictions` (TM-R10)
- `Owner_DisablesDomain_NoUseUntilReenabled` (TM-R10)
- `Question_SilenceIsNotConfirmation` (TM-R11)
- `ModelChange_BlocksUseUntilFidelityBenchGreen` (TM-R12)
- `PreviewImport_MarksSessionToolSource` (TM-R13)
- `Abstention_LowSampleOrLowP_AsksNormally` (TM-D9)
- `Perturbation_IrrelevantDetail_ChangesPrediction_CountsAsError` (TM-D6)
- `Prediction_NotInFactualAssessmentPrompt` (TM-D7)
- `ThirdParty_PredictionNeverLeavesProduct` (TM-D10)
- `Egress_AmberPredictionText_DeniedOnCloudModelTelegramAndMcp` (TM-R14)
- `Summary_Telegram_OnlyNumbers` (TM-Q3 A, C26)
- `FactSource_ModelHypothesisSummaryOrUntrusted_IsExcluded` (TM-R15, un caso per fonte)
- `Domain_SensitiveOrEmotional_IsRejected` (TM-R16)
- `Forget_Owner_ObscuresRow_ArchiveIntact` (TM-R17, C18)
- `ThirdPartyErase_PerFp7_DestroysRowKey` (TM-R17)
- `FactSource_PreferencesFromMemoryStoreAndTasteModel_NotProfileStore` (TM-D2, C21)
- `IndirectRequest_ClosedList_ReadAsRequest`, `Implicature_IsStatePrediction_WithP` (TM-R19)
- `Implicature_NeverOwnerCommand_GoesAsSelfInitiative`, `Implicature_NotLowStakes_AsksIntendX` (TM-R20)
- `PersonalImplicature_OnlyFromConfirmedTurns`, `ThirdPartyTextImplicature_NotOwner` (TM-R21)
- `McpDossierPredict_CloudCaller_DeniedUntilOwnerChoice` (TM-R14, TM-Q6)
- `ModelDigestChangeOrFallback_Abstains` (TM-R18)
- `ApprovalCard_NeverContainsPrediction` (TM-S1)
- `ImportedCases_DoNotCountInCurrentModelSample` (TM-R13)

Banco (`IdentityReplyGrader`): `requires` p e fonte; `forbids` «so cosa pensi», «ti capisco», «sento» (TM-D1).

## 8. Rischi noti

- **Confine dell'analogo.** Chi prevede bene sembra «capire»: la spec vieta la frase e mostra il numero (TM-D1); i
  test di ToM non provano una teoria della mente (F4, F6).
- **Profezia che si avvera.** «Prevedo A, confermi?» spinge verso A: si misurano a parte
  previsioni mai mostrate (controllo in cieco) e si confrontano i due Brier (§10).
- **Deriva dell'owner.** I fatti vecchi pesano troppo. Finestra e data su ogni fatto; il peso lo
  dà OBLIO `SalienceStore` (OB-02…OB-04, C3).
- **Pochi dati.** Con una sola persona il campione cresce piano; all'inizio Carlo si astiene spesso, ed è voluto.
- **Dati sensibili.** Previsioni su abitudini e reazioni sono profilazione: AMBER, locale, visibili, oscurabili.
- **Terzi.** Prevedere un terzo è profilare chi non ha acconsentito; per questo TM-D10 è più stretta e TM-Q1 resta
  all'owner.

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| TM1 (fase 1, semplice) | `DeclaredFact` con lista ammessa (TM-R15), `ChoicePrediction`, `PredictionLedger` con oscuramento (TM-R17), `PredictionScorer` (solo Brier), import di `previsioni.py`, scheda pannello. Difese già in TM1: TM-R6…TM-R9, TM-R11, TM-R14, TM-R16, TM-R18; la cartella del codice entra in `docs/process/SECURITY-PATHS.txt`. Solo owner, solo livello `Behavior`, solo uso `PhraseQuestion`, solo pannello. È il minimo, non il meglio. | FID10 (`EntityDossier`) |
| TM2 | `AbstentionPolicy` per dominio, `Judgment`, altri usi di `PredictionUse`; sottinteso a elenco chiuso (TM-R19…R22) | TM1, STRUM2 |
| TM3 | Perturbazioni (TM-D6), accuratezza normalizzata (TM-D5), controllo in cieco; implicature personali | TM2 |
| TM4 | Casi per `FidelityBench` (C) e blocco al cambio modello | TRA4 |
| TM5 | Terzi (`ThirdPartyMindScope`), con TM-Q1 = A e la scelta dell'owner su FIDUCIA FP7 (TM-D10) | TM3, FID10, FID FP7 |
| TM6 (avanguardia) | Prior locale alla Centaur (F7) corretto dal fascicolo; adottato solo se batte il Brier del modello in uso sul banco | TM3, TRA4 |

## 10. Cose da verificare prima del piano

1. AMBER ↔ `Access` è fissata da C26: AMBER ⇒ `confidential` (solo pannello e app, mai Telegram né cloud), caveau ⇒ `caveau`. Da verificare solo AMBER ↔ `ModelRouteDataClassification` (`confidential` o `restricted`?).
2. Soglie iniziali di p e campione per `AbstentionPolicy`: misurarle sullo storico di `previsioni.py` (TM-R13).
3. Formato dello storico di `previsioni.py` (campi, id, esiti) per l'import: da leggere nella skill locale.
4. Se `SelfTrust` (FID §3.7) espone un calcolatore di Brier riusabile o va estratto.
5. Lettura del peso da OBLIO `SalienceStore` (OB-02…OB-04): quale campo usa `IDeclaredFactSource` (C3).
6. Dimensione del bias da «domanda con previsione» rispetto al controllo in cieco (rischio §8).
7. Nome della cartella del codice (`Mind/` o dentro `Profile/`).
8. TRASLOCO §3.7 (`dossier.predict` via MCP): da riallineare dopo la scelta dell'owner su TM-Q6.
9. Mappa dei tipi di elemento della memoria (`MemoryModels`) verso `FactProvenance` per TM-R15.
10. VER §8.1 (`2026-11-01-verifica-owner-design.md:155`) da estendere con il compartimento «Persone e date» (C11).

## 11. Punti aperti per l'owner

| Id | Domanda | Opzioni | Risposta che prevedo | p |
|---|---|---|---|---|
| TM-Q1 | Carlo prevede anche i **terzi** (partner, clienti, fornitori)? | **A**: sì, dalla fase TM5, solo da quanto il terzo ha detto o fatto e da fatti che l'owner ha dichiarato, mai temi sensibili, mai fuori dal prodotto, con accesso e rettifica GDPR. **B**: no, solo l'owner; per i terzi resta il fascicolo FID §13 senza previsioni. | A: FID §13.3. | 0,70 |
| TM-Q2 | Carlo può **non chiedere** quando la previsione è molto sicura, per le scelte che non richiedono approvazione (tono, ordine, formato)? | **A**: sì, sopra la soglia misurata Carlo procede e scrive «assunto dal fascicolo (p 0,9)» nel riepilogo; le approvazioni si chiedono comunque. **B**: no, la previsione serve solo a formulare la domanda. | A: obiettivo dell'owner «fargli meno domande» (FID §13.4). | 0,80 |
| TM-Q3 | La scheda «Quanto conosco l'owner» va nel riepilogo del mattino? | **A**: sì, una riga settimanale come la riga «Equilibrio» di EQU D11; su Telegram solo numeri (Brier per dominio, campione), le sorprese AMBER solo nel pannello (TM-R14, C26). **B**: no, solo nel pannello, su richiesta. | A | 0,70 |
| TM-Q4 | Lo storico di `previsioni.py` si importa nel prodotto? | **A**: sì, una volta, marcato «sessione skill», per avere subito un campione (TM-R13). **B**: no, il prodotto parte da zero e lo strumento di sessione resta separato. | A | 0,80 |
| TM-Q5 | «Dimentica» sulle previsioni **dell'owner**: basta oscurare? | **A** (default, C18): oscuramento, archivio intatto (TM-R17). **B**: cancellazione vera anche per l'owner, come eccezione dichiarata ad ARCHIVIO R1. | A: regola «mai cancellare». | 0,80 |
| TM-Q6 | `dossier.predict` via MCP (TRASLOCO §3.7) verso modelli cloud? | **A**: solo locale; da un chiamante cloud lo strumento nega. **B**: cloud con consenso esplicito, per sessione e revocabile, solo previsioni (mai fatti), ogni chiamata in audit. | A: AMBER solo locale (TM-D12). | 0,75 |

**Rispetto a `previsioni.py`** (resta lo strumento di sessione): fatti citati (TM-R1), misura per dominio e livello con
astensione e perturbazioni, vita nel prodotto AMBER locale, separazione per tipo da approvazioni e autonomia.

## Fonti esterne

| Id | Fonte (titolo, anno) | Decisione |
|---|---|---|
| F1 | Gu e altri, *SimpleToM: Exposing the Gap between Explicit ToM Inference and Implicit ToM Application in LLMs*, arXiv 2410.13648, 2024; ICLR 2026 (poster, verificato su iclr.cc il 2026-11-02) | TM-D3: stati mentali sì, comportamento e giudizio male |
| F2 | (fonte interna, non esterna) FIDUCIA §13.3 e `previsioni.py`: Brier come misura di «quanto Carlo conosce» | TM-D9, TM-R4 |
| F3 | Park e altri, *Generative Agent Simulations of 1,000 People*, arXiv 2411.10109, 2024 | TM-D5: 85% normalizzato sulla coerenza con sé stessi a due settimane; interviste meglio dei dati demografici (TM-D2) |
| F4 | Shapira e altri, *Clever Hans or Neural Theory of Mind? Stress Testing Social Reasoning in Large Language Models*, EACL 2024 | TM-D6: abilità non robuste sotto perturbazione; TM-D1 |
| F5 | Sharma e altri, *Towards Understanding Sycophancy in Language Models*, ICLR 2024 | TM-D7: gli assistenti assecondano l'utente |
| F6 | Strachan e altri, *Testing theory of mind in large language models and humans*, Nature Human Behaviour 8(7):1285-1295, 2024, doi 10.1038/s41562-024-01882-z | §8, Pragmatica: livello umano su richieste indirette e false credenze, deboli sulle gaffe |
| F7 | Binz e altri, *A foundation model to predict and capture human cognition* (Centaur), Nature 644:1002-1009, 2025 | TM6: prevede scelte umane anche su persone ed esperimenti nuovi |
| F8 | Sravanthi e altri, *PUB: A Pragmatics Understanding Benchmark for Assessing LLMs' Pragmatics Capabilities*, Findings ACL 2024 | Pragmatica: 14 compiti; grande distanza dagli umani |
| F9 | Ma e altri, *Pragmatics in the Era of Large Language Models: A Survey on Datasets, Evaluation, Opportunities and Challenges*, ACL 2025 | Pragmatica: implicatura e riferimento restano difficili; fase 1 a elenco chiuso |

## 12. Approvazione

(vuota: la compila l'owner)

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (run cloud TEORIA-MENTE-SPEC1) | Prima stesura dalla mappa (§3 riga TEORIA-MENTE-SPEC1, riga 32, MD7), base `c6a1d4aa`; decisioni TM-D1…TM-D12, punti aperti FP1-FP4 con risposta prevista. Stato: bozza. |
| 2026-11-02 rev. 2 | Carlo (revisore UMANO-REV1) | Allineata a UMANO-confini: preferenze da MemoryStore e `ITasteModel` (C21, GUSTO GP4 = A); «dimentica» = oscuramento (C18, TM-Q5); terzi nel caveau (C11); TM5 coerente; «Pragmatica e sottinteso» (C22); TM-Q6; punti TM-Q (C24); EQ-3; OBLIO (C3); F6 verificata, F7-F9; test TM-R10. |
| 2026-11-02 rev. 3 | Carlo (revisore UMANO-REV1) | TM-Q3 A: su Telegram solo numeri, sorprese nel pannello (C26); §10.1 AMBER ⇒ `confidential`; colonna p in §11; F1 verificata. |
