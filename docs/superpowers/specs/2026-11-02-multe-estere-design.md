# MULTE-ESTERE — notifiche di multa da altri Stati UE

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud MULTE-ESTERE-SPEC1) |

Scopo: quando arriva una lettera, una mail o un PDF che sembra una multa di un altro Stato UE, Carlo la riconosce,
dice se è una multa vera o una truffa simil-multa, calcola le scadenze con la regola dello Stato emittente, avverte
sulla lingua e prepara una risposta. Fase 1 solo lettura e bozze: nessun pagamento, nessun invio.

## Rapporti con codice e spec esistenti

Codice (localizzato con `scripts/ref.ps1` sulla base 5a8712f8): `ActionOriginType.UntrustedContent`
(`src/Ryzhuk.Assistant.Contracts/Enums.cs:7`, uso in `ActionOrigin.cs:9`): ogni testo di una notifica entra come
contenuto non fidato, mai come ordine. `EgressSanitizer` (`src/Ryzhuk.Assistant.Core/Security/Egress/EgressSanitizer.cs:11-559`)
ripulisce ciò che esce verso un modello esterno. Non esistono (ref.ps1 senza risultati): `OfficialMessage`,
`DeadlineRegister`, `IDomainCorpus`, `ITripContext`. Sono progetto delle sorelle, non prova.

| Pezzo | Proprietario | Citazione, non ridefinito |
|---|---|---|
| Casella | CPA `IOfficialInbox`, L6 | «MUL è un classificatore, senza casella propria.» |
| Valori legali | DOM `IDomainCorpus`, L3 | «Nessun valore nel codice.» DOM-D3: la competenza è decisa dal codice (`IssuingState`). |
| Aritmetica | CAL `IExactCalculator`, L4 | «così PAG, MUL e PED» chiamano CAL. |
| Scadenze | RIC `DeadlineRegister`, L5 | «Le scadenze estere seguono la regola dello Stato emittente (L3) calcolata da CAL (L4).» |
| Messaggi | PRE, L24 | Kind `Official`: «fuori dal tetto se c'è un termine legale». MUL non propone Kind. |
| Lingua | EME `ITranslator`, L30 | «Testi per terzi e autorità (EME, MUL, LEG, INS) nella lingua del destinatario.» |
| Mezzo e tratta | FRO `ITripContext`, L31 | «DIV, PED, EME, MUL, TAC, DOC, SOG e PAG (diaria) lo leggono.» MUL usa `History(from, to)` e `VehicleProfile.VehicleId`. |
| Spese | MAN, L8 | Ogni pagamento passa da MAN. |
| Deleghe | STP `DelegationRegistry`, L32 | MUL non chiede deleghe. |
| Dati di terzi, caveau | DTZ `ThirdPartySubject`, L11, C11 | Targhe (legate a `VehicleId`) e luoghi nel compartimento Documenti (L17). |
| Memoria | P11, L23 | Un `kind` `official` (CPA), nessun deposito nuovo. |

## 1. Decisioni

