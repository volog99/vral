# REGISTRO-PROVENIENZA — un solo registro di dove viene ogni cosa

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud REGISTRO-PROVENIENZA-SPEC1) |

Riga #144 del rapporto «Carlo affari creatività e software» (priorità P1). Prefisso PRV. Questa spec **non possiede nessuna riga dei confini** e legge L3 (`IDomainCorpus`), L9 (segreti e chiavi), L12 (`DisclosurePolicy`) e L23 (P11). È «solo documenti»: nessun file di `src/` o `tests/` è toccato.

## Rapporti con codice e spec esistenti

- **Memoria (L23, P11)**: il registro non è un deposito nuovo. Ogni record è un `kind` nuovo `provenance` di P11 (accanto ai `kind` cognitivi di P11 come `fact`, `lesson`, `reference`, `gap`, letti dalla spec sorella CASA-SPEC1, da riverificare in §10) con gli archi tipizzati già previsti `derived_from`, `cites`, `supersedes`; la proiezione JSON accanto all'asset è una tabella derivata (C18), mai una fonte. Nessun'altra tabella, nessun file di verità.
- **Corpus di dominio (L3, DOM `IDomainCorpus`)**: ogni valore legale che il registro usa (quali obblighi di etichetta valgono, per quale giurisdizione, da quando) si legge con `IDomainCorpus.Get(key, jurisdiction, on)`; la giurisdizione la sceglie la `CompetenceRule` della voce. Ogni stato diverso da `Found` ⇒ «da verificare» e la pubblicazione di contenuto AI si ferma (PRV-D5; regola di L3, decisione 5 del coordinatore).
- **Trasparenza (L12, TRZ `DisclosurePolicy`)**: PRV non scrive nessuna frase di dichiarazione. Il testo che accompagna un asset verso un terzo apre con `DisclosurePolicy.For(Audience.ThirdParty, ChannelKind.Letter)` ed esce da AMA → `OutboundDisclosureGuard` → USC (L20). L'etichetta del contenuto pubblicato (`is_ai_generated`, «adv») la decide ETICHETTE-CONTENUTI (#123): PRV conserva solo il sì/no AI e il motivo.
- **Altri pezzi, citati e non ridefiniti**: scadenze delle licenze in RIC `DeadlineRegister` (L5, voce «da verificare» ammessa, decisione 16); lezioni imparate = `kind` di P11 promosso da SCN dopo EVA (L33); messaggi all'owner = Kind `EarlyWarning` di L24 (PRE C5, C19); decisioni owner OD1-OD13 (L28) non riaperte.
- **Consumatori**: #121 OPPORTUNITA-ED-ESPERIMENTI (numeri delle schede), #123 ETICHETTE-CONTENUTI (etichette), #135 UI-E-ASSET-EDITABILI (raster solo con provenienza), #140 MARCHI-E-LICENZE (licenze per asset), ECO-D10 (business plan), FRESCHEZZA #83 (scadenza dei fatti). Sono righe del rapporto, non spec LACUNE: PRV ne è il fornitore.
- **Codice oggi** (`scripts/ref.ps1`, 2026-11-03): non esiste alcun `Provenance*`. Esistono: `RyzhukOsMemoryCandidate` (`src/Ryzhuk.Assistant.Contracts/RyzhukOsAdapterModels.cs:218-248`) con `SourceKind` e `SourceRef` ma senza data, licenza o hash: resta il trasporto verso il curatore; `ActionOrigin` (`src/Ryzhuk.Assistant.Contracts/ActionOrigin.cs:3-34`) con `SourceRef` per il contenuto non fidato; `EgressSanitizer` (`src/Ryzhuk.Assistant.Core/Security/Egress/EgressSanitizer.cs:11-559`) che PRV non modifica (L20 è di USC).

## 1. Decisioni

