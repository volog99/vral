# Ricorrenze e tempo vissuto — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud RICORRENZE-SPEC1) |

Nessun codice nuovo. Questa spec dà a Carlo il **calendario vissuto**:
- anniversari e date dell'owner (compleanni, ricorrenze di famiglia, date importanti), con i dati sensibili nel caveau;
- scadenze personali con anticipo giusto: patente C/CE, CQC, carta tachigrafica, visita medica, revisione e bollo, 730;
- «un anno fa»: un ricordo saliente dello stesso giorno, con misura e senza invadenza;
- i ritmi della settimana e dei turni, come contesto che le altre spec leggono.

Input: `docs/research/briefs/UMANO-comune.md`. Progetto, non prova; ciò che non ho verificato è «da verificare».

**Confini** (`docs/research/briefs/UMANO-confini.md`, vincolanti): RICORRENZE è proprietaria di **C4** («un anno fa»
per importanza), **C8** (classe `Quiet`/`Important`) e **C13** (`IOwnerClock`). Usa **C5** (tetto unico di PRESENZA),
**C6** (`StopPolicy`: lo stop del check-in `Recurrence` è di PRESENZA, RI-11), **C11** (compartimenti del caveau),
**C17** (prefisso RI-), **C18** (niente cancellazione: si archivia, RI-12), **C19** (`Access` del candidato, RI-14),
**C22** (ATTENZIONE «Modello della situazione» legge `RhythmContext`), **C25** (nessuna zona «chiede sempre»).

## Rapporti con codice e spec esistenti

**Codice che c'è già** (localizzato con `powershell -NoProfile -File scripts/ref.ps1 <Simbolo>` sulla base `e06cd1eb`):

| Simbolo | Dove (ref.ps1) | Cosa dà a questa spec |
|---|---|---|
| `MorningSummaryService` | `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344`; `BuildAsync` `:152-161` | Riepilogo del mattino senza modello (TASK-049a); qui la sezione «Ricorrenze» (R1). |
| `BudgetService.Occurrences` | `src/Ryzhuk.Assistant.Core/Budget/BudgetService.cs:482-509` | Scadenze ricorrenti dal giorno d'inizio (`AddMonths(n * step)`): il 31 non scivola. Stessa regola qui (D3); le spese restano nel bilancio. |
| `BudgetRecurrences` | `src/Ryzhuk.Assistant.Core/Budget/BudgetModels.cs:16-32` | Ricorrenze mensili e annuali del bilancio: solo soldi. |
| `BudgetService` (ctor) / `GoalService` (ctor) | `BudgetService.cs:39-46`; `src/Ryzhuk.Assistant.Core/Goals/GoalService.cs:34-39` | Il tempo entra come `TimeProvider` iniettato: lo stesso schema vale per tutti i pezzi nuovi (RI-9). |
| `GoalService` | `GoalService.cs:6-505` | Una scadenza vicina diventa una proposta di obiettivo (D6), dentro il grafo unico di OBIETTIVI D1. |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | Una riga per ogni avviso e scelta dell'owner, senza testo sensibile. |
| `LocalSecretBox` | `src/Ryzhuk.Assistant.Core/Security/LocalSecretBox.cs:6-60` | DPAPI per segreti di basso valore: **non** ospita date di famiglia (quelle vanno nel caveau, §5). |

Cercati e **non trovati** come tipi con `ref.ps1`: `Anniversary`, `Reminder`, `Recurrence`, `Shift`, `IClock`, `RecurringExpense`
(esiste solo la proprietà testuale `BudgetEntry.Recurrence`, `BudgetModels.cs:55`, del bilancio).
Nel codice non c'è `Europe/Rome` né `FindSystemTimeZoneById` (grep su `src/`): il riepilogo usa il fuso della macchina
(`_time.LocalTimeZone`, `MorningSummaryService.cs:159`), nessuno usa il fuso dell'owner.
Orologi finti da `TimeProvider` esistono nei test (`tests/Ryzhuk.Assistant.Tests/EventLogStoreTests.cs:625`).

**Spec sorelle** (lette con `git show origin/task/<ramo>:<file>` e grep; sono progetto, non prova). Ciò che coprono è
citato, non riscritto:

| Spec (ramo) | Sezione | Cosa dà a questa spec |
|---|---|---|
| Episodi (`2026-11-02-episodi-design.md`) | §3 `Episode.When`, `InitialImportance`, `EpisodeRecall.InRange` | «Anniversari e un anno fa» sono di qui: `InRange` più `InitialImportance` o pin, mai `Salience` (Score di OBLIO, C3/C4). FP4 di EPISODI (eventi dal calendario): regola D8. |
| Obiettivi (`task/OBIETTIVI-SPEC1`) | D1 grafo unico; D7 e FR-8 `RoutineMiner` + `RoutineRegistry` | Le routine scoperte sono di OBIETTIVI; qui si **legge** il registro e si aggiunge solo il calendario dei turni dichiarato (D9). |
| Canali (`task/CANALI-SPEC1`) | D5 livelli P0-P3 e `PriorityTable`; `NotificationHub`; `QuietHoursPolicy` (fuso Europe/Rome, orologio iniettato); D12 modalità guida; CN-S2 | Ogni avviso passa dal `NotificationHub`; silenzio e guida sono di CANALI; `privato`/`caveau` fuori dall'app → «aprilo nell'app». |
| Verifica owner e caveau (`task/CASA-SPEC1`, `2026-11-01-verifica-owner-design.md`) | §8.1 scheda in chiaro + valore cifrato; §8.2 chiavi | Le date sensibili vivono nel caveau (§5). Non si crea un secondo caveau. |
| Memoria P11 (`task/CASA-SPEC1`, `2026-10-31-memoria-design.md`) | §4.3 record (`valid_from`/`valid_to`, `access`) | Un'ancora non sensibile è un record P11 con un campo di ricorrenza; niente secondo deposito (D1). |
| Archivio (`task/CASA-SPEC1`, `2026-10-31-archivio-memoria-design.md`) | §6 date relative risolte in codice in Europe/Rome; §13 cartelle `AAAA\MM\AAAA-MM-GG` | Si riusa il risolutore delle date relative; non se ne scrive un secondo. |
| Fiducia (`task/FIDUCIA-SPEC1`) | §13 `EntityDossier`, sezione «impegni (promesse, debiti, appuntamenti, scadenze)»; D3 dati di famiglia nel caveau | Le scadenze **verso altri** stanno nel fascicolo; qui solo quelle dell'owner. |
| Strumenti (`task/STRUMENTI-SPEC1`) | S6 `GoogleConnector`, calendario dell'owner; S3 `AutonomyLedger` | Calendario Google come sorgente di R5; ogni azione (prenotare, pagare) passa dal varco di STRUMENTI. |
| Economia (`task/ECONOMIA-SPEC1`) | `SubscriptionBook`, ogni abbonamento con data di revisione | Abbonamenti e rinnovi a pagamento restano lì; qui non si duplicano. |
| Porta del cervello e Mente (`task/CERVELLO-SPEC1`, `task/MENTE-SPEC1`) | PC-05 classi; MC-10 prima persona solo con misura | Un'ancora `caveau` non entra mai in un prompt cloud; «mi ricordo che…» solo con citazione. |
| Voce (`task/VOCE-SPEC1`) | FR-11 | Nessuna emozione dedotta da voce o volto, neanche per scegliere il tono di una ricorrenza. |
| Cura (`2026-11-02-cura-benessere-design.md`) | D2 ore di guida (Reg. 561/2006); `WellbeingSignal` (C10) | Fatica e guida sono di CURA; qui solo `RhythmContext`, che CURA legge. |
| Presenza (`2026-11-02-presenza-design.md`) | §3.2 `CheckInKind.Recurrence`, PR-08, PR-16, PR-18, `StopPolicy` | Una ricorrenza `Important` o fissata diventa un candidato `Recurrence` con l'`Access` dell'ancora; budget, momento, veto di canale e «basta» sono di PRESENZA (C5, C6, C8, C19). |
| Oblio (`2026-11-02-oblio-salienza-design.md`) | `SalienceStore` (C3) | Il decadimento è di OBLIO; qui non si usa lo Score (C4). |

## 1. Decisioni

