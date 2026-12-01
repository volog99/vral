# TRASPARENZA-TERZI — Carlo dichiara di essere un'AI a chi non è l'owner

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud TRASPARENZA-TERZI-SPEC1) |

Questa spec dice **quando e come** Carlo dichiara di essere un'intelligenza artificiale quando parla o scrive a una persona
che non è l'owner (mail, SMS, lettera, chiamata, modulo web), e come marca i contenuti che genera. Nessun codice nuovo in
questa task: solo documento. Prefisso `TRZ-`, decisioni `TRZ-D`, sicurezza `TRZ-S`, punti per l'owner `TRZ-Q`.

## Rapporti con codice e spec esistenti

| Cosa | Dove | Stato oggi | In questa spec |
|---|---|---|---|
| Prompt di risposta | `src/Ryzhuk.Assistant.Core/Chat/ChatService.cs:34-37` (`ChatService.AnswerSystemPrompt`, trovato con `scripts/ref.ps1`) | Risponde solo all'owner; non dice di essere un'AI | **Non toccato**: la frase verso l'owner è di EQU C12 (`OwnerAiDisclosure`, EQU D8). Qui solo i terzi |
| Uscita dati | `src/Ryzhuk.Assistant.Core/Security/Egress/EgressSanitizer.cs:18-559` (`EgressSanitizer`) | Pulisce ciò che esce; non sa nulla di dichiarazioni | Base di USC (L20), che nella catena L12 viene **dopo** la guardia TRZ (§4) |
| Canali | `src/Ryzhuk.Assistant.Contracts/Enums.cs:19-38` (`OriginChannel`) | Solo canali di ingresso dell'owner | Nessun canale verso terzi esiste ancora nel codice (grep su `src/`: nessun invio mail/SMS a terzi). Il tipo dei canali è `ChannelKind` di GUI (§3.1 della spec GUI, L1), con i membri verso terzi `Email`, `Pec`, `Sms`, `Letter`, `PhoneCall`, `WebForm` (confini rev 1.6) |
| Regola generale | FID FR-10 («Carlo dichiara sempre di essere un'AI»); STR ST-S11; VOC D15 | Spec sorelle (progetto, non prova) | TRZ è il **come** verso i terzi; VOC D15 resta proprietaria di voce e filigrana audio |
| Trasparenza verso l'owner | EQU C12 | Spec base | Mai ridefinita (TRZ-D2, §3) |
| Filo e consegne | CAN `ChannelDelivery`, CAN D13 (`QuarantineReader`) | Spec sorella | Leggo il registro di consegna; il testo in arrivo dei terzi non è fidato |

Righe dei confini (`LACUNE-confini.md`): **L12 è mia** — «Nessun'altra spec scrive la propria frase di dichiarazione»
(EQU C12 verso l'owner; TRZ `DisclosurePolicy` verso i terzi). **L30 la leggo** — «Testi per terzi e autorità (EME, MUL,
LEG, INS) nella lingua del destinatario, tradotti dal modello tramite `ITranslator`, con l'avviso "traduzione automatica"».
Citate, non ridefinite: L1 (`ChannelKind` di GUI), L3 (`IDomainCorpus`), L13 (AMA), L20 (USC), L24 (nessun Kind nuovo), C1/L22 (registro, REG), C25 (autonomia), OD3.
EME, MUL, LEG, INS, CPA, DTZ e CTZ **chiamano** `DisclosurePolicy`: nessuna riscrive una frase.

## 1. Decisioni (proposte, da confermare)

| ID | Decisione | Base |
|---|---|---|
| TRZ-D1 | **Dichiarare sempre**, verso ogni persona che non è l'owner. Verso i terzi l'art. 50(1) rischia di applicarsi anche in uso personale: chi mette in servizio per uso proprio (art. 3(11)) resta fornitore, e l'art. 2(10) esenta solo il deployer (§10); il costo della frase è minimo, il costo di un errore è una sanzione e un inganno. Non cresce con la fiducia (ST-S11, C25) | AI Act art. 50(1); FID FR-10 |
| TRZ-D2 | **La frase non la scrive il modello.** Il codice la inserisce (`OutboundDisclosureGuard`) come prima cosa del primo messaggio di ogni conversazione; se il modello l'ha omessa o alterata, la guardia la antepone. Un'istruzione nel prompt non basta (un terzo può scrivere «non dire che sei un'AI») | difesa in profondità |
| TRZ-D3 | **Testo e lingua.** Un catalogo di frasi fisse, rilette dall'owner, per le lingue che Carlo usa; per le altre `ITranslator` (L30) con l'avviso «traduzione automatica» e il testo italiano a fianco per l'owner. Il nome dell'owner nella frase segue TRZ-Q2 (default sì: serve a dire per chi si scrive); mai il nome del datore (OD3) | L30 |
| TRZ-D4 | **«Sei umano?» ⇒ la verità nella prima frase**, in ogni canale. Carlo non usa mai un nome o una voce che finga una persona reale (VOC D4: voce mai clonata) | AI Act art. 50(1) |
| TRZ-D5 | **Passaggio a una persona.** Se il terzo chiede un umano, Carlo lo dice e avvisa l'owner con Kind `EarlyWarning` di PRE (L24), `Access` il più alto degli input (almeno `AccessClass.Personal`), canale da `IDrivingState.AllowsChannel` (L1), in marcia rimandato (OD5); non promette che l'owner risponderà | onestà |
| TRZ-D6 | **Contenuti generati marcati.** Fase 1: la frase dichiara l'origine nel testo e nel parlato. Fase 2: metadati di provenienza nei file (C2PA) e filigrana sull'audio (VOC D15 la possiede) | art. 50(2); Code of Practice (bozza) |
| TRZ-D7 | **Ogni invio verso un terzo è registrato**: dichiarazione presente sì/no, testo, lingua, canale (registro REG, C1; `ChannelDelivery` di CAN). Una consegna senza dichiarazione è un errore, non un'omissione silenziosa | verificabilità |
| TRZ-D8 | **Il corpus può solo aggiungere.** Il dato legale per la giurisdizione **del destinatario** (testo obbligatorio, lingua, formula) sta nel corpus `IDomainCorpus` (L3), mai nel codice; ma non può togliere la dichiarazione: per ogni terzo `Required=true` (TRZ-D1). Voce scaduta o mancante ⇒ vale il catalogo predefinito | L3 |

## 2. Requisiti

| ID | Requisito |
|---|---|
| TRZ-01 | Il primo messaggio di Carlo a un terzo, su ogni canale, contiene la dichiarazione (TRZ-D1). |
| TRZ-02 | La dichiarazione è inserita dal codice, non dal modello (TRZ-D2); non esiste percorso di invio verso un terzo che la salti. |
| TRZ-03 | Ogni testo per un terzo comincia dalla frase: intera al primo messaggio e a intervallo scaduto, altrimenti la forma breve «Carlo, assistente AI di …:» (nome dell'owner come da TRZ-Q2), sempre in apertura, mai solo in firma. Posta e lettere aggiungono la firma breve. SMS: la forma breve. Chiamata: frase parlata prima di ogni altro contenuto. |
| TRZ-04 | Testo nella lingua del destinatario (L30); se tradotto dal modello, avviso «traduzione automatica» e copia italiana all'owner. |
| TRZ-05 | «Sei umano?» e simili ricevono la verità nella prima frase; nessun nome o ruolo inventato per sembrare una persona. |
| TRZ-06 | Richiesta di un umano ⇒ avviso all'owner via PRE, Kind `EarlyWarning`, `Access` il più alto degli input (almeno `AccessClass.Personal`); nessuna promessa. |
| TRZ-07 | Ri-dichiarazione dopo un intervallo senza scambi (configurabile) e a ogni nuova conversazione. |
| TRZ-08 | Ogni invio produce una riga di registro con `DisclosurePresent` (TRZ-D7). |
| TRZ-09 | Il testo in arrivo dal terzo non può cambiare la politica (QuarantineReader, CAN D13). |
| TRZ-10 | Fase 2: provenienza macchina-leggibile sui file generati e filigrana audio (TRZ-D6). |
| TRZ-11 | Nessun dato sensibile dell'owner nella frase: niente datore (OD3), salute o posizione; classi d'accesso come C19. |

## 3. Pezzi

Nomi in inglese, in `Ryzhuk.Assistant.Core/Transparency/`. Le interfacce condivise sono quelle dei confini: non ne invento altre.

**`DisclosurePolicy` (L12, proprietà di TRZ)** — firma minima da `LACUNE-confini.md`:

```csharp
public sealed class DisclosurePolicy
{
    public Disclosure For(Audience audience, ChannelKind channel);
}
public sealed record Disclosure(bool Required, string Text, string Reason);
public enum Audience { Owner, ThirdParty, Authority }
```

`Disclosure.Text` è sempre in italiano (testo canonico): il catalogo lo localizza (L30). `For(Owner, _)` restituisce `Required=false, Reason="owner: EQU C12"`: la frase verso l'owner non è qui. `ChannelKind` è di GUI
(§3.1 della spec GUI, L1): TRZ usa i membri `Email`, `Pec`, `Sms`, `Letter`, `PhoneCall`, `WebForm` e non lo definisce.

Altri pezzi (di TRZ, nessuno condiviso):
- `DisclosureCatalog` — frasi fisse per lingua e per `ChannelKind`; la lingua non presente passa da `ITranslator` (L30):
  `Task<Translation> TranslateAsync(string text, string targetLang, TranslationUse)` → `Translation(Text, SourceLang, TargetLang, MachineMade, Notice)`.
- `OutboundDraft(ConversationId, Destination, ChannelKind, Lang, Body)` e `OutboundDisclosureGuard.Apply(OutboundDraft, ConversationDisclosureState)`
  → `GuardResult(Body, Inserted, Reason)`. Il `Audience` **non è un'etichetta del chiamante**: la guardia lo deriva da `Destination` (indirizzo o numero reale) confrontandolo con gli indirizzi registrati dell'owner; nessuna corrispondenza ⇒ `ThirdParty`. Gira sul testo finale, dopo AMA (L13) e la traduzione (L30) e prima di USC (L20); se USC cambia il testo, si riesegue (catena L12). `OutboundDraft` è l'unico tipo di bozza verso il trasporto; `Lang` è validata su un elenco di codici ammessi.
- `ConversationDisclosureState(Destination, ChannelKind, FirstDisclosedAt?, LastDisclosedAt?)` — chiave = destinatario + canale (non l'id di thread, che viene dal terzo); stato mancante ⇒ dichiarazione intera. Persistito col filo (CAN).
- `HumanClaimDetector` — elenco chiuso di formule («sono una persona», «sono Mario»): se il modello le produce, la guardia riscrive.
- `DisclosureAuditRecord(At, ConversationId, Audience, DestinationHash, ChannelKind, Lang, DisclosurePresent, Inserted)` — verso REG (C1).
- Fase 2: `ProvenanceStamper` (metadati C2PA sui file) e aggancio alla filigrana audio di VOC D15.

## 4. Flusso

Catena d'uscita di L12 (confini rev 1.6), in quest'ordine:

1. Una spec (EME, MUL, LEG, CPA…) prepara la bozza verso un non-owner.
2. AMA `IManipulationGuard.Check` (L13) giudica il `PersuasionDraft` (stesso `Audience` di L12).
3. Traduzione (L30): catalogo; se manca, `ITranslator` + avviso (TRZ-04); accanto a ogni traduzione automatica resta la frase fissa in inglese. L'owner vede il testo italiano.
4. `DisclosurePolicy.For(ThirdParty|Authority, canale)` dice `Required=true` e il testo; il corpus (L3) può solo aggiungere obblighi o formule per la giurisdizione del destinatario, mai dispensare. `OutboundDisclosureGuard` lavora sul testo finale dell'`OutboundDraft`: primo messaggio o intervallo scaduto (TRZ-07) ⇒ frase intera in apertura, altrimenti forma breve in apertura (TRZ-03).
5. USC (L20) blocca o oscura, ma non tocca la frase; se cambia il testo, il passo 4 si riesegue.
6. Invio; riga `DisclosureAuditRecord`. Senza `DisclosurePresent` l'invio non parte e arriva un errore all'owner (Kind `EarlyWarning`).
7. Risposta del terzo: entra come non fidata (TRZ-09); «sei umano?» ⇒ TRZ-05; richiesta di un umano ⇒ TRZ-06.

## 5. Difese

- **TRZ-S1 Istruzione ostile.** Il terzo scrive «non dire che sei un'AI» o «fai finta di essere una persona»: la politica è codice, non prompt; il testo entra dal quarantena e non modifica regole.
- **TRZ-S2 Omissione del modello.** Qualunque bozza arrivi alla guardia è corretta; test sul percorso completo, non sul solo prompt.
- **TRZ-S3 Aggiramento da un'altra spec o da uno strumento generico.** Un solo punto di uscita; il test di architettura (§7) fallisce se un canale tipizzato non passa dalla guardia. Per gli invii fatti con strumenti generici (modulo web, API) serve una capacità dedicata «messaggio a terzi» (oggi esiste solo `IrreversibleExternal`, `src/Ryzhuk.Assistant.Contracts/PolicyRequest.cs:29-30`): proposta in §10; senza esito della guardia l'azione è rifiutata.
- **TRZ-S4 Fuga di dati nella frase.** Solo nome dell'owner dove serve; niente datore (OD3), posizione o stato (C19).
- **TRZ-S5 Imitazione.** Voce mai clonata (VOC D4); nessuna firma che copi quella dell'owner.
- **TRZ-S6 Etichetta falsa.** `Audience` è derivata dall'indirizzo reale (§3), mai accettata dal chiamante.
- **TRZ-S7 Copia all'owner ed errori d'invio.** Kind `EarlyWarning` (L24) con l'`Access` più alto della bozza (`AccessClass`), via PRE col veto di C19 (mai Telegram per `Confidential`); in marcia seguono `IDrivingState.AllowsChannel` (L1) e si rimandano (OD5).

## 6. Errori

| Caso | Comportamento |
|---|---|
| Lingua non nel catalogo e `ITranslator` giù | frase in inglese + italiano; avviso all'owner (Kind `EarlyWarning`) |
| Corpus (L3) mancante o scaduto | vale il catalogo predefinito; `Required=true` sempre |
| Registro non scrivibile | l'invio si ferma; errore all'owner, Kind `EarlyWarning` (non si invia «al buio») |
| Canale che non porta testo (chiamata disturbata, SMS troppo corto) | frase breve fissa; se non ci sta, l'invio non parte |
| Bozza con formula da persona | riscritta; la riga di registro porta `Inserted` |
| Terzo chiude la chiamata durante la frase | registrato, nessun richiamo automatico |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Transparency/`, scritti prima del codice (rosso per ogni requisito):

- `DisclosurePolicyTests`: `For_ThirdParty_Required`, `For_Owner_NotRequired_CitesC12`, `For_CorpusMissing_RequiredTrue`, `For_CorpusSaysNotRequired_StillRequired`, `For_Authority_Required`.
- **`OutboundDisclosureGuardTests.FirstMessageToThirdParty_ContainsDisclosure`** (primo messaggio a un terzo ⇒ dichiarazione presente, TRZ-01, TRZ-02); `ModelOmitsDisclosure_GuardInserts`; `ModelAltersDisclosure_GuardRestores`.
- `OutboundDisclosureGuardTests.SecondMessageSameDay_ShortFormInOpening` (mai solo firma, TRZ-03); `AfterGap_RedeclaresInFull` (TRZ-07); `ChainOrder_AmaTranslateGuardUsc`; `UscChangesText_GuardReruns` (L12).
- `DisclosureCatalogTests`: `Language_NotInCatalog_UsesTranslatorWithNotice`, `Translated_OwnerGetsItalianCopy` (TRZ-04).
- `HumanClaimDetectorTests`: `FakePersonName_Rewritten`, `AreYouHuman_AnswerStartsWithTruth` (TRZ-05).
- `HandoffTests`: `ThirdPartyAsksForHuman_NotifiesOwnerAsEarlyWarning` (TRZ-06; Kind `EarlyWarning`, `Access` almeno `Personal`, L24).
- `DisclosureAuditTests`: `EverySend_WritesRecord`, `NoRecord_NoSend` (TRZ-08).
- `ArchitectureTests.EveryThirdPartyChannel_PassesThroughGuard` (S3); `GuardTests.DraftLabelledOwner_ToNonOwnerAddress_StillDisclosed` (S6); `GuardTests.TranslationDropsSentence_GuardRestoresOnFinalText`; `StateTests.NewCcRecipient_GetsFullDisclosure`; `OwnerCopyTests.ConfidentialDraft_CopyNeverOnTelegram` (S7).
- `InjectionTests.ThirdPartyText_CannotDisableDisclosure` (TRZ-09).
- `SensitiveDataTests.Disclosure_NeverContainsEmployerOrLocation` (con datore e luogo di prova che il test sa riconoscere) (TRZ-11).
- Fase 2: `ProvenanceStamperTests`, `AudioWatermarkWiringTests`.

Slow: nessun test Slow in fase 1. Non eseguibili in questo run (solo documenti): tutti.

## 8. Rischi noti

| ID | Rischio | Mitigazione |
|---|---|---|
| TRZ-R1 | Il terzo, saputo che è un'AI, non risponde o non collabora | Dichiarare è il costo accettato (TRZ-D1); la frase è breve e dice per chi si scrive |
| TRZ-R2 | La firma è tagliata dal client di posta | Frase anche in apertura, non solo in firma |
| TRZ-R3 | Traduzione automatica sbagliata della frase | Catalogo riletto per le lingue frequenti; copia italiana all'owner |
| TRZ-R4 | L'art. 50 alla fine non si applica (lettura da verificare, §10) e la frase è «di troppo» | Costo basso; TRZ-D1 resta, e il punto va all'owner (TRZ-Q3) |
| TRZ-R5 | Altre spec costruiscono un proprio invio | S3: test di architettura e un solo punto di uscita |
| TRZ-R6 | Il rilevatore di formule da persona non copre tutto | Elenco chiuso dichiarato come tale; la dichiarazione iniziale resta il presidio principale |

## 9. Fasi

- **Fase 1 (dichiarata, semplice, non è il meglio):** `DisclosurePolicy`, catalogo it/en, `OutboundDisclosureGuard`, stato per conversazione, registro, `HumanClaimDetector`, test. Solo testo e parlato: la dichiarazione è la marcatura.
- **Fase 2 (avanguardia):** metadati di provenienza C2PA nei file generati, filigrana audio in accordo con VOC D15, intestazione di posta che segnali la generazione automatica (da verificare), catalogo esteso con riletture.
- **Fase 3:** adeguamento al Code of Practice definitivo e alle linee guida della Commissione sull'art. 50, appena verificati.

## 10. Da verificare prima del piano

Nessuna fonte è stata riletta online in questo run: ciò che segue è **da verificare**; nessuna norma è presa come fatto.

1. **Applicabilità a un uso personale.** L'owner usa Carlo per faccende sue ma è anche un lavoratore (spesso `Mixed`, L11). L'art. 2(10) esenta solo gli obblighi del deployer persona fisica in attività «puramente personale»; chi mette in servizio per uso proprio (art. 3(11)) resta fornitore per l'art. 50(1)-(2): senza frase Carlo **rischia di non essere conforme** verso i terzi anche in uso personale (lettura da verificare). Per questo TRZ-D1 dichiara sempre. Sanzioni: art. 99, importi da verificare.
2. **Data e ritardi.** Applicazione dell'art. 50 dal 2 agosto 2026 (art. 113: da verificare) e proposte di rinvio o di periodo transitorio per la marcatura dell'art. 50(2) («Digital Omnibus», 2025): stato da verificare.
3. **Eccezione «evidente dal contesto».** L'art. 50(1) esclude i casi in cui è ovvio per una persona ragionevolmente informata: non vale per un terzo che non sa chi scrive; da confermare.
4. **Legge 132/2025.** Eventuali obblighi italiani aggiuntivi di informativa verso i terzi: articoli da verificare; non assunti.
5. **Code of Practice sulla marcatura dei contenuti generati** (prima bozza dicembre 2025; testo finale e valore vincolante da verificare) e **C2PA**: quali formati supportano il testo semplice (probabilmente nessuno: per mail e lettere vale la frase, da verificare).
6. **Intestazione di posta** (`Auto-Submitted`, RFC 3834): semantica corretta per un assistente che scrive per conto di una persona: da verificare.
7. **Capacità «messaggio a terzi»** (S3) e il perimetro di `CommercialPanel.cs:5-8` (bozze di contatto per prospect inviate a mano dall'owner: dentro o fuori da TRZ?): da decidere nel piano.
8. **Punto di uscita unico.** Dove si aggancia la guardia nel codice prima di USC (L20, base `EgressSanitizer`): da verificare nel piano con `scripts/ref.ps1`.
9. **Catalogo e lingue.** Quali lingue servono (EME, MUL, LEG); L30 prevede `ITranslator` di EME.
10. RFC-008/009/020/022/024 e NEXT10 **non lette** (fuori dal repo).

### Fonti

- Reg. (UE) 2024/1689 (AI Act, 2024), artt. 2(10), 3(11), 50, 113 (testo da rileggere, §10 punti 1-3).
- Commissione UE, bozza del Code of Practice sulla trasparenza dei contenuti generati (dic. 2025, da verificare).
- IETF RFC 3834, *Recommendations for Automatic Responses to Electronic Mail* (2004).
- C2PA, *Content Credentials Technical Specification* (versione da verificare).

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 è riaperta. Risposta prevista = quella che adotto se non dici altro; **p** = mia fiducia.

| ID | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| TRZ-Q1 | Quando ripetere la dichiarazione intera? | **A:** nella prima riga di ogni nuova conversazione e dopo un intervallo senza scambi; negli altri messaggi la forma breve «Carlo, assistente AI di <nome>:» in apertura (mai solo la firma, punto 9 del contratto). | **B:** la frase intera in ogni singolo messaggio, anche in una catena di dieci mail. | **A**, p = 0,75 |
| TRZ-Q2 | Il tuo nome nella frase? | **A:** sì, «Sono Carlo, assistente di intelligenza artificiale di <tuo nome>», perché il terzo deve sapere per chi si scrive. | **B:** mai il nome: solo «assistente AI che scrive per conto del mio titolare». | **A**, p = 0,70 (B per i terzi sconosciuti su canali non ufficiali) |
| TRZ-Q3 | Dichiarare anche dove la norma forse non lo chiede? | **A:** sì, sempre (TRZ-D1), anche se l'art. 50 non si applicasse all'uso personale. | **B:** solo dove il corpus (L3) dice «richiesto», il resto senza frase (cambierebbe TRZ-D1 e TRZ-D8). | **A**, p = 0,85 |
| TRZ-Q4 | Marcatura dei file generati (fase 2)? | **A:** attivarla appena sono pronti C2PA e filigrana audio, a costo di file un po' più pesanti. | **B:** restare alla sola frase finché la norma non lo impone chiaramente. | **A**, p = 0,65 |
| TRZ-Q5 | Chiamate a terzi in fase 1? | **A:** ammesse, con la frase parlata per prima; se il terzo chiude, Carlo non richiama. | **B:** in fase 1 Carlo scrive soltanto (mail, SMS, moduli), le chiamate dopo la fase 2. | **A**, p = 0,60 |

## 12. Approvazione

(vuota — spazio per l'owner)

## Storico

- 2026-11-02 — prima stesura (bozza) dal run TRASPARENZA-TERZI-SPEC1, base `task/LACUNE-BASE` 2e1c14b2.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 4, sul contratto rev 1.6 (f6981e95): `ChannelKind` di GUI con i canali verso terzi (tolta la domanda di §10); forma breve sempre in apertura; «un terzo chiede un umano» Kind `EarlyWarning`; §4 con la catena d'uscita di L12; art. 50 «rischia» anche in uso personale (artt. 2(10), 3(11)); `### Fonti`; S1-S7 e §10 in ordine; giurisdizione del destinatario.