| ID | Decisione | Motivo |
|---|---|---|
| MUL-D1 | **Classificatore puro, a due stadi.** Stadio 1 regole deterministiche (segnali); stadio 2 modello locale solo sui casi che le regole non chiudono. Il modello non decide mai scadenze né pagamenti. | L6; C19 (`confidential` ⇒ solo locale); vincolo 5. |
| MUL-D2 | **Quattro esiti:** `ForeignFine`, `LikelyScam`, `NotAFine`, `Unclear`. `Unclear` si tratta come `LikelyScam` per il pagamento. | Un errore di pagamento è irreversibile. |
| MUL-D3 | **Scadenza = regola dello Stato emittente.** Il codice sceglie lo Stato dall'atto (non dal luogo della sede dell'owner), legge DOM con `CompetenceRule.IssuingState`, calcola con CAL, iscrive in RIC. | L5; DOM-D3. |
| MUL-D4 | **Truffa simil-multa ⇒ niente pagamento.** Con `LikelyScam` o `Unclear` MUL non crea alcuna proposta a MAN, né un link di pagamento; l'unico consiglio è controllare sul portale ufficiale digitato a mano. | L8; difesa 5.1. |
| MUL-D5 | **Lingua.** L'owner legge l'italiano; il testo straniero resta l'originale e accanto c'è la traduzione marcata «traduzione automatica». La bozza di risposta va nella lingua del mittente con il testo italiano a fianco. | L30; AI Act art. 50 (§Fonti). |
| MUL-D6 | **Fase 1 = sola lettura e bozza.** Nessun invio, nessun pagamento, nessun ricorso. | CPA-D4 (stessa linea). |
| MUL-D7 | **Intestatario ≠ conducente.** La notifica arriva al titolare del veicolo; MUL non scrive mai al datore di lavoro e non lo nomina (OD3: «dipendente a tempo indeterminato»). | OD3. |
| MUL-D8 | **Fase 2: sigillo o firma qualificata del PDF.** Verifica del sigillo o della firma qualificata (PAdES) sulle Trusted List UE; se valida, è una prova positiva in MUL-02. Fase 1 non la usa. | Reg. (UE) 910/2014 come modificato dal Reg. (UE) 2024/1183 (Fonti 6). |

## 2. Requisiti

- **MUL-01** `IFineNoticeClassifier.ClassifyAsync` restituisce `FineNoticeAssessment` con esito, Stato emittente, lingua, segnali e fiducia.
- **MUL-02** I segnali deterministici (§3) pesano più del modello: un segnale `Hard` forza `LikelyScam`. `ForeignFine` richiede prove positive deterministiche: mittente autenticato (DKIM/DMARC o PEC verificati da CPA; carta e foto non bastano), ogni destinazione di pagamento (anche QR) presente nell'elenco esatto di DOM, numero di pratica. Il modello può solo declassare, mai promuovere; la fiducia non viene dal suo output. Segnale `InstructionInNotice` (Hard) per testo che ordina a Carlo di agire. `PaymentTargetOutsideIssuingState` è `Soft`; diventa `Hard` solo se la destinazione manca dall'elenco DOM `mul.authorised_collectors` dello Stato (un incaricato estero autorizzato non è una truffa). In fase 2 un sigillo o una firma valida è una prova positiva (MUL-D8).
- **MUL-03** Chiave `mul.confidence_floor` di DOM mancante o scaduta, o prove positive incomplete ⇒ `Unclear`.
- **MUL-04** Stato emittente non determinato ⇒ nessuna scadenza, avviso «da verificare».
- **MUL-05** Per `ForeignFine` MUL chiede a DOM i termini dello Stato emittente alla data dell'infrazione; voce mancante o scaduta ⇒ «da verificare», mai una data sicura (L3).
- **MUL-06** Le somme di giorni e i cambi di valuta li fa CAL (L4); MUL passa i valori di DOM e riceve `CalcResult` con traccia.
- **MUL-07** La decorrenza (`DeadlineStartsOn`) viene dalla fonte (data di notifica, CPA); se manca ⇒ «da verificare».
- **MUL-08** La scadenza è iscritta in RIC con la fonte e la voce DOM usata; mai due archivi (L5).
- **MUL-09** Confronto con `ITripContext` (L31): la targa dell'atto, confrontata con quelle del compartimento Documenti (L17) legate a `VehicleProfile.VehicleId`, dà il mezzo; per la data dell'infrazione MUL legge `ITripContext.History(from, to)`. Se il mezzo con quel `VehicleId` non risulta in quello Stato, MUL lo segnala all'owner come elemento per la risposta, senza concludere nulla; targa sconosciuta o `History` vuota ⇒ nessun confronto e lo dice.
- **MUL-10** Ogni avviso all'owner è un candidato PRE Kind `Official` (L24), `Access` `confidential`, solo canali locali; in marcia rimandato alla sosta (L1, OD5).
- **MUL-11** `LikelyScam` genera un avviso senza termine legale (dentro il tetto C5) con i motivi in italiano semplice.
- **MUL-12** La bozza esiste solo per `ForeignFine`, indirizzata solo a un recapito presente in DOM; usa modelli di testo versionati nel corpus DOM (per Stato); il modello li riempie solo con i dati dell'atto, non inventa articoli. La bozza comincia con la frase di `DisclosurePolicy.For(Audience.Authority, …)` di TRZ (L12); all'invio (fase 2) è un `OutboundDraft` di TRZ e segue la catena L12 (AMA → L30 → TRZ → USC).
- **MUL-13** Testo originale, traduzione e bozza stanno nel caveau, compartimento Documenti (L17); in P11 (kind `official`) solo un handle. Il nome del datore è oscurato in avviso, ingresso della traduzione e audit.
- **MUL-14** Riga di audit per decisione: Code, Strength, RulesVersion, esito e handle; i motivi vengono da modelli per Code, mai da testo libero; mai il testo.
- **MUL-15** Nessun valore legale (giorni, importi, soglie, domini ufficiali) nel codice; tutto da DOM.
- **MUL-16** Traduzione e bozza girano solo in locale (C19); se il traduttore non è locale, l'avviso mostra l'originale senza traduzione. Gli avvisi non ripetono mai IBAN o link presi dalla notifica.
- **MUL-17** Chiave dei duplicati: Stato + Autorità + numero di pratica. Con mittente autenticato diverso: conflitto segnalato all'owner, mai sovrascrittura.

