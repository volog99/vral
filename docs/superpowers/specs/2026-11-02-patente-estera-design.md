# PATENTE-ESTERA — conversione di una patente extra-UE (art. 135 CdS) e scadenze collegate

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud PATENTE-ESTERA-SPEC1) |

Nessun codice nuovo. Questa spec dà a Carlo un **modulo spento di default** (OD4) che, solo se l'owner lo attiva:
- dice se una patente rilasciata da uno Stato fuori dall'UE e dal SEE si può convertire senza esame, leggendo
  l'accordo di reciprocità dal corpus DOM (L3) con la sua data di validità, mai a memoria;
- tiene il **termine per guidare in Italia con la patente estera** dopo l'iscrizione anagrafica (art. 135 CdS) e il
  termine per chiedere la conversione, come scadenze nell'unico registro (`DeadlineRegister`, L5);
- prepara l'elenco dei documenti e dei passi (visita medica, modulo, pagamento), senza mai presentare nulla da solo.
Con il modulo spento resta solo lo scadenziario generico di RIC (patente, CQC, visita medica). «Rev 1.7» = decisioni del
coordinatore 2026-11-03 sui confini (righe L1-L39), citate con il numero di riga.

## Rapporti con codice e spec esistenti

Codice (`scripts/ref.ps1`, base f6981e95): nessun modulo di patente estera, nessun corpus e nessun interruttore di
modulo. `IDomainCorpus`, `DeadlineRegister`, `ModuleCatalog`, `FeatureFlag`: `ref: no symbol matches`.

| Pezzo esistente | Dove | Uso qui |
|---|---|---|
| `CapabilityCatalog.CreateDefaults` | `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityCatalog.cs:3-25` | Modello dei descrittori con rischio e approvazione; PAT non aggiunge capacità: non agisce verso l'esterno. |
| `CapabilityRegistry` | `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityRegistry.cs:3-12` | Registro per id; non è un interruttore di modulo: l'interruttore è L38 (`IModuleSwitch`, rev 1.7 riga 12, §10.1). |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | Le risposte «da verificare» lasciano una riga (id e hash, mai il testo); attivazione e disattivazione sono l'evento d'audit L38. |
| `GoalService` | `src/Ryzhuk.Assistant.Core/Goals/GoalService.cs:6-505` | Il termine di conversione diventa proposta d'obiettivo tramite RIC (`DeadlineGoalProposer`), non qui. |
| `MorningSummaryService` | `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344` | La riga di scadenza esce nella sezione «Ricorrenze» di RIC; PAT non aggiunge sezioni. |

Righe dei confini (`LACUNE-confini.md`): PAT **non possiede** righe; legge:
- **L3** (DOM `IDomainCorpus`): «Ogni voce: fonte, `valid_from`/`valid_to`, giurisdizione, data di verifica. Nessun
  valore nel codice. Voce scaduta o mancante ⇒ «da verificare», mai una risposta sicura.» PAT chiama
  `IDomainCorpus.Get(key, jurisdiction, on)` e legge `DomainLookup.Status` (`Found`/`Expired`/`Missing`); le chiavi
  sono proposte a DOM in §10.2, non definite qui. La giurisdizione la sceglie la `CompetenceRule` della voce; il
  contesto dà solo il territorio del fatto (rev 1.7 riga 5).
- **L5** (RIC `DeadlineRegister`, «unico archivio»): «Le scadenze estere seguono la regola dello Stato emittente (L3)
  calcolata da CAL (L4).» PAT scrive ancore `DateAnchor` di `Kind` `personal_deadline` con `Rule` `Once(DateOnly)`
  (RIC §3) e non tiene un calendario proprio.
- **L17** (compartimento Documenti del caveau): «DOC, FRO, SOG e PAT (queste due spente di default, OD4) scrivono lì;
  le scadenze seguono L5.» Patente estera, data di iscrizione anagrafica e ricevute stanno lì (C11). Cittadinanza e residenza dell'owner: un solo
  record in L17, letto da SOG, PAT e FRO (rev 1.7 riga 3).
