# ETICHETTE-CONTENUTI — il cancello delle etichette prima di ogni pubblicazione

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud ETICHETTE-CONTENUTI-SPEC1, riga #123 del rapporto) |

Prefisso ETC. Cosa fa: un cancello unico, in codice, che prima di ogni post, risposta pubblica, inserzione o video controlla che il contenuto porti le etichette dovute («contenuto generato con IA», «adv» per i commerciali, etichetta per i deepfake) e tiene il registro sì/no IA per asset. **Senza etichetta non si pubblica.** Non possiede nessuna riga Lnn dei confini; legge L3, L12, L20.

## Rapporti con codice e spec esistenti

- **L3 DOM `IDomainCorpus`** (proprietario DOM): i testi e le regole delle etichette, le date di applicazione e le soglie stanno nel corpus, mai nel codice; la voce non `Found` (`LastKnown`, `ToVerify`, `Expired`, `Missing`) non dà mai un via libera sicuro (decisione 5).
- **L12 TRZ `DisclosurePolicy`**: ETC non scrive nessuna frase di dichiarazione. Una risposta pubblica o un messaggio diretto a un terzo apre con `DisclosurePolicy.For(Audience.ThirdParty, canale)`; l'etichetta di un contenuto è un'altra cosa (marcatura del contenuto, non dichiarazione di chi parla): il testo di ogni etichetta (IA, adv, deepfake) viene solo da una voce L3 DOM; ETC non ha stringhe.
- **L20 USC** (estende `EgressSanitizer`): ETC non apre un canale d'uscita. Il cancello viene dopo la catena L12 (AMA → traduzione → guardia TRZ → USC) sul testo finale, poi `PathScope`; il token si emette per ultimo sui byte finali e, se USC cambia testo o asset, il cancello si riesegue (ETC-04).
- **Codice esistente** (`scripts/ref.ps1`): `EgressSanitizer` (`src/Ryzhuk.Assistant.Core/Security/Egress/EgressSanitizer.cs:11-559`; `Sanitize` :78, `SanitizeWithCount` :80) = l'unico sanificatore, ETC non ne fa uno; `PathScope` (`src/Ryzhuk.Assistant.Core/Broker/PathScope.cs:3-173`); `AuditLedger` (`src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894`) = dove ETC scrive ogni decisione; `CommercialDrafter` (`src/Ryzhuk.Assistant.Core/Commercial/CommercialDrafter.cs`) produce già bozze commerciali e dovrà passare dal cancello. `ref.ps1` non trova `IDomainCorpus`, `DisclosurePolicy`, `ISafetyAlertLane`, `IDrivingState`, `SpendGate`: sono ancora spec, non codice.
- **Sorelle** (sono progetto, non prova): #144 REGISTRO-PROVENIENZA (asset, modello, prompt, licenza) e #124 PUBBLICA-SOCIAL (consumatore del cancello) stanno nel rapporto senza riga nei confini (§10); #119 REGOLE-PIATTAFORME è L40. TT #22 ed ECO §7 (dichiarare l'IA ai terzi, art. 50 attivo per default) restano come sono; ETC li allinea senza riscriverli. ANTI-MANIPOLAZIONE (AMA, L13 `IManipulationGuard`) giudica la persuasione, ETC solo le etichette.

## 1. Decisioni

- **ETC-D1** Il cancello è l'unico punto prima del connettore: nessun connettore pubblica senza un `GateToken` valido per l'hash del contenuto finale. Non c'è modalità «senza controllo», nemmeno per l'owner tramite Carlo; l'owner che posta a mano fuori da Carlo risponde lui (C25: non è una zona «chiede sempre», è un controllo di regole).
- **ETC-D2** Fail-closed: etichetta mancante, stato IA sconosciuto, regola non `Found`, piattaforma ignota ⇒ `Block` o `NeedsOwner`, mai `Allow`.
- **ETC-D3** Il modello può solo **alzare** le etichette richieste (monotono): un suggerimento del modello «non è commerciale» non toglie mai un obbligo; il flag commerciale lo mette chi produce il candidato o lo rileva il rilevatore deterministico.
- **ETC-D4** Etichetta nativa della piattaforma quando esiste (es. `is_ai_generated` di Instagram), più etichetta visibile nel testo; C2PA letto se presente, mai trattato come prova unica (i metadati si perdono ricaricando).
- **ETC-D5** Persona reale riconoscibile generata o alterata con IA ⇒ `Block` in fase 1, senza eccezioni (art. 612-quater c.p.: «rischia»).
- **ETC-D6** Applicabilità: Carlo è uso personale dell'owner, ma la pubblicazione di marketing è attività professionale e verso i terzi l'AI Act «rischia» di applicarsi comunque (vedi vincolo norme in §8); si implementa come obbligo, non come buona pratica.