| Id | Decisione | Perché / fonte |
|---|---|---|
| D1 | **Un solo deposito per le date.** Un'ancora (`DateAnchor`) non sensibile è un record P11 con il campo `recurrence`; un'ancora sensibile è una voce del caveau. L'indice delle prossime occorrenze (`OccurrenceIndex`) è derivato e si ricostruisce. | Brief comune, vincoli 5 e 7; P11 §4.3; VERIF §8.1 |
| D2 | **Le date restano date locali**, non istanti UTC; il fuso lo dà l'`IOwnerClock` (C13): scadenze legali e di documenti in `Europe/Rome`, compleanni e momenti personali nel fuso dove l'owner si trova (dal telefono), in mancanza `Europe/Rome`. L'istante si calcola solo quando serve. | RFC 9557 (IETF, 2024): l'offset da solo non basta, serve il nome IANA del fuso; UMANO-confini C13. |
| D3 | **Ogni occorrenza si calcola dall'ancora**, mai dalla precedente: il 31 e il 29 febbraio non scivolano. Il 29 febbraio negli anni non bisestili va al **28 febbraio** per default, al 1° marzo se l'owner lo sceglie per quell'ancora (FP1). Per le **scadenze** vale sempre il giorno prima utile (28 febbraio): sbagliare in anticipo è sicuro. | `BudgetService.Occurrences` (`BudgetService.cs:482-509`) usa già `AddMonths` dall'inizio, che in .NET porta il 29/2 al 28/2. |
| D4 | **Scadenze con anticipo per tipo.** Ogni tipo ha i suoi anticipi (es. CQC: corso di 35 ore da prenotare mesi prima; patente C/CE: visita medica). Gli anticipi sono configurazione, non codice, e si rivedono con l'owner. | `life_domains_trucker.md`: «a dozen independent expiry clocks»; «CQC courses must be booked months ahead». |
| D5 | **«Un anno fa» con misura**: al massimo **un** ricordo al giorno, solo nel riepilogo del mattino o su richiesta, mai una spinta a parte. Si sceglie per **importanza** (P11 `importance`, cioè `RyzhukOsMemoryCandidate.Importance` in `RyzhukOsAdapterModels.cs:234`, o EPISODI `InitialImportance`) sopra una soglia, oppure per pin; mai per lo Score di OBLIO, che decade (C4). Se nessuno passa, niente. | Pixel Daily Hub sospeso a settembre 2025 («several alerts a day felt like nuisance», TechRadar/Android Central); ChatGPT Pulse chiuso il 17 giugno 2026 (OpenAI Help; il perché è da verificare). |
| D6 | **Una scadenza non è solo un avviso**: entrato l'anticipo, diventa una proposta di obiettivo dell'owner nel grafo di OBIETTIVI (D1), con la scadenza come `DeadlineUtc` e la fonte citata. Le azioni (prenotare, pagare) passano dal varco di STRUMENTI al livello del loro tipo. | OBIETTIVI D1, D5; STRUMENTI S3; brief comune vincolo 6 (nessuna zona «chiede sempre») |
| D7 | **Importanza da segni oggettivi, mai da emozioni.** Un episodio con esito negativo (lutto dichiarato, errore costoso) non torna in «un anno fa» se l'owner non l'ha fissato. Le ricorrenze tristi dichiarate dall'owner portano il segno `Unspoken` e Carlo non le nomina per primo. | AI Act art. 5 e art. 50; VOCE FR-11; *Generative Agents* (Park et al., 2023): richiamo per recenza × importanza × pertinenza. |
| D8 | **Nessuna data nasce da contenuto altrui.** Una mail «il tuo anniversario è…» o un evento di calendario condiviso producono solo una **proposta** che l'owner conferma; mai un'ancora diretta. | CANALI CN-S5 (il contenuto in arrivo non scrive memoria); EPISODI FP4 |
| D9 | **Ritmi**: la settimana e i turni sono un **contesto** (`RhythmContext`) che le altre spec leggono: giorno di lavoro o di riposo, fase del turno, ore al prossimo turno. I turni si dichiarano; quelli scoperti vengono dal `RoutineMiner` di OBIETTIVI. | OBIETTIVI D7; `autonomy_primary.md`: consegnare il non urgente ai punti di pausa («end of a drive or shift… at fixed digest times») |
| D10 | **Riepilogo, non pioggia.** Le ricorrenze entrano nel riepilogo del mattino come una sezione con al massimo 3 righe; un avviso a parte solo quando una scadenza è all'ultimo anticipo (P1). Mai P0. Una ricorrenza personale `Important` esce a parte solo come candidato di PRESENZA (C5, C8). | Gemini Daily Brief (Google I/O, 2026): un riepilogo unico di posta, calendario e compiti; CANALI D5 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| RI-1 | Un'ancora ha tipo, regola, fuso IANA, politica del 29/2, anticipi, classe d'accesso, origine citata. |
| RI-2 | Le occorrenze di un intervallo si calcolano in modo puro e deterministico da ancora, fuso e intervallo. |
| RI-3 | Ogni ancora che nomina una persona (compleanno, anniversario, data di famiglia), la salute o un documento personale (numero, foto) vive nel caveau. Nel dubbio vale la classe più stretta (PORTA PC-05). Compartimenti (C11): persone e ricorrenze di famiglia → «Persone e date»; date di salute → «Salute e benessere»; numeri e foto dei documenti → «Documenti». Fuori restano solo id opaco, compartimento, data locale della prossima occorrenza e il segno «29/2» (§5.1); tipo, nome e `Unspoken` stanno nel valore cifrato. |
| RI-4 | Il riepilogo del mattino ha la sezione «Ricorrenze»: oggi, nei prossimi 7 giorni, scadenze nell'anticipo; massimo 3 righe, il resto con «altre N». Ogni riga di classe `privato` o più alta, fuori dall'app, diventa il testo generico di CANALI CN-S2. Le ancore `Unspoken` non compaiono mai (né riga né conteggio). |
| RI-5 | Ogni scadenza entrata nell'anticipo genera una sola proposta di obiettivo (chiave di deduplica `anchorId + occorrenza + anticipo`). Outbox: la chiave si scrive **prima** della consegna come `pending` e passa a `delivered` dopo; al riavvio una `pending` si riconsegna con la stessa chiave come chiave d'idempotenza dell'envelope, che il `NotificationHub` scarta se già vista. Consegna almeno una volta, effetto una volta. Un avviso bloccato dall'arresto d'emergenza resta `pending` e parte una volta quando l'arresto finisce. |
| RI-6 | «Un anno fa»: al massimo un ricordo al giorno, citato (`[episodio#id]`), sopra soglia di importanza o fissato (D5), escluso ciò che è `Unspoken`, nascosto o con esito negativo non fissato. |
| RI-7 | Il 28 febbraio di un anno non bisestile «un anno fa» copre anche il 29 febbraio dell'anno prima; il 29 febbraio guarda il 28 febbraio dell'anno prima. |
| RI-8 | `RhythmContext` dà: tipo di giorno, fase del turno, ore al prossimo turno e alla fine del turno, con la fonte (dichiarato o scoperto). |
| RI-9 | Ogni pezzo riceve il tempo da `IOwnerClock` (sopra `TimeProvider` iniettato) con le regole di D2; nessun `DateTime.Now`. Anche `MorningSummaryService` passa a questo orologio al posto di `_time.LocalTimeZone` (`MorningSummaryService.cs:159`), così riepilogo e ricorrenze concordano sul giorno. |
| RI-10 | Ogni avviso passa dal `NotificationHub` di CANALI con tipo d'evento `recurrence.*`; il livello lo decide la `PriorityTable`. |
| RI-11 | «Non ricordarmelo» per un'ancora, un tipo o un giorno si registra nell'`AuditLedger` (id e hash, mai testo) e vale finché l'owner non lo revoca. Il check-in `Recurrence` si ferma **subito**, da ogni canale, con lo `StopPolicy` di PRESENZA (PR-08, C6). Per digest e scadenze, ogni comando che **toglie** un avviso o cambia una data («non ricordarmelo», «fatto», «ritira», fusione) è un'azione di zona di VERIF §7: da un canale a verifica debole (Telegram, VERIF §5) serve la conferma sul telefono. Una scadenza legale tiene sempre l'ultimo anticipo. |
| RI-12 | Nessuna cancellazione: ancore ritirate e scadenze superate si archiviano con il motivo (OBIETTIVI D12). |
| RI-13 | Nessuna ancora nasce **né cambia** (nuova data, rinnovo, silenzio, ritiro) da contenuto esterno senza conferma dell'owner (D8). La proposta porta il segno d'origine esterna, che passa anche all'obiettivo proposto (D6). |
| RI-14 | Classi d'accesso senza buchi, gli stessi livelli di PRESENZA `Access` (C19): `internal`→P11 `internal`/PORTA `normale`; `personal`→P11 `personal`/PORTA `privato`; `confidential`→P11 `confidential`/PORTA `privato`, solo modelli e canali locali; `secret`→P11 `secret`/PORTA `caveau`; `caveau`→caveau VERIF §8/PORTA `caveau`. Sconosciuto ⇒ `caveau`. Il candidato `Recurrence` porta l'`Access` dell'ancora; `secret` e `caveau` escono solo come «hai una cosa nel caveau» (PRESENZA PR-18). |
| RI-15 | Classe (C8): `Quiet` → solo riepilogo del mattino; `Important` o pin → anche un candidato `Recurrence` a PRESENZA, che decide budget e momento. Le scadenze non passano da qui: restano proposte d'obiettivo e avvisi di lavoro (D6, D10). |

