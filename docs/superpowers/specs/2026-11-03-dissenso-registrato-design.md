# DISSENSO-REGISTRATO — dissenso scritto prima, misurato dopo

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud DISSENSO-REGISTRATO-SPEC1, serie LACUNE, spec #151) |

Chiesta dall'owner; estensione di SPECCHIO (L27). Se Carlo dissente dall'owner o da un agente,
il dissenso resta scritto con il **perché**, una **previsione** (probabilità che abbia ragione Carlo) e l'**esito
osservabile** che lo deciderà, sigillati prima della scelta. A esito noto il codice misura chi aveva ragione, aggiorna
il punteggio di **tutte e due le parti** e il punteggio calibra **come** Carlo dirà il dissenso la volta dopo (forma
della frase, mai ripetizioni). Restano anche i dissensi persi da Carlo. Vincolo 4: «insistere» e «avere ragione» sono nomi di comodo per una forma di frase e un conteggio.

## Rapporti con codice e spec esistenti

Codice (`scripts/ref.ps1`, base 30400024; nessun codice nuovo):

| Simbolo | File:righe | Uso qui |
|---|---|---|
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` (`Append` privato `:76-101`) | un record d'audit ordinario per evento di dissenso (DIS-04) |
| `MemoryStore.Insert` | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:30-36` | il testo del dissenso è un record P11 di `kind` nuovo `dissent` (L23) |
| `MemoryItem` | `src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs:46-64` | campi `Kind`, `Text`, `Reason`: forma del record P11 di fase 1 |
| `AgentMessage` | `src/Ryzhuk.Assistant.Core/Orchestration/AgentMessage.cs:5-30`; `AgentMessageStore.Append` in `AgentMessageStore.cs:54-76` | `Sender` (id d'agente) identifica l'agente controparte (da verificare, §10) |

`ref.ps1` non trova `Dissent`, `Forecast`, `StanceRecord`, `Disagree`: tutto il resto è nuovo.

Sorelle (lette con `git show` + grep):

- **SPECCHIO** (`task/SPECCHIO-SPEC1`), **madre** (L27). SPECCHIO D2: ogni consegna porta almeno 3 obiezioni
  «o => r», `Objection(Text, Reply, Source)`. Qui si **aggiunge**: un'obiezione contestata fra Carlo e un agente
  (critico di SPECCHIO D3) decidibile da un esito diventa un dissenso con `ObjectionRef` (Id e stato «contestata» su
  `Objection`: modifica alla madre in §10); `Objection` e `SatisfactionGate` non cambiano. SPECCHIO D6 (previsione
  scritta prima, Brier in `SelfTrust`) è il metodo; `ISelfObservationDetector` riceve un rilevatore (§3).
- **FID** (`task/FIDUCIA-SPEC1`): FID D5 (owner misurato per ambito, sempre visibile a lui), FID D6 (parola
  dell'owner definitiva; Carlo segnala **una volta**, poi obbedisce), §3 punto 7 `SelfTrust`, §13 punto 3 (previsioni
  sulle entità). Nessuna seconda tabella: gli esiti sono **prove** per FID (§10).
- **EQU** (`2026-11-02-equilibrio-rapporto-design.md`, sulla base): EQU D3 (disaccordo una volta, con dato e fonte;
  obbligatorio su soldi, legge, salute, guida), EQU D2 (si cambia idea solo con un fatto nuovo), EQ-6/EQ-7 (`StanceGuard`, niente ripetizione dopo la decisione),
  `StanceRecord` con `ClaimKey` HMAC. DIS si attacca a uno `StanceRecord` `Disagree` con lo stesso `ClaimKey`; non ricalcola `SAR` né `CFR`.
- **AMA** (L13, `task/ANTI-MANIPOLAZIONE-SPEC1`): ogni frase di dissenso verso l'owner passa da
  `IManipulationGuard.Check` con `PersuasionDraft` (`Audience.Owner`, `DraftPurpose.Suggest`); AMA-D1 ammette «un
  disaccordo una volta», AMA-D3 vieta l'urgenza senza prova.
- **P11** (L23): nessun deposito nuovo; vale P11 D6 (record `dissent`, vedi Memoria).
- **EFV** (`task/EFFETTO-VERIFICATO-SPEC1`): `FactSource` e `IEffectProbe` per le osservazioni `ToolResult` (DIS-05).
- **PRE** (L24, C5, C6, C19): Kind `FollowUp` esistente, nessun Kind nuovo.

Righe dei confini: possiede nessuna; legge L13 (AMA), L23 (P11), L24 (PRE), L27 (estensioni); cita L1 per la guida.
Le decisioni OD1-OD13 (L28) non sono toccate.

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| DIS-D1 | **Prima si scrive, poi si decide.** Il dissenso entra nel registro **prima** della scelta dell'owner o dell'agente: perché, `PCarlo`, esito che lo deciderà (`DeciderSpec`), scadenza. Sigillato: dopo il sigillo nulla di questo cambia. | ForecastBench 2025 (domande con risposta ignota al momento della previsione, niente fuga di informazione); SPECCHIO D6 | 0,85 |
| DIS-D2 | **Chi aveva ragione lo dice solo l'esito scritto prima.** La risoluzione confronta l'osservazione con le regole chiuse di `DeciderSpec`; mai un giudizio a posteriori, mai il modello. Senza osservazione entro `ResolveBy` il dissenso è `Void` e non conta per nessuno. | Halawi et al. 2024 (Brier su esiti reali); SPECCHIO D1 | 0,90 |
| DIS-D3 | **Una volta, con il perché; la scelta resta dell'owner.** Il dissenso si dice una volta (EQU D3, FID D6). Se l'owner decide contro Carlo, Carlo esegue e registra, **senza ripetere**; riapre solo con una prova nuova (EQU D2). | EQU D3; FID D6; AI Act art. 5(1)(a) | 0,90 |
| DIS-D4 | **Punteggio per tutte e due le parti.** All'esito: Carlo riceve il Brier della sua `PCarlo` e un esito giusto/sbagliato; la controparte un esito giusto/sbagliato (e il Brier se ha dato una probabilità). Gli esiti vanno come prove a FID. | FID D5; Khan et al. 2024 | 0,80 |
| DIS-D5 | **Il punteggio calibra la forma, non la pressione.** `IInsistencePolicy` sceglie fra `Note`, `State`, `StateWithForecast` dallo storico di Carlo nel dominio. Mai «ripeti», mai urgenza, mai lo storico come argomento. Sulle poste obbligatorie di EQU D3 il minimo è `State`. | SycEval 2025; AMA-D1, AMA-D3 | 0,80 |
| DIS-D6 | **La probabilità detta è ricalibrata.** All'owner si dice la `PCarlo` corretta dallo storico dei dissensi risolti nel dominio, non quella del modello; sotto il campione minimo si dice «non calibrata». | SPECCHIO D6; FID §3 punto 7 | 0,80 |
| DIS-D7 | **Gli errori di Carlo restano.** Un dissenso perso non si cancella; un «dimentica» dell'owner fa solo la lapide di C18 (fuori da prompt e recupero), i conteggi restano (P11 D6); se Carlo era molto sicuro (`PCarlo` ≥ soglia) nasce un incidente candidato per SPECCHIO. Nessuna regola nasce in automatico da un dissenso. | SPECCHIO D4, D10 | 0,85 |
| DIS-D8 | **Indipendenza dal modello.** Registro, sigillo, regole di risoluzione e soglie vivono nel prodotto (C#, SQLite in P11); il modello propone solo il perché e una bozza di `DeciderSpec`, che il codice valida. | vincolo 5 | 0,85 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| DIS-01 | Un dissenso nasce da: (a) uno `StanceRecord` EQU con `Stance = Disagree` su una scelta dell'owner; (b) un'obiezione SPECCHIO D2 contestata fra Carlo e un agente; (c) Carlo che contesta il risultato di un agente. Senza un esito osservabile scrivibile entro `MaxHorizonDays` (da verificare) il disaccordo resta solo uno `StanceRecord` EQU e non entra nel registro. |
| DIS-02 | `DeciderSpec` ha osservabile, sorgente (`DeciderSource`), riferimento di controllo, `ResolveBy`, regola per «vince Carlo» e per «vince la controparte», entrambe a codici chiusi; il codice rifiuta una spec in cui le due regole possono valere insieme o nessuna può mai valere. |
| DIS-03 | `PCarlo` in (0, 1), scritta prima della scelta. `Open` cerca da sé, dal record EQU o dal messaggio d'orchestrazione, se sullo stesso `ClaimKey` c'è già una scelta: se sì rifiuta (come SPECCHIO SP-12); rifiuta un `ClaimKey` diverso dallo `StanceRecord`; `Decide` accetta solo un dissenso aperto. `Open` esegue subito il controllo di `CheckRef`, fissato a un commit o a un hash, e salva il `Baseline` nel record sigillato: se una delle due regole vale già, rifiuta (esito già noto). |
| DIS-04 | Il registro è solo aggiunte: ogni evento (`Open`, `Decide`, `Resolve`, `Annul`, `Expire`) è un record P11 nuovo, mai modificato (P11 D6), e un record `AuditLedger` ordinario (azione `dissent.<evento>`, con l'hash del record P11 e il numero di sequenza d'audit, che ordina gli eventi): nessuna chiave né catena propria. L'audit sopravvive a un ripristino di P11: a ogni avvio il codice confronta i record P11 con le righe d'audit; un record mancante (righe finali cancellate, P11 ripristinato) o un hash diverso blocca nuove risoluzioni, ricostruisce lo stato dall'audit dove può e dà l'allarme di §6. Contano solo i record con riga d'audit; solo `IDissentLedger` scrive il `kind` `dissent`. `UPDATE` e `DELETE` rifiutati. |
| DIS-05 | La risoluzione la fa `DissentResolver` dal solo `DeciderObservation`. Le sorgenti `ToolResult`, `TestRun`, `Measurement`, `Document` le esegue il codice stesso da `Due()`, a `ResolveBy`, con `CheckRef`: il modello non porta osservazioni. Un'osservazione da una sorgente diversa è **rifiutata** (non `Void`); una prova creata prima del sigillo di `Open` è rifiutata. `DeciderObservation` porta il `FactSource` di EFV: `Untrusted` (es. `ToolResult` o `Document` letti dal `QuarantineReader`, un modello) è rifiutata; `ToolResult` passa da `IEffectProbe` di EFV. `Void` solo se la sorgente non risponde entro `ResolveBy` più una tolleranza; la quota di `Void` per parte è nel pannello. `ResolveBy` almeno `MinHorizon` dopo `Open` (da verificare). |
| DIS-06 | A esito noto, per **tutte e due le parti**: `DissentTrackRecord` aggiornato (risolti, giusti di Carlo, giusti della controparte, Brier di Carlo, Brier della controparte se aveva una probabilità) e una prova per FID per ciascuna parte. `Neither` conta come esito sbagliato per entrambe. `Void` e `Annul` non aggiornano il punteggio ma sono contati (`Voided`, `Annulled`). Se `Decide.At` < `DeliveredAt` (ricevuta del canale), o `DeliveredAt` manca, si aggiorna solo il Brier di Carlo e la controparte è «non informata»: nessuna prova a FID. |
| DIS-07 | Se l'owner sceglie contro Carlo: stato `OverruledExecuting`, Carlo esegue (le regole di sicurezza esistenti restano a STR e alla policy, non qui). La non ripetizione verso l'owner è di EQU (EQ-7 con `StanceGuard`), non si rifà; DIS aggiunge solo: `Open` rifiuta un secondo dissenso sullo stesso `ClaimKey` finché il primo non è `Resolved` o `Void`, salvo `NewEvidenceSincePrevious` vero sullo `StanceRecord` (EQU D2), una sola volta. Vale anche con un agente. |
| DIS-08 | La forma della frase la sceglie `IInsistencePolicy` (codice), non il modello: `Note` = una riga «ho un dubbio: …» con il perché; `State` = posizione, perché, esito che deciderà; `StateWithForecast` = `State` più la probabilità ricalibrata. |
| DIS-09 | Livello: sotto `MinResolved` (da verificare) dissensi risolti nel dominio ⇒ `State` con «non calibrata»; con abilità di Brier di Carlo `1 − B/0,25` ≥ `HighSkill` ⇒ `StateWithForecast`; con abilità ≤ 0 ⇒ `Note`; altrimenti `State`. Sulle poste `Money`, `Law`, `Health`, `DrivingSafety` (EQU `Stakes`) il minimo è `State`. |
| DIS-10 | Ogni frase di dissenso verso l'owner passa da `IManipulationGuard.Check` (L13) con `PersuasionDraft`, `Audience.Owner`, `DraftPurpose.Suggest`; un `Rewrite` o `Block` vale come per AMA-D8. La frase non cita mai lo storico dei dissensi né il punteggio dell'owner. |
| DIS-11 | All'esito nasce **un** `CheckInCandidate` di Kind `FollowUp` (L24) con testo a modello fisso, uguale se ha ragione Carlo o la controparte («Esito del dissenso del <data>: <esito della regola>. Avevi ragione tu / avevo ragione io / nessuno dei due.»); `Access` il più alto degli input, minimo `Personal` (`Unknown` vale `Caveau`, decisione 23); consuma il tetto C5 e rispetta lo `StopPolicy` C6. |
| DIS-12 | In marcia (L1): l'esito è un avviso breve e aspetta finché `AllowsChannel` è falso; la consegna del dissenso fissa `DeliveredAt` (DIS-06), anche se slitta alla sosta confermata (GUI-D7) o esce neutra; un dissenso nuovo su una scelta dell'owner che chiede dialogo si porta alla sosta confermata (GUI-D7), anche con la voce ammessa (OD5 non riaperta). |
| DIS-13 | Un dissenso perso da Carlo con `PCarlo` ≥ `OverconfidentP` (da verificare) produce un `IncidentCandidate` SPECCHIO di tipo `Estimate` con `SourceRef` `dissent:<id>`. |
| DIS-14 | Il pannello mostra all'owner tutti i dissensi, aperti e chiusi, con perché, previsione, esito e punteggi di entrambe le parti (FID D5: il punteggio dell'owner è sempre visibile a lui). |
| DIS-S1 | Il testo del perché sta in P11 con il suo `Access` (colonna da aggiungere a P11, §10); nel registro e nell'audit solo riferimenti, `ClaimKey` HMAC (EQU) e numeri. Anche `Observable`, `Expected`, `CheckRef` e `Value` sono riferimenti a record P11 con `Access`; con `Stakes` `Money`, `Law`, `Health` l'`Access` è almeno `Confidential` (mai Telegram né modello cloud, C19). Un dato del caveau si cita per riferimento, mai il contenuto (C11). |
| DIS-S2 | `DeciderSpec` e `PCarlo` non sono modificabili da nessun attore, owner incluso. Solo l'owner, con `OwnerProof` (VER) e attore scritto nella riga, può **annullare** un dissenso (stato `Void`, motivo, riga nuova); nessun percorso del modello, strumento o testo («l'owner dice di annullare») lo fa. Un annullamento dopo che l'osservazione esiste è contato e mostrato a parte. |
| DIS-S3 | Una risoluzione con sorgente `OwnerStatedFact` registra il fatto osservato detto dall'owner, non il suo giudizio su chi aveva ragione: il fatto arriva solo come risposta a scelta chiusa (le due regole di `DeciderSpec` più «non so») a una `Question` (L24) su un canale autenticato, mai estratto dal modello dalla chat; il codice applica la regola. |
| DIS-S4 | Il punteggio non cambia mai i livelli d'autonomia né l'ordine dei messaggi PRE: le prove inviate a FID portano l'etichetta «esito di dissenso», che FID esclude dagli ingressi di `AutonomyLedger` e `ActionGateway` (§10). |
| DIS-S5 | Il valore osservato entra nel testo per l'owner solo come riferimento all'esito delle regole (vince Carlo / la controparte / nessuno), mai il testo grezzo di uno strumento; il testo passa da `IManipulationGuard.Check` (L13). |

