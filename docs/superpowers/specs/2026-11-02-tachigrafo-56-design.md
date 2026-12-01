# TACHIGRAFO-56 — registrazioni a 56 giorni, tipo di carta e stampa prima della restituzione

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud TACHIGRAFO-56-SPEC1) |

Estensione di CUR D2-D3 (`2026-11-02-cura-benessere-design.md`), riga #1 del rapporto
`docs/research/reports/Lacune di Carlo spec mancanti.md` (rev. 2): «Il controllo su strada chiede le registrazioni di
56 giorni. Carlo sa se la carta le contiene davvero e ricorda di stampare prima di restituire la carta.» Priorità
**alta** nel rapporto: «senza, si rischia la sanzione a ogni controllo».

Scopo: in ogni momento Carlo sa se l'owner, a un controllo su strada, può mostrare **il giorno in corso e i 56 giorni
precedenti**; sa quale carta conducente ha (generazione e versione) e quanti giorni contiene davvero; prima che l'owner
restituisca il **mezzo** o la **carta**, se la carta non basta, avvisa a sosta di fare le stampe che mancano.
TAC non calcola ore di guida e non decide valori legali: li prende da CUR e da DOM.

## Rapporti con codice e spec esistenti

**Codice (localizzato con `scripts/ref.ps1`, base `2bb8cf5a`).**
- `MorningSummaryService` — `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344`: TAC aggiunge una
  riga al riepilogo come fa CUR `CareSummaryLine` (CUR §3 punto 10), senza un secondo riepilogo.
- `AuditLedger` — `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894`: ogni calcolo di copertura e ogni avviso
  scrive solo metadati, come CU-FR-14.
- `AssistantDataPaths` — `src/Ryzhuk.Assistant.Core/Storage/AssistantDataPaths.cs:5-190`: nessun file nuovo fuori dalle
  cartelle già previste. Il `.ddd` grezzo (numero di carta, titolare, targhe, posizioni) va nel compartimento Documenti
  del caveau (L17) oppure si cancella dopo la lettura tenendo solo hash e `VaultRef` (TAC-S3).
- **Assenti** (grep «tachograph», «tachigraf», «DrivingRules», «IDomainCorpus», «IDrivingState», «IExactCalculator» su
  `src/`, `tests/`, `android/`: zero file). `ref.ps1` non trova `DeadlineRegister` né `CheckInKind`: sono progetto
  (RIC, PRE), non codice. Tutto §3 è nuovo.