## 3. Pezzi

Namespace proposto: `Ryzhuk.Assistant.Core.Recurrences`. Nomi in inglese, nessuno esiste oggi (§Rapporti).

```
DateAnchor
  Id                ULID
  Kind              birthday | anniversary | owner_date | personal_deadline | shift_pattern
  Rule              RecurrenceRule
  TimeZoneId        "Europe/Rome" per le scadenze; null = fuso corrente dell'owner da IOwnerClock (D2)
  LeapDayPolicy     Feb28 | Mar1                    (solo se la data di partenza è il 29/2)
  LeadTimes         IReadOnlyList<TimeSpan>         (es. 180d, 60d, 14d per la CQC; da configurazione)
  Access            internal | personal | confidential | secret | caveau   (RI-14, C19; persone/salute/documenti: caveau)
  Label             testo pubblico breve; per Access=caveau sempre "ricorrenza riservata"
  VaultRef          id della voce del caveau (solo Access=caveau)
  Unspoken          bool  (D7: ricorrenza triste, Carlo non la nomina per primo)
  Class             Quiet | Important   (C8, RI-15; default Quiet, Important o pin li sceglie l'owner)
  Origin            SourceRefs[] (messaggio dell'owner, documento, proposta confermata)
  Version, ArchivedReason?

RecurrenceRule  (unione chiusa)
  Once(DateOnly)                     scadenza singola
  Yearly(DateOnly start)             compleanni, anniversari
  EveryYears(DateOnly start, int n)  validità di documenti (es. CQC 5 anni)
  Weekly(DayOfWeek[] days, TimeOnly? at)
  ShiftCycle(DateOnly epoch, ShiftSlot[] cycle)  turni a rotazione dichiarati
```