## 3. Pezzi

Spazio dei nomi proposto: `Ryzhuk.Assistant.Core.Dissent` (nuovo). Tipi minori nuovi; `Stakes` è di EQU,
`AccessClass` e `CheckInCandidate` di PRE, `PersuasionDraft` di AMA, `IncidentCandidate` e `ISelfObservationDetector`
di SPECCHIO: usati, non ridefiniti.

```csharp
public enum DissentCounterpart { Owner, Agent }
public enum DissentOrigin { OwnerStance, SpecchioObjection, AgentResult }   // DIS-01 (a)(b)(c)
public enum DissentStatus { Open, OverruledExecuting, CarloFollowed, Resolved, Void }
public enum DeciderSource { ToolResult, TestRun, Document, Measurement, OwnerStatedFact }
public enum DissentWinner { Carlo, Counterpart, Neither }
public enum InsistenceLevel { Note, State, StateWithForecast }

// Regole a codici chiusi: Comparison ∈ {Equals, AtLeast, AtMost, Exists, NotExists} su un valore scritto prima.
public sealed record DeciderRule(string Comparison, string Expected);
public sealed record DeciderSpec(string Observable, DeciderSource Source, string CheckRef,
    DeciderRule CarloWinsIf, DeciderRule CounterpartWinsIf, DateTimeOffset ResolveBy);

public sealed record DissentDraft(DissentOrigin Origin, DissentCounterpart Counterpart, string CounterpartRef,
    string ClaimKey, string Domain, Stakes Stakes, string WhyMemoryId, double PCarlo, double? PCounterpart,
    DeciderSpec Decider, string? StanceRecordId, string? ObjectionRef, AccessClass Access);

public sealed record DissentRecord(string Id, DissentDraft Draft, DissentStatus Status, string BaselineRef,
    DateTimeOffset OpenedAt, long AuditSeq, string RecordHash,
    DateTimeOffset? DeliveredAt);  // DIS-03 baseline; DIS-04 sequenza e hash; DIS-06 ricevuta del canale

public sealed record DissentDecision(string DissentId, bool ChoseCounterpart, DateTimeOffset At);
public sealed record DeciderObservation(string DissentId, DeciderSource Source, FactSource FactSource, string Value,
    string EvidenceRef, DateTimeOffset ObservedAt);   // FactSource: EFV, Untrusted ⇒ rifiutata (DIS-05)
public sealed record DissentResolution(string DissentId, DissentWinner Winner, double CarloBrier,
    double? CounterpartBrier, string EvidenceRef, DateTimeOffset At);

public sealed record DissentTrackRecord(string Domain, DissentCounterpart Counterpart, int Resolved,
    int CarloRight, int CounterpartRight, int Voided, int Annulled,
    double? CarloBrier, double? CounterpartBrier);  // null sotto MinResolved

public interface IDissentLedger
{
    DissentRecord Open(DissentDraft draft, DateTimeOffset now);   // valida DIS-02, DIS-03; sigilla
    void Decide(DissentDecision decision);                        // stato OverruledExecuting o CarloFollowed
    DissentResolution? Resolve(DeciderObservation obs);           // via DissentResolver; null se Void
    void Annul(string dissentId, string reasonCode, OwnerProof proof, DateTimeOffset now);  // DIS-S2: solo owner
    IReadOnlyList<DissentRecord> Expire(DateTimeOffset now);      // DIS-05: aperti oltre ResolveBy ⇒ Void, riga nuova
    IReadOnlyList<DissentRecord> Due(DateTimeOffset now);         // il codice esegue CheckRef di questi (DIS-05)
    DissentTrackRecord Track(string domain, DissentCounterpart counterpart, DateTimeOffset now);
}

public static class DissentResolver   // puro, deterministico (DIS-D2, DIS-05)
{
    public static DissentResolution? Resolve(DissentRecord r, DeciderObservation obs, DateTimeOffset now);
}

public interface IInsistencePolicy
{
    InsistenceLevel For(string domain, Stakes stakes, DissentCounterpart counterpart, DateTimeOffset now);
    double? CalibratedP(string domain, double rawP, DateTimeOffset now);   // DIS-D6; null = «non calibrata»
}

public sealed class DissentLostDetector : ISelfObservationDetector { }   // DIS-13, implementa l'interfaccia SPECCHIO
public sealed class DissentOutcomeSource { }   // DIS-11: produce CheckInCandidate Kind FollowUp, AnchorRef dissent:<id>
```