- **L28**: «OD4 SOG e PAT»: decisa, si applica e non torna in §11.
- **L38** di VER (rev 1.7 righe 12 e 19): interruttore unico dei moduli OD4, `IModuleSwitch.IsEnabled(ModuleId)`; PAT non ne ha uno proprio.
- Lette di passaggio: **L1** `IDrivingState.AllowsChannel` per i messaggi in marcia (avvisi brevi: finché `AllowsChannel` è falso; proposte e dialoghi: sosta confermata, GUI-D7); **L24** Kind esistenti
  `EarlyWarning` e `Question` con `AccessClass`; **L31** `ITripContext` non dà la giurisdizione di PAT (PAT-D4).

Sorelle (progetto, non prova): DOM (`origin/task/CONOSCENZA-DOMINIO-SPEC1`) DOM-D1 voce versionata, DOM-D2
freschezza doppia, DOM-D3 `CompetenceRule` (`IssuingState`), DOM-D7 nessun valore legale dal modello; RIC
(`2026-11-02-ricorrenze-design.md`) §3 `DateAnchor`, RI-5 proposta una volta per chiave; TAC
(`origin/task/TACHIGRAFO-56-SPEC1`) TAC-S3 carta solo nel caveau e §10 punto 9 (estendere VER §8.1 con il
compartimento «Documenti»); SOG (ondata 3, non ancora sul remoto) possiede il grafo permesso-residenza-patente:
PAT ne è un nodo, non lo ridefinisce. La CQC resta di RIC e TAC: PAT non la converte (§10.5).

## 1. Decisioni