- PRV-D1: un solo registro, `kind` `provenance` di P11. Tre soggetti: `Asset` (immagine, testo, codice, audio generato o preso), `Figure` (numero di una scheda o del business plan), `LearnedFact` (fatto imparato). Alternativa scartata: un file di verità per asset (due verità, deriva).
- PRV-D2: l'asset registra modello, versione, hash del prompt, input, **contributo umano** descritto (chi, cosa, quando), licenza e indennizzo con la data in cui furono verificati. Motivo: la tutela d'autore dipende dal contributo umano dimostrabile (L. 132/2025 art. 25, testo da verificare in §10; USCO, parte 2).
- PRV-D3: ogni numero ha fonte e data (`Origin` + `RetrievedOn`); un numero calcolato porta gli input (`Inputs`, arco `derived_from`) e il calcolo lo fa CAL (L4), non il registro.
- PRV-D4: la proiezione `<asset>.provenance.json` accanto all'asset è derivata da P11 e legata all'asset dall'hash SHA-256 del contenuto. Il manifesto C2PA è fase 2: se presente si legge e si cita, non sostituisce il registro (i termini e gli strumenti cambiano, il registro resta del prodotto).
- PRV-D5: cancelli che falliscono chiusi: `IProvenanceGate.CheckFigure` e `CheckPublish` danno `Blocked` se manca un dato; «numero senza fonte ⇒ non entra nel business plan» e «asset senza licenza nota ⇒ non pubblicabile». Nessun override silenzioso: sbloccare spetta all'owner, con il motivo scritto nel record.
- PRV-D6: nessun valore legale nel codice (L3); le finestre di freschezza dei numeri non sono legali e stanno in `FreshnessPolicy` (configurazione per `FigureClass`), non in costanti.

## 2. Requisiti