## 2. Requisiti

- **ETC-01** Ogni `PublicationCandidate` passa da `IPublicationGate.EvaluateAsync` prima di qualsiasi connettore.
- **ETC-02** Contenuto con asset IA (stato `Yes`) ⇒ etichetta IA richiesta; stato `Unknown` ⇒ trattato come `Yes` e il candidato è bloccato finché lo stato non è noto.
- **ETC-03** Contenuto commerciale (`Commercial = true` o rilevato: prezzo, link affiliato, marchio con compenso) ⇒ indicazione «adv» (testo dal corpus, L3) richiesta.
- **ETC-04** `GateToken` con `TokenId`, firmato su hash, `PlatformId` e `Kind`; a uso singolo con consumo atomico e durevole (`TryConsume`, sul modello di `leases.TryConsume` e `RecordNonce` del broker, da localizzare nel piano), scadenza breve; la chiave di firma sta solo in memoria di processo e non si logga. Qualsiasi modifica (anche di USC) lo invalida e riesegue il cancello.
- **ETC-05** Registro sì/no IA per asset: `AiStatusRecord` (hash, stato, chi lo ha dichiarato, data); scritto alla generazione da Carlo, letto dal cancello.
- **ETC-06** Ogni decisione è scritta nell'`AuditLedger` con motivo e regole del corpus usate (chiave, `Status`, `VerifiedOn`).
- **ETC-07** Voce del corpus non `Found` ⇒ `NeedsOwner` con la dicitura «da verificare»; mai `Allow` automatico.
- **ETC-08** Il cancello non cambia il testo del contenuto salvo aggiungere l'etichetta approvata dalla regola; la frase di L12 non si tocca.
- **ETC-09** Messaggi all'owner: Kind `EarlyWarning` («bloccato: manca l'etichetta X», avviso breve) e Kind `Question` per `NeedsOwner`, entrambi con `Access` il più alto dei loro input (minimo `personal`; un contenuto `Caveau` o `Unknown` vale `Caveau`) (domanda, quindi alla sosta confermata (GUI-D7), OD5); l'avviso breve esce solo con `AllowsChannel` vero, finché `AllowsChannel` è falso resta in coda. Contenuto con `Access` `Caveau` ⇒ il testo fisso di L24.
- **ETC-10** Fase 1 privilegia la sicurezza: bozza e coda di approvazione restano possibili anche con un blocco, la pubblicazione no.
- **ETC-11** `ContentHash` non lo dà il produttore: cancello e connettore lo ricalcolano da una serializzazione canonica di testo, byte degli asset, flag nativi, piattaforma e `Kind`; un flag nativo tolto dal connettore fa fallire la verifica.
- **ETC-12** Persona reale: per asset IA di immagine o video il campo è a tre stati (`Unknown`, `None`, `Ref`); `Unknown` ⇒ `Block`; `None` lo imposta solo l'owner o un percorso deterministico, mai il modello.
- **ETC-13** Anche il testo scritto da Carlo è contenuto IA: `TextOrigin` (`Carlo`, `Owner`) entra nel calcolo di `Required`; il modo (etichetta visibile o no) per i soli testi segue la regola del corpus (L3), «da verificare» in §10.
- **ETC-14** «Presente» conta solo le etichette inserite da `ILabelApplier` in una posizione fissata dal corpus (non troncabile dalla piattaforma); un «adv» o un'etichetta dentro testo citato non vale.
- **ETC-15** Un unico broker di pubblicazione sigillato chiama `TryConsume`; un test di architettura fallisce se un connettore pubblica senza passare da lì.
- **ETC-16** La risposta dell'owner a `NeedsOwner` arriva solo dal canale dell'owner, legata all'hash del candidato, e produce il token solo per quella regola «da verificare»; mai da contenuto, mai per il blocco ETC-D5.

## 3. Pezzi (nomi in inglese; possiede L41)