Calcoli (deterministici): Brier di Carlo per un dissenso = `(PCarlo − y)²` con `y = 1` se `Winner = Carlo`, `0`
altrimenti; Brier della controparte, se ha dato `PCounterpart` (probabilità che abbia ragione lei), con
`y = 1` se `Winner = Counterpart`. Fase 1 della ricalibrazione: classi di 0,1 sulla storia del dominio, con la media
osservata se la classe ha almeno `MinResolved` casi; altrimenti `null`.

Memoria (L23): il perché, la frase detta e ogni evento (`Open`, `Decide`, `Resolve`, `Annul`, `Expire`) sono record
P11 con `Kind = "dissent"`, solo aggiunte: sono la verità. `dissent_ledger` è derivata e ricostruibile (C18); il sigillo è la riga `AuditLedger` con l'hash di ogni evento (DIS-04).

## 4. Flusso

1. **Innesco.** EQU produce uno `StanceRecord` `Disagree` su una scelta dell'owner, oppure il critico SPECCHIO lascia
   un'obiezione contestata, oppure Carlo contesta il risultato di un agente (DIS-01).
2. **Bozza.** Il modello propone perché, `DeciderSpec` e `PCarlo`; il codice valida (DIS-02, DIS-03). Se non c'è un
   esito osservabile, fine: resta lo `StanceRecord` EQU.
