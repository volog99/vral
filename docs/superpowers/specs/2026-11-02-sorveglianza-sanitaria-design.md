# SORVEGLIANZA-SANITARIA — idoneità alla mansione, visite e scadenze

| Campo | Valore |
|---|---|
| Data | 2026-11-02 |
| Stato | bozza, da approvare dall'owner |
| Autore | Carlo (run cloud SORVEGLIANZA-SANITARIA-SPEC1), da rivedere con il critico |

Riga #17 del rapporto «Lacune di Carlo spec mancanti» (rev. 2): visite del medico competente, accertamenti periodici
per le patenti superiori (C, D, E), idoneità alla mansione e sue scadenze; priorità **alta**: se l'idoneità salta, il
capo non può lavorare. Prefisso dei requisiti `SAN`. La spec non interpreta nessun esito medico: tiene le date, avvisa in
tempo e custodisce il dato dove deve stare.

## Rapporti con codice e spec esistenti

| Pezzo | Dove | Rapporto |
|---|---|---|
| Valori e periodicità legali | L3, DOM `IDomainCorpus` | SAN **legge** (`Get`, `Search`); nessun intervallo, soglia o giorno nel codice. Voce `Expired`/`Missing` ⇒ «da verificare». |
| Scadenze | L5, RIC `DeadlineRegister` | SAN **non ha un registro**: iscrive le scadenze lì (RIC-5 dedupe, `IOwnerClock` C13, Europe/Rome per scadenze legali). |
| Salute | L16, CUR `WellbeingSignal` (C10) | L16 assegna a SAN l'idoneità alla mansione con la firma minima `IFitnessRegistry` / `FitnessSnapshot` (parte SAN, confini rev 1.6); i segnali dichiarati restano di CUR (CU-FR-12). FAR (estende CUR) legge `FitnessSnapshot`; CUR D6 (sonno prima della visita) legge la prossima data. |
| Caveau | C11, compartimento «Salute e benessere» | I dati stanno qui; scheda in chiaro stretta come in RIC §5.1. Codice: nessun caveau in `src/` (`scripts/ref.ps1 SecretVault`: nessun simbolo); VER §8.1 descrive solo le credenziali. |
| Memoria | `MemoryStore` (`src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:8-810`), P11 (L23) | Nessun deposito nuovo; in memoria solo `[san:<id>]`. |
| Coda cifrata | `LocalSecretBox` (`Security/LocalSecretBox.cs:6-60`) | Come CUR: caveau chiuso ⇒ coda locale cifrata, solo aggiunta. |
| Audit | `AuditLedger` (`Audit/AuditLedger.cs:16-894`) | Solo id opaco, tipo e azione. |
| Riepilogo | `MorningSummaryService` (`Summary/MorningSummaryService.cs:66-344`) | Una riga neutra, locale; vedi SAN-06. |
| Messaggi all'owner | L24, PRE (C5, C19) | SAN è una sorgente; non sceglie canale né momento. Ogni avviso è Kind `Care` (L24: salute e benessere) con `Access` `AccessClass.Caveau` e testo generico C19; il canale lo decide `IDrivingState.AllowsChannel` (L1) e in marcia tutto, anche il P1, si rimanda alla sosta (OD5). Domande e conferme: Kind `Question`, stesso `Access`, rimandate in marcia. Le scadenze di idoneità sono avvisi di scadenza legale (CU-FR-9: restano di CANALI/OBIETTIVI, C20). |

SAN possiede la parte SAN di L16: `IFitnessRegistry` e `FitnessSnapshot` di §3 coincidono con la firma minima dei confini (rev 1.6);
il resto di L16 (`WellbeingSignal`) è di CUR. I consumatori (FAR, CUR D6) chiamano solo `SnapshotAsync`. Il datore di lavoro non compare:
l'owner è «dipendente a tempo indeterminato» (OD3).

## 1. Decisioni