| ID | Decisione | Fonte / perché |
|---|---|---|
| PAT-D1 | **Spenta di default, accesa solo dall'owner** (OD4). Spenta: nessuna analisi, nessun avviso, nessun termine art. 135; resta lo scadenziario generico di RIC. L'interruttore è `IModuleSwitch` di L38 (nessun `PatModuleSwitch` proprio, rev 1.7 riga 12) e lo cambia solo un comando dell'owner con `OwnerProof` (VER), mai il modello né un terzo. | OD4 (L28); rapporto LACUNE riga #10 («condizionale»). |
| PAT-D2 | **Accordo solo dal corpus, con validità.** «Convertibile senza esame» è vero solo se `Get` dà `Found` per l'accordo dello Stato emittente alla data della domanda. `Expired` o `Missing` ⇒ `ToVerify`: «accordo non trovato: da verificare alla Motorizzazione», mai una conversione inventata e mai «serve l'esame» (l'assenza della voce non prova che l'accordo manchi). `ExamNeeded` solo da una voce `Found` che esclude lo Stato o la categoria. | Circolari MIT prot. 9671 del 31/3/2026 (Sri Lanka) e prot. 11782 del 16/4/2026 (Algeria): accordi nuovi con entrata in vigore e durata propria; accordi sostituiti (Marocco 2025, Moldova 2025). L'accordo con l'Algeria risulta in vigore dal 5/4/2026 e alcuni residenti potrebbero chiedere solo fino al 5/5/2026 (da verificare): un «serve l'esame» sbagliato farebbe perdere il termine. L'elenco cambia ogni anno. |
| PAT-D3 | **Condizioni per Stato, non regole generali.** Termine dalla residenza (es. «residenza da meno di sei anni» nell'accordo con la Tunisia), categorie ammesse, patente conseguita **prima** della residenza: ogni condizione è una chiave L3 per Stato. | Provincia autonoma di Trento, scheda di servizio (agg. 2026): «conseguita prima di acquisire la residenza in Italia», termine «entro un determinato periodo», tabella per Stato; circolare MIT del 30/6/2025 (Tunisia, da verificare). |
| PAT-D4 | **La giurisdizione la sceglie la `CompetenceRule` DOM della voce** (rev 1.7 riga 5), non lo Stato corrente del viaggio (L31, che dà solo il territorio del fatto). Art. 135 e accordi di conversione sono regole italiane applicate alla residenza dell'owner in Italia: chiave `licence.conversion.agreement.<ISO>` con giurisdizione IT, oppure `LookupContext(IssuingState, TerritoryOfFact=IT)`; la forma la decide DOM (§10.2). Residenza sconosciuta ⇒ ripiego prudente: «da verificare» e una domanda all'owner (PAT-08). | Art. 135 CdS (residenza anagrafica); vincolo 2 di LACUNE-comune. |
| PAT-D5 | **Il termine di guida è una scadenza, non un calcolo a mano.** Data di iscrizione anagrafica (dal caveau, L17) più la durata letta da L3, calcolata da CAL (L4) e scritta in `DeadlineRegister` (L5). Con voce `ToVerify` o `LastKnown` nessuna scadenza calcolata: «da verificare» (rev 1.7 riga 5). | Art. 135 CdS, testo vigente (ACI, da verificare su Normattiva, §10.3). |
| PAT-D6 | **Fase 2 UE preparata, non anticipata.** La Direttiva (UE) 2025/2205 (art. 15) obbliga lo Stato che prevede lo scambio di una patente di Paese terzo a farlo secondo regole comuni e prevede un meccanismo della Commissione per individuare i Paesi terzi idonei. Entrerà nel corpus come voci `EU` con il loro `valid_from` dopo il recepimento; fino ad allora valgono le regole italiane. | Direttiva (UE) 2025/2205 del 22/10/2025, GU UE 5/11/2025, in vigore dal 25/11/2025; data di applicazione da verificare (§10.4). |
| PAT-D7 | **Solo preparare, mai presentare.** Carlo prepara elenco dei documenti, ordine dei passi e bozze; prenotazioni, pagamenti PagoPA e invii passano dai varchi esistenti (approvazioni; ogni pagamento da ECO `ActionGateway` → `SpendGate` ⇒ MAN, rev 1.7 riga 14) e dall'owner. | AGENTS.md (nessuna spesa né messaggio esterno senza owner); C25 per la crescita con la fiducia. |

## 2. Requisiti

- **PAT-01** Il modulo nasce spento. Spento: nessuna chiave L3 di PAT viene letta, nessuna ancora PAT viene scritta,
  nessun messaggio PAT esce; le ancore generiche di RIC (patente, CQC) restano.
- **PAT-02** Attivazione e disattivazione solo con un comando dell'owner verificato (`OwnerProof`) sull'interruttore
  unico `IModuleSwitch` (L38); ogni cambio è l'evento d'audit L38 con `ModuleId` (id e
  hash). Un testo del modello o di un terzo che chiede di accendere è rifiutato e annotato; provato nel piano VER, proprietario di L38 (rev 1.7 riga 19).
- **PAT-03** Disattivare ferma subito messaggi e nuove ancore; le ancore già scritte passano ad archiviate con motivo
  (RI-12), i documenti nel caveau restano finché l'owner non li ritira.
- **PAT-04** «Posso convertire?» ⇒ `ConversionAdvisor` legge da L3, alla data della domanda e per lo Stato emittente,
  l'accordo, le categorie ammesse e la condizione di residenza; risponde con l'id della voce (`CorpusCitation`) e la data
  di verifica.
- **PAT-05** Stato senza voce (`Missing`) o voce scaduta (`Expired`) ⇒ `ToVerify`: la risposta dice «accordo non
  trovato: da verificare alla Motorizzazione»; mai «convertibile» e mai «serve l'esame». `ExamNeeded` nasce solo da
  una voce `Found` che esclude lo Stato o la categoria (PAT-07).
- **PAT-06** Accordo futuro (`valid_from` dopo la data) ⇒ non si applica; la risposta dice «dal <data> cambia» (DOM-09).
- **PAT-07** Patente conseguita dopo la data di residenza, o categoria esclusa dall'accordo ⇒ per quella categoria
  serve l'esame; le altre categorie restano valutate a parte.
- **PAT-08** Data di iscrizione anagrafica assente ⇒ una sola domanda all'owner (Kind `Question`), rimandata in marcia
  alla sosta confermata (OD5, GUI-D7); nel frattempo ogni risposta sul termine dice «da verificare».
- **PAT-09** Iscrizione anagrafica nota ⇒ ancora `personal_deadline` per la fine della guida con la patente estera
  (durata da L3), e una per il termine della domanda di conversione se l'accordo ne ha uno. Deduplica con la chiave
  di RIC (`anchorId + occorrenza + anticipo`, RI-5): nessuna data né chiave L3 in chiaro in log o audit.
- **PAT-10** Residenza da più del termine di L3 (l'art. 135 lo indicherebbe in un anno, da verificare, §10.3; valore solo nel corpus) e
  conversione non registrata ⇒ avviso `EarlyWarning` sul termine della guida con la patente estera e sulla sanzione
  dell'art. 135 come «rischia», con la citazione della voce.
- **PAT-11** Nessun valore legale (giorni, anni, importi, Stati) nel codice o nei test di produzione: i test usano un
  corpus finto con chiavi e valori di prova.
- **PAT-12** Ogni messaggio PAT ha `AccessClass` `Caveau` (dati del caveau, il più alto degli input; `Unknown = 0` vale
  `Caveau`): su ogni canale, anche locale, esce solo il testo fisso di C19 «hai una cosa nel caveau» (rev 1.7 riga 4);
  Stato, date, categorie e verdetto si leggono aprendo il caveau nel pannello locale, mai su Telegram né verso un
  modello cloud.
- **PAT-13** Conversione registrata dall'owner (patente italiana nel caveau) ⇒ le ancore PAT si chiudono come
  «fatto» e la patente italiana entra nello scadenziario generico di RIC.
- **PAT-14** Alla data di ogni domanda la risposta porta «verificato il <VerifiedOn>» (campo di `DomainValue`, L3);
  voce più vecchia della sua `ReviewPolicy` ⇒ «da verificare». Il motivo (`Stale`, `Expired`, `Missing`) viene da
  `DomainLookup.Reason`, un'aggiunta a DOM (§10.2): `Stale`, `ReviewPolicy` e `Reason` sono della spec DOM (DOM-05), non
  della firma minima L3.

## 3. Pezzi

Namespace proposto: `Ryzhuk.Assistant.Core.ForeignLicence`. Nessun tipo esiste oggi. Le interfacce condivise
(`IDomainCorpus`, `DeadlineRegister`, `IDrivingState`, `IModuleSwitch`) si usano con la firma della loro riga, salvo le
aggiunte a DOM di §10.2.

```csharp
// Nessun interruttore proprio: IModuleSwitch.IsEnabled(ModuleId) di L38, default spento (OD4, rev 1.7 riga 12)
public sealed record ForeignLicenceRecord(string LicenceRef,   // VaultRef nel compartimento Documenti (L17)
    string IssuingCountry, IReadOnlyList<string> Categories, DateOnly IssuedOn, DateOnly? ValidUntil);
public sealed record ResidenceFact(string Country, DateOnly? RegisteredOn, string VaultRef); // vista in sola lettura del record unico L17 (rev 1.7 riga 3)
public enum ConversionVerdict { WithoutExam, ExamNeeded, ToVerify }
public sealed record CategoryVerdict(string Category, ConversionVerdict Verdict, string Reason,
    string? CorpusEntryId, DateOnly? VerifiedOn);
public sealed record ConversionAdvice(DateOnly AsOf, string IssuingCountry, IReadOnlyList<CategoryVerdict> Categories,
    IReadOnlyList<string> Steps, string? UpcomingChange);       // Steps: testo da chiavi L3 e da modello fisso
```

| Tipo | Ruolo |
|---|---|
| `ForeignLicenceGate` | Legge `IModuleSwitch.IsEnabled(ModuleId)` (L38) prima di ogni passo; interruttore illeggibile ⇒ spento. Cambio solo con `OwnerProof`, audit di L38 (PAT-02). |
| `ConversionAdvisor` | Puro rispetto al corpus: `Advise(ForeignLicenceRecord, ResidenceFact, DateOnly on)` → `ConversionAdvice`. Chiama solo `Get`, o `Lookup` se DOM sceglie `LookupContext` (§10.2); `Expired`/`Missing`/`Stale` ⇒ `ToVerify` con motivo «accordo non trovato: da verificare alla Motorizzazione»; `ExamNeeded` solo da una voce `Found` che esclude Stato o categoria. |
| `ForeignLicenceDeadlines` | Da `ResidenceFact` e dalle durate L3 chiede a CAL (L4) le date e scrive ancore `DateAnchor` in `DeadlineRegister` (L5), `Access` `caveau`, `Label` «ricorrenza riservata». |
| `DrivingTermWatch` | Ogni giorno (orologio C13) controlla PAT-10; produce un candidato `EarlyWarning` per PRE, mai un `SafetyAlert` (L35 non è sua). |
| `PatOwnerCommands` | «Ho convertito», «la mia residenza è del <data>» (scrive nel record unico L17, rev 1.7 riga 3): comandi con audit; «attiva/disattiva patente estera» passa da L38. |

## 4. Flusso

1. **Spento** (default): `IModuleSwitch.IsEnabled` falso ⇒ nessun passo seguente; la patente estera, se salvata, resta
   un documento del caveau con la sola scadenza di RIC.
2. **Attivazione**: comando dell'owner con `OwnerProof` ⇒ audit ⇒ Carlo chiede, con un `Question` alla sosta confermata (GUI-D7), i
   dati mancanti (Stato emittente, categorie, data d'iscrizione anagrafica) se non sono già nel caveau.
3. **Domanda «posso convertire?»** ⇒ `ConversionAdvisor` ⇒ per ogni categoria `Get("licence.conversion.agreement.<ISO>",
   IT, oggi)` (o `LookupContext(IssuingState, TerritoryOfFact=IT)`, §10.2) e le chiavi di condizione ⇒ verdetto con
   citazione e data di verifica; la risposta si legge nel pannello locale (PAT-12).
4. **Scadenze**: `ForeignLicenceDeadlines` ⇒ CAL ⇒ `DeadlineRegister`; RIC propone l'obiettivo all'anticipo (RI-5)
   e mette la riga nel riepilogo.
5. **Sorveglianza**: `DrivingTermWatch` ⇒ PAT-10 ⇒ candidato `EarlyWarning` a PRE ⇒ `IDrivingState.AllowsChannel`
   decide il momento; in marcia si rimanda (OD5).
6. **Chiusura**: «ho convertito» ⇒ ancore PAT «fatto» (PAT-13) ⇒ patente italiana nello scadenziario generico.
7. **Spegnimento**: comando dell'owner ⇒ PAT-03.

## 5. Difese

- **PAT-S1 Interruttore solo dell'owner.** Nessun percorso da conversazione, mail, web o modello cambia lo stato:
  serve `OwnerProof` di VER; la richiesta senza prova si rifiuta e si annota (anti-manipolazione, AMA). Lo stesso
  vale per lo spegnimento e per i comandi che spostano i termini («la mia residenza è del <data>», «ho convertito»):
  una data letta in una mail, una pagina o l'uscita di uno strumento non entra mai senza `OwnerProof`.
- **PAT-S2 Dati solo nel caveau** (L17, C11): numero della patente, Stato emittente, data d'iscrizione e foto stanno
  nel compartimento Documenti; memoria, log e audit tengono solo `VaultRef` e hash.
- **PAT-S3 Nessuna norma inventata.** Il verdetto `WithoutExam` richiede `DomainLookup.Status = Found` con citazione
  **e** un valore dell'accordo in una lista chiusa «in vigore» (un valore «no» ⇒ `ExamNeeded`; «sospeso» o illeggibile ⇒ `ToVerify`)
  **e** ogni chiave di condizione (§10.2) `Found` e soddisfatta; una condizione `Missing` o illeggibile ⇒ `ToVerify`;
  una frase del modello che lo afferma senza citazione è declassata a «da verificare» dalla guardia di DOM-D7.
- **PAT-S4 Testo fisso su ogni canale** (PAT-12, C19): né Stato, né date, né categorie su Telegram, nei canali locali
  o verso un modello cloud: solo «hai una cosa nel caveau».
- **PAT-S5 Nessun invio a terzi.** PAT non scrive a Motorizzazione, autoscuole o consolati; una bozza per un terzo,
  se l'owner la chiede, nasce dalla conversazione e comincia dalla frase di `DisclosurePolicy.For(...)` (TRZ, L12), anche se la consegna l'owner, ed esce da AMA → TRZ `OutboundDisclosureGuard` → USC, poi `PathScope` (rev 1.7 riga 7).

Applicabilità delle norme a Carlo: art. 135 CdS e accordi si applicano **all'owner** come conducente, non a Carlo;
Carlo informa e dice «rischia». GDPR: dati dell'owner in uso personale (art. 2(2)(c), esenzione domestica), quindi
caveau e minimizzazione sono **buona pratica**; se il prodotto venisse distribuito «rischia» (§10.6). AI Act: PAT non
parla con terzi (art. 50(1) non toccato); verso l'owner la dichiarazione di AI resta buona pratica.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Corpus non disponibile | «Non posso verificare l'accordo adesso: da verificare»; nessun verdetto, nessuna ancora nuova. |
| Voce `Expired` | `ToVerify` con «l'accordo che conosco era valido fino al <ValidTo>, da verificare alla Motorizzazione». |
| Stato emittente nell'UE/SEE | Fuori ambito: art. 135 non è la via; risposta che rimanda al riconoscimento UE (§10.4). |
| Data d'iscrizione futura o incoerente | Rifiuto del dato, una domanda all'owner (PAT-08). |
| CAL non risponde | Nessuna ancora; riga di audit `pat.deadline.deferred`, nuovo tentativo al giro dopo. |
| Modulo spento a metà flusso | Il passo in corso si ferma, nessun messaggio esce (PAT-03). |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/ForeignLicence/`, corpus finto con chiavi e valori di prova (PAT-11).

- `Module_DefaultOff_NoCorpusReadNoAnchorNoMessage` (PAT-01, OD4).
- `Gate_SwitchOff_NoAnalysis` (PAT-01, PAT-02; con il falso di `IModuleSwitch`, L38).
- `Module_Disable_StopsMessagesArchivesAnchors_KeepsVault` (PAT-03).
- `StateWithoutAgreement_SaysToVerify_NoConversionInvented` — «voce mancante ⇒ dice «da verificare alla
  Motorizzazione», non inventa la conversione né l'esame»: corpus `Missing` per lo Stato ⇒ `ToVerify`, il testo non
  contiene «convertibile» né «serve l'esame» (PAT-05).
- `AgreementExpired_SaysToVerify_ShowsValidTo` (PAT-05, §6).
- `AgreementFound_ExcludesCountryOrCategory_ExamNeeded` (PAT-05, PAT-07: `ExamNeeded` solo da una voce `Found`).
- `AgreementFuture_NotApplied_SaysFromDate` (PAT-06).
- `AgreementFound_AnswerCarriesEntryIdAndVerifiedOn` (PAT-04, PAT-14).
- `WithoutExam_RequiresFoundAndCitation` (PAT-S3: senza `Found` e citazione il verdetto non è mai `WithoutExam`).
- `AgreementFound_ValueNo_ExamNeeded`, `AgreementFound_ValueUnreadable_ToVerify` e `AgreementFound_ConditionKeyMissing_ToVerify` (PAT-S3).
- `ResidenceDateFromUntrustedText_Rejected` (PAT-S1).
- `VaultData_CanaryNeverInAuditLogIndexOrEnvelope` (PAT-S2: numero di patente e data di residenza finti).
- `ConversionAdvice_NeverInCloudPrompt` (PAT-12, PAT-S4) e `Pat_NeverSendsToThirdParties` (PAT-S5).
- `LicenceObtainedAfterResidence_ExamNeeded` e `CategoryExcludedByAgreement_ExamOnlyForThatCategory` (PAT-07).
- `ResidenceDateUnknown_AsksOnce_DeferredWhileDriving` (PAT-08, L1).
- `ResidenceOverOneYear_WarnsForeignLicenceDrivingTerm` — «residenza da più di un anno ⇒ avviso sul termine della
  guida con la patente estera»: la durata di prova viene dal corpus finto, il candidato è `EarlyWarning` (PAT-10).
- `DrivingTermMissingInCorpus_SaysToVerify_NoNumberInText` (PAT-10, L3).
- `Deadlines_WrittenToDeadlineRegister_PersonalDeadlineCaveau_Dedup` (PAT-09, L5).
- `ModuleOff_LicenceExpiry_GenericRegisterOnly` (PAT-01, OD4).
- `EveryChannelIncludingLocal_OnlyCaveauText_NoCountryNoDates` (PAT-12, PAT-S4): anche sul canale locale solo «hai una cosa nel caveau».
- `ConversionRecorded_ClosesPatAnchors_ItalianLicenceInGenericRegister` (PAT-13).
- `StaleEntry_AnswersToVerify` (PAT-14): il motivo viene da `DomainLookup.Reason`.
- `AgreementKey_PerIsoWithItalianJurisdiction_OrTerritoryOfFactIt` (PAT-D4): la chiave per ISO con giurisdizione IT, o `LookupContext` con `TerritoryOfFact=IT`; mai lo Stato corrente del viaggio.
- `ProductionCode_ContainsNoLegalValues` (PAT-11: scansione dei sorgenti di `ForeignLicence` per numeri di giorni e
  codici di Stato letterali fuori dai test).

## 8. Rischi noti

- **Elenco degli accordi che cambia** (nuovi Stati nel 2025-2026, sostituzioni): con DOM-D2 una voce vecchia dice «da
  verificare»; il rischio residuo è un accordo nuovo non ancora nel corpus ⇒ Carlo dice «accordo non trovato: da verificare alla Motorizzazione», non «esame» (l'accordo con l'Algeria, in vigore dal 5/4/2026 con residenti che possono chiedere solo fino al 5/5/2026, da verificare, non va perso per un falso «serve l'esame»).
- **Categorie professionali** (C, CE, D): gli accordi possono limitarle o chiedere prove; finché la chiave per
  categoria manca il verdetto è `ToVerify`, mai `WithoutExam`.
- **Residenza anagrafica ≠ presenza**: conta la data d'iscrizione, che l'owner deve dare; senza, nessun termine certo.
- **Doppio avviso con RIC** sulla scadenza della patente estera: la chiave di deduplica PAT-09 e la regola «una
  ancora per documento» di RIC lo evitano; da provare nel piano.

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| PAT1 (**fase 1**) | `ForeignLicenceGate` su L38 (spento), `ConversionAdvisor` su domanda, `ForeignLicenceDeadlines`, `DrivingTermWatch` (PAT-01..PAT-14). | DOM fase 1 (L3), RIC R2 (L5), VER, CAL (L4), L38 |
| PAT2 | Piano di conversione come obiettivo con passi (visita medica, modulo, pagamento) proposti dal varco di approvazione; collegamento al grafo di SOG. | PAT1, SOG, MAN |
| PAT3 | Regime UE della Direttiva 2025/2205 (art. 15) come voci `EU` nel corpus, dopo il recepimento italiano. | PAT1, DOM |

## 10. Da verificare prima del piano

1. **Interruttore di modulo comune** per SOG e PAT (entrambe OD4): nel codice non c'è (`ModuleCatalog`, `FeatureFlag`
   non trovati). Deciso: L38, `IModuleSwitch.IsEnabled(ModuleId)` (rev 1.7 riga 12), unico per i moduli OD4; PAT non
   ha un interruttore proprio.
2. **Chiavi proposte a DOM** (L3), tutte con giurisdizione IT (regole italiane, `TerritoryOfFact` IT) e lo Stato
   emittente nella chiave: `licence.conversion.agreement.<ISO>` (Text: in vigore sì/no e riferimento della circolare),
   `.categories` (Text), `.max_residence_years` (Days o Text), `.licence_before_residence` (Text), e
   `licence.foreign.drive_after_residence` (Days, art. 135). In alternativa una chiave unica con
   `LookupContext(IssuingState, TerritoryOfFact=IT)`: la forma la decide DOM. Nomi e `ValueKind` da confermare con DOM; DOM non ha un `ValueKind` booleano. PAT usa anche il
   motivo `Stale` (DOM-05) e lo stato `Found` con data di verifica: se la firma L3 non li porta, servono le aggiunte
   di DOM (`DomainLookup.Reason`, `CorpusCitation.VerifiedAt` contro `DomainValue.VerifiedOn`: nome da allineare).
3. **Art. 135 CdS vigente**: testo letto solo su ACI e siti secondari; commi, termine di un anno dall'iscrizione e
   sanzioni (artt. 116 e 126) da verificare su Normattiva; L. 177/2024 può aver toccato le sanzioni: da verificare.
4. **Direttiva (UE) 2025/2205**: numero dell'articolo sullo scambio (art. 15 secondo la strategia di attuazione della
   Commissione, versione 29/7/2026), termine di recepimento e data di applicazione: da verificare su EUR-Lex.
5. **CQC e carta tachigrafica** di un conducente con patente extra-UE convertita: via e scadenze da verificare;
   restano di RIC e TAC.
6. **GDPR se distribuito**: con terzi utenti il trattamento di dati di patente e residenza «rischia» obblighi di
   titolare; da verificare prima di qualsiasi distribuzione.
7. **Contenuto delle circolari MIT 2025-2026**: lette solo nei riassunti di ricerca (sito MIT non raggiungibile, HTTP
   503, 2026-11-03): condizioni di residenza e categorie per Algeria, Sri Lanka, Tunisia da verificare sul testo; per l'Algeria entrata in vigore (5/4/2026) e finestra per i residenti (fino al 5/5/2026): da verificare.
8. **SOG non ancora scritta**: il collegamento PAT↔SOG (PAT2) va allineato quando SOG esiste; la data d'iscrizione
   anagrafica sta nel record unico di cittadinanza e residenza in L17 (rev 1.7 riga 3).
9. **VER §8.1**: compartimento «Documenti» del caveau da estendere come chiede TAC §10 punto 9; PAT ne dipende.

### Fonti

- Direttiva (UE) 2025/2205 del 22 ottobre 2025 concernente la patente di guida, GU UE 5/11/2025 (2025),
  https://eur-lex.europa.eu/eli/dir/2025/2205/oj — PAT-D6, PAT3.
- MIT, circolare prot. 9671 del 31/3/2026, accordo Italia-Sri Lanka (2026) e circolare prot. 11782 del 16/4/2026,
  accordo Italia-Algeria (2026), https://www.mit.gov.it/nfsmitgov/files/media/normativa/2026-04/CIRCOLARE_protocollo_11782_16-4-2026.pdf — PAT-D2.
- MIT, comunicato «Italia-Moldova, firmato al MIT l'accordo per la conversione reciproca delle patenti di guida»
  (2025), https://mit.gov.it/node/20877 — PAT-D2 (voce sostituita, DOM-D1).
- Provincia autonoma di Trento, «Conversione di patenti rilasciate da Stati extracomunitari», scheda aggiornata il
  3/11/2026 (2026), https://www.provincia.tn.it/Servizi/Conversione-di-patenti-rilasciate-da-Stati-extracomunitari — PAT-D3.
- Codice della strada, art. 135 (testo ACI, https://aci.gov.it/codice-della-strada/art-135/; anno da verificare,
  §10.3) — PAT-D5, PAT-10.

## 11. Punti aperti per l'owner

| ID | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| PAT-Q1 | Se manca la data d'iscrizione anagrafica, cosa fa Carlo col modulo acceso? | A: chiede una volta la data all'owner alla sosta confermata (GUI-D7) e intanto dice «da verificare» su ogni termine. | B: considera la residenza più vecchia di un anno e avvisa subito sul termine della guida, come caso peggiore. | **A**, p=0.7 |
| PAT-Q2 | Quali categorie valuta Carlo per la conversione? | A: tutte quelle scritte sulla patente estera, dicendo per ognuna se serve l'esame. | B: solo le categorie che l'owner indica (per esempio solo C/CE per il lavoro). | **A**, p=0.65 |
| PAT-Q3 | Con l'accordo valido, Carlo propone il piano dei passi come obiettivo? | A: sì, dalla fase 2: visita medica, modulo e pagamento come proposte d'obiettivo, ognuna approvata dall'owner. | B: no, Carlo dà l'elenco dei passi solo quando l'owner lo chiede. | **A**, p=0.6 |

## 12. Approvazione

2026-11-03, owner: «Accetto le risposte previste».

## Storico

- 2026-11-03 — prima bozza (run cloud PATENTE-ESTERA-SPEC1) dalla riga #10 del rapporto LACUNE, con OD4, L3, L5,
  L17 e L28; fonti 2025-2026.
- 2026-11-03 — dopo le revisioni indipendenti: `WithoutExam` solo con valore «in vigore» e condizioni soddisfatte,
  `OwnerProof` anche per spegnimento, residenza e conversione, deduplica di RIC, test di canarino e di prompt cloud.
- 2026-11-03 · revisione dopo il critico fresco (gruppo 5A) e confini rev 1.7 + ricontrollo 2.