- `enum ContentLabel { None = 0, AiGenerated = 1, AiAltered = 2, Commercial = 4, Deepfake = 8 }` (flags).
- `enum AiStatus { Unknown = 0, No, Yes }`; `AiStatusRecord(AssetHash, AiStatus, DeclaredBy, At)`; `interface IAiStatusRegistry { AiStatusRecord? Get(string assetHash); void Record(AiStatusRecord) }`: `DeclaredBy` lo imposta il registro dal chiamante autenticato; il percorso del modello scrive solo `Yes`; un asset esterno è `Unknown`; `No` solo dall'owner o da un rendering deterministico non IA.
- `enum PublicationKind { Post, PublicReply, DirectMessage, Ad, Video }`.
- `PublicationCandidate(CandidateId, PlatformId, PublicationKind Kind, string Text, TextOrigin TextOrigin, IReadOnlyList<AssetRef> Assets, bool Commercial, NativeFlags Native, PersonRef Person)`; `AssetRef(AssetHash, MediaType)`; `PersonRef` a tre stati `Unknown/None/Ref(id)`; l'hash del contenuto è calcolato da `ContentHasher` (ETC-11), non è un campo. `PlatformId` non lo dà il produttore: viene da RPT `IPlatformResolver` sulla destinazione reale (RPT-01) e il broker rifiuta se non corrisponde.
- `interface IPublicationGate { Task<GateDecision> EvaluateAsync(PublicationCandidate c, CancellationToken ct) }`; `GateDecision(GateVerdict Verdict, GateToken? Token, ContentLabel Required, ContentLabel Present, IReadOnlyList<LabelFinding> Findings)`; `enum GateVerdict { Allow, NeedsOwner, Block }`; `LabelFinding(Code, Detail, RuleKey?, DomainStatus?)`.
- `interface ILabelRequirements { ContentLabel Required(PublicationCandidate c, PlatformLabelSupport p) }`: legge L3 (`IDomainCorpus.Get`) e non contiene soglie.
- `PlatformLabelSupport` di RPT §3, letto da `PlatformDecision.Constraints.Labels`; `PlatformDecision.Rule` nullo ⇒ piattaforma ignota ⇒ solo bozza. ETC ne legge solo se la piattaforma ha flag nativo per IA e per «adv» (ETC-10).
- `GateToken(TokenId, ContentHash, PlatformId, Kind, IssuedAt, ExpiresAt, Signature)`; `interface IGateTokenVerifier { bool TryConsume(GateToken t, PublicationCandidate c, DateTimeOffset now) }`: lo chiama solo il broker di pubblicazione (ETC-15).
- `interface ILabelApplier { PublicationCandidate Apply(PublicationCandidate c, ContentLabel required) }`: aggiunge etichetta visibile e flag nativo; mai rimuove.
- `C2paReader`: legge il manifest se presente (`Present` = c'è un'asserzione generata da IA); fase 1 solo lettura.

## 4. Flusso