| ID | Decisione | Fonte | p |
|---|---|---|---|
| SAN-D1 | **Carlo ricorda, non interpreta.** Registra tipo, data dell'ultima e della prossima scadenza; non legge, non commenta e non deduce nulla dall'esito. Nessun modello vede un valore sanitario. | GDPR art. 9: sui dati propri dell'owner l'uso domestico (art. 2(2)(c)) lo esclude, quindi buona pratica; AI Act (Reg. UE 2024/1689, 2024): Carlo non è alto rischio, buona pratica (articolo in §10); se distribuito «rischia» (§10) | 0,90 |
| SAN-D2 | **Tre tipi di obbligo**: visita del medico competente (sorveglianza sanitaria), accertamento periodico per mansioni a rischio (alcol, sostanze) per le patenti C/D/E, idoneità sanitaria della patente. La CQC e la patente come documento sono di RIC/DOC (L17), non di SAN. | rapporto #17; D.Lgs. 81/2008 art. 41 (da verificare): obbligo del datore e del medico, non di Carlo | 0,85 |
| SAN-D3 | **La data viene dal documento dell'owner, non dalla legge.** La periodicità la fissa il medico competente (caso per caso): SAN usa DOM (L3) solo per un controllo di plausibilità («oltre l'intervallo massimo atteso: chiedi conferma»). Con DOM scaduta o mancante: nessun controllo, «da verificare». | Dir. (UE) 2025/2205 (2025, numero da verificare): i requisiti medici delle patenti possono cambiare; non obbliga Carlo | 0,85 |
| SAN-D4 | **Le scadenze vivono in RIC** (L5); SAN non crea un secondo registro. Anticipi lunghi (la visita si prenota con settimane di preavviso), ultimo avviso P1, dopo la scadenza avviso ripetuto fino alla conferma «rinnovata» (SAN-Q4). | RIC RI-5, RI-10 | 0,85 |
| SAN-D5 | **Il dato sanitario sta solo nel compartimento «Salute e benessere»** (L16, C11). Memoria, chat, prompt, log, Telegram e cloud ricevono `[san:<id>]` o la forma generica «hai una scadenza nel caveau» (C19). | EDPB, Linee guida 01/2025 sulla pseudonimizzazione (2025, bozza) | 0,90 |
| SAN-D6 | **Mai al datore, alla flotta o a terzi.** Il giudizio di idoneità va dal medico competente al lavoratore e al datore (da verificare, §10 punto 10); Carlo non fa da canale né da controllo a distanza. | L. 132/2025 (2025) sull'IA nel lavoro; art. 4 L. 300/1970 (CUR D10): obblighi del datore, per Carlo buona pratica | 0,90 |
| SAN-D7 | **Avanguardia, in fasi.** Fase 1: inserimento manuale (testo o voce trascritta) e promemoria. Fase 2: validità della patente letta da credenziale verificabile (patente mobile / wallet UE), senza digitare. Fase 3: foto del giudizio con OCR locale e conferma. | Reg. (UE) 2024/1183 eIDAS 2 (2024) | 0,75 |

## 2. Requisiti

