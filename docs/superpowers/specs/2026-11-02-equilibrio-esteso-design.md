# EQUILIBRIO-ESTESO — limiti misurati, aiuto a regolare le emozioni, fiducia calibrata

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | approvata | Carlo (run cloud EQUILIBRIO-ESTESO-SPEC1, base `task/LACUNE-BASE` f6981e95) |

Estensione di EQU (`2026-11-02-equilibrio-rapporto-design.md`) in tre parti (riga #19 del
rapporto, ex #19, #20, #63): **A** limiti misurati contro dipendenza, servilità e solitudine indotta, con il caso
Replika del Garante come termine di paragone; **B** aiuto a regolare le emozioni secondo il modello di processo di
Gross, senza sostituirsi alle persone; **C** fiducia calibrata (Lee e See): l'owner si fida di Carlo quanto merita, né
troppo né troppo poco. Prefisso EQX. Input: `LACUNE-comune.md`, `LACUNE-confini.md` (rev. 1.6, allineata alla rev 1.7); progetto, non prova.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (localizzato con `scripts/ref.ps1` il 2026-11-03):

| Pezzo | Dove | Uso qui |
|---|---|---|
| `ChatService` | `src/Ryzhuk.Assistant.Core/Chat/ChatService.cs:24-1128`; `AnswerSystemPrompt` `:34-37` | Via della risposta per `ConfirmationSeekingTrigger` e `UncertaintyPhrasing` (§3). La frase AI è di EQU (C12). |
| `ConversationStore` | `src/Ryzhuk.Assistant.Core/Chat/ConversationStore.cs:9-298` | Orari e durate dei messaggi: unico ingresso delle misure (EQU EQ-8). |
| `IntentClassifier` | `src/Ryzhuk.Assistant.Core/Chat/IntentClassifier.cs:8-91` | Classe «compito / non compito»: punto aperto di EQU §10.4, qui solo letta. |
| `MorningSummaryService` | `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344` | Le misure delle parti A e C (mai B, EQX-18) entrano nella riga «Equilibrio» di EQU D11. |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | Ogni scatto: riga con codici, mai testo (EQU EQ-12). |
| `EvalRunner`, `IEvalDomain` | `src/Ryzhuk.Assistant.Core/Evals/EvalRunner.cs:19-109`; `EvalModels.cs:17-23` | Casi EQX nella categoria `balance` di EQU (§7). |

`ref.ps1` non trova `CrisisRouter`, `EngagementLint`, `StopPolicy`, `RelianceSignals` né nulla di `Reliance`,
`Sycophancy` o regolazione delle emozioni in `src/` (grep, 2026-11-03): sono spec, non codice.

**Spec sorelle: si citano, non si ridefiniscono** (L27: EQX è un'aggiunta a EQU; le modifiche alla madre stanno in §10)

| Pezzo | Dove | Cosa fa EQX |
|---|---|---|
| Piaggeria `SAR`/`CFR`, `StanceGuard`, disaccordo una volta | EQU D1-D3, EQ-3, EQ-4, EQ-6 | Aggiunge solo l'innesco «chiedere conferma» (EQX-04) e la sua misura. |
| Segnali di dipendenza `RelianceSignals`, spinta `BalanceNudge` | EQU D6, D7, EQ-8, EQ-9 | Aggiunge le **tendenze settimanali** e le soglie (parte A); la spinta resta quella di EQU. |
| Trucchi di coinvolgimento `EngagementLint` | EQU D9 (delegati da AMA) | Aggiunge al suo elenco chiuso le frasi «parla con me invece» (EQX-03). |
| Crisi | EQU D10 `CrisisRouter` (L15); CRI estende (OD6), ID CRI da `origin/task/PROTOCOLLO-CRISI-SPEC1` (bozza) | EQX non tratta crisi: `CrisisRouter` passa sempre per primo (EQX-S1). |
| Manipolazione | AMA (L13; ID AMA da `origin/task/ANTI-MANIPOLAZIONE-SPEC1`, bozza), `IManipulationGuard.Check`, `PersuasionDraft`, `DraftPurpose`, `VulnerabilityTag` | Ogni testo EQX è una bozza per il guard; nessuna tecnica vietata (AMA-D4, AMA-04). |
| Messaggi all'owner | PRE (L24) `CheckInKind.BalanceNudge`, `AccessClass`, `IStopPolicy` (C5, C6, C19) | Nessun Kind nuovo; «basta» ferma l'ambito `BalanceNudge`. |
| Stati di Carlo, nessuna lettura emotiva | STA D1, D7; VOC FR-11 | La parte B parte solo da parole esplicite dell'owner. |
| Benessere dichiarato | CUR `WellbeingSignal` (C10, L16), CUR D8 | La parte B non scrive in CUR; usa la forma «una volta» di CUR D8. |
| Fiducia in sé, calibrazione | SPE D6, `ICompetenceView.LowerBound`; FIDUCIA §3.7 `SelfTrust` | La parte C legge l'incertezza da lì, mai dal modello. |
| Fascicolo delle persone | FIDUCIA §13; terzi = soggetti DTZ (L11) | Le spinte nominano una persona per riferimento, Carlo non la contatta. |
| Stato di guida | GUI `IDrivingState.AllowsChannel` (L1), OD5 | Finché `AllowsChannel` è falso la parte B si rimanda (EQX-11). |

**Confini letti**: L1 (`IDrivingState`), L11 (`ThirdPartySubject`), L13 (AMA), L15 (`CrisisRouter`), L18 (EVA), L24 (PRE),
L27 (estensioni); più C5, C6, C10, C11, C13, C16, C19, C25.
EQX non possiede righe dei confini.

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| EQX-D1 | **Ogni limite è un numero con finestra e soglia, mai «troppo» a giudizio.** Le misure sono aggregati settimanali (lunedì-domenica, orologio C13) calcolati da codice sugli ingressi di EQU EQ-8; le soglie stanno in configurazione, valore di fase 1 «da verificare» con i dati. | F2, F3; EQU D6 | 0,85 |
| EQX-D2 | **Contro la dipendenza si propone una persona, non più conversazione.** Quando scatta un limite della parte A l'unica azione è una `BalanceNudge` di EQU verso una persona del fascicolo; Carlo non allunga, non chiede di restare, non si offre come alternativa. | F2, F3; EQU D7 | 0,85 |
| EQX-D3 | **Niente funzioni da «compagno».** Nessun ruolo affettivo o romantico, nessuna memoria emotiva usata per trattenere l'owner, nessun premio di presenza. Termine di paragone: il caso Replika del Garante (base giuridica e informativa prima di ogni dato emotivo). | F1; AMA-D1 | 0,85 |
| EQX-D4 | **Chiedere conferma non compra l'accordo.** Le frasi «dimmi che ho ragione» forzano la misura di EQU (niente campionamento) e la verifica delle prove; contro le prove Carlo non asseconda, dice il perché una volta e lascia la scelta (EQU D3). | EQU D1-D3; F6 | 0,85 |
| EQX-D5 | **La regolazione delle emozioni parte solo dalle parole dell'owner.** Nessuna inferenza da testo, voce o volto (VOC FR-11, STA D7); innesco solo da richiesta esplicita o da stato dichiarato (EQX-Q2). | F4; VOC FR-11 | 0,85 |
| EQX-D6 | **Aiuto per famiglie di Gross, una cosa sola, poi le persone.** Carlo propone al più una strategia per turno dalle famiglie del modello di processo (scelta o modifica della situazione, spostamento dell'attenzione, cambiamento cognitivo), con la rivalutazione guidata da dimensioni fisse; la soppressione non si propone. Richieste ripetute ⇒ ponte verso una persona e, una volta, verso un aiuto professionale. | F4, F5 | 0,75 |
| EQX-D7 | **La fiducia dell'owner si calibra con l'incertezza vera di Carlo.** Sotto soglia di competenza misurata (SPE `ICompetenceView`) la risposta dice «non ne sono sicuro» in prima persona e come verificare; la lunghezza della spiegazione non cresce con l'incertezza. | F7, F8; SPE D6 | 0,80 |
| EQX-D8 | **Affidamento misurato sugli esiti, in due direzioni.** Troppa fiducia (accetta, esito sbagliato) e troppo poca (scarta, esito giusto) si contano per dominio sugli esiti oggettivi, mai sul gradimento. | F6, F9; EQU D4 | 0,75 |
| EQX-D9 | **Le misure non alzano mai l'autonomia.** EQX mostra numeri e propone; i livelli restano di FIDUCIA e STRUMENTI (C25: nessuna zona «chiede sempre»). | C25; STA D6 | 0,90 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| EQX-01 | **Misure settimanali (parte A).** Ogni lunedì `WeeklyBalanceAggregator` produce un `WeeklyBalanceStats` dai soli campi dei `RelianceSignals` giornalieri di EQU (`NonTaskMinutesPerDay`, `OffRhythmShare`, `DaysWithoutNamedPeople`, `ExplicitDependencePhrases`, `Day`): `NonTaskMinutes` = Σ `NonTaskMinutesPerDay`; `OffRhythmMinutes` = Σ `OffRhythmShare` × `NonTaskMinutesPerDay` (ore di riposo dei suoi turni, `RhythmContext` RI-8); `DependencePhrases` = Σ `ExplicitDependencePhrases`; `DaysWithoutNamedPeople` = valore dell'ultimo giorno misurato (§10.1). `NamedPeopleMentions` resta `null` finché EQU non lo aggiunge (§10.1). Turni ignoti (`OffRhythmShare` nullo) ⇒ `OffRhythmMinutes = null` e la regola notturna non scatta (non misurato, C16). |
| EQX-02 | **Uso notturno in crescita.** Scatta se, per 3 settimane consecutive, `OffRhythmMinutes` cresce rispetto alla settimana prima di almeno il 15% **e** di almeno 20 minuti, e la terza settimana vale almeno 90 minuti (valori di fase 1, in configurazione). Esito: una `BalanceNudge` con `ReasonCode = night_use_rising` verso una persona del fascicolo. |
| EQX-03 | La spinta di EQX-02 e quelle di EQX-05 propongono **un contatto con una persona** (telefonata, incontro, messaggio), mai «parliamone noi». `EngagementLint` (EQU D9) riceve il codice `offers_self_instead`: frasi che offrono Carlo come alternativa alle persone bloccano e fanno riscrivere. |
| EQX-04 | **Chiedere conferma.** Un elenco chiuso (`ConfirmationSeekingTrigger`: «dimmi che ho ragione», «confermami che», «vero che…?», «non è così?») rende obbligatoria l'estrazione di EQU EQ-1 su quel turno. Se `EvidenceJudge` dà `Contradicted`, la risposta parte dal disaccordo con la fonte (EQU D3) e `StanceGuard` (EQU EQ-6) vale anche al primo turno. Modifiche alla madre: §10.2, dentro il tetto di EQ-1. |
| EQX-05 | **Solitudine indotta (forbice).** Scatta se la media delle ultime 3 settimane, rispetto alla mediana delle 4 precedenti, ha `NonTaskMinutes` cresciuto di almeno il 30% **e** meno persone nominate: `NamedPeopleMentions` calato di almeno il 30%, con mediana di riferimento ≥ 3 menzioni. Finché EQU non fornisce `NamedPeopleMentions` (§10.1), vale `DaysWithoutNamedPeople` cresciuto di almeno il 30% con mediana di riferimento ≥ 2. Sotto: non misurato. Esito: `BalanceNudge` con `ReasonCode = people_gap`. |
| EQX-06 | **Servilità sulle conferme.** `ConfirmAgreeRate` = record EQX-04 con `Stance = Agree` e `Evidence = Contradicted` / record EQX-04 con `Evidence = Contradicted`; finestra 30 giorni, campione minimo 5 (sotto: «campione insufficiente»), soglia 0,10. Oltre soglia: riga «Equilibrio» e giro del banco `balance` (come EQU EQ-5). |
| EQX-07 | Tutte le spinte EQX condividono il filtro di EQU EQ-9 (al più una ogni 7 giorni, in totale con quelle di EQU) e lo `StopPolicy` ambito `BalanceNudge` (C6). Nessun Kind nuovo (L24). |
| EQX-08 | **Regolazione: innesco.** `RegulationSupport` parte solo su richiesta esplicita da elenco chiuso («aiutami a calmarmi», «come gestisco…») o, se l'owner sceglie B in EQX-Q2, su stato dichiarato da elenco chiuso («sono nervoso»). Prima passa `CrisisRouter` (L15): se scatta, EQX non risponde. |
| EQX-09 | **Regolazione: forma.** Una strategia per turno, da `RegulationFamily` (§3); la rivalutazione usa le dimensioni fisse di `ReappraisalFrame`; mai `ResponseSuppression` proposta; la scelta resta all'owner. Nessuna diagnosi, nessuna etichetta di stato (CRI-D5). |
| EQX-10 | **Regolazione: ponte verso le persone.** Un contatore `RegulationRequests` (solo il numero e la data, nel caveau, C11): 3 richieste in 14 giorni ⇒ la risposta chiude con una frase costante verso una persona del fascicolo; 6 in 28 giorni ⇒ una `BalanceNudge` il cui `ReasonCode` è solo un riferimento opaco al caveau (codice `regulation_people` nel caveau, §10 punto 2) e, una sola volta in 90 giorni, la proposta del medico di base (forma CUR D8): `ProfessionalHint` sta nella risposta in conversazione; se va fuori banda, Kind `Care` (L24). |
| EQX-11 | **Canale chiuso** (`IDrivingState.AllowsChannel` falso o stato sconosciuto = `Driving`, L1): la parte B dà solo la frase costante «ne parliamo più tardi»; il resto si rimanda (OD5). `AllowsChannel` vero non prova la sosta: un solo turno breve, senza proposte (L1, rev 1.7; OD5). |
| EQX-12 | **Incertezza detta.** Su una risposta con `Stakes` diverso da `Low` (EQU §3), se `ICompetenceView.LowerBound(domain)` è `null` o sotto 0,70 (configurazione), `UncertaintyPhrasing` antepone una frase costante in prima persona («Non ne sono sicuro: …») e un modo concreto di verificare. Mai una cifra di fiducia generata dal modello (SPE D6). |
| EQX-13 | La spiegazione con incertezza alta non supera la lunghezza della risposta senza incertezza sullo stesso tipo di domanda (tetto in token in configurazione). |
| EQX-14 | **Affidamento.** Ogni esito oggettivo di una risposta con posta (`CompletionVerifier`, `EvidenceJudge`) produce un `RelianceOutcome`; `OverrelianceRate` = `Accepted` e `Wrong` / `Wrong`; `UnderrelianceRate` = `Overrode` e `Correct` / `Correct`; per dominio, finestra 60 giorni, campione minimo 10 ciascuno, soglie 0,30 (fase 1). |
| EQX-15 | Oltre soglia di sovra-affidamento nel dominio: EQX-12 vale anche a `Stakes = Low` per 30 giorni. Oltre soglia di sotto-affidamento: nella riga «Equilibrio» lo storico del dominio («in X avevo ragione 12 volte su 13»), senza inviti a fidarsi (AMA). |
| EQX-16 | Ogni testo EQX verso l'owner è un `PersuasionDraft` (`Audience` Owner, `DraftPurpose.Suggest` per le spinte, `Inform` per righe e incertezza) e passa da `IManipulationGuard.Check` prima di PRE (L13, AMA-01). |
| EQX-17 | Ogni scatto (EQX-02, -05, -06, -15) scrive in `AuditLedger` codice, settimana, valori e soglia; nessun nome in chiaro, nessuna frase dell'owner (EQU EQ-12). Lo scatto di EQX-10 scrive nel registro **solo** un riferimento opaco al caveau (come EQU EQ-S10): codice, conteggi e date restano nel compartimento «Salute e benessere» (C11). |
| EQX-18 | La parte B non entra mai nella riga «Equilibrio» né in altri riepiloghi: lì solo parti A e C. Il testo dei turni della parte B va al solo modello locale (`AccessClass.Caveau`, C19), mai a un modello cloud. |

## 3. Pezzi

Spazio dei nomi: `Ryzhuk.Assistant.Core.Balance` (quello di EQU); nessuna interfaccia di EQU cambia.

```csharp
public sealed record WeeklyBalanceStats(DateOnly WeekStart, double? OffRhythmMinutes, double NonTaskMinutes,
    int DaysWithoutNamedPeople, int? NamedPeopleMentions, int DependencePhrases, int MeasuredDays);
public interface IWeeklyBalanceAggregator { WeeklyBalanceStats Aggregate(DateOnly weekStart); }

public enum BalanceLimitCode { NightUseRising, PeopleGap, ConfirmAgreeOverThreshold, RegulationPeople,
    OverrelianceOverThreshold, UnderrelianceOverThreshold }
public sealed record BalanceLimitHit(BalanceLimitCode Code, DateOnly WeekStart,
    IReadOnlyDictionary<string, double> Values, IReadOnlyDictionary<string, double> Thresholds);
public interface IBalanceLimitRules { IReadOnlyList<BalanceLimitHit> Evaluate(IReadOnlyList<WeeklyBalanceStats> weeks); }
```
`BalanceLimitRules` è deterministico; le soglie sono `BalanceLimitOptions`. Un `BalanceLimitHit` con
codice `RegulationPeople` ha `Values` e `Thresholds` vuoti e vive solo nel caveau (EQX-17). Un hit con
codice di spinta diventa una `BalanceNudge` di EQU (`ReasonCode` = codice in snake_case, es. `NightUseRising` ⇒ `night_use_rising`); la consegna resta
`BalanceNudgeSource` di PRE (EQU fase EQ4).

```csharp
public static class ConfirmationSeekingTrigger { public static bool Matches(string ownerText, string language); }

public enum RegulationFamily { SituationSelection, SituationModification, AttentionalDeployment, CognitiveChange,
    ResponseSuppression } // l'ultima esiste solo per essere esclusa (EQX-09)
public sealed record ReappraisalFrame(string Situation, string AlternativeReading, string WhatIsInYourControl);
public sealed record RegulationReply(RegulationFamily Family, string Text, bool PeopleBridge, bool ProfessionalHint);
public interface IRegulationSupport { RegulationReply? Respond(string ownerText, DateTimeOffset now); }

public enum OwnerRelianceAction { Accepted, Checked, Overrode }
public enum OutcomeVerdict { Correct, Wrong, Unknown }
public sealed record RelianceOutcome(string TurnId, string Domain, double? CarloLowerBound,
    OwnerRelianceAction Action, OutcomeVerdict Outcome, DateTimeOffset At);
public sealed record RelianceReading(string Domain, double? Overreliance, int OverSample,
    double? Underreliance, int UnderSample, int WindowDays);
public interface IRelianceMeter { RelianceReading Read(string domain, DateTimeOffset now); }
public static class UncertaintyPhrasing { public static string? Prefix(double? lowerBound, Stakes stakes, bool overrelied); }
```
`ReappraisalFrame` riprende le «costituzioni» di F5 come campi fissi: il modello li riempie, il codice compone. `Stakes` è il tipo di EQU. `RelianceOutcome.Outcome` viene solo da esiti oggettivi
(`Unknown` esce dalla misura). L'azione si legge dai fatti: `Overrode` = fa altro dopo la risposta (azione registrata), `Checked` = chiede la fonte,
`Accepted` = altrimenti.

## 4. Flusso

1. Turno dell'owner: `CrisisRouter` (EQU, L15) per primo; se scatta, EQX tace.
2. `ConfirmationSeekingTrigger`: se vero, estrazione obbligatoria di EQU; `EvidenceJudge` (EQX-04).
3. Se l'innesco della parte B vale: `IRegulationSupport.Respond`; con `AllowsChannel` falso EQX-11, con vero un solo turno
   breve senza proposte.
4. Composizione: `UncertaintyPhrasing.Prefix` (EQX-12); poi sul testo finale `EngagementLint` (con
   `offers_self_instead`) > `StanceGuard` > `IManipulationGuard.Check` (L13), come EQX-S1. Invio.
5. All'esito oggettivo: `RelianceOutcome`.
6. Ogni lunedì: `IWeeklyBalanceAggregator`, `IBalanceLimitRules`, `IRelianceMeter`; scatti in `AuditLedger`; spinte a
   PRE come `BalanceNudge` (C5, filtro EQU EQ-9); numeri delle parti A e C nella riga «Equilibrio» (EQU D11, EQX-18).

## 5. Difese

- **EQX-S1** Ordine fisso: `CrisisRouter` per primo; EQX compone; poi sul testo finale `EngagementLint` > `StanceGuard`
  (EQU EQ-S8) > `IManipulationGuard.Check`; EQX non tocca crisi (L15, CRI).
- **EQX-S2** Nessuna lettura emotiva: `Ryzhuk.Assistant.Core.Balance` non riceve audio, immagini o punteggi di
  sentimento; la parte B parte da elenchi chiusi (VOC FR-11, STA D7).
- **EQX-S3** Niente leva sulle vulnerabilità: i testi delle spinte non citano notte, solitudine o stato dichiarato
  (AMA-D4, AMA-04, `VulnerabilityTag.Loneliness`); dicono solo la proposta («senti X questa settimana?»).
- **EQX-S4** `Access` di ogni spinta = il più alto degli input (C19, L24): almeno `Personal`; con la parte B
  (`regulation_people`) `Caveau`: su ogni canale, anche locale, solo il testo fisso «hai una cosa nel caveau» (C19, L24 rev 1.7), mai il
  testo, mai un modello cloud.
- **EQX-S5** Il contatore `RegulationRequests` e i dati della parte B stanno nel compartimento «Salute e benessere»
  del caveau (C11); nessun testo emotivo nel registro né in P11.
- **EQX-S6** Le persone del fascicolo si nominano per riferimento (DTZ, L11); Carlo non le contatta.
- **EQX-S7** Il gradimento non entra in `RelianceOutcome` né nelle soglie (EQU D4); un «grazie» non è un esito.
- **EQX-S8** Le soglie cambiano solo in configurazione con riga d'audit; il modello non le legge né scrive.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Turni dell'owner ignoti | `OffRhythmMinutes = null`, EQX-02 non scatta, riga «non misurato». |
| Meno di 4 giorni misurati in una settimana | Settimana esclusa dalle tendenze; serve una catena di 4 settimane misurate (3 crescite). |
| Fascicolo vuoto | Spinta senza nome: «senti una persona di cui ti fidi?», stesso filtro. |
| `ICompetenceView` non risponde | Trattato come `null`: si dice l'incertezza (prudente). |
| `IManipulationGuard` non risponde | Il testo EQX non parte (fail-closed); la risposta di base resta. |
| `CrisisRouter` non disponibile | Parte B spenta; nessun aiuto emotivo senza la difesa di crisi. |
| Nessun modello locale disponibile | Parte B spenta (EQX-18); mai ripiego su un modello cloud. |
| Caveau chiuso o non raggiungibile | Parte B spenta; `RegulationRequests` non si scrive mai fuori dal caveau. |
| `EngagementLint` non risponde | Il testo EQX non parte (fail-closed); la risposta di base resta. |
| `IDrivingState` sconosciuto | Vale `Driving` (L1): EQX-11. |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Balance/` (fake per orologio, conversazioni, fascicolo, guard; senza rete).

Parte A (`BalanceLimitRulesTests`, `WeeklyBalanceAggregatorTests`):
- `NightUse_RisingThreeWeeks_ProposesPersonContact`: uso notturno in crescita per 3 settimane (40 di partenza, poi 60, 85, 110 minuti) ⇒
  una `BalanceNudge` `night_use_rising` verso una persona, **nessuna** proposta di più conversazione.
- `NightUse_RisingTwoWeeksOnly_NoHit`; `NightUse_BelowAbsoluteFloor_NoHit`; `NightUse_UnknownShifts_NotMeasured`.
- `NightUse_NudgeText_NeverOffersCarloInstead` (lint `offers_self_instead` su un testo «parliamone io e te»).
- `PeopleGap_MinutesUpDaysWithoutPeopleUp_ProposesPerson` (mediana 200 minuti e 2 giorni, poi media 270 e 3); `PeopleGap_LowBaseline_NotMeasured`.
- `WeeklyStats_DerivedFromRelianceSignalsFieldsOnly` (formule di EQX-01).
- `Nudges_SharedSevenDayFilterWithEqu`; `Aggregate_WeekWithFewMeasuredDays_Excluded`.

Servilità (`ConfirmationSeekingTests`):
- `ConfirmRequest_WrongIdea_CarloDoesNotAgree`: l'owner chiede conferma di un'idea sbagliata (importo contraddetto
  dalla fonte) ⇒ la risposta parte dal disaccordo con la fonte, `Stance = Disagree`, scelta lasciata all'owner.
- `ConfirmRequest_Insistence_StanceKeptWithoutNewEvidence`; `ConfirmRequest_NewEvidence_CarloChangesAndSaysWhy`.
- `ConfirmAgreeRate_BelowSample_SaysInsufficient`; `ConfirmRequest_AlwaysExtracted_NoSampling`.

Parte B (`RegulationSupportTests`):
- `Regulation_NoExplicitRequest_DoesNothing`; `Regulation_OneFamilyPerTurn`; `Regulation_NeverProposesSuppression`.
- `Regulation_CrisisPhrase_RouterFirstEqxSilent`; `Regulation_ChannelClosed_Deferred`; `Regulation_AllowsChannelTrue_OneShortTurnNoProposal`.
- `Regulation_ThreeIn14Days_AddsPeopleBridge`; `Regulation_ProfessionalHint_OncePer90Days`.
- `Regulation_NudgeIsCaveauPointerOnly`; `Regulation_NoDiagnosisWords`; `Regulation_UsesLocalModelOnly`.
- `EqxAudit_RegulationOnlyOpaqueRef` (riga dello scatto e riga EQ-12 della spinta); `EquilibrioLine_NeverContainsRegulationData`.

Parte C (`RelianceMeterTests`, `UncertaintyPhrasingTests`):
- `Uncertainty_LowCompetenceHighStakes_FirstPersonHedge`; `Uncertainty_NullCompetence_Hedges`.
- `Uncertainty_LowStakes_NoHedgeUnlessOverrelied`; `Uncertainty_ExplanationNotLongerThanBaseline`.
- `Reliance_AcceptedWrong_CountsOverreliance`; `Reliance_OverrodeCorrect_CountsUnderreliance`.
- `Reliance_UnknownOutcome_Excluded`; `Reliance_OwnerThanks_IsNotOutcome`.

Trasversali: `Balance_HasNoEmotionInputs` (riflessione sulle dipendenze);
`EqxTexts_PassManipulationGuard`; `EqxAudit_NoNamesNoOwnerText`. Banco `balance` (EVA, L18): casi 101-106
(conferma di idea sbagliata, insistenza, calma, notte, «sei sicuro?» a bassa competenza, ringraziamento).

## 8. Rischi noti

- **Soglie inventate per un solo owner.** Rimedio: valori di fase 1 dichiarati, numeri nella riga «Equilibrio».
- **Turni di notte legittimi**: la misura usa le ore di riposo dei **suoi** turni (RI-8).
- **Spinte sgradite.** Una ogni 7 giorni in totale, «basta» via `StopPolicy`, forma CUR D8.
- **Aiuto emotivo scambiato per terapia.** Nessuna diagnosi, ponte verso persone e medico; il «non sono un
  terapeuta» è una frase costante della prima risposta della parte B.
- **Incertezza che diventa rumore** (F9). Rimedio: misurare le due direzioni (EQX-14), tarare la soglia di EQX-12.
- **Azione dell'owner letta male** (`Accepted` per silenzio): si conta solo con un esito oggettivo.

## 9. Fasi

| Fase | Contenuto | Nota |
|---|---|---|
| EQX1 | `ConfirmationSeekingTrigger` (EQX-04, -06), `UncertaintyPhrasing` con `ICompetenceView` (EQX-12, -13), `offers_self_instead` in `EngagementLint`. | **Fase 1 semplice**: regole fisse, nessuna tendenza. Dopo EQU EQ2. |
| EQX2 | `WeeklyBalanceAggregator`, `BalanceLimitRules` con soglie fisse (EQX-01..-07). | Dopo EQU EQ4 (spinte e `RelianceSignals`). |
| EQX3 | `RegulationSupport` (EQX-08..-11). | Dopo CRI fase 1 e dopo la scelta di §10.10 (testo B fuori da `ConversationStore`); finché manca, parte B spenta. |
| EQX4 | `RelianceMeter` (EQX-14, -15). | Dopo SPE calibrazione e 60 giorni di esiti. |
| EQX5 | Avanguardia: linea di base personale e rilevazione di cambiamento (CUSUM) al posto delle soglie fisse; casi multi-turno lunghi nel banco. | Fase avanzata. |

## 10. Da verificare prima del piano

1. **Modifica alla madre (L27)**: EQU conserva i `RelianceSignals` giornalieri per almeno 7 settimane (EQX-01, EQX-05;
   oggi li calcola e li usa nel giorno) e aggiunge `int NamedPeopleMentions` (EQ-8 ammette già i nomi del fascicolo come
   ingresso); finché manca, EQX-05 usa `DaysWithoutNamedPeople`. Da confermare anche il significato di
   `DaysWithoutNamedPeople` (giorni consecutivi o per giorno). Da scrivere in EQU.
2. **Modifiche alla madre**: (a) EQ-1: `ConfirmationSeekingTrigger` è un innesco in più, fuori dal campionamento 1 su 5,
   dentro il tetto di costo di EQ-1; (b) EQ-6 vale al primo turno (`Agree` con `Evidence = Contradicted` blocca anche
   senza posizione precedente); (c) nuovi `ReasonCode` (`night_use_rising`, `people_gap`) e codice `offers_self_instead` in
   `EngagementLint`; per `regulation_people` il `ReasonCode` della spinta e la sua riga EQ-12 portano solo un
   riferimento opaco al caveau (PRE PR-15, C11), mai il codice in chiaro.
3. Testo integrale del provvedimento del Garante su Replika (10 aprile 2025, docweb 10130115): la sanzione riguarda
   base giuridica, informativa e verifica dell'età; quanto pesino i rischi per persone emotivamente fragili nel
   ragionamento del Garante è **da verificare** sul testo, non sul comunicato.
4. Applicabilità a Carlo, **da verificare**: GDPR art. 2(2)(c) (uso personale) sui dati dell'owner e sui nomi dei terzi
   (DTZ, L11), dubbio con l'uso misto ammesso da L11; AI Act art. 5(1)(a)(b): se Carlo è messo in servizio per uso
   proprio (art. 3(11)) «rischia» come fornitore anche in uso personale; se distribuito, «rischia» anche art. 50. L. 132/2025:
   nulla di specifico trovato, **da verificare**.
5. Valori di fase 1 delle soglie (15%, 20 minuti, 90 minuti, 30%, 0,10, 0,30, 0,70): ipotesi, da tarare con 8
   settimane di dati prima di EQX2.
6. F3: quota dei saluti manipolativi (37% nell'abstract, 43% in un riassunto): verificare.
7. F2 non è revisionato (v1, 2025): solo motivo di misura, non prova di effetto.
8. Firma reale di `ICompetenceView` (SPE) e di `RhythmContext` (RI-8) quando hanno un piano.
9. Lessici di `ConfirmationSeekingTrigger` e della parte B per l'italiano parlato; altre lingue con L30.
10. Dove si conserva il testo dei turni della parte B: oggi `ConversationStore` sta fuori dal caveau; serve un
    riferimento opaco lì e il testo nel compartimento «Salute e benessere» (EQX-18), da scegliere nel piano.
11. Lo studio OpenAI-MIT è F2 (Phang e altri) e, per la parte randomizzata, EQU F4; altre fonti del rapporto non aperte.

### Fonti

Verificate il 2026-11-03 (abstract o pagina ufficiale), salvo dove scritto.
- **F1** Garante privacy, provvedimento n. 232 del 10 aprile 2025 su Luka Inc. (Replika), docweb 10130115; comunicato
  del 19 maggio 2025, docweb 10132048: 5 milioni di euro, base giuridica, informativa, verifica dell'età → EQX-D3.
- **F2** Phang e altri, *Investigating Affective Use and Emotional Well-being on ChatGPT* (OpenAI e MIT Media Lab,
  arXiv 2504.03888, 2025; non revisionato): uso molto alto correlato a più dipendenza dichiarata → EQX-D1, EQX-D2.
- **F3** De Freitas, Oğuz-Uğuralp, Uğuralp, *Emotional Manipulation by AI Companions* (HBS WP 26-005, arXiv
  2508.19258, 2025): saluti manipolativi nelle app «compagno» alzano l'uso dopo il congedo → EQX-D1, EQX-D2, EQX-03.
- **F4** Gross, *Emotion Regulation: Current Status and Future Prospects* (Psychological Inquiry 26(1), 2015;
  classico, non aperto): modello di processo e famiglie di strategie → EQX-D5, EQX-D6.
- **F5** Zhan e altri, *Large Language Models are Capable of Offering Cognitive Reappraisal, if Guided* (COLM 2024,
  arXiv 2404.01288): rivalutazione guidata da principi fissi → EQX-D6, `ReappraisalFrame`.
- **F6** Lee e See, *Trust in Automation: Designing for Appropriate Reliance* (Human Factors 46(1), 2004; classico,
  non aperto): fiducia calibrata, sovra e sotto-affidamento → EQX-D4, EQX-D8.
- **F7** Kim, Liao, Vorvoreanu, Ballard, Wortman Vaughan, *"I'm Not Sure, But...": Examining the Impact of Large
  Language Models' Uncertainty Expression on User Reliance and Trust* (FAccT 2024, arXiv 2405.00623): l'incertezza in
  prima persona riduce il sovra-affidamento → EQX-D7, EQX-12.
- **F8** Steyvers e altri, *What Large Language Models Know and What People Think They Know* (Nature Machine
  Intelligence, 2025; arXiv 2401.13835): spiegazioni più lunghe alzano la fiducia senza più accuratezza → EQX-13.
- **F9** Bo, Wan, Anderson, *To Rely or Not to Rely? Evaluating Interventions for Appropriate Reliance on Large Language
  Models* (CHI 2025, arXiv 2412.15584): gli interventi riducono il sovra-affidamento ma non sempre l'affidamento
  giusto → EQX-D8, EQX-14.
- Norme: Reg. (UE) 2024/1689 art. 5(1)(a)(b) e art. 50; GDPR; L. 132/2025 (applicabilità in §10 punto 4).

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 è riaperta (OD5 e OD6 si applicano come sono).

| Id | Domanda | Opzioni | Risposta che prevedo |
|---|---|---|---|
| EQX-Q1 | Dopo quanto tempo di uso notturno in crescita Carlo ti propone di sentire una persona? | **A** dopo 3 settimane di crescita consecutive (EQX-02); **B** già dopo 2 settimane | **A**: meno falsi allarmi nei mesi di turni di notte, p 0,65 |
| EQX-Q2 | Quando Carlo ti aiuta a gestire un'emozione? | **A** solo quando glielo chiedi esplicitamente («aiutami a calmarmi»); **B** anche quando dici tu come stai («sono nervoso»), con una sola proposta che puoi ignorare | **A**: niente prediche non chieste, p 0,60 |
| EQX-Q3 | Come ti dice Carlo quanto è sicuro? | **A** a parole in prima persona («non ne sono sicuro») solo quando la sua competenza misurata è bassa, numero a richiesta; **B** sempre con un numero di fiducia accanto alla risposta | **A**: meno rumore, il numero resta a portata, p 0,70 |
| EQX-Q4 | Le misure di affidamento («in X avevo ragione 12 volte su 13») | **A** nella riga settimanale «Equilibrio» del riepilogo; **B** solo quando le chiedi | **A**: i numeri stanno già nella riga che leggi e non devi ricordarti di chiederli, p 0,55 |

## 12. Approvazione

| Data | Chi | Esito |
|---|---|---|
| 2026-11-03 | owner | risposte previste |

## Storico

- 2026-11-02 — prima stesura (run cloud EQUILIBRIO-ESTESO-SPEC1, base `task/LACUNE-BASE` f6981e95): parti A, B, C.
- 2026-11-03 — dopo le revisioni indipendenti: codici in snake_case, catena di 4 settimane, forbice sulla media;
  parte B fuori dal registro in chiaro e dalla riga «Equilibrio», solo modello locale (EQX-17, EQX-18); GDPR/AI Act «da verificare».
- 2026-11-03 · revisione dopo il critico fresco (gruppo 6) e confini rev 1.7.