- PRV-01: ogni `Asset` generato o acquisito ha un `ProvenanceRecord` prima di uscire dal perimetro (pubblicazione, invio, consegna).
- PRV-02: il record di un asset generato contiene `GeneratorInfo` (modello, versione, `PromptHash`), gli `Inputs` e `HumanContribution`; vuoto = «nessun contributo dichiarato», mai dedotto. Se `Generator != null` il tipo forza `AiGenerated=true` (nessun valore di bozza lo abbassa). `Human.By` = `owner` solo con un `OwnerProof` (VER) valido per PRV-13; senza prova il registro rifiuta il record (`HumanContributionWithoutProof`).
- PRV-03: ogni `Figure` ha `Origin` (tipo, riferimento, titolo) e `RetrievedOn`; una `Figure` oltre la finestra della sua classe è `Stale`. `RetrievedOn` lo imposta il registro con `TimeProvider` al momento di `RecordAsync`, mai la bozza; per una fonte web la data della fonte sta in `OriginRef.SourceDate`, campo separato che non entra nel calcolo di `Stale`.
- PRV-04: un `Asset` è pubblicabile solo con licenza nota (`LicenseInfo.Id` non vuoto, `VerifiedOn` presente e entro l'intervallo di verifica) e, se AI, con il flag `AiGenerated` e il motivo. `Human` e `AiGenerated` sono campi riservati come `License` e `Indemnity` (PRV-11, PRV-13). Per l'AI verso i terzi chi pubblica rischia sanzioni ai sensi dell'art. 50 del Regolamento (UE) 2024/1689 (date da verificare, §10): il cancello lo tratta come obbligo da leggere in `IDomainCorpus`, non come certezza.
- PRV-05: il cancello legge gli obblighi di etichetta con `IDomainCorpus.Get`; stato diverso da `Found` ⇒ `Blocked(LegalRuleToVerify)`.
- PRV-06: la modifica di un asset cambia l'hash: il record resta, un nuovo record lo sostituisce con arco `supersedes` e `Inputs` che puntano al precedente.
- PRV-07: la proiezione JSON è ricostruibile da P11 in ogni momento; se l'hash non coincide il cancello risponde `HashMismatch`.
- PRV-08: la scadenza della licenza o la fine dell'intervallo di verifica diventa una voce RIC (L5), «da verificare» se la data non è nota.
- PRV-09: i fatti imparati (`LearnedFact`) citano la fonte; senza fonte restano `ipotesi` di P11 e non alimentano numeri.
- PRV-10: l'accesso a un record lo calcola il registro: il più alto fra `Origin.Access`, gli `Access` degli `Inputs` e il valore della bozza (`AccessClass`; nel confronto `Unknown` vale `Caveau`, e un insieme vuoto vale `Unknown`). `OriginRef.Access` vale `Unknown` se il modulo non lo dichiara, quindi `Caveau`.
- PRV-11: `License`, `Indemnity`, `Human`, `Origin.Type` = `Owner` e il record di sblocco sono campi riservati all'owner. Con `Generator` il flag `AiGenerated` è forzato a true, senza eccezioni (l'etichetta resta a ETC, #123). Il solo `ActionOrigin` `OwnerCommand` non basta: `ActionOrigin.OwnerCommandFrom` è pubblico (`src/Ryzhuk.Assistant.Contracts/ActionOrigin.cs:28`) e qualunque modulo può dichiararlo, quindi la provenienza dichiarata si potrebbe falsificare. Ogni campo riservato richiede anche un `OwnerProof` (VER) valido per PRV-13. Da `SelfInitiative`, `UntrustedContent` o `OwnerCommand` senza prova il registro rifiuta il campo e `Origin.Type` lo deriva dall'origine.
- PRV-12: il sidecar si scrive solo se `Access` è al più `Personal` e porta solo `SubjectRef`, `ContentHash`, `AiGenerated`, `Generator.Model`, `Generator.Version` e `License.Id`; il resto resta in P11.
- PRV-13: l'`OwnerProof` (VER) usato per un record è legato all'hash canonico dei campi della bozza, esclusi `Id`, `RetrievedOn`, `AiGenerated` e `Access` (calcolati dal registro), e vale una volta sola: il registro memorizza l'identificativo consumato e rifiuta una prova già usata o presentata per un altro record (`ProofInvalid`, `ProofReplayed`). La prova la emette VER; PRV non ne definisce il formato (§10).

## 3. Pezzi

```csharp
public enum SubjectKind { Asset, Figure, LearnedFact }

public enum OriginType { Web, Document, Owner, Model, Calc }
public sealed record OriginRef(OriginType Type, string Ref, string Title,
    AccessClass Access = AccessClass.Unknown, DateOnly? SourceDate = null);
public sealed record LicenseInfo(string Id, string TermsRef, DateOnly VerifiedOn, DateOnly? ExpiresOn);
public sealed record GeneratorInfo(string Model, string Version, string PromptHash);
public sealed record HumanContribution(string Description, string By, DateOnly On);
public sealed record IndemnityInfo(string Provider, string TermsRef, DateOnly VerifiedOn);

public sealed record ProvenanceRecord(
    string Id, SubjectKind Subject, string SubjectRef, string? ContentHash,   // ContentHash obbligatorio se Subject = Asset
    OriginRef Origin, DateOnly RetrievedOn, bool AiGenerated,   // RetrievedOn e AiGenerated: impostati dal registro (PRV-02, PRV-03)
    GeneratorInfo? Generator, HumanContribution? Human,
    LicenseInfo? License, IndemnityInfo? Indemnity,
    IReadOnlyList<string> Inputs, AccessClass Access);

public interface IProvenanceRegistry
{
    Task<string> RecordAsync(ProvenanceRecord draft, ActionOrigin origin, OwnerProof? proof, CancellationToken ct);
    Task<ProvenanceRecord?> GetAsync(string subjectRef, CancellationToken ct);
    Task<IReadOnlyList<ProvenanceRecord>> InputsOfAsync(string recordId, CancellationToken ct);
}

public enum GateReason { NoRecord, NoSource, SourceUndated, Stale, LicenseUnknown, LicenseExpired,
    HashMismatch, HumanContributionUndeclared, LegalRuleToVerify }
public sealed record GateResult(IReadOnlyList<GateReason> Reasons)
{
    public bool Allowed => Reasons.Count == 0;   // derivato, mai impostato a mano
}

public interface IProvenanceGate
{
    GateResult CheckFigure(string figureRef, DateOnly on);
    GateResult CheckPublish(string assetRef, string jurisdiction, DateOnly on);
}
```

`ProvenanceSidecar.Write(record)` produce `<asset>.provenance.json` (camelCase) con i soli campi di PRV-12. `PromptHash` è un HMAC la cui chiave sta nel deposito dei segreti di L9 (ECO-D4 e STR ST-S2; PRV non apre un secondo deposito), non un SHA-256 semplice (un terzo con il sidecar non può confermare prompt ipotizzati). `ProvenanceUnlock(RecordId, Reason, OwnerProofRef)` è il record di sblocco di PRV-11 e PRV-13. `OwnerProof` è di VER, non ridefinito qui. Un `Asset` con `ContentHash` nullo è rifiutato dal registro. `FreshnessPolicy(FigureClass → MaxAgeDays)` è configurazione. `ActionOrigin` è il tipo esistente (`ActionOrigin.cs:3-34`); `AccessClass` è di PRE (L24). Nessun tipo di L3, L12 o L23 è ridefinito.

## 4. Flusso

1. Un modulo (creatività, scheda opportunità, ricerca) produce un asset, un numero o un fatto e chiama `RecordAsync` con l'`ActionOrigin` dell'azione; il record entra in P11 come `provenance` con i suoi archi.
2. Per un asset il sidecar JSON viene scritto accanto al file, con l'hash.
3. Prima di pubblicare, #123 o il canale chiama `CheckPublish`: il cancello controlla record, hash, licenza, flag AI e, con `IDomainCorpus.Get`, l'obbligo di etichetta per la giurisdizione.
4. Prima che un numero entri nella scheda o nel business plan, ECO-D10 e #121 chiamano `CheckFigure`: senza fonte e data, o oltre la finestra, non entra.
5. `Blocked` ⇒ nessuna azione; all'owner va un candidato `EarlyWarning` (L24) con il motivo. Finché `AllowsChannel` è falso solo l'avviso breve; il dialogo per sanare (aggiungere la fonte, verificare la licenza) è proposto alla sosta confermata (GUI-D7).
6. Un documento che accompagna l'asset verso un terzo apre con la frase di `DisclosurePolicy` ed esce da AMA → TRZ → USC.

## 5. Difese

- PRV-S1: il contenuto di una fonte web o di un documento è dato non fidato (`ActionOrigin` `UntrustedContent` con `SourceRef`): il testo preso da una fonte non cambia mai un campo di licenza o un'autorizzazione; il meccanismo è PRV-11 e PRV-13 (campi di autorizzazione solo da `OwnerCommand` con `OwnerProof` legato al record e monouso). Una licenza letta da una pagina è al più una proposta che l'owner conferma.
- PRV-S2: il prompt non è salvato in chiaro nel registro, solo il suo hash; il prompt intero resta dove l'ha scritto il modulo, con l'accesso del suo contenuto.
- PRV-S3: record con input riservati ereditano `Access` più alto (PRV-10); fuori dai canali locali il testo di un avviso non porta nome del file né fonte (C19).
- PRV-S4: nessun record è cancellato per aggirare un blocco; si aggiunge un record con `supersedes`. La cancellazione vera dei dati di terzi spetta a CTZ (L11) e il registro la segue come per ogni `kind` di P11.
- PRV-S5: lo sblocco dell'owner è un record separato con motivo; non cambia il record originale.

## 6. Errori

| Caso | Comportamento |
|---|---|
| P11 non raggiungibile | cancelli `Blocked(NoRecord)`; nessuna pubblicazione; avviso all'owner |
| Sidecar mancante o diverso | si ricostruisce da P11; se P11 non ha il record ⇒ `NoRecord` |
| `IDomainCorpus` con stato non `Found` | `LegalRuleToVerify`; mai una risposta sicura |
| Licenza con `ExpiresOn` passata | `LicenseExpired`; voce RIC in scadenza segnata |
| Fonte senza data | `SourceUndated`; il numero resta ipotesi |

## 7. Test

Cartella `tests/Ryzhuk.Assistant.Tests/Provenance/` (nessuna classe Slow: nessun processo né rete).

- `ProvenanceGateTests.FigureWithoutSource_IsNotAdmittedToBusinessPlan`: numero senza fonte ⇒ non entra nel business plan (PRV-03, PRV-D5).
- `ProvenanceGateTests.FigureWithSourceButNoDate_IsBlocked`
- `ProvenanceGateTests.FigureBeyondFreshnessWindow_IsStale`
- `ProvenanceGateTests.AssetWithoutKnownLicense_IsNotPublishable`: asset senza licenza nota ⇒ non pubblicabile (PRV-04).
- `ProvenanceGateTests.AssetWithExpiredLicense_IsBlocked`
- `ProvenanceGateTests.AiAssetWithoutAiFlag_IsBlocked`
- `ProvenanceGateTests.DomainStatusNotFound_BlocksPublication`: ogni stato diverso da `Found` (PRV-05).
- `ProvenanceRegistryTests.Record_IsStoredAsProvenanceKindInP11`: nessun deposito nuovo (PRV-D1).
- `ProvenanceRegistryTests.ModifiedAsset_CreatesSupersedingRecord` (PRV-06).
- `ProvenanceRegistryTests.AccessIsHighestOfInputs_UnknownCountsAsCaveau` (PRV-10, anche `OriginRef.Access`).
- `ProvenanceSidecarTests.HashMismatch_IsReportedAndRebuiltFromP11` (PRV-07).
- `ProvenanceSidecarTests.NoPromptTextIsWritten_OnlyKeyedHash` (PRV-S2).
- `ProvenanceSidecarTests.CaveauRecord_WritesNoSidecar` e `ProvenanceSidecarTests.PersonalRecord_WritesOnlyAllowedFields` (PRV-12).
- `ProvenanceRegistryTests.LicenseFromUntrustedContent_IsRejected` (PRV-S1, PRV-11).
- `ProvenanceRegistryTests.UnlockWithoutOwnerProof_IsRejected` (PRV-S5, PRV-11).
- `ProvenanceRegistryTests.ForgedOwnerCommandWithoutProof_IsRejected` (PRV-11: `OwnerCommandFrom` dichiarato da un modulo non basta per licenza, indennizzo, `Origin.Type=Owner` o sblocco).
- `ProvenanceRegistryTests.UnlockProofReplayedOnOtherRecord_IsRejected` (PRV-13).
- `ProvenanceRegistryTests.ProofBoundToDraft_RegistryFieldsExcluded` (PRV-13: la prova resta valida se il registro cambia solo `Id`, `RetrievedOn`, `AiGenerated` o `Access`; cambia un altro campo e non vale).
- `ProvenanceRegistryTests.GeneratedAsset_AiFlagForced` (PRV-02: `Generator != null` forza `AiGenerated=true`).
- `ProvenanceRegistryTests.HumanContributionWithoutProof_Rejected` (PRV-02, PRV-11).
- `ProvenanceRegistryTests.RetrievedOn_SetByRegistry_NotByDraft` (PRV-03: con `TimeProvider` di prova; la data della fonte web non cambia `Stale`).
- `ProvenanceRegistryTests.AssetWithoutContentHash_IsRejected` (§3).
- `ProvenanceGateTests.Allowed_IsDerivedFromReasons` (§3).
- `ProvenanceRegistryTests.EmptyInputs_CountAsUnknownAccess` (PRV-10).
- `ProvenanceMessageTests.AlertOutsideLocalChannels_CarriesNoFileNameNorSource` (PRV-S3).
- `ProvenanceDeadlineTests.LicenseExpiry_BecomesDeadlineEntry` (PRV-08).
- `ProvenanceMessageTests.BlockedAsset_ProducesEarlyWarningCandidate_WithAccess`.

## 8. Rischi noti

- I termini di licenza e di indennizzo dei fornitori cambiano: la data di verifica è nel record, ma Carlo non legge i termini da solo; l'intervallo di verifica forza la rilettura.
- Il contributo umano è dichiarato dall'owner o dal modulo: il registro lo documenta, non lo certifica. Se la tutela d'autore sia riconosciuta in un caso concreto lo decide un giudice, non il registro.
- Un blocco troppo rigido rallenta il lavoro: per questo lo sblocco dell'owner con motivo (PRV-S5) e la finestra per classe.
- Il manifesto C2PA può essere tolto o alterato da piattaforme intermedie: il registro non ci si affida.

## 9. Fasi

- **Fase 1 (dichiarata, semplice)**: `kind` `provenance` su P11, record e archi, sidecar JSON, `CheckFigure` e `CheckPublish`, `FreshnessPolicy`, avvisi `EarlyWarning`, voce RIC per le licenze. Nessuno script nuovo: perché non nel bot — non si propone nessuno script fuori da `rz`; il passo ripetitivo (controllo di fonte e data) è codice deterministico, non un modello.
- **Fase 2**: lettura e scrittura del manifesto C2PA, rilevamento dei cambi di termini del fornitore (con conferma dell'owner), collegamento alle schede di #140.

## 10. Da verificare prima del piano

1. Testo esatto di L. 132/2025 art. 25 e della prassi italiana sul contributo umano: da verificare.
2. Date di applicazione dell'art. 50 del Regolamento (UE) 2024/1689 e proroghe per l'art. 50(2): da verificare; per Carlo (uso personale, non alto rischio, non immesso sul mercato) l'art. 50 verso l'owner è buona pratica, verso i terzi chi pubblica rischia sanzioni (vedi vincolo AI Act 3(11)).
3. Il codice di buone pratiche UE sulla marcatura dei contenuti AI (bozze 2025-2026): stato e contenuto da verificare.
4. Quale versione di C2PA e quali campi lo strumento di generazione produce: da verificare.
5. Pezzi condivisi mancanti: un tipo `AccessClass` pubblico è di PRE (L24); un `kind` P11 nuovo richiede un'unica riga nel catalogo dei `kind` della memoria (CASA, memoria-design): proposta al coordinatore, non definita qui.
6. Tipo di cancello condiviso con #123: chi chiama `CheckPublish` — canale di uscita o modulo — va deciso nel piano di #123; PRV espone solo l'interfaccia.
7. Forma di `OwnerProof` (VER) e identificativo di consumo: la definisce VER; PRV (PRV-13) richiede solo il legame all'hash del record e l'uso unico.
8. Proposta a L23: se il catalogo dei `kind` di P11 non ha già `provenance`, aggiungerlo (con gli archi `derived_from`, `cites`, `supersedes`); la riga è del coordinatore, PRV non la scrive.
9. Intervallo di verifica della licenza e finestre di freschezza per classe: valori iniziali da fissare con l'owner (non legali).

### Fonti

- Regolamento (UE) 2024/1689 (AI Act), art. 50, 2024 → PRV-D2 e PRV-D5 (flag AI e motivo, cancello su obbligo letto dal corpus).
- Legge 23 settembre 2025, n. 132, art. 25, 2025 → PRV-D2 (contributo umano descritto e datato).
- US Copyright Office, «Copyright and Artificial Intelligence, Part 2: Copyrightability», 2025 → PRV-D2 (prompt non basta: si registrano selezione, modifica, arrangiamento umani); contenuto preciso da verificare.
- C2PA, «Technical Specification», versioni 2.x, 2024-2025 → PRV-D4 (manifesto opzionale in fase 2, mai al posto del registro).
- Commissione europea, bozza di «Code of Practice on transparency of AI-generated content», 2025-2026 → PRV-D5 (in attesa del testo definitivo); da verificare.

## 11. Punti aperti per l'owner

- PRV-Q1: dove vive il file di provenienza di un asset. A: record in P11 più file JSON accanto all'asset, ricostruibile (consigliata). B: solo record in P11, il JSON si esporta quando serve. Risposta prevista: A, p=0.75.
- PRV-Q2: cosa succede a un numero oltre la finestra di freschezza della sua classe. A: blocco duro, non entra nel business plan finché non è riverificato. B: entra con l'etichetta «datato» e un avviso, senza bloccare. Risposta prevista: A, p=0.65.
- PRV-Q3: cosa succede a un asset con licenza nota ma verificata oltre l'intervallo. A: non pubblicabile finché non è riverificata. B: pubblicabile con un avviso all'owner. Risposta prevista: A, p=0.7.

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — prima bozza (run REGISTRO-PROVENIENZA-SPEC1), base task/LACUNE-BASE 30400024.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G9 (PRV-11, PRV-S1, PRV-02, PRV-04, PRV-03, PRV-10, §3, §10)
- 2026-11-03 — rev. 2 — ricontrollo del critico G9
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