| ID | Requisito |
|---|---|
| SAN-01 | L'owner registra a voce o testo «la visita del medico competente scade il …»; Carlo propone tipo e data, l'owner conferma, poi si scrive. Nessuna scrittura senza conferma (data ambigua ⇒ domanda). Proposta e conferma passano dalla conversazione o da PRE con Kind `Question` e `Access` `AccessClass.Caveau`; in marcia si rimandano alla sosta (OD5). |
| SAN-02 | Il valore (date, tipo, note) è cifrato nel compartimento «Salute e benessere»; in chiaro solo la scheda: id opaco, compartimento, prossima data locale, `AccessClass.Caveau`. |
| SAN-03 | Ogni voce iscrive una scadenza in `DeadlineRegister` (L5) con id opaco; l'anticipo che scatta produce un avviso tramite `NotificationHub` (RIC-10), una sola volta per chiave (RIC-5); la chiave di SAN è `id + anticipo` e, dopo la scadenza, `id + giorno`, così le ripetizioni di SAN-04 non confliggono con la deduplica. |
| SAN-04 | **Idoneità in scadenza ⇒ avviso in tempo.** Ai tempi degli anticipi di §4 l'avviso parte; l'ultimo è P1, e in marcia anche il P1 si rimanda alla sosta (OD5, L1). Scaduta e non confermata: avviso ripetuto fino alla conferma o al tetto di SAN-Q4. |
| SAN-05 | L'avviso è Kind `Care` (L24) con `Access` `AccessClass.Caveau`, il più alto dei suoi input, e testo C19 caveau; il canale lo sceglie PRE con `IDrivingState.AllowsChannel` (L1), stato sconosciuto = `Driving`. Su **ogni** canale, schermata di blocco e voce in cabina comprese, dice solo «hai una scadenza nel caveau». Il dettaglio («scade la visita del medico competente tra 14 giorni») si mostra dopo `OwnerProof`, nell'app o nel pannello. Non dice mai che l'owner «non può lavorare» né «è inidoneo»: la conseguenza è del medico e del datore. |
| SAN-06 | Il riepilogo mattutino ha la stessa riga generica (`AccessClass.Caveau`); la scheda in chiaro è solo locale, mai cloud né ricerca (come RIC §5.1). |
| SAN-07 | `FitnessSnapshot(on)` ha `Access` fisso `AccessClass.Caveau` (L16): dà a FAR e a CUR D6 stato (`Valid`, `DueSoon`, `Expired`, `Unknown`) e giorni mancanti, mai il testo; chi lo legge eredita la classe e non lo ripete a un canale più basso. |
| SAN-08 | Le periodicità e gli intervalli massimi vengono da DOM (L3) con giurisdizione fissa `IT`: lavoro e patente seguono lo Stato emittente, non `ITripContext` (L31); valore `Expired`/`Missing` ⇒ SAN mostra «da verificare» e salta il solo controllo di plausibilità. |
| SAN-09 | Carlo non ricorda mai l'esito. Una regola **locale** deterministica (parole chiave di visita/idoneità/accertamento, senza modello) marca l'intero turno come «turno sanitario» **prima** di `ConversationStore`, del registratore vocale, di P11 e di qualsiasi modello: con SAN-Q2 = A testo e audio del turno si **scartano** e resta solo `FitnessInput` (tipo e date) nel caveau; altrove solo `[san:<id>]`. Vale anche per ogni turno, dell'owner e di Carlo, mentre una domanda o una conferma di SAN è aperta (risposta senza parole chiave, proposta «tipo + data»). La voce per questi turni solo con riconoscimento vocale **locale**, altrimenti solo testo. Risposta all'owner: «non lo tengo». |
| SAN-10 | Aggiornamento: «ho fatto la visita, la prossima è il …» chiude la voce precedente e ne apre una nuova; la storia resta nel caveau, nessuna cancellazione silenziosa. La conferma «rinnovata» richiede `OwnerProof` (voce ≠ identità, SAN-S5); senza prova gli avvisi continuano. |
| SAN-11 | Caveau chiuso: coda cifrata `LocalSecretBox`, solo aggiunta; l'owner sa che è in attesa; nessun avviso con dato in chiaro. |

## 3. Pezzi

Tipi di SAN (nomi in inglese); gli altri pezzi sono letti con la firma dei confini. `IFitnessRegistry` e `FitnessSnapshot(On, Items)` sono la firma minima della parte SAN di L16 (confini rev 1.6); `FitnessStatus` e `FitnessState` sono gli `Items` che SAN aggiunge.

```csharp
public enum FitnessKind { WorkplaceVisit, SubstanceScreening, LicenseMedical }
public enum FitnessState { Valid, DueSoon, Expired, Unknown }
public sealed record FitnessInput(FitnessKind Kind, DateOnly NextDue, DateOnly? LastDone);
public sealed record FitnessEntry(string Id, FitnessKind Kind, DateOnly NextDue, string VaultRef); // Id opaco
public sealed record FitnessStatus(string Id, FitnessKind Kind, FitnessState State, int? DaysLeft);
public sealed record FitnessSnapshot(DateOnly On, IReadOnlyList<FitnessStatus> Items)
{
    public AccessClass Access => AccessClass.Caveau; // fissa: chi legge non la abbassa
}
public interface IFitnessRegistry
{
    Task<FitnessEntry> RecordAsync(FitnessInput input, OwnerProof proof, CancellationToken ct);
    Task<FitnessSnapshot> SnapshotAsync(DateOnly on, CancellationToken ct);
}
```