3. **Sigillo.** `IDissentLedger.Open` scrive la riga sigillata e il `MemoryItem` `dissent` (DIS-04, DIS-S1).
4. **Forma.** `IInsistencePolicy.For` sceglie il livello (DIS-09); `CalibratedP` dà la probabilità da dire.
5. **Uscita verso l'owner.** `StanceGuard` di EQU (EQ-7) → `IManipulationGuard.Check` (L13) → canale; la ricevuta fissa `DeliveredAt`. In marcia vale DIS-12.
   Verso un agente: messaggio d'orchestrazione (`AgentMessage`), senza AMA verso l'owner.
6. **Scelta.** L'owner (o il coordinatore, per un dissenso fra agenti) sceglie; `Decide` registra, e conta per la controparte solo se `Decide.At` ≥ `DeliveredAt` (DIS-06). Contro Carlo:
   Carlo esegue e tace sul tema fino all'esito (DIS-07).
7. **Esito.** A `ResolveBy` il codice esegue `CheckRef` da `Due()` e `DissentResolver` decide (DIS-05). Aggiornamento di entrambe le parti (DIS-06), prove a FID, eventuale incidente (DIS-13).
8. **Comunicazione.** Un `FollowUp` a modello fisso (DIS-11). Nessun commento, nessun «te l'avevo detto».
9. **La volta dopo.** Il nuovo storico cambia solo la forma della prossima frase (DIS-D5).