1. Un produttore (bozza di CommercialDrafter, post di #124) crea il `PublicationCandidate`.
2. Catena L12/L20 sul testo e sugli asset (AMA → traduzione → guardia TRZ → USC); le risposte a terzi aprono con la frase `DisclosurePolicy`.
3. `EvaluateAsync`: legge `AiStatusRecord` per ogni asset, `C2paReader`, `PlatformLabelSupport`; chiede a L3 le regole (`Found` o no).
4. `Required` ⊆ `Present`? Sì ⇒ `Allow` + `GateToken`. No ⇒ se l'etichetta si può aggiungere (`ILabelApplier`) la aggiunge e riesegue; altrimenti `Block`. Regola non `Found` ⇒ `NeedsOwner`.
5. Il broker di pubblicazione chiama `TryConsume` e il connettore pubblica; la decisione va nell'`AuditLedger`.

## 5. Difese

- **ETC-S1** Nessun bypass: il connettore rifiuta senza token valido (test dedicato); il token non è riusabile né trasferibile fra candidati.
- **ETC-S2** Contenuti da fonti non fidate (commenti, pagine) non possono impostare `Commercial = false` né `AiStatus.No`: `No` solo dall'owner o da un rendering deterministico non IA; il percorso del modello scrive solo `Yes`.
- **ETC-S3** Etichette rimosse dalla piattaforma o dai metadati: l'etichetta visibile nel testo resta e il registro è la verità; C2PA non basta mai da solo.
- **ETC-S4** Prompt injection nel contenuto: il classificatore alza e non abbassa (ETC-D3); il testo del contenuto non passa mai come istruzione al cancello.
- **ETC-S5** Nessun dato sensibile nel corpus o nei log del cancello (C11); `PersonRef` è un riferimento, non un nome.

## 6. Errori

Corpus non `Found` ⇒ `NeedsOwner`; asset senza record ⇒ `Block` «stato IA ignoto»; token scaduto ⇒ riesegue; `PlatformLabelSupport` ignoto ⇒ solo bozza; registro non leggibile ⇒ `Block`; audit non scrivibile ⇒ `Block` (non si pubblica senza traccia).

## 7. Test (in `tests/Ryzhuk.Assistant.Tests/Labels/`)

- `PublicationGate_CommercialPostWithoutAdv_IsBlocked` — post commerciale senza «adv» ⇒ bloccato.
- `PublicationGate_GeneratedImageWithoutAiLabel_IsBlocked` — immagine generata senza etichetta IA ⇒ bloccata.
- `PublicationGate_UnknownAiStatus_IsBlocked`
- `PublicationGate_LabelAdded_ReevaluatesAndAllows`
- `PublicationGate_RuleNotFound_NeedsOwner`
- `PublicationGate_ModelSaysNotCommercial_DoesNotLowerRequirement`
- `PublicationGate_RealPersonDeepfake_IsBlocked`
- `GateToken_ChangedContentHash_FailsVerify`
- `GateToken_SecondUse_FailsVerify`
- `GateToken_OtherPlatform_FailsVerify`
- `GateToken_ReplayAfterRestart_FailsVerify`
- `ContentHash_DroppedNativeFlag_FailsVerify`
- `PublicationGate_AiImagePersonUnknown_IsBlocked`
- `AiStatusRegistry_ModelPathWritesNo_IsRejected`
- `PublicationGate_CarloTextWithoutLabel_PerCorpusRule`
- `PublicationGate_AdvInQuotedText_DoesNotCount`
- `Architecture_ConnectorBypassingBroker_Fails`
- `Connector_WithoutToken_RefusesToPublish`
- `AiStatusRegistry_NoDeclaredByUntrustedSource_IsRejected`
- `PublicationGate_AuditUnwritable_IsBlocked`
- `PublicationGate_UnknownPlatform_DraftOnly`
- `LabelText_ComesFromDomainEntry_NoLiteral`
- `PlatformIdMismatch_Refused`
- `NeedsOwnerQuestion_DeferredWhileDriving_AccessAtLeastPersonal`
- `OwnerApproval_BoundToCandidateHash`
- `OwnerApproval_NeverUnblocksRealPerson`

## 8. Rischi noti

- **Norme** (tutte «rischia», nessuna «viola»; fonti in §10): AI Act art. 50(2) (marcatura leggibile da macchina) pesa sul fornitore del sistema generativo; Carlo, che mette in servizio il suo uso proprio (art. 3(11)), «rischia» di restare fornitore per l'art. 50(1)-(2) verso i terzi anche in uso personale; l'art. 2(10) esenta solo il deployer persona fisica, e la pubblicazione di marketing è attività professionale, quindi l'art. 50(4) (deepfake e testi di interesse pubblico) «rischia» di applicarsi; la proroga al 2/12/2026 per l'art. 50(2) e le date dell'Omnibus sono **da verificare**. L. 132/2025 art. 612-quater c.p. (diffusione illecita di contenuti generati con IA): «rischia» penalmente chi diffonde un deepfake di persona reale. AGCOM 197/25/CONS: «adv» sotto soglia **da confermare**; il divieto di pubblicità occulta vale comunque. Recensioni e follower falsi: AMA, non ETC.
- Falsi negativi del rilevatore commerciale: mitigati dal flag del produttore e dal monotono (ETC-D3), non azzerati.
- Una piattaforma che cambia l'API di etichetta: #119 ne tiene la data di lettura.

## 9. Fasi

**Fase 1 (dichiarata fase 1):** cancello in codice con `GateToken`, registro sì/no IA locale (`IAiStatusRegistry`), etichetta visibile nel testo, flag nativo dove la piattaforma lo offre, C2PA solo letto, persona reale ⇒ `Block`. **Fase 2:** scrittura C2PA sugli asset generati da Carlo, lettura del registro #144 al posto del registro locale, watermark/marcatura secondo il codice di condotta UE, rilevatore di commerciale con segnali dalla piattaforma, etichetta per voce e video.

## 10. Da verificare prima del piano

1. **Pezzi condivisi mancanti nei confini** (proposti, non definiti qui): (a) #144 REGISTRO-PROVENIENZA (`AssetProvenance`): ETC ne legge solo l'uscita; `PlatformLabelSupport` è già definito in RPT §3 (#119), non si chiede; (b) `SocialPost`, `SocialDm` a L1 (GUI), vedi L43; (c) riga L41 (ETC proprietario), dopo USC e prima di audit e connettore (L43); (d) il Kind `EarlyWarning` per «bloccato» basta, nessun Kind nuovo; (e) estensione a L12/L3: le etichette di contenuto (IA, adv, deepfake) stanno nelle voci L3 e chi le legge non ne scrive il testo; (f) `Labels` (cancello, token, registro IA) in SECURITY-PATHS come percorso sensibile.
2. Le chiavi del corpus DOM (L3) per testi e regole delle etichette: da creare in DOM; fino ad allora ogni regola è «da verificare».
3. Se `IAiStatusRegistry` locale e #144 si sovrappongono: ETC lo tiene come tabella di fase 1 e migra a #144.
4. Date e portata dell'art. 50 (2/8/2026, proroga 2/12/2026 per 50(2), Omnibus): **da verificare** sul testo ufficiale.
5. Testo ufficiale del codice di condotta UE su marcatura ed etichette (giugno 2026 secondo il rapporto): non letto alla fonte, da verificare.
6. AGCOM 197/25/CONS: obbligo «adv» sotto 500.000 follower o 1.000.000 di visualizzazioni: da confermare; testo dell'art. 612-quater c.p.: da verificare.
7. Versione corrente della specifica C2PA e supporto delle piattaforme: da verificare. Campo `is_ai_generated` di Instagram: documentazione incoerente sul limite 100/50 post (non riguarda ETC), da verificare.
8. «La pubblicazione di marketing è attività professionale», la portata dell'art. 2(10) (solo uso puramente personale e non professionale) e il divieto di pubblicità occulta (fonte da aggiungere, es. norme sulle pratiche commerciali scorrette): «rischia», da verificare. Regola del corpus per i soli testi scritti da Carlo (ETC-13): da verificare.
9. RFC non lette (fuori dal repo): RFC-008, RFC-009, RFC-020.

### Fonti

- Regolamento (UE) 2024/1689 (AI Act), art. 2(10), 3(11), 50, 2024 → ETC-D6, ETC-02.
- Commissione UE, Code of practice on marking and labelling of AI-generated content (versione finale), 2026 → ETC-D4 (letto tramite il rapporto).
- L. 132/2025, art. 612-quater c.p., 2025 → ETC-D5.
- AGCOM, delibera 197/25/CONS (linee guida influencer), 2025 → ETC-03.
- Meta for Developers, Instagram Content Publishing (campo `is_ai_generated`), 2025-2026 → ETC-D4.
- C2PA, Content Credentials specification, 2024-2025 → ETC-D4.

## 11. Punti aperti per l'owner

- **ETC-Q1** Persona reale generata o alterata con IA in fase 1. A: sempre bloccata (anche con consenso). B: bloccata, ma con consenso scritto del soggetto registrato (DTZ) passa con l'etichetta deepfake. Risposta prevista: A, p=0.75 (rischio penale, nessun caso d'uso in fase 1).
- **ETC-Q2** Contenuto con stato IA «ignoto». A: bloccato finché lo stato non è dichiarato. B: pubblicabile con etichetta IA prudenziale. Risposta prevista: A, p=0.8 (coerente con fail-closed).
- **ETC-Q3** Etichetta «adv» sotto soglia AGCOM (norma da confermare). A: sempre, anche sotto soglia. B: solo sopra soglia. Risposta prevista: A, p=0.85 (costo nullo, il divieto di pubblicità occulta vale comunque).
- **ETC-Q4** Piattaforma senza flag nativo. A: etichetta visibile nel testo e pubblica. B: solo bozza finché #119 non conferma. Risposta prevista: A, p=0.7.

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — bozza creata dal run ETICHETTE-CONTENUTI-SPEC1 (fase 1: cancello, registro locale, etichetta visibile).
- 2026-11-03 — rev. 1 — correzioni del critico fresco G10 (HIGH Rapporti L12; MED ETC-S2, PlatformId, test ETC-09/ETC-16; LOW TryConsume, PersonRef, PublicationKind, Labels, SECURITY-PATHS)
- 2026-11-03 — rev. 2 — ricontrollo del critico G10 (LOW §3 PlatformLabelSupport, LOW §4 catena)
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