- `FitnessParser`: regole deterministiche (nessun modello) da frase dell'owner a `FitnessInput`; date relative risolte da `IOwnerClock` (C13).
- `FitnessVaultAdapter`: scrive nel compartimento «Salute e benessere» (C11); caveau chiuso ⇒ coda cifrata (SAN-11).
- `FitnessDeadlineBridge`: iscrive/aggiorna la scadenza in `DeadlineRegister` (L5) con id opaco; mai il testo.
- `FitnessPlausibility`: chiede a `IDomainCorpus.Get("san.<kind>.max_interval_months", "IT", on)` (L3); `DomainLookup.Status` ≠ `Found` ⇒ nessun giudizio.
- `FitnessAlertSource`: sorgente di avvisi Kind `Care` (L24), `Access` `AccessClass.Caveau`, testo C19 generico; canale da `IDrivingState.AllowsChannel` (L1), in marcia tutto rimandato alla sosta (OD5); dettaglio solo dopo `OwnerProof` (SAN-05).
- `HealthTurnGuard`: regola locale di SAN-09, prima di `ConversationStore`, registratore e modelli.
- Fase 2: `LicenseCredentialReader` (patente mobile), fase 3: `JudgmentPhotoReader` (OCR locale).

## 4. Flusso

0. `HealthTurnGuard` (SAN-09) marca il turno prima di ogni deposito e modello.
1. L'owner dice la data (SAN-01); `FitnessParser` propone; conferma dell'owner.
2. Verifica `OwnerProof` (VER) → `FitnessVaultAdapter` scrive il valore; scheda in chiaro.
3. `FitnessPlausibility` interroga DOM: oltre l'intervallo massimo atteso ⇒ domanda di conferma (Kind `Question`, rimandata in marcia); DOM mancante ⇒ «da verificare».
4. `FitnessDeadlineBridge` iscrive in `DeadlineRegister`; anticipi di default (SAN-Q1) 60, 30, 14, 7, 1 giorni.
5. Anticipo entrato ⇒ `FitnessAlertSource` → `NotificationHub` (Kind `Care`, momento e canale di PRE, `AllowsChannel` di L1).
6. Scaduta senza conferma ⇒ avviso ripetuto (SAN-Q4); «rinnovata, prossima il …» ⇒ SAN-10.
7. FAR e CUR D6 chiamano `SnapshotAsync`.

## 5. Difese

- **SAN-S1 Dato sanitario mai in chiaro nella memoria, né negli altri depositi.** `MemoryStore` e gli indici ricevono solo `[san:<id>]`. Il turno sanitario (SAN-09) è intercettato prima di `ConversationStore` (`assistant.db`), dell'archivio audio, di P11 e del log (come CU-S9): nessuno di questi depositi tiene il testo o l'audio. Il titolo dell'obiettivo creato da `DeadlineGoalProposer` (RIC-5) è neutro («scadenza nel caveau») con `[san:<id>]`, e così le righe di `AuditLedger` che lo citano.
- **SAN-S2 Nessun modello vede il valore.** Prompt e risposte cloud contengono id opaco; la costruzione del prompt rifiuta testo del compartimento.
- **SAN-S3 Nessuna interpretazione.** Nessuna inferenza sulla salute (AI Act, articolo da verificare). La regola di SAN-09 riconosce l'*argomento* del turno (parole chiave), non l'esito, e scarta tutto il turno: non serve un elenco di esiti.
- **SAN-S4 Nessuna uscita.** Datore, flotta, terzi, USC (L20): mai; `ThirdPartySubject` (L11) non si crea per il medico: solo la sua funzione, nell'elenco delle fonti.
- **SAN-S5 Voce non autenticata** (voce ≠ identità, VER): lettura dei dettagli, registrazione e conferma «rinnovata» solo dopo `OwnerProof`; l'avviso non ha il dettaglio. Telegram rubato o voce altrui in cabina non spengono gli avvisi.
- **SAN-S6 Audit** con id, tipo, azione; mai date né esiti.
- **SAN-S7 Storia in sola aggiunta**: nessun editing silenzioso dei record di idoneità.

## 6. Errori