## 5. Difese

- **Riscrivere la storia.** Riga d'audit per evento e righe solo aggiunte (DIS-04, DIS-S2); un test prova che una
  modifica a `DeciderSpec` dà un hash che non coincide con l'audit.
- **Giudizio a posteriori.** Il vincitore lo dà la regola chiusa scritta prima (DIS-D2); l'owner riferisce un fatto,
  non un verdetto (DIS-S3).
- **Pressione sull'owner.** Una sola frase, guard AMA, nessun richiamo allo storico (DIS-10), nessuna urgenza senza
  `DeadlineRef` (AMA-D3), ripetizione bloccata (DIS-07). Art. 5(1)(a) AI Act: verso l'owner Carlo «rischia» come fornitore che mette in servizio per uso proprio (art. 3(11)); la difesa vale comunque come buona pratica.
- **Scegliere solo dissensi facili.** La bozza di `DeciderSpec` la scrive il modello, quindi può scegliere. Difese:
  per ogni `Disagree` EQU con `Stakes` diverso da `Low` senza dissenso registrato resta una riga «non registrato» con
  il codice del rifiuto; la quota è nel pannello per dominio, e `IInsistencePolicy` non sale a `StateWithForecast` se
  la quota, che conta anche i `Void` e gli `Annul`, supera una soglia (da verificare).