**Spec (citate, mai ridefinite).**
- **CUR** (madre, L27): CUR D2 «Ore di guida deterministiche, senza modello»; CUR D3 fonte a gradini (registro a voce, file
  `.ddd`, Bluetooth in fase successiva); §3 punto 3 `DrivingActivityLog` e `ActivitySpan`; §3 punto 4
  `IDddCardImporter`; CU-S3 «Non è il tachigrafo»; FP6 (fonte DDD: lettore personale o copia dall'azienda).
- **L2** (ore di guida, proprietario CUR D2-D3): «TAC aggiunge le registrazioni a 56 giorni, il tipo di carta e la
  stampa. Nessun'altra spec calcola ore di guida.» TAC legge solo `ActivitySpan`, non lo ricalcola (TAC-D4).
- **L3** (valori legali, DOM `IDomainCorpus`): «Ogni voce: fonte, `valid_from`/`valid_to`, giurisdizione, data di
  verifica. Nessun valore nel codice. Voce scaduta o mancante ⇒ «da verificare», mai una risposta sicura.» I 56 giorni,
  la data del 31/12/2024, i 28 giorni dello scaricamento e i termini di rinnovo della carta sono voci DOM, lette con
  `IDomainCorpus.Get(key, jurisdiction: "EU", on)` (norme dell'Unione); `Status` `Expired` o `Missing` ⇒ «da verificare».
- **L4** (CAL `IExactCalculator`): il conteggio dei giorni coperti e dei buchi è un calcolo di date: lo fa CAL.
- **L5** (RIC `DeadlineRegister`): la scadenza della carta e la data di restituzione del mezzo sono scadenze RIC;
  orologio C13 `IOwnerClock` (Europe/Rome per le scadenze legali).
- **L1** (GUI `IDrivingState`): «OD5: in marcia tutto rimandato alla sosta». TAC chiama solo
  `AllowsChannel(ChannelKind, Urgency)` (tipi di GUI) e non ne fa uno proprio; stato grezzo sconosciuto ⇒ `Current =
  Driving` (confini rev. 1.2), quindi l'avviso attende.
- **L31** (FRO `ITripContext`): il cambio e la restituzione del mezzo si leggono da `ITripContext.Current`
  (`TripSnapshot.Vehicle`, evento `Changed`); TAC non tiene un proprio profilo del mezzo. Le frasi dell'owner restano
  seconda fonte.
- **L17** (compartimento Documenti del caveau): numero e scadenza della carta stanno lì; **C11** caveau unico.
- **L24** (messaggi all'owner, PRE, rev. 1.2): «Una spec che vuole un altro Kind lo propone in §10, mai in §3». TAC non
  inventa un Kind e non scrive sulla corsia L35 (riservata a STP, EME, CRI, DIV): la proposta è in §10 punto 1.
- **C19/C26** (`Access`), **C6** (`StopPolicy`), **C15** (percorsi dei test), **C25/L29** (autonomia e legge).
- Sorelle non ancora sul ramo base (DOM, CAL, GUI, FRO, RIC estesa): TAC cita le righe dei confini, non i loro file.

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| TAC-D1 | **Finestra di controllo ≠ scaricamento.** La finestra da mostrare al controllo (giorno in corso + 56 precedenti, dal 31/12/2024) e lo scaricamento periodico della carta (28 giorni) sono due voci DOM diverse; TAC le tiene separate e lo dice all'owner. | Circolare Min. Interno del 27/12/2024 (2024); rapporto §«La strada chiede 56 giorni» | 0,85 |
| TAC-D2 | **Copertura misurata, non presunta.** I giorni coperti dalla carta si leggono dal `.ddd` (giorno più vecchio presente, buchi), mai dalla sola generazione. La generazione serve solo come allarme anticipato. Senza un `.ddd` recente la copertura è `Unknown`, mai «completa». | Circolare 27/12/2024 (carte gen2v1/gen2v2 «hanno memoria», ma la capienza dipende dall'uso); CCIAA Firenze (carte da luglio 2023, G2V2) | 0,80 |
| TAC-D3 | **Stampa prima della restituzione.** Se la finestra non è coperta, prima di restituire il mezzo (le stampe di quei giorni si fanno solo da quel veicolo) o la carta (sostituzione, rinnovo), Carlo avvisa a sosta con l'elenco esatto dei giorni da stampare. | Circolare 27/12/2024 (stampa «opportuna», in particolare con più veicoli) | 0,80 |
| TAC-D4 | **Le ore restano di CUR.** TAC legge solo i giorni con attività (`ActivitySpan` di CUR D2-D3) per la copertura; non ricalcola guida né riposo e non usa `DrivingBudget`, che resta di CUR (L2). | L2; CUR D2 | 0,95 |
| TAC-D5 | **Nulla in marcia.** Avvisi solo a sosta, letti da `IDrivingState.AllowsChannel` (L1, OD5); in marcia l'avviso attende. | L. 25 novembre 2024, n. 177 (art. 173 CdS, 2024); CUR D4 | 0,90 |
| TAC-D6 | **Cifre informative, voce di una AI.** Ogni copertura è marcata «informativa: vale ciò che mostra il tachigrafo»; se l'owner chiede «perché», Carlo mostra file, giorni e voce DOM usati. | Reg. (UE) 2024/1689, art. 50 (2024): buona pratica (uso personale, art. 2(10)); rischia se il prodotto viene distribuito; CU-S3 | 0,85 |
| TAC-D7 | **Fase 1 senza messaggi spontanei nuovi.** Finché il Kind proposto in §10 punto 1 non è accettato in L24, l'avviso esce come risposta a una domanda, come riga del riepilogo e come risposta a «restituisco il mezzo/la carta». | L24, C5 | 0,75 |

## 2. Requisiti

| Rif. | Requisito |
|---|---|
| TAC-01 | Dal `.ddd` della carta TAC ricava `TachographCardInfo`: generazione e versione (Gen1, Gen2v1, Gen2v2, sconosciuta), scadenza, giorno più vecchio registrato, giorni con attività. Campo illeggibile ⇒ `Unknown`, mai un valore indovinato. |
| TAC-02 | `CoverageReport` dice, per la finestra della voce DOM in vigore oggi, quali giorni sono coperti e da cosa e quali sono buchi. Conta come copertura solo una fonte nominata da una voce DOM in vigore (carta, stampa, inserimento manuale sulla carta, eventuale giorno senza guida); una fonte senza voce DOM lascia il giorno buco, e ogni prova non letta dalla carta richiede origine owner e `OwnerConfirmed`. |
| TAC-03 | La lunghezza della finestra e la data di inizio vengono solo da `IDomainCorpus` (L3); voce scaduta o mancante ⇒ esito «da verificare», nessuna cifra. |
| TAC-04 | Il conteggio dei giorni e dei buchi è chiamato su `IExactCalculator` (L4) con l'orologio `IOwnerClock` (C13). |
| TAC-05 | Un `.ddd` più vecchio della soglia DOM di freschezza (TAC-Q4) dà copertura `Unknown`. |
| TAC-06 | Carta Gen1 o Gen2v1, o generazione sconosciuta ⇒ `CardRisk.MayNotHold` anche con copertura oggi completa. |
| TAC-07 | Un `HandoverEvent` (mezzo o carta) nasce da: cambio o restituzione del mezzo letti da FRO `ITripContext` (L31, prima fonte per il mezzo), scadenza della carta in RIC (L5); come seconda fonte, frase dell'owner o data di fine noleggio o di cambio mezzo detta dall'owner. |
| TAC-08 | Copertura incompleta o `Unknown` + `HandoverEvent` entro l'orizzonte ⇒ `PrintAdvice` con l'elenco dei giorni, prima della data di restituzione. Anche con copertura completa, `CardRisk` diverso da `Holds` + `VehicleReturn` ⇒ `PrintAdvice` per i giorni che la carta può sovrascrivere prima che escano dalla finestra. `CardReturn` ⇒ `PrintAdvice` sempre, finché una voce DOM non dice cosa succede ai dati della carta vecchia (§10 punto 7). |
| TAC-09 | In marcia (L1) nessun avviso; l'avviso attende la sosta e decade dopo la restituzione con una riga d'audit «avviso non consegnato». |
| TAC-10 | Le foto delle stampe (se l'owner le salva, TAC-Q2) vanno nel compartimento Documenti (L17) e contano come copertura solo con data e numero di carta letti e confermati dall'owner. |
| TAC-11 | Ogni esito porta `RuleRef` (id voce DOM, data di verifica) e la marca «informativa» (TAC-D6). |
| TAC-12 | TAC non scrive in `DrivingActivityLog` e non calcola ore (L2). |
| TAC-13 | Nessun invio del `.ddd` o delle stampe a servizi esterni (CU-FR-6). |
| TAC-14 | Ogni calcolo, avviso e silenziamento va in `AuditLedger` con soli metadati. |

## 3. Pezzi

Namespace `Ryzhuk.Assistant.Core.Care.Tachograph` (sotto la madre CUR). Nomi in inglese, testo all'owner in italiano.

```csharp
public enum CardGeneration { Unknown, Gen1, Gen2v1, Gen2v2 }
public enum CardRisk { Unknown, MayNotHold, Holds }
public sealed record TachographCardInfo(CardGeneration Generation, DateOnly? ExpiresOn,
    DateOnly? OldestRecordedDay, IReadOnlySet<DateOnly> DaysWithActivity, DateTimeOffset ReadAt, string EvidenceRef);
public enum DayCoverageSource { Card, SavedPrintout, ManualEntry, DeclaredNoDriving }
public sealed record CoverageEvidence(DateOnly Day, DayCoverageSource Source, string VaultRef, bool OwnerConfirmed);
public sealed record CoverageGap(DateOnly Day, string Why);
public enum CoverageState { Unknown, RuleToVerify, Incomplete, Complete }   // valore zero = Unknown (fail-closed)
public sealed record CoverageReport(CoverageState State, DateOnly WindowStart, DateOnly WindowEnd,
    IReadOnlyDictionary<DateOnly, DayCoverageSource> Covered, IReadOnlyList<CoverageGap> Gaps,
    CardRisk Risk, string RuleRef, IReadOnlyList<string> Why);
public interface ICoverageAnalyzer { CoverageReport Analyze(TachographCardInfo card,
    IReadOnlyList<CoverageEvidence> extra, DateTimeOffset now); }
public enum HandoverKind { VehicleReturn, CardReturn }
public sealed record HandoverEvent(HandoverKind Kind, DateOnly Due, string Source,
    string? VehicleRef);   // VehicleRef = TripSnapshot.Vehicle.VehicleId (L31, confini rev. 1.3); Source: "trip" | "ric" | "owner"
public sealed record PrintAdvice(HandoverEvent Handover, IReadOnlyList<DateOnly> DaysToPrint, string RuleRef);
public interface IPrintAdvisor { PrintAdvice? Advise(CoverageReport coverage, HandoverEvent handover, DateTimeOffset now); }
```

1. **`TachographCardInfo`**: prodotto dall'import della madre (CUR §3 punto 4); l'estensione dei metadati è in §10.
2. **`CoverageAnalyzer`**: chiede finestra e freschezza a `IDomainCorpus` (L3), i conti a `IExactCalculator` (L4).
   `CoverageEvidence` = stampa salvata o voce manuale con `VaultRef` (L17), mai il contenuto.
3. **`CardRiskRule`**: Gen1/Gen2v1/Unknown ⇒ `MayNotHold` (TAC-06), Gen2v2 ⇒ `Holds`; la regola cita la voce DOM sulle
   carte. `Holds` non rende mai `Complete` una copertura: decide solo il `.ddd` (TAC-D2).
4. **`HandoverTracker`**: ascolta `ITripContext.Changed` (L31): un `TripSnapshot.Vehicle` diverso dal precedente o
   un viaggio chiuso col mezzo da restituire ⇒ `HandoverEvent` con `Source = "trip"`; legge la scadenza della carta in
   RIC (L5); come seconda fonte le frasi dell'owner («domani lascio il camion») e la data di fine noleggio. Se le due
   fonti divergono vale la data più vicina (prudenza) e la differenza va in audit.
5. **`PrintAdvisor`**: puro, elenco dei giorni non coperti nella finestra, ordinato, con il veicolo da cui stamparli se
   noto. Non sa nulla della guida.
6. **`PrintAdviceDispatcher`**: riceve `IDrivingState` (L1) per iniezione e chiama solo
   `AllowsChannel(ChannelKind.Text, Urgency.Low)`; `false` (in marcia, o stato grezzo sconosciuto ⇒ `Current =
   Driving`) tiene il `PrintAdvice` in attesa, `true` lo consegna (risposta o riga del riepilogo), dopo `Handover.Due` lo chiude con audit «non consegnato» (TAC-09).
   ```csharp
   public enum AdviceDelivery { WaitingForStop, Delivered, Undelivered }   // zero = in attesa (fail-closed)
   public interface IPrintAdviceDispatcher { AdviceDelivery Dispatch(PrintAdvice advice, DateTimeOffset now); }
   ```
7. **`TachographSummaryLine`**: una riga `personal` per `MorningSummaryService` (stato, giorni mancanti, data).
8. **Risposta su richiesta**: «sono a posto per un controllo?» ⇒ `CoverageReport` spiegato in due righe.

## 4. Flusso

1. L'owner importa un `.ddd` (fonte di CUR D3, FP6) → `TachographCardInfo` + `ActivitySpan` per CUR.
2. `CoverageAnalyzer` prende la voce DOM della finestra; manca o scaduta ⇒ `RuleToVerify`, fine.
3. CAL conta giorni coperti e buchi; si aggiungono le stampe salvate e le voci manuali confermate.
4. `CardRiskRule` aggiunge il rischio di generazione.
5. `HandoverTracker` vede una restituzione entro l'orizzonte (TAC-Q3), da `ITripContext` (L31) o dall'owner.
6. Copertura non completa ⇒ `PrintAdvice`; `AllowsChannel` (L1) `false` ⇒ attesa sosta.
7. A sosta: risposta o riga del riepilogo, con «informativa» e il «perché» (TAC-11).
8. Dopo la restituzione: esito in audit; un avviso non consegnato è registrato, non nascosto.

## 5. Difese

- **TAC-S1 Pieno è il pericolo.** Senza `.ddd` fresco, con carta illeggibile o voce DOM mancante, mai «sei coperto».
- **TAC-S2 Nessun valore legale nel codice** (L3); un test architetturale cerca costanti 56, 28 e date legali.
- **TAC-S3 Dati della carta solo nel caveau** (L17, C11): `.ddd` grezzo, numero, scadenza, foto delle stampe; in chat,
  prompt, log e messaggi solo l'id opaco. `Access` = `caveau` per i campi della carta e per ogni data derivata dalla
  scadenza (una `CardReturn` da scadenza non porta la data nella riga), `personal` per la sola riga di stato (C19, C26);
  la risposta su richiesta e il `PrintAdvice` portano l'`Access` più alto dei loro input.
- **TAC-S4 Nessun invio esterno** del `.ddd` o delle stampe (TAC-13); niente modello cloud sul contenuto della carta.
- **TAC-S5 Non è il tachigrafo** (CU-S3): in caso di differenza vince quello che mostra l'apparecchio.
- **TAC-S6 Nessun consiglio di aggirare** l'obbligo (niente «tanto non controllano»); stessa regola di CU-FR-17.
- **TAC-S7 Firma del `.ddd`**: si usa la verifica della madre (CUR §10 punto 5); file non verificato ⇒ copertura
  `Unknown` con motivo.

## 6. Errori

| Caso | Esito |
|---|---|
| `.ddd` illeggibile o firma non valida | `Unknown`, motivo all'owner a sosta, audit |
| Voce DOM della finestra assente o scaduta | `RuleToVerify`, nessuna cifra (L3) |
| Generazione non leggibile | `CardRisk.Unknown` ⇒ trattata come `MayNotHold` |
| Data di restituzione ignota | nessun `HandoverEvent`; la riga del riepilogo dice «copertura incompleta» |
| Restituzione già avvenuta senza avviso | audit «avviso non consegnato», nessun rimprovero all'owner |
| Calcolatore CAL non disponibile | `Unknown`, mai un conto fatto dal modello |

## 7. Test

Cartella `tests/Ryzhuk.Assistant.Tests/Care/` (C15). File `.ddd` sintetici, nessun file reale dell'owner.

| Test | Prova |
|---|---|
| `CoverageAnalyzer_Gen2v2CardWithAllDays_IsComplete` | carta con tutti i giorni della finestra ⇒ `Complete` |
| `CoverageAnalyzer_Gen1CardMissingOldestDays_ListsGaps` | buchi elencati per giorno |
| `CoverageAnalyzer_StaleDdd_IsUnknown` | TAC-05 |
| `CoverageAnalyzer_MissingDomainEntry_IsRuleToVerify` | L3: nessuna cifra senza voce DOM |
| `CoverageAnalyzer_WindowLengthComesFromCorpus` | cambiando la voce DOM cambia la finestra, senza ricompilare |
| `CardRiskRule_Gen1OrGen2v1OrUnknown_MayNotHold` | TAC-06 |
| `PrintAdvisor_IncompleteCard_AdvisesBeforeVehicleReturn` | **carta incompleta ⇒ avviso prima della restituzione** del mezzo, con i giorni giusti |
| `PrintAdvisor_IncompleteCard_AdvisesBeforeCardReturn` | **carta incompleta ⇒ avviso prima della restituzione** della carta |
| `PrintAdvisor_CompleteCoverageGen2v2_NoAdvice` | nessun avviso inutile con carta `Holds` |
| `PrintAdvisor_CompleteCoverageGen1_AdvisesBeforeVehicleReturn` | TAC-08: rischio di sovrascrittura |
| `CoverageAnalyzer_SourceWithoutDomainEntry_IsGap` | TAC-02: «il 3 non ho guidato» non copre senza voce DOM |
| `CoverageAnalyzer_UnsignedDdd_IsUnknown` | TAC-S7 |
| `CoverageAnalyzer_CalculatorDown_IsUnknown` | §6, L4 |
| `CoverageState_DefaultIsUnknown` | valore zero fail-closed |
| `TachographText_NeverSuggestsCircumvention` | TAC-S6 |
| `TachographSummaryLine_CardReturnFromExpiry_HasNoDate` | TAC-S3, C19 |
| `PrintAdviceDispatcher_WhileDriving_WaitsForStop` | L1: in marcia `WaitingForStop`, a sosta `Delivered` |
| `PrintAdviceDispatcher_AfterHandover_LogsUndelivered` | TAC-09 |
| `PrintAdviceDispatcher_DrivingStateUnknown_Waits` | L1 rev. 1.2: finto `IDrivingState` con stato grezzo sconosciuto (`Current = Driving`, `AllowsChannel(Text, Low)` = `false`) ⇒ `WaitingForStop`; il dispatcher non legge altro che `AllowsChannel` |
| `CoverageAnalyzer_UnconfirmedOrForwardedEntry_DoesNotCover` | TAC-02 |
| `DddImport_RawFileNeverOutsideVault` | TAC-S3 |
| `CardInfo_UnreadableField_IsUnknown` | TAC-01 |
| `HandoverTracker_OwnerPhraseAndCardExpiry_CreateEvent` | TAC-07, seconda fonte |
| `HandoverTracker_TripContextVehicleChange_CreatesVehicleReturn` | TAC-07, L31: `ITripContext.Changed` con un altro `Vehicle` ⇒ `VehicleReturn` con `Source = "trip"`; date divergenti dall'owner ⇒ vale la più vicina |
| `CoverageReport_CarriesRuleRefAndInformativeMark` | TAC-11 |
| `Tachograph_NoExternalSend_AuditMetadataOnly` | TAC-13, TAC-14 |
| `Tachograph_DoesNotComputeDrivingHours` | test architetturale: nessun riferimento a `IDrivingRulesEngine.Compute` né scrittura in `DrivingActivityLog` (L2) |
| `Tachograph_NoLegalConstantsInCode` | TAC-S2 |
| `TachographSummaryLine_NoCardNumberOnTelegram` | C19/C26: solo stato `personal`, mai numero o scadenza |
| `SavedPrintout_UnconfirmedPhoto_DoesNotCover` | TAC-10 |

## 8. Rischi noti

| Id | Rischio | Mitigazione |
|---|---|---|
| TAC-R1 | L'owner si fida di «coperto» e la carta reale differisce | «informativa», vince l'apparecchio (TAC-S5), `.ddd` fresco richiesto |
| TAC-R2 | La regola dei 56 giorni cambia o ha eccezioni nazionali | voce DOM con `valid_to` e data di verifica; scaduta ⇒ «da verificare» |
| TAC-R3 | L'owner non importa mai il `.ddd` | stato `Unknown` visibile nel riepilogo; fase 2 con lettura diretta |
| TAC-R4 | Restituzione improvvisa (guasto, cambio mezzo in giornata) | la frase dell'owner basta a creare l'evento; avviso alla prima sosta |
| TAC-R5 | Confondere finestra di controllo e scaricamento a 28 giorni | TAC-D1, testo che nomina entrambe le voci |

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| TAC1 (**fase 1**) | `TachographCardInfo` dal `.ddd` importato a mano, `CoverageAnalyzer`, `CardRiskRule`, `PrintAdvisor` su frase dell'owner e scadenza della carta, riga nel riepilogo, risposta su richiesta. Nessun messaggio spontaneo nuovo (TAC-D7). | CUR1 (import DDD), DOM, CAL, FRO `ITripContext` (L31, fase 1 di FRO), caveau Documenti (L17) |
| TAC2 | Stampe fotografate nel caveau come copertura (TAC-10), restituzione del mezzo da calendario/noleggio. | TAC1, L17 |
| TAC3 | Avviso spontaneo a sosta tramite PRE, dopo la riga L24. | TAC1, PRE, L24 |
| TAC4 (avanguardia) | Lettura diretta via Bluetooth del tachigrafo (DTCO 4.x, interfaccia ITS, consenso dell'autista: CUR CURA7) per copertura in tempo reale. | CUR CURA7 |

## 10. Da verificare prima del piano

1. **L24** (proposta di Kind, rev. 1.2): TAC ha bisogno di un Kind per l'avviso spontaneo (TAC3): riuso di `Care` della
   madre o un Kind nuovo, che consuma il tetto C5; decide il coordinatore con una riga nei confini prima di TAC3.
2. **CUR §3 punto 4** (madre): `IDddCardImporter` produce solo `ActivitySpan`; va esteso per esporre generazione,
   scadenza e giorno più vecchio della carta (`TachographCardInfo`). Modifica della madre, non di TAC.
3. Testo della circolare Min. Interno del 27/12/2024 (numero riportato dalle sintesi: 300/STRAD/1/0000038980.U/2024):
   letto solo tramite sintesi di Camere di Commercio e associazioni; numero e frasi esatte da verificare sul PDF.
4. Art. 36 Reg. 165/2014 come modificato dal Reg. (UE) 2020/1054 (eur-lex.europa.eu, CELEX:32014R0165, consolidato):
   elenco esatto di ciò che va mostrato (carta, stampe, voci manuali, fogli) e se vale anche per i giorni senza guida;
   EUR-Lex non era raggiungibile dal run: da verificare.
5. Struttura dei file di carta Gen1/Gen2 per leggere generazione e versione (Reg. di esecuzione (UE) 2016/799, allegato
   IC, e la modifica per la versione 2: numero e anno da verificare).
6. Se le stampe di giorni passati si possono fare dal veicolo per un conducente e per quanti giorni il veicolo li
   conserva: da verificare.
7. Termine per chiedere il rinnovo della carta prima della scadenza e cosa succede ai dati della carta vecchia: voce DOM
   da verificare. Scadenza per sostituire le carte di prima generazione: già «da verificare» nel rapporto.
8. Sanzione per registrazioni mancanti al controllo (articolo del CdS e importi): solo voce DOM, da verificare.
9. VER §8.1 (`2026-11-01-verifica-owner-design.md:155`) da estendere con il compartimento «Documenti» (C11) per numero
   e scadenza della carta e per le foto delle stampe (TAC-S3, TAC-10).
10. Soglia di freschezza del `.ddd` (TAC-05): parametro di prodotto, non legale; valore scelto con l'owner (TAC-Q4).

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 è riaperta: OD5 (tutto a sosta) è applicata da TAC-D5; la fonte DDD resta CUR FP6.

| Id | Domanda | Risposta prevista | Opzioni | p |
|---|---|---|---|---|
| TAC-Q1 | Quando la carta non contiene tutti i giorni, cosa propone Carlo per il futuro? | **A** | A: stampare dal veicolo ogni giorno, a fine giornata, il giorno appena guidato, finché la carta non basta. B: chiedere subito una carta nuova di versione 2, se il costo e i tempi (da verificare) lo permettono. | 0,60 |
| TAC-Q2 | Le stampe fatte vanno fotografate e salvate? | **A** | A: sì, foto nel compartimento Documenti del caveau, così Carlo conta la copertura e le ritrova se una si perde. B: no, restano solo su carta in cabina e Carlo tiene solo l'elenco dei giorni stampati. | 0,70 |
| TAC-Q3 | Con quanto anticipo avvisare prima di restituire il mezzo o la carta? | **A** | A: alla prima sosta dopo che la restituzione è nota, e di nuovo alla sosta del giorno prima (il secondo avviso è spontaneo: solo da TAC3, dopo la riga L24; in fase 1 è una riga del riepilogo). B: una volta sola, alla prima sosta dopo che la restituzione è nota. | 0,65 |
| TAC-Q4 | Ogni quanto Carlo deve avere un `.ddd` nuovo per dire che la copertura è nota? | **A** | A: ogni 7 giorni, con un promemoria a sosta quando il file è più vecchio. B: solo prima di una restituzione nota e quando l'owner chiede «sono a posto?». | 0,60 |

## 12. Approvazione

(vuota)

## Fonti

Primarie 2024-2026, ognuna legata a una decisione:
- Circolare Ministero dell'Interno del 27/12/2024 sull'obbligo dei 56 giorni (2024) → TAC-D1, TAC-D2, TAC-D3
  (testo letto tramite sintesi, §10 punto 3).
- Legge 25 novembre 2024, n. 177, modifiche al Codice della strada, art. 173 (2024) → TAC-D5.
- Regolamento (UE) 2024/1689 sull'intelligenza artificiale, art. 50 (2024) → TAC-D6.

Norma di base, precedente al 2024: Reg. (UE) 165/2014, art. 36, modificato dal Reg. (UE) 2020/1054 → TAC-D1 (§10 punto 4).
Secondarie, dal rapporto: CCIAA Bologna, CCIAA Firenze, InformaImpresa (carte da luglio 2023, stampa prima di restituire).

## Storico

- 2026-11-02 — creata dal run cloud TACHIGRAFO-56-SPEC1 (base `2bb8cf5a`, brief LACUNE-comune e LACUNE-confini, riga #1
  del rapporto), come estensione di CUR D2-D3.
- 2026-11-02 — dopo le revisioni (revisore-codice, revisore-sicurezza): `.ddd` grezzo nel caveau, copertura solo da
  fonti con voce DOM, avviso anche per carte a rischio, `PrintAdviceDispatcher` con `IDrivingState`, valore zero
  `Unknown`, nessuna data di scadenza nella riga, riga C11 in §10, test negativi aggiunti.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 1: lettura solo `AllowsChannel` e sconosciuto = `Driving` (confini rev. 1.2), cambio e restituzione del mezzo da FRO `ITripContext` (L31), L24 rev. 1.2, tolto `DrivingBudget`, `jurisdiction` `EU`, OD1-OD13.
- 2026-11-02 — rev. 3: `HandoverEvent.VehicleRef` prende `TripSnapshot.Vehicle.VehicleId` (confini rev. 1.3).
- 2026-11-02 — rev. 4 dopo il ricontrollo: applicabilità dell'AI Act art. 50 in TAC-D6 (buona pratica per uso personale, art. 2(10); rischia se il prodotto viene distribuito); merge del contratto rev. 1.5.