| Evento | Comportamento |
|---|---|
| Data ambigua o nel passato lontano | Domanda all'owner; nessuna scrittura. |
| DOM scaduta/mancante | «da verificare»; si salta solo la plausibilità. |
| Caveau chiuso | Coda cifrata, avviso «in attesa» senza dato (Kind `Care`, `AccessClass.Caveau`). |
| `DeadlineRegister` non risponde | Voce nel caveau comunque; riprova all'avvio; l'owner lo sa. |
| Telefono con fuso vecchio | Scadenze legali: Europe/Rome (C13). |
| Esito detto a voce | Non salvato (SAN-09). |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Sorveglianza/`:
- `FitnessDeadlineTests`: `ExpiringFitness_RaisesNoticeAtEachLead` (idoneità in scadenza ⇒ avviso in tempo, SAN-03/04); `LastLead_IsP1`; `Expired_RepeatsUntilConfirmed`; `NoticeNeverStatesInability` (SAN-05).
- `FitnessMemoryLeakTests`: `HealthValue_NeverInMemoryOrLogs` (dato sanitario mai in chiaro nella memoria: dopo il flusso completo, scansione di `memoria.db`, `assistant.db`, archivio audio, obiettivi, log, `AuditLedger` e prompt catturati da un modello finto: solo `[san:<id>]`); `HealthTurn_InterceptedBeforeConversationStore`; `SpokenOutcome_StoredNowhere` (SAN-09); `ClarificationReply_IsHealthTurn` (anche i turni di Carlo); `VoiceHealthTurn_RequiresLocalAsr`; `Card_NotSearchableNorSentToCloud`; `GoalTitle_IsNeutral`.
- `FitnessAccessTests`: `Notice_IsGenericOnEveryChannel` (schermata di blocco e voce); `Summary_LineIsGeneric`; `Snapshot_IsCaveauClass` (asserisce `Access`); `Renewed_WithoutProof_KeepsAlerts` (SAN-S5); `Notice_IsCareKindCaveau` (L24); `Driving_DefersEvenP1` (OD5).
- `FitnessVaultTests`: `Value_OnlyInHealthCompartment`; `ClosedVault_QueuesEncrypted`; `CardInClear_HasNoValue`.
- `FitnessPlausibilityTests`: `DomExpired_SaysToVerify`; `DomMissing_SkipsCheck`; `NoLegalNumbersInCode` (test architetturale: nessuna periodicità nel sorgente).
- `FitnessChannelTests`: `Telegram_GetsGenericForm` (C19); `CloudModel_NeverSeesValue`.
- `FitnessSnapshotTests`: `Snapshot_HasStateNotText`; `Update_ClosesPreviousEntry`.
- `FitnessEgressTests`: `NoPathToEmployerOrFleet`.

## 8. Rischi noti

- Dimenticare la data: l'owner non la inserisce (mitigazione: domanda guidata dopo ogni visita e promemoria RIC).
- Falsa sicurezza: un promemoria non garantisce l'idoneità; il testo non afferma conseguenze (SAN-05).
- Norme che cambiano (Dir. 2025/2205): i valori sono in DOM con `valid_from`.
- Scheda in chiaro che rivela il tipo di visita: resta solo `caveau` + data, nessun tipo.
- Dati già in chat prima dell'attivazione: SAN non li recupera dalla memoria; SAN non li cancella (nessuna cancellazione silenziosa): l'owner decide con il caveau (cancellazione di dati già in chat: da definire con VER/ARC, §10 punto 14).

## 9. Fasi

- **Fase 1 (SAN1)**: parser, caveau, ponte verso `DeadlineRegister`, avvisi, `FitnessSnapshot`, test di fuga. Richiede caveau esteso (VER §8.1) e DOM con le voci `san.*`.
- **Fase 2 (SAN2)**: lettura della validità della patente da credenziale verificabile (eIDAS 2, Dir. 2025/2205); nessun inserimento manuale per quel tipo.
- **Fase 3 (SAN3)**: foto del giudizio con OCR locale e conferma; la foto resta solo nel caveau e si scarta dopo l'OCR (tengo solo le date, SAN-Q2 = A); bozza di richiesta di prenotazione (SAN-Q3), solo su approvazione.

## 10. Da verificare prima del piano

1. RIC: `DeadlineRegister` ha «visita medica» (RIC §3) ma non tre tipi né la classe `caveau` sul tipo; da estendere (RFC non letta).
2. VER §8.1 da estendere con il compartimento «Salute e benessere» (C11).
3. DOM: voci `san.workplace.max_interval_months`, `san.substance.max_interval_months`, `san.license.max_interval_months` con fonte e verifica; **da verificare** anche l'elenco delle mansioni a rischio (patenti C/D/E) e la fonte (Intesa 30/10/2007, accordo 18/09/2008, D.Lgs. 81/2008 art. 41): nessuna è stata riletta nel testo ufficiale in questo run.
4. Dir. (UE) 2025/2205: numero, recepimento italiano, requisiti medici per C/D e data di applicazione: **da verificare**.
5. L. 132/2025: articolo sul lavoro e obblighi del lavoratore: **da verificare**.
6. EDPB 01/2025: stato (bozza o definitiva): **da verificare**.
7. Reg. (UE) 2024/1183: scenario patente nel wallet, quando disponibile in Italia: **da verificare**.
8. RFC-008/009/020 non lette; CUR D6 e C20 letti dalla spec sulla base (`2026-11-02-cura-benessere-design.md`).
9. Non riletta in questo run: RIC §5.1 (scheda in chiaro). Il Kind `Care` e `AccessClass` vengono dal catalogo L24 dei confini rev 1.6.
10. D.Lgs. 81/2008 art. 41: chi riceve il giudizio di idoneità e in quale forma: **da verificare**. L'AI Act come base di «nessuna inferenza sulla salute» (SAN-S3): articolo **da verificare**.
11. `LicenseCredentialReader` (fase 2) va allineato a DOC (L17, la patente come documento) e gli anticipi di SAN-Q1 a RIC, che possiede la logica degli anticipi.
12. VER §7: aggiungere una riga di zona per «Salute e benessere» (prova per leggere e per confermare «rinnovata»); VOCE: audio dei turni sanitari nel caveau o scartato, `ConversationStore` e archivio audio dietro l'intercettazione di SAN-09.
13. SAN-S1 dipende dall'intercettazione in chat come CU-S9; i percorsi in chiaro di `ConversationStore` non sono garantiti: da chiudere nel piano. Il riconoscimento vocale reale (`IAsrEngine`, TASK-023) non è ancora scelto: fino ad allora i turni sanitari sono solo testo.
14. Dati sanitari già finiti in chat prima di SAN: non recuperabili da SAN; come rimuoverli da `assistant.db` e dall'archivio audio senza contraddire «mai cancellare in silenzio» è un punto per VER/ARC.
15. Se Carlo venisse distribuito, GDPR art. 9, AI Act (artt. 5 e 50) e L. 132/2025 rischiano di applicarsi a SAN: **da verificare**.

## 11. Punti aperti per l'owner

Nessuna delle decisioni OD1-OD13 (L28) è riaperta; sotto, solo scelte proprie di SAN.

| ID | Domanda | A | B | Risposta prevista | p |
|---|---|---|---|---|---|
| SAN-Q1 | Anticipi di default degli avvisi | **A**: 60, 30, 14, 7 e 1 giorno prima, l'ultimo P1. | **B**: 30, 7 e 1 giorno prima, l'ultimo P1. | A | p=0,70 |
| SAN-Q2 | Che cosa tenere dell'esito | **A**: solo tipo e date; nessun esito né prescrizione. | **B**: anche l'esito dichiarato dall'owner (idoneo, con prescrizioni), cifrato nel caveau. | A | p=0,65 |
| SAN-Q3 | Bozza di richiesta di prenotazione | **A**: Carlo ricorda e basta, nessuna bozza. | **B**: Carlo prepara una bozza (senza nome del datore) che l'owner approva prima di inviarla; il testo per il terzo segue la catena L12 (frase TRZ in apertura). | A | p=0,65 |
| SAN-Q4 | Dopo la scadenza non confermata | **A**: avviso P1 ogni giorno fino alla conferma «rinnovata», al massimo 7 giorni, poi una volta a settimana. | **B**: un solo avviso il giorno dopo. | A | p=0,70 |
| SAN-Q5 | Foto del giudizio | **A**: sì, in fase 3, con OCR locale e conferma. | **B**: mai, solo inserimento manuale. | A | p=0,70 |

## 12. Approvazione

(vuota: da compilare dall'owner)

## Storico

- 2026-11-02 — prima stesura (run cloud SORVEGLIANZA-SANITARIA-SPEC1), base `task/LACUNE-BASE` 2e1c14b2.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 4, sul contratto rev 1.6 (f6981e95): avvisi Kind `Care` con `AccessClass.Caveau`, `AllowsChannel` (L1) e rinvio in marcia anche del P1 (OD5); conferme Kind `Question`; parte SAN di L16 con la firma minima dei confini (tolta la richiesta di §10); giurisdizione `IT` motivata; applicabilità di ogni norma; numero della Dir. 2025/2205 da verificare.