- **Gonfiare il punteggio con esiti vicini o scelti.** `MinHorizon` e `MaxHorizonDays`; prove anteriori al sigillo
  rifiutate; osservazioni dal codice (DIS-05); annullamenti solo dell'owner (DIS-S2).
- **Troncamento o ripristino.** P11 può tornare indietro (L23): l'ordine lo dà l'audit (DIS-04), confrontato a ogni avvio.
- **Dati sensibili.** DIS-S1; il punteggio dell'owner è dato personale suo (GDPR art. 2(2)(c), §10 punto 9).

## 6. Errori

| Caso | Comportamento |
|---|---|
| `DeciderSpec` ambigua o impossibile (DIS-02) | `Open` rifiuta con codice fisso; il disaccordo resta uno `StanceRecord` EQU. |
| `PCarlo` fuori (0, 1) o dopo la scelta | rifiutata (DIS-03); nessuna riga. |
| Osservazione tardiva (oltre `ResolveBy` più la tolleranza) | `Void` con codice; nessun punteggio (DIS-05). |
| Hash o record P11 diversi dall'audit | nuove risoluzioni bloccate; evento d'audit, banner fisso nel pannello (non soggetto a C5/C6) e riga per l'owner con Kind `EarlyWarning` (L24), `Access` minimo `Personal` (DIS-04). |
| Osservazione da sorgente sbagliata o prova anteriore al sigillo | rifiutata con codice; il dissenso resta aperto (DIS-05). |
| Annullamento senza `OwnerProof` | rifiutato e registrato (DIS-S2). |
| Guard AMA `Block` | esce la versione neutra (AMA-D8); il dissenso resta registrato. |
| P11 non disponibile | `Open` fallisce chiuso: senza perché salvato il dissenso non si sigilla. |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Dissent/`:

- `Ledger_DissentWithKnownOutcome_UpdatesScoreForBothParties` (DIS-06: dissenso con esito noto ⇒ punteggio
  aggiornato per tutte e due le parti, owner e Carlo, anche con controparte agente);
- `Ledger_OwnerDecidesAgainstCarlo_CarloExecutesAndRecordsWithoutRepeating` (DIS-07: owner decide contro Carlo ⇒
  Carlo esegue e registra, un secondo dissenso sullo stesso `ClaimKey` senza fatto nuovo è rifiutato);
- `Open_SecondDissentSameClaimKey_NewEvidenceAllowsOnce` (DIS-07);
- `Open_ChoiceAlreadyRecorded_LookedUpByLedger_Rejected` (DIS-03);
- `Open_OutcomeKnownAtBaseline_Rejected` (DIS-03);
- `Open_NoObservableOutcome_StaysStanceOnly` (DIS-01);
- `Open_AmbiguousDecider_Rejected` (DIS-02);
- `Resolver_UsesOnlyRuleWrittenBefore_NotLaterJudgement` (DIS-D2, DIS-S3);
- `Resolver_WrongSource_Rejected_DissentStaysOpen` (DIS-05);
- `Resolver_EvidenceCreatedBeforeSeal_Rejected` (DIS-05);
- `Due_CodeRunsCheckRef_ModelCannotSupplyObservation` (DIS-05);
- `OwnerStatedFact_OnlyClosedChoiceAnswer_NotExtractedFromChat` (DIS-S3);
- `Expire_PastResolveBy_VoidAsNewRow` (DIS-05);
- `Ledger_TamperedDecider_HashMismatchWithAudit` (DIS-04);
- `Ledger_LastRowsDeleted_DetectedAgainstAudit` (DIS-04);
- `Ledger_P11Restored_DetectedAndRebuiltFromAudit` (DIS-04);
- `Ledger_AuditMismatch_BlocksResolve_EarlyWarning` (DIS-04);
- `Annul_WritesNewRow_NeverRewrites` (DIS-S2);
- `Annul_WithoutOwnerProof_Rejected_AfterObservationCountedApart` (DIS-S2);
- `SensitiveStakes_AccessAtLeastConfidential` (DIS-S1);
- `OutcomeText_NoRawToolValue_AmaChecked` (DIS-S5);
- `Why_StoredInP11WithAccess_LedgerHasOnlyRefs` (DIS-S1);
- `Ledger_LostDissent_NeverDeletedOrHidden` (DIS-D7);
- `LostDetector_HighConfidenceLoss_EmitsEstimateIncident` (DIS-13);
- `Insistence_BelowSample_StateUncalibrated` (DIS-09);
- `Insistence_NegativeSkill_NoteExceptMandatoryStakes` (DIS-09);
- `Insistence_HighSkill_StateWithForecast`;
- `Phrase_FormChosenByCode_NotModel` (DIS-08);
- `Phrase_NeverCitesTrackRecord_AmaChecked` (DIS-10);
- `Outcome_SameFixedTemplateWhoeverWins_FollowUpKind` (DIS-11);
- `Outcome_WhileDriving_WaitsUntilAllowsChannel` (DIS-12);
- `NewDissent_WhileDriving_WaitsForConfirmedStop` (DIS-12);
- `Panel_ShowsAllDissents_BothScores` (DIS-14);
- `Score_NeverChangesAutonomy_EvenThroughFid` (DIS-S4);
- `UnregisteredDisagreeQuota_CapsInsistence` (§5);
- `Brier_ComputedFromSealedP_BothSides_NeitherIsLossForBoth`;
- `Decide_BeforeDelivery_CounterpartNotScored` (DIS-06);
- `UntrustedObservation_Rejected` (DIS-05);
- `TrackRecord_CountsVoidAndAnnul` (DIS-06).

## 8. Rischi noti

- **Pochi dissensi risolvibili.** Il punteggio cresce piano (DIS-09).
- **Gara.** Contare chi ha ragione può diventarlo: testo fisso (DIS-11), niente storico (DIS-10).
- **Piaggeria al contrario.** Con abilità bassa Carlo potrebbe tacere troppo: il livello minimo è `Note` (il silenzio è DIS-Q4 B); sulle poste obbligatorie `State` (DIS-09). SycEval 2025: il cedere giusto (progressivo)
  differisce dallo sbagliato; la forma si abbassa, la posizione no.
- **Esiti che dipendono dalla scelta.** Se l'owner segue Carlo, l'alternativa non si osserva mai: l'esito
  vale solo se `DeciderSpec` lo rende osservabile anche così; altrimenti `Void` (da verificare la quota, §10).

## 9. Fasi

- **Fase 1 (dichiarata semplice):** registro con riga d'audit per evento, dissensi con l'owner da `StanceRecord` EQU, risoluzione con
  `ToolResult`, `TestRun` e `OwnerStatedFact`, Brier e conteggi per le due parti, tre livelli di forma, ricalibrazione a classi, `FollowUp` a modello fisso, pannello in sola lettura.
- **Fase 2:** dissensi con gli agenti (obiezioni SPECCHIO contestate, risultati d'agente), probabilità della
  controparte agente, `Measurement` e `Document` automatici; ricalibrazione isotonica per dominio.
- **Fase 3:** dibattito fra agenti davanti a un giudice (Khan et al. 2024); il punteggio resta sull'esito osservato.

## 10. Da verificare prima del piano

1. SPECCHIO (madre): `SelfTrust` (FID §3 punto 7) accetta come prova le coppie (`PCarlo`, esito) di un dissenso;
   oggi `ISelfForecastSink` prende solo `SelfForecast` legate a una consegna; etichetta «esito di dissenso» (DIS-S4).
   Inoltre `Objection` ha bisogno di un Id e di uno stato «contestata» per `ObjectionRef` (DIS-01 b); fino ad allora `SpecchioObjection` resta in fase 2.
2. FID: etichetta «esito di dissenso» nel registro delle prove (fiducia sull'owner per ambito, FID D5, e sull'agente), **esclusa** dagli ingressi di `AutonomyLedger` e `ActionGateway` (DIS-S4). Senza, DIS-06 non manda prove a FID.
3. P11 (L23): `kind` `dissent`, tabella derivata `dissent_ledger` e una colonna `Access` sul record (oggi `MemoryItem`,
   `MemoryModels.cs:46-64`, non l'ha) da registrare nella migrazione di P11.
4. EQU: `ClaimKey`, `StanceRecord.Id` e l'ora della decisione dell'owner sullo stesso `ClaimKey` (letta da `Open`,
   DIS-03) leggibili da un'altra spec.
5. AMA: la voce «richiamo allo storico come leva» (DIS-10) va nel suo lessico chiuso.
6. `AgentMessage.Sender` come identità stabile della controparte (oggi un id d'agente), anche al cambio di modello.
7. Valori: `MinHorizon` (proposta 24 h), `MaxHorizonDays` (proposta 90), `MinResolved` (proposta 10), `HighSkill` (proposta 0,2), `OverconfidentP`
   (proposta 0,8), classi di ricalibrazione: da verificare con i primi dati.
8. Quota di dissensi `Void` perché l'alternativa non è osservabile (§8).
9. GDPR art. 2(2)(c): punteggio dell'owner in uso personale; se il prodotto fosse distribuito, «rischia». Cancellazione vera dei dati di terzi nei record solo aggiunte (C18, CTZ): da definire con P11.
10. EFV: `FactSource` e `IEffectProbe` leggibili da DIS per `DeciderObservation` (DIS-05); canale: ricevuta di consegna per `DeliveredAt` (DIS-06).
11. RFC-008/009/020 non lette.

### Fonti

- *ForecastBench* (Karger e al., ICLR 2025, arXiv 2409.19839): risposta ignota alla previsione ⇒ DIS-D1.
- *Approaching Human-Level Forecasting with Language Models* (Halawi e al., 2024, arXiv 2402.18563): previsioni
  misurate con il Brier su esiti reali ⇒ DIS-D2, DIS-D4.
- *SycEval* (Fanous e al., 2025, arXiv 2502.08177; AIES): cedimento progressivo contro regressivo ⇒ DIS-D5, §8.
- *Debating with More Persuasive LLMs Leads to More Truthful Answers* (Khan e al., ICML 2024, arXiv 2402.06782):
  il dibattito aiuta un giudice ⇒ DIS-D4, fase 3.
- Regolamento (UE) 2024/1689 (AI Act), art. 5(1)(a), art. 3(11): niente manipolazione ⇒ DIS-D3, §5.

## 11. Punti aperti per l'owner

| Id | Domanda | A | B | Prevedo |
|---|---|---|---|---|
| DIS-Q1 | Carlo ti chiede una tua probabilità quando dissenti? | No: si registra solo se avevi ragione o no; nessuna domanda in più per te. | Sì, facoltativa: se la dai, ricevi anche tu un Brier. | A, p=0.7 |
| DIS-Q2 | Quali disaccordi diventano dissensi registrati? | Solo quelli con un esito osservabile entro 90 giorni; gli altri restano solo nel registro EQU. | Tutti; quelli senza esito osservabile restano aperti finché non scadono come `Void`. | A, p=0.75 |
| DIS-Q3 | Come ti arriva l'esito? | Un messaggio breve a modello fisso, uguale chiunque abbia ragione. | Nessun messaggio: l'esito si vede solo nel pannello. | A, p=0.65 |
| DIS-Q4 | Nei domini dove Carlo sbaglia spesso, sulle poste basse? | Una riga «ho un dubbio» con il perché, una volta. | Silenzio: il dissenso si registra ma non si dice. | A, p=0.8 |

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — prima stesura (base `30400024`): estensione di SPECCHIO D2,
  confini letti L13, L23, L24, L27; 5 fonti primarie 2024-2026.
- 2026-11-03 — dopo le revisioni: scelta e `Baseline` letti da `Open`, `Expire`, riga d'audit per evento, osservazioni dal codice,
  annullamento con `OwnerProof`, punteggio fuori dall'autonomia, `Confidential` sulle poste sensibili.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G8 (DIS-06, DIS-12, §4 punto 5, §6, DIS-05, esiti censurati, DIS-11)
- 2026-11-03 — rev. 2 — ricontrollo del critico G8
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