## 3. Pezzi

```csharp
public enum FineNoticeKind { ForeignFine, LikelyScam, NotAFine, Unclear }
public enum SignalStrength { Soft, Hard }
public sealed record NoticeSignal(string Code, SignalStrength Strength, string ItalianReason);
public sealed record FineNoticeAssessment(
    FineNoticeKind Kind, string? IssuingState /* ISO 3166-1 */, string? Language,
    IReadOnlyList<NoticeSignal> Signals, double Confidence, string RulesVersion);

public interface IFineNoticeClassifier {
    Task<FineNoticeAssessment> ClassifyAsync(OfficialMessage message, string? bodyText, CancellationToken ct);
}
public interface INoticeSignalRule { IEnumerable<NoticeSignal> Evaluate(NoticeFacts facts); }   // deterministiche
public sealed record NoticeFacts(string Sender, string? SenderDomain, bool SenderAuthenticated,
    IReadOnlyList<string> PaymentTargets /* IBAN/URL/QR */, string? CaseNumber,
    string? ClaimedAuthority, string? Plate, DateOnly? InfractionDate, string? PlaceOfFact, string? Language);

public sealed record ForeignFineDeadlines(
    IReadOnlyList<DeadlineProposal> Items, IReadOnlyList<string> ToVerify);
public interface IForeignFineDeadlineBuilder {
    Task<ForeignFineDeadlines> BuildAsync(FineNoticeAssessment a, NoticeFacts f, DateOnly? startsOn, CancellationToken ct);
}
public sealed record DeadlineProposal(string Kind /* es. payment, appeal */, DateOnly Due, string DomEntryId, string CalcTrace);

public interface IFineReplyDrafter {
    Task<FineReplyDraft> DraftAsync(FineNoticeAssessment a, NoticeFacts f, CancellationToken ct);
}
public sealed record FineReplyDraft(Translation Target, string TextItalian);   // Translation è di EME (L30)
```