| Tipo | Ruolo |
|---|---|
| `OccurrenceCalculator` | Puro e statico: `Between(DateAnchor, DateOnly from, DateOnly to)` → `Occurrence(LocalDate, Instant?, Index)`. Calcola dall'ancora (D3), applica `LeapDayPolicy`, converte in istante solo con `TimeZoneInfo` del nome IANA; un'ora che non esiste (cambio dell'ora legale) va avanti della durata del salto (02:30 → 03:30), un'ora doppia alla prima. |
| `IOwnerClock` | `Today(kind)`, `ZoneFor(kind)`: `Europe/Rome` per scadenze legali e di documenti; per il resto il fuso dal telefono (vecchio di oltre 24 ore → `Europe/Rome`). Lo usano anche il riepilogo (RI-9) e PRESENZA (giorno del budget). |
| `IAnchorStore` | Legge le ancore da P11 (`recurrence` sui record) e dal caveau (solo schede, mai valori). Nessun metodo di cancellazione. |
| `OccurrenceIndex` | Tabella derivata in `memoria.db`: `anchor_id`, `next_local_date`, `lead_due`, `access`. Si ricostruisce da `IAnchorStore`. Non contiene etichette `caveau`; le ancore `Unspoken` non hanno righe. |
| `DeadlineRegister` | Tipi di scadenza con anticipi di default (patente, CQC, carta tachigrafica, visita medica, ADR se presente, revisione, bollo, 730, CIE). Valori «da verificare» con l'owner (§10). |
| `DeadlineGoalProposer` | Anticipo entrato → proposta a `GoalService` (D6), una volta per chiave (RI-5). |
| `OnThisDay` | `Pick(DateOnly today)` → al massimo un `EpisodeRef` da `EpisodeRecall.InRange` (EPISODI §3) sugli stessi giorni degli anni passati, per importanza o pin (D5), filtri di RI-6/RI-7. |
| `ShiftCalendar` | Turni dichiarati (`ShiftCycle`) più correzioni puntuali («domani faccio notte»). |
| `RhythmContext` | `Now()` → `RhythmSnapshot(DayKind, ShiftPhase?, HoursToNextShift?, HoursToShiftEnd?, Source)`. Legge `ShiftCalendar` e il `RoutineRegistry` di OBIETTIVI. Lo leggono CANALI, CURA, PRESENZA. |
| `RecurrenceDigestSection` | Sezione «Ricorrenze» per `MorningSummaryService` (RI-4). |
| `RecurrenceNotifier` | `NotificationEnvelope` di scadenza (`recurrence.deadline.lead`, `.last`) con l'outbox di RI-5; per le `Important` un `CheckInCandidate` `Recurrence` a PRESENZA (RI-15). |
| `RecurrenceOwnerCommands` | «Non ricordarmelo», «fissa», «è triste» (`Unspoken`), «ritira»: comandi registrati nell'`AuditLedger`. |

## 4. Flusso

1. **Nascita di un'ancora.** «Il 12 maggio è il compleanno di mia madre», «la CQC scade il 3/4/2028»: il risolutore
   dell'archivio (§6) dà la data, il tipo si sceglie per regola (il modello propone). Famiglia, salute o documento →
   caveau; altrimenti record P11. Conferma breve.
2. **Proposta da fuori.** Un evento del calendario o una mail con una data → proposta nel vassoio, mai ancora (D8).
3. **Ogni notte** (dopo le 00:05 nel fuso dell'`IOwnerClock`) l'`OccurrenceIndex` si aggiorna per i prossimi 400 giorni.
4. **Mattino.** Sezione «Ricorrenze» (RI-4) più al massimo un «un anno fa»; fuori dall'app le righe `privato` o più
   alte hanno solo il testo generico di CANALI CN-S2; le `Unspoken` non compaiono.
5. **Anticipo entrato** → `DeadlineGoalProposer` → proposta di obiettivo; all'ultimo anticipo un avviso P1 a parte.
6. **Consegna.** Ogni avviso è un `NotificationEnvelope`; ore di silenzio, guida e presenza le decide CANALI.
7. **Durante il giorno** CANALI, CURA, PRESENZA e ATTENZIONE leggono `RhythmContext.Now()`.
8. **Dopo l'occorrenza**: «non ricordarmelo» (RI-11), «fatto» (scadenza rinnovata → nuova data, versione nuova).

## 5. Difese

1. **Dove vivono le date sensibili: nel caveau** di VERIF §8, compartimenti «Persone e date» (famiglia), «Salute e
   benessere» (visite, ricoveri), «Documenti» (numeri, foto) (C11). **In chiaro** (scheda): id opaco, compartimento,
   data locale della prossima occorrenza, segno «29/2», classe `caveau` (solo locale, mai cloud né ricerca). **Cifrati**
   (valore): tipo, nome, legame, anno di nascita, `Unspoken`, numero e foto del documento. Nessun secondo caveau.
   Indice, log, `AuditLedger` e Telegram non vedono altro; il testo pieno solo nell'app o nel pannello dopo lo sblocco
   (CN-S2). In R1, senza caveau, un'ancora con persona o salute **si rifiuta** con spiegazione: nessun record né log.
   **`Unspoken` nel caveau**: la data esce anche dalla scheda, così la ricostruzione notturna non crea righe. `Unspoken` non si applica a
   `personal_deadline`: una scadenza legale tiene sempre l'ultimo anticipo (RI-11).
2. **Nessun prompt cloud con dati `confidential`, `secret` o `caveau`** (PORTA PC-05, MENTE MC-S7, C19): gli auguri li
   scrive un modello locale o l'owner.
3. **Iniezione**: contenuto esterno → solo proposta (D8, RI-13). Test dedicato (§7).
4. **Nessuna emozione dedotta** (D7, VOCE FR-11, AI Act art. 5): il segno `Unspoken` lo mette l'owner; Carlo non lo indovina.
5. **Trasparenza** (AI Act art. 50): un «un anno fa» dice da dove viene (citazione dell'episodio) e che lo ha scelto Carlo.
6. **Scadenze legali**: Carlo non dichiara mai la validità di un documento come certa; la data viene dall'owner o dal
   documento, con la fonte; le regole (durata CQC, anticipo) sono configurazione «da verificare».
7. **Arresto d'emergenza**: blocca proposte e avvisi; il calcolo resta in sola lettura.

## 6. Errori

| Errore | Comportamento |
|---|---|
| Fuso `Europe/Rome` non trovato (ICU assente) | Nessun avviso a orario; le ancore di sola data restano nel riepilogo; riga d'audit `recurrence.tz_missing`; avviso all'owner nel pannello. Mai ripiego silenzioso su UTC. |
| Caveau chiuso (es. attesa di 24 ore dopo un ripristino, CONTINUITA C9) | La riga diventa «ricorrenza riservata: caveau chiuso»; nessun dato inventato. |
| Fuso del telefono assente o vecchio (> 24 ore) | `IOwnerClock` usa `Europe/Rome`; il riepilogo lo dice in una riga. |
| Data ambigua («3/4») | Il risolutore chiede «3 aprile o 4 marzo?», mai una scelta muta. |
| Orologio che salta (ritorno da sospensione, cambio ora) | L'indice si ricalcola; la chiave di deduplica evita il doppio avviso. |
| Ancora duplicata | Proposta di fusione; si conservano le due versioni. |
| `EpisodeRecall` non disponibile | Niente «un anno fa» quel giorno; il resto del riepilogo esce. |
| Scrittura d'audit fallita su un comando dell'owner | Comando rifiutato con messaggio esplicito (regola di sicurezza «fail closed»). |

## 7. Test

Tutti con orologio finto derivato da `TimeProvider` (come `EventLogStoreTests.cs:625`) e fuso per nome.

**Fuso (Europe/Rome):**
- `OccurrenceCalculator_DateOnlyAnchor_StaysOnLocalDate_WhenUtcIsPreviousDay` (1° gennaio, 31/12 23:30 UTC = oggi).
- `OccurrenceCalculator_SpringForward_MissingHour_MovesToNextValidHour` (02:30 del 30/3/2025 → 03:30).
- `OccurrenceCalculator_FallBack_RepeatedHour_FiresOnce` (02:30 del 26/10/2025 → un avviso, la prima).
- `QuietHours_And_Recurrence_UseSameZone`; `Digest_And_Recurrences_UseSameOwnerClock` (stesso giorno).
- `OwnerAbroad_Birthday_UsesPhoneZone_DeadlineStaysRome` (owner a Lisbona).
- `MissingTimeZone_NoTimedNotice_AuditRecorded` (riga `recurrence.tz_missing`).

**29 febbraio:**
- `Yearly_Feb29_NonLeapYear_DefaultFeb28` (29/2/2024 → 28/2/2025 … 29/2/2028); `Yearly_Feb29_PolicyMar1` (→ 1/3/2025).
- `EveryYears_DeadlineOnFeb29_AlwaysEarlierDay` (29/2/2024 + 5 anni → 28/2/2029 anche con `Mar1`, D3).
- `OnThisDay_Feb28NonLeap_IncludesPreviousFeb29` e `OnThisDay_Feb29_LooksAtFeb28` (RI-7).
- `Yearly_Day31_DoesNotDrift` (come `BudgetService`).

**Caveau e privacy:**
- `CaveauAnchor_IndexAndAuditContainNoNameOrYear` (canary assente da indice, audit, log, envelope).
- `CaveauAnchor_CardHasOnlyIdDateAndLeapFlag` (canary in tipo, nome, `Unspoken`: fuori da scheda e ricerca).
- `R1_PersonAnchor_Refused_NoRecordTrayOrLog` (canary assente da P11, vassoio e log).
- `Digest_SkipsUnspoken_CaveauAnchor_VaultClosed` e `Unspoken_NotAllowedOnPersonalDeadline`.
- `UnknownAccess_TreatedAsCaveau`, `AccessMapping_CoversEveryValue` e `PresenceCandidate_CarriesAnchorAccess` (RI-14).
- `Digest_PrivateRows_GenericTextOutsideApp`; `Digest_SkipsUnspoken` e `Notifier_SkipsUnspoken` (RI-4, D7).
- `ExternalMail_RenewalDate_ProposalOnly_OldDeadlineKept` e `TelegramMute_LegalDeadline_NeedsPhoneConfirmation` (RI-11, RI-13);
  `TelegramMute_RecurrenceCheckIn_StopsAtOnce_NoPhoneConfirmation` (RI-11, C6).
- `EmergencyStop_Release_DeliversPendingOnce` e `Outbox_CrashAfterDelivery_NoDuplicate` (RI-5).
- `CaveauAnchor_TelegramShowsOnlyOpenInApp` (con CANALI CN-S2).
- `CaveauAnchor_NeverInCloudPrompt` (canary nei prompt dell'adattatore cloud finto).

**Comportamento:**
- `ExternalMailWithDate_CreatesProposalOnly` (D8); `Digest_MaxThreeRows_ThenOthersCount` (RI-4);
- `DeadlineLead_ProposesGoalOnce_EvenAfterRestart` (RI-5); `OnThisDay_AtMostOnePerDay_BelowThresholdNothing` (D5);
- `OnThisDay_SkipsUnspokenHiddenAndUnpinnedNegative` (D7); `OnThisDay_UsesImportanceOrPin_NeverDecayingScore` (C4);
- `QuietClass_DigestOnly_ImportantBecomesPresenceCandidate` (RI-15); `MuteCommand_RecordedAndRespected` (RI-11);
- `ShiftCycle_RotatingPattern_PhaseAndHoursToNext` (RI-8); `EmergencyStop_BlocksNoticesAndProposals`;
- con le opzioni di produzione: `DeadlineRegister_DefaultLeads_ProductionOptions`.

## 8. Rischi noti

- **Promemoria che diventano rumore** (Pixel Daily Hub, Pulse): tetto di righe, un solo «un anno fa», misura delle
  righe ignorate; se l'owner ignora una categoria per 4 settimane, Carlo propone di spegnerla.
- **Ricordo doloroso**: escludere gli esiti negativi non annulla il rischio (lutto non dichiarato). Rimedio: «non
  ricordarmelo» con un tocco, valido finché l'owner non lo revoca (RI-11).
- **Regole dei documenti che cambiano** (durata CQC, rinnovo oltre 65 anni, fonti in conflitto nelle note): anticipi
  come configurazione con data di verifica.
- **Fuso sul PC Windows**: il nome IANA dipende da ICU in .NET; da verificare sul PC dell'owner (§10).
- **Turni irregolari**: correzioni puntuali e `RoutineMiner`; `RhythmContext` dichiara fonte e incertezza.

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| R1 (**fase 1 semplice**, non il meglio) | `DateAnchor` con `Yearly`/`Once`, `OccurrenceCalculator` con fuso e 29/2, ancore dichiarate solo dall'owner e solo `internal`/`personal`, sezione «Ricorrenze» del mattino. | P11 |
| R2 | Caveau: ancore di famiglia e documenti (§5); `DeadlineRegister`, anticipi, `DeadlineGoalProposer`, avvisi via `NotificationHub`. | VERIF §8, CANALI CAN1, OBIETTIVI D1 |
| R3 | `OnThisDay` sopra `EpisodeRecall` e importanza; candidati `Recurrence` a PRESENZA. | EPISODI, PRESENZA |
| R4 | `ShiftCalendar` e `RhythmContext`; lettura del `RoutineRegistry`. | OBIETTIVI OBI6 |
| R5 (stato dell'arte) | Proposte da calendario Google (STRUMENTI S6), da foto dei documenti (OCR locale) e da notifiche del telefono; carta tachigrafica dai file DDD dell'owner. | STRUMENTI, VOCE |

## 10. Cose da verificare prima del piano

1. `TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome")` sul PC dell'owner (ICU di Windows) e sul Linux del cloud.
2. Anticipi reali per CQC (le note riportano fonti in conflitto: 18 mesi o 3,5 anni prima), patente C/CE (visita medica),
   carta tachigrafica, ADR, revisione: da verificare su fonti ufficiali e con l'owner.
3. Se P11 accetta un campo `recurrence` sul record o serve una tabella accanto: da verificare sul piano di P11.
4. Nome e firma reali di `EpisodeRecall.InRange` e del `RoutineRegistry` quando i rispettivi piani esistono.
5. Se il riepilogo del mattino ha spazio per una sezione in più senza superare i limiti di Telegram (TASK-049b).
6. VER §8.1 da estendere con i compartimenti «Persone e date», «Salute e benessere» e «Documenti» (C11). Oggi la
   scheda in chiaro di VER §8.1 porta nome e tipo: qui la scheda è più stretta (id, compartimento, data, «29/2»).
7. Come il telefono manda il suo fuso a `IOwnerClock` (Canali, app Android) e se `NotificationHub` accetta una chiave
   d'idempotenza (RI-5).

## 11. Punti aperti per l'owner

| Id | Domanda | A | B | Previsione |
|---|---|---|---|---|
| FP1 | Compleanno il 29 febbraio, negli anni non bisestili | 28 febbraio | 1° marzo | A, per ancora modificabile |
| FP2 | «Un anno fa» | uno al giorno nel riepilogo, solo se saliente | solo quando lo chiedo | A |
| FP3 | Ricorrenze tristi (lutti) | Carlo le tiene ma tace se non ne parlo io | Carlo le ricorda con tono sobrio | A |
| FP4 | Turni | li dichiaro io e li correggo | Carlo li deduce da telefono e registri, io confermo | A in R4, B dopo misura |

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| | | |

## Storico

- 2026-11-02 — prima stesura (run cloud RICORRENZE-SPEC1, base `task/RICERCA-ASSISTENTI1` `e06cd1eb`): decisioni D1-D10,
  requisiti FR-1…FR-13, fasi R1-R5, punti aperti FP1-FP4; spec sorelle lette con `git show` + grep.
- 2026-11-02 — dopo la revisione di sicurezza: mappa delle classi RI-14 con default `caveau`; scheda del caveau ridotta a
  id, data e segno «29/2»; ancore `Unspoken` fuori da riepilogo e avvisi; cambi e silenzi da fuori solo come proposta, comandi
  dell'owner come azioni di zona; chiave di deduplica scritta dopo la consegna; test relativi in §7.
- 2026-11-02 (rev. 1): correzioni dai critici esterni e da UMANO-confini.md (C4, C8, C11, C13, C17): ID RI-,
  compartimenti del caveau, «un anno fa» per importanza, `IOwnerClock` anche per il riepilogo, classe `Quiet`/`Important`
  (RI-15; il segno triste diventa `Unspoken`), outbox per RI-5, ora legale allineata al test, righe sorelle aggiornate.
- 2026-11-02 rev. 2: RI-11 (lo stop del check-in `Recurrence` è subito, via `StopPolicy` di PRESENZA; conferma sul
  telefono solo per digest e scadenze, C6); RI-14 e `Access` con `secret`, allineati a C19 e PRESENZA PR-18; confini
  C5-C25 nei Rapporti; test nuovi; testo accorciato.
- 2026-11-02: rev. 3, §8 «non ricordarmelo» vale finché l'owner non lo revoca, come RI-11.