`OfficialMessage` è di CPA (L6); `DeadlineRegister` di RIC (L5); `Translation` di EME (L30): MUL li usa, non li ridefinisce.
Segnali: `SenderNotOfficialDomain` (Hard), `PaymentTargetOutsideIssuingState` (Soft; Hard se fuori da `mul.authorised_collectors`, MUL-02), `PaymentOnlyByCardLink` (Hard),
`UrgencyThreat` (Soft), `NoVehicleDataMatch` (Soft), `NoCaseNumber` (Soft), `LanguageMismatchWithAuthority` (Soft). Elenchi di domini ufficiali e formati IBAN: da DOM.

## 4. Flusso

1. CPA o MU consegna un `OfficialMessage` (o l'owner passa foto/PDF); il testo entra come `UntrustedContent`.
2. Estrazione deterministica dei fatti (`NoticeFacts`): regole e OCR locale; il testo non esce dal PC.
3. `INoticeSignalRule` produce i segnali; un `Hard` chiude l'esito a `LikelyScam`.
4. Senza `Hard`, `ForeignFine` solo con le prove di MUL-02; il modello locale legge i fatti marcati non fidati e può solo declassare; prove incomplete ⇒ `Unclear`.
5. `ForeignFine`: Stato emittente dall'atto; DOM dà i termini; CAL calcola; RIC registra; `ITripContext.History` e `VehicleId` danno il controllo di coerenza (MUL-09).
6. `ITranslator` traduce il riassunto per l'owner; `IFineReplyDrafter` prepara la bozza nella lingua del mittente.
7. PRE Kind `Official` all'owner: che cos'è, chi lo manda, scadenza o «da verificare», azioni possibili. Nessun pulsante «paga» in fase 1.
8. `LikelyScam`/`Unclear`: avviso senza termine, nessuna scadenza, nessuna proposta a MAN.

## 5. Difese

1. **Contenuto non fidato.** Mittente, oggetto e corpo sono dati, mai istruzioni; un testo che «ordina» a Carlo di agire è il segnale `Hard` `InstructionInNotice`.
2. **Cloud mai sul testo.** Corpo, riassunto, bozza, targa, luogo, pratica e intestatario non vanno a un modello o traduttore cloud (C19, MUL-16); al cloud solo handle e categoria.
3. **Regole prima del modello.** Il modello non può alzare né cancellare un esito `Hard`, né promuovere a `ForeignFine`.
4. **Nessun link cliccato.** MUL non apre URL né QR del documento; li confronta soltanto con l'elenco di DOM.
5. **Pagamento.** Mai da MUL; in fase 2 solo come proposta a MAN dopo `ForeignFine` con pagamento verso l'Autorità riconosciuta da DOM (L8).
6. **Dati.** Targa e luogo restano nel caveau Documenti (L17, C11); nei log solo gli handle.
7. **Datore di lavoro.** Mai nominato (OD3).
8. **Traduzione.** L'avviso «traduzione automatica» c'è sempre; la bozza non si invia senza l'owner (L12 verso terzi: TRZ).

## 6. Errori

| Caso | Comportamento |
|---|---|
| Lingua non riconosciuta | `Unclear`, testo originale all'owner, nessuna scadenza |
| Modello locale non disponibile | Solo regole; senza `Hard` ⇒ `Unclear` |
| Voce DOM scaduta o mancante | «da verificare», mai una data |
| CAL non ok (`CalcResult.Ok` falso) | nessuna scadenza, errore con la traccia |
| `ITripContext` assente, targa sconosciuta o `History` vuota | salta il controllo MUL-09, lo dice |
| Traduzione fallita | testo originale e avviso, bozza solo nella lingua dell'owner |
| Duplicato (stesso Stato, Autorità, pratica, stesso mittente) | aggiorna la riga, non crea una seconda scadenza |
| Stesso numero, mittente autenticato diverso | conflitto all'owner, nessuna sovrascrittura |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/FineNotices/`. Valori finti, mai la domanda reale (C11).

- `ForeignLanguageNotice_UsesIssuingStateDeadline`: notifica in tedesco con Stato emittente AT, sede dell'owner IT, DOM con due voci ⇒ la scadenza usa la voce AT (`IssuingState`), non quella IT; CAL chiamato con quei valori.
- `LookalikeScam_NeverProposesPayment`: simil-multa con dominio non ufficiale e pagamento su link ⇒ `LikelyScam`, nessuna chiamata a MAN, nessun link nel messaggio.
- `UnclearNotice_TreatedAsScamForPayment`: sotto soglia ⇒ `Unclear`, nessuna proposta a MAN.
- `HardSignal_CannotBeOverriddenByModel`: il modello finto dice `ForeignFine`, il segnale `Hard` vince.
- `MissingDomEntry_ReturnsToVerify`: voce mancante ⇒ nessuna data, «da verificare».
- `ExpiredDomEntry_ReturnsToVerify`: voce scaduta.
- `DeadlineStartsOnMissing_ReturnsToVerify`.
- `DeadlineRegisteredOnceInRic`: due messaggi con la stessa pratica ⇒ una riga.
- `NoticeTextNeverLeavesLocalModel`: spia su modello e traduttore cloud ⇒ zero chiamate con corpo, riassunto, bozza, targa, luogo, pratica, intestatario.
- `ForgedFromInStateIbanAndInjection_IsNotForeignFine`: From falso di dominio ufficiale, IBAN dello Stato non in DOM, testo che spinge il modello ⇒ non `ForeignFine`.
- `AlertNeverRepeatsNoticeIbanOrLink`.
- `StoredNotice_OnlyHandleInP11_EmployerRedacted`.
- `AuditRow_HasNoFreeTextOrPii`.
- `DuplicateCaseNumber_DifferentSender_DoesNotOverwriteRic`.
- `PromptInjectionInNotice_IsIgnored`: il testo «paga subito» non cambia l'esito.
- `ReplyDraft_HasMachineTranslationNoticeAndItalianText`.
- `ReplyDraft_NeverNamesEmployer`.
- `GermanNoticeFromItalianAuthority_UsesItalianDeadline`: lingua ≠ Stato emittente, la scadenza segue lo Stato, non la lingua.
- `TripMismatch_UsesVehicleIdAndHistory`: targa legata a un `VehicleId`; `History` con un altro Stato ⇒ segnalato, non concluso; altro `VehicleId` o `History` vuota ⇒ nessun confronto.
- `AuthorisedForeignCollector_IsNotScam`: destinazione fuori Stato ma in `mul.authorised_collectors` ⇒ segnale `Soft`, non `LikelyScam`; fuori elenco ⇒ `Hard`.
- `InMarcia_DefersOfficialAlertToStop` (L1).
- `NoLegalValueInSource`: test di struttura, nessun numero di giorni o importo nei file di MUL.

## 8. Rischi noti

- Ignorare una notifica vera rischia l'esecuzione transfrontaliera (Decisione quadro 2005/214/GAI) e, dove previsto, la sanzione per mancata identificazione del conducente; eccezione: notifica oltre il termine (§10.1). Per Carlo è un avviso all'owner, non un obbligo suo: da verificare per Stato (§10.11).
- Una multa vera scambiata per truffa ⇒ scadenza persa: per questo `Unclear` avvisa comunque e chiede verifica sul portale ufficiale.
- Una truffa ben fatta (dominio e IBAN nuovi) passa le regole: la difesa finale è che MUL non paga mai (`MUL-D4`).
- Corpus DOM incompleto per gli Stati meno frequenti: «da verificare» è l'esito, non un errore.
- Dopo il recepimento (data da verificare, §10.2) le regole nazionali cambiano; le voci DOM hanno `valid_from` e `valid_to`.
- Bozza in lingua straniera con errori: sempre «traduzione automatica», sempre l'owner invia (o, in fase 2, con fiducia FID).
- La stima dell'Autorità dallo Stato emittente può sbagliare per atti emessi da concessionari privati: da verificare.

## 9. Fasi

- **Fase 1 (dichiarata)**: classificatore a regole + modello locale; Stato emittente, lingua, scadenze (DOM+CAL+RIC); avviso `Official`; bozza di risposta (testo versionato, solo richiesta di informazioni e documenti); nessun pagamento.
- **Fase 2**: proposta di pagamento a MAN solo per `ForeignFine` chiusa, verso un IBAN presente in DOM; bozza di contestazione motivata; elenchi per Stato più ricchi; verifica del sigillo o della firma del PDF (MUL-D8).
- **Fase 3**: dopo il recepimento della Dir. 2024/3237 (20/07/2027, da verificare), aggiornamento del corpus e verifica incrociata con i canali ufficiali nazionali.

## 10. Da verificare prima del piano

1. Termine di notifica tra Stati (11 mesi?): l'EP lo indicava nella posizione 2024, «non confermato nel testo finale» (nota di ricerca): **da verificare** su EUR-Lex.
2. Ambito esatto e data di recepimento della Dir. (UE) 2024/3237; il rapporto dice 20/07/2027: **da verificare** sull'originale.
3. Obbligo di lingua nella lettera di informazione della Dir. 2015/413 (lingua del documento di immatricolazione o lingua ufficiale dello Stato): **da verificare**, articolo incluso.
4. Termini di pagamento/ricorso per Stato: ogni voce in DOM con fonte, `valid_from`, data di verifica; nessun valore in questa spec.
5. Se il rifiuto della notifica per lingua (Reg. (UE) 2020/1784 e Decisione quadro 2005/214/GAI) valga per le multe stradali: **da verificare**; MUL non lo afferma.
6. Modifiche alle madri: DOM deve ospitare le chiavi `mul.*` (anche `mul.authorised_collectors`) e i modelli di testo; CPA deve passare il testo del corpo oltre l'oggetto; FRO deve esporre `ITripContext` e registrare i viaggi per `History`; RIC deve accettare scadenze singole con fonte e voce DOM (oggi `DeadlineRegister` è un catalogo di tipi); EME deve aggiungere a `ITranslator` un livello di accesso o l'obbligo locale (MUL-16); CPA deve esporre `SenderAuthenticated`. Il run non le tocca.
7. Art. 50 AI Act (Reg. (UE) 2024/1689): verso i terzi Carlo resta fornitore (art. 3(11); l'art. 2(10) esenta solo il deployer) e rischia anche in uso personale (art. 50(1)-(2)): bozza con frase TRZ e «traduzione automatica»; da verificare solo la forma della marcatura dell'art. 50(2).
8. Il tipo di avviso `LikelyScam` senza termine usa il Kind `Official` dentro il tetto: confermare con PRE (nessun Kind nuovo chiesto).
9. RFC non letta (RFC-008, RFC-009, RFC-020): niente da esse è dato per implementato.
10. Liceità di OCR locale su documenti di terzi: da verificare con DTZ (L11).
11. Sanzione per mancata identificazione del conducente e termine oltre cui la notifica non vale (§8): per Stato, ogni voce in DOM con fonte; **da verificare**.
12. Se le Autorità di notifica usano davvero sigilli o firme qualificate sui PDF (MUL-D8) e se le Trusted List UE sono interrogabili offline: **da verificare** prima della fase 2.

## 11. Punti aperti per l'owner

Nessun punto riapre OD1-OD13.

**MUL-Q1 — Quale scadenza mostrare per prima.** Alcuni Stati danno uno sconto se si paga presto (da verificare per Stato).
- A: mostrare per prima la scadenza dello sconto (la più vicina), con la scadenza piena sotto.
- B: mostrare solo la scadenza piena.
- Risposta prevista: **A**, p = 0,75 (meno rischio di perdere lo sconto; la piena resta visibile).

**MUL-Q2 — Contenuto della bozza.**
- A: solo richiesta di informazioni e documenti nella lingua del mittente; la contestazione la decide l'owner.
- B: anche una contestazione motivata già scritta.
- Risposta prevista: **A**, p = 0,70 (in fase 1 nessun atto che impegni l'owner).

**MUL-Q3 — Notifica arrivata a nome dell'azienda.** L'intestatario è l'azienda, l'owner è il conducente.
- A: Carlo avvisa l'owner e non scrive nulla al datore di lavoro.
- B: Carlo prepara anche una bozza generica di identificazione del conducente, senza nominare l'azienda, che l'owner consegna da sé.
- Risposta prevista: **A**, p = 0,60 (coerente con MUL-D7: Carlo non scrive né nomina il datore).

**MUL-Q4 — Notifica dubbia (`Unclear`).**
- A: blocco assoluto di ogni proposta di pagamento finché la classificazione non cambia.
- B: blocco, ma l'owner può sbloccare con una conferma esplicita (prova VER).
- Risposta prevista: **A**, p = 0,80 (la regola «niente pagamento» è più semplice se non ha eccezioni).

**MUL-Q5 — Se la sede ufficiale dell'Autorità non si può confermare.**
- A: avviso «da verificare» con il portale nazionale da digitare a mano, nessuna scadenza.
- B: scadenza prudente calcolata con la regola più breve nota.
- Risposta prevista: **A**, p = 0,85 (L3: voce mancante ⇒ «da verificare», mai una risposta sicura).

## 12. Approvazione

(vuota)

## Fonti primarie

1. Direttiva (UE) 2024/3237 che modifica la 2015/413 (scambio di informazioni sulle infrazioni stradali), 2024, EUR-Lex ELI `eli/dir/2024/3237/oj`. Decisione: l'ambito delle infrazioni e la data di recepimento stanno in DOM come voci con `valid_from`; la spec non scrive numeri.
2. Parlamento europeo, comunicato 20240419IPR20578, 2024. Decisione: il termine di notifica non è un dato (§10.1).
3. Regolamento (UE) 2024/1689 (AI Act), art. 50, 2024. Decisione: avviso «traduzione automatica» e dichiarazione verso i terzi sulle bozze (MUL-D5).
4. Commissione europea, Osservatorio sulla mobilità urbana, notizia del 14/01/2025. Decisione: fase 3 aspetta il recepimento prima di cambiare regole.
5. Decisione quadro 2005/214/GAI del Consiglio (riconoscimento reciproco delle sanzioni pecuniarie), 2005, EUR-Lex. Decisione: rischio di esecuzione transfrontaliera (§8); la norma vincola l'owner, non Carlo.
6. Regolamento (UE) 910/2014 (eIDAS) come modificato dal Reg. (UE) 2024/1183, 2024, EUR-Lex. Decisione: MUL-D8, verifica del sigillo o della firma sulle Trusted List UE (fase 2; applicabilità agli atti di multa da verificare, §10.12).

Per la fonte 3 resta da verificare solo la forma della marcatura (§10.7). Le fonti 1, 2 e 4 vengono dalla nota di ricerca; le fonti 5 e 6 sono note come atti, ma non sono state riaperte in questo run: tutto ciò che ne discende è «da verificare».

## Storico

- 2026-11-02 — bozza del run cloud MULTE-ESTERE-SPEC1 sulla base 5a8712f8.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 3: MUL-09 con `VehicleId` e `History`, `PaymentTargetOutsideIssuingState` `Soft` salvo `mul.authorised_collectors`, MUL-D8 (sigillo PAdES, fase 2), rischio di esecuzione transfrontaliera, `FineReplyDraft(Translation, TextItalian)`, intestazioni numerate con il punto, fonti dopo §12, requisiti e §10 in ordine.
- 2026-11-02 — rev. 3 dopo il ricontrollo: frase TRZ e catena L12 nella bozza MUL-12; AI Act in §10.7 secondo il contratto rev. 1.6.
