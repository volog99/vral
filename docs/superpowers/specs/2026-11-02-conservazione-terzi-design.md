# CONSERVAZIONE-TERZI — conservazione e cancellazione vera dei dati di terzi

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (coordinatore), run cloud CONSERVAZIONE-TERZI-SPEC1 |

Prefisso CTZ. Riga dei confini: **possiede nessuna riga Lnn**; **legge L11** (`ThirdPartySubject`, di DTZ), L12 (`DisclosurePolicy`,
TRZ), L21 (`IContextCandidateSource`, CTX), L23 (P11, con l'eccezione dichiarata per il registro di CTZ) e L30 (`ITranslator`). Il testo di L11 assegna a CTZ:
conservazione, cancellazione vera (OD1 = A) e l'oscuramento d'urgenza che ARC rimanda. Questa spec non ridefinisce L11: lo usa.

## Rapporti con codice e spec esistenti

- **L11 (DTZ)**, quote: «CTZ possiede conservazione, **cancellazione vera** dei dati di terzi (OD1 = A: su richiesta esplicita del terzo
  confermata dall'owner, copie e backup inclusi) e la procedura di oscuramento d'urgenza che ARC rimanda. C18 resta per i dati dell'owner.»
  DTZ chiama CTZ per `RetainUntil` (DTZ-08) e per la cancellazione (DTZ §4 punto 7); CTZ non decide ruolo, base giuridica o ingresso (DTZ).
- P11 D6 (memoria): «"Dimentica" **does not delete**. [...] **Never delete anything.**» CTZ è l'unica eccezione, e solo per i dati di terzi:
  modifica alla madre in §10, non qui. **ARC §13.3**: «La procedura di redazione non fa parte di questa spec. Avrà una spec propria»: è questa.
- **RET D8 / RC-23**: «su richiesta esplicita li cancello»; RC-23 riscrive i giorni chiusi, firma un manifesto che punta al vecchio
  (`prev_manifest_hash`) e vi lascia una riga di cancellazione, «nessun hash di foglia delle righe tolte vi resta». CTZ generalizza lo stesso
  schema a tutti i depositi; TRT (RET) chiama CTZ per i flussi. RET D8 resta com'è.
- **C18** (UMANO-confini): «La cancellazione vera vale solo per i dati di terzi». I dati dell'owner restano a lapide/oscuramento (C18);
  CTZ non li tocca. **C11**: i nomi dei terzi stanno nel compartimento «Persone e date»; **C19**: livelli di accesso.
- **VER**: `OwnerProof` (L-confini, firma minima) prova ogni conferma. **L3** (`IDomainCorpus`): ogni valore legale (giorni, soglie) è lì.
- **Codice** (`scripts/ref.ps1`): `MemoryStore` `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:8-810` (oggi cancella fisicamente:
  `:50`, `:364`, `:446-449`, `:509`; la conversione a «archivia» è di P11 F1b/MEMARCH1); `BackupService`
  `src/Ryzhuk.Assistant.Core/Backup/BackupService.cs:14-560` (`Create`/`Verify`/`Restore` su file cifrato con passphrase; `:291-314` già usa
  `PRAGMA secure_delete=ON` e `VACUUM` sulla copia per non lasciare tracce in pagine libere: stesso metodo per CTZ);
  `AssistantDataPaths` `src/Ryzhuk.Assistant.Core/Storage/AssistantDataPaths.cs:5-190`. Nessun tipo CTZ esiste oggi.

## 1. Decisioni

| ID | Decisione | Perché |
|---|---|---|
| CTZ-D1 | **OD1 = A applicata.** La cancellazione vera vale solo per i dati di un `SubjectId` (L11), su **richiesta esplicita del terzo** registrata dall'owner e **confermata** dall'owner con `OwnerProof`; copie e backup inclusi. Nessun'altra via: né il modello né un messaggio ricevuto la avviano. | L28 OD1; RET D8. GDPR art. 17: per i soggetti `Domestic` l'art. 2(2)(c) lo esclude (buona pratica); per i `Mixed` «rischia». |
| CTZ-D2 | Due tempi. (1) **Oscuramento d'urgenza** (`Quarantine`): subito, dopo la sola registrazione e una prova dell'owner, il soggetto esce da prompt, recupero, viste, notifiche e riassunti; il grezzo resta illeggibile al prodotto. (2) **Cancellazione** dopo la conferma. L'oscuramento è reversibile, la cancellazione no. | È il «oscuramento d'urgenza» che ARC rimanda; chiude la finestra fra richiesta e cancellazione. |
| CTZ-D3 | C18 resta: dati dell'owner = lapide, mai cancellazione vera. Un record con soggetti misti (owner e terzo) si **riscrive** togliendo solo la parte del terzo se separabile; se non lo è, è `Inseparable` e l'owner decide (§11 CTZ-Q2). | Un solo proprietario per pezzo (C18, L11). |
| CTZ-D4 | La cancellazione toglie contenuto, sale **e** commit/foglia delle righe del terzo (come RC-23); il giorno si riscrive, il manifesto nuovo punta al vecchio per hash e porta una **riga di cancellazione** firmata; il file del vecchio manifesto si cancella. Il commit con sale distrutto previsto da ARC §13.3 vale solo per l'oscuramento senza cancellazione. | EDPB 02/2025; coerenza con RC-23. |
| CTZ-D5 | Backup: ogni copia raggiungibile si rigenera senza il dato (ripristino in cartella temporanea, riscrittura, nuovo backup, vecchio file sanificato per livello). Una copia non raggiungibile (disco fuori sede) resta `Pending`; la **lista di cancellazione** si applica a ogni ripristino. La richiesta è `Verified` solo con tutte le copie attestate. | NIST 800-88; `BackupService`. |
| CTZ-D6 | Ogni richiesta chiude con un **certificato di cancellazione** firmato: per ogni deposito, righe trovate, tolte, verificate assenti; mai contenuto né nome. Scadenza di risposta = valore del corpus DOM (L3), mai nel codice. | EDPB CEF 2025; art. 12(3). |
| CTZ-D7 | `RetainUntil` lo calcola CTZ: durata dal corpus DOM per ruolo e tipo di record (`RetentionDecision`); dove il corpus non ha la voce, `RetainUntil` è nullo, la durata è «da verificare» (L3) e il dato non entra. A scadenza il soggetto è oscurato; la cancellazione segue §11 CTZ-Q1. Mancanza di valore ⇒ il dato non entra (DTZ §6). | DTZ-08. |
| CTZ-D8 | **Limiti dichiarati**: modelli cloud, log del fornitore e copie fuori dal controllo di Carlo non si cancellano da qui; il certificato li elenca come `OutOfReach`. Dati di terzi non sono mai nei pesi (DTZ-D6). | EDPB Opinion 28/2024. |
| CTZ-D9 | **Blocco legale**: se i dati servono per un obbligo di legge o per far valere un diritto (art. 17(3)(b), (e), «rischia» se ignorato), l'owner mette un `LegalHold` e la cancellazione si rifiuta con motivo registrato. Lo decide solo l'owner. | Eccezioni dell'art. 17(3). |
| CTZ-D10 | Il registro delle cancellazioni è append-only, **senza contenuto**: `SubjectId` opaco, date, conteggi, hash del certificato. Vive nel file firmato append-only di CTZ-D13, fuori da P11 (eccezione dichiarata di L23, confini rev 1.6); P11 ne tiene solo lo specchio come `kind` `erasure_event`, `Access` `internal` (`AccessClass.Internal`); la deny-list è una tabella derivata ricostruibile dal file. | Eccezione L23: il registro deve sopravvivere a cancellazioni e ripristini della memoria. |
| CTZ-D11 | Tutto è codice deterministico, nessun modello (zero AI): script prima dell'AI. | PROCESSO §15. |
| CTZ-D12 | Ogni `OwnerProof` è legata a operazione, `requestId`, `SubjectId` e (per `Erase`) `planHash`, e vale una volta. Una prova data per `Quarantine` o per un'altra richiesta non autorizza `Erase`. La conferma avviene fuori dal pannello (comando dell'owner con testo digitato); la registrazione si può fare dal pannello. | Un'azione irreversibile non può usare una prova di un'azione reversibile. |
| CTZ-D13 | Il registro delle cancellazioni e la deny-list stanno **fuori dall'insieme ripristinabile** (file firmato separato fuori da P11, eccezione L23, copiato nei backup ma unito, non sostituito, a ogni ripristino prima che i dati si aprano). Ripristino con registro illeggibile ⇒ rifiutato; `IsDenied` con tabella mancante ⇒ `true` per tutti i soggetti non confermati (fail-closed). | Un backup precedente alla cancellazione non deve riportare il dato. |
| CTZ-D14 | Inventario dei backup **append-only** (ogni copia creata, anche fuori sede, più copie dichiarate dall'owner); `Verified` solo se ogni voce è `Erased` o dichiarata `OutOfReach` dall'owner. Prima di sanificare il vecchio backup si esegue `Verify` e un ripristino di prova del nuovo. | `BackupRecordStore` oggi ricorda solo l'ultimo backup. |

## 2. Requisiti

- CTZ-01 Una richiesta nasce solo da un'azione dell'owner con `OwnerProof` valida e legata (CTZ-D12); richieste da messaggi, mail o modelli sono rifiutate.
- CTZ-02 `Quarantine` rende il soggetto invisibile a recupero, prompt, viste, riassunti, notifiche e ricerca entro un'unica transazione di deny-list; il grezzo non è leggibile dal prodotto. Per il contesto, CTX (L21) chiama `IErasureDenyList.IsDenied(SubjectId)` in un solo punto dell'assemblaggio, fail-closed (registro muto ⇒ candidato scartato); le sorgenti `IContextCandidateSource` non filtrano da sole.
- CTZ-03 `Erase` richiede la conferma separata dell'owner (digitata) e il piano (`ErasurePlan`) con il suo hash, che copre soggetto, id e versioni delle righe, `LegalHold` e `Inseparable`; `EraseAsync` ricalcola il piano a ingestione congelata e rifiuta se differisce, e ricontrolla `LegalHold` per target; cambia il piano ⇒ nuova conferma.
- CTZ-04 Ogni deposito (P11 e derivati, ARC, flussi RET, backup, caveau Persone e date) implementa `IErasureTarget`; un deposito senza target registrato blocca la richiesta (non si chiude per ignoranza).
- CTZ-05 La cancellazione toglie anche i derivati: embedding, indici, riassunti con `SubjectId` (DTZ-D5), viste ARC e relative righe di `INDICE.md`.
- CTZ-06 ARC: i giorni toccati si riscrivono, nuovo manifesto firmato con `prev_manifest_hash` e riga di cancellazione, verifica d'integrità che accetta il salto di radice solo con quella riga (RC-24); la riga porta `requestId`, hash del certificato e riferimento `OwnerProof`, verificati indipendentemente dal firmatario del manifesto.
- CTZ-07 Ogni backup raggiungibile si rigenera; ogni copia non raggiungibile resta `Pending` e entra nella lista di applicazione al ripristino.
- CTZ-08 Dopo l'esecuzione `Verify` cerca il dato in ogni deposito e copia (righe tolte, identificativi, nome dal caveau); trovato ⇒ stato `Failed`, nessun certificato.
- CTZ-09 Il certificato non contiene contenuto, nomi o hash di righe tolte.
- CTZ-10 Esecuzione idempotente e ripresa dopo interruzione per target; stato per target persistito.
- CTZ-11 `LegalHold` blocca la cancellazione e non l'oscuramento; motivo registrato.
- CTZ-12 `IRetentionPolicy.Decide` non contiene numeri legali: li legge da L3 e restituisce `RetainUntil` nullo se la voce manca.
- CTZ-13 Un record `Inseparable` non si cancella da solo: `Quarantine` per la parte del terzo e decisione dell'owner.
- CTZ-14 Il dato cancellato non rientra: una nuova ingestione dello stesso `SubjectId` cancellato è rifiutata finché l'owner non registra un nuovo soggetto.
- CTZ-15 Nessun segreto o dato di terzi in log, audit o rapporti: solo conteggi e id.
- CTZ-16 La risposta al terzo sull'esito (art. 12(3)) segue la catena d'uscita di L12: AMA `Check` → `ITranslator.TranslateAsync` nella lingua del destinatario (L30, avviso «traduzione automatica», testo italiano a fianco per l'owner) → guardia TRZ con la frase di `DisclosurePolicy.For(Audience.ThirdParty, …)` in apertura → USC (L20). Non contiene nulla del dato cancellato; l'invio lo approva l'owner (Kind `Question`, rimandato in marcia, OD5).

## 3. Pezzi

Nomi in inglese; `CancellationToken ct` sottinteso. L11 si usa, non si cambia.

```csharp
public enum ErasureStage { Unknown = 0, Registered, Quarantined, Confirmed, Executing, Verified, Failed, Refused }
public enum CopyState { Unknown = 0, Erased, Pending, OutOfReach }

public sealed record ErasureRequest(string RequestId, string SubjectId, DateTimeOffset ReceivedAt,
    string ChannelCode, string RequestTextRef /* caveau Persone e date */, string RegisteredByProofRef);
public sealed record ErasurePlan(string RequestId, IReadOnlyList<TargetPlan> Targets, string PlanHash);
public sealed record TargetPlan(string TargetId, IReadOnlyList<RowRef> Rows /* id + versione, mai contenuto */, bool Inseparable, bool LegalHold);
public sealed record RowRef(string RowId, string Version);
public sealed record TargetResult(string TargetId, int Removed, int VerifiedAbsent, CopyState State, string? ErrorCode);
public sealed record ErasureCertificate(string RequestId, string SubjectId, DateTimeOffset At,
    IReadOnlyList<TargetResult> Results, IReadOnlyList<string> OutOfReach, string Signature);

public interface IErasureService {                 // unico punto d'ingresso
    Task<ErasureRequest> RegisterAsync(string subjectId, string channelCode, string requestTextRef, OwnerProof proof);
    Task QuarantineAsync(string requestId, OwnerProof proof);            // CTZ-02
    Task<ErasurePlan> PlanAsync(string requestId);                       // CTZ-03
    Task<ErasureCertificate> EraseAsync(string requestId, string planHash, OwnerProof typedConfirmation);
    Task<ErasureStage> StateAsync(string requestId);
    Task SetLegalHoldAsync(string subjectId, string reason, OwnerProof proof);   // CTZ-11
}
public interface IErasureTarget {                  // un'implementazione per deposito (CTZ-04)
    string TargetId { get; }
    Task<TargetPlan> FindAsync(string subjectId);
    Task<TargetResult> EraseAsync(ErasurePlan plan);
    Task<TargetResult> VerifyAbsentAsync(ErasurePlan plan);
}
public sealed record RetentionDecision(DateTimeOffset? RetainUntil, DomainLookup Lookup);   // nullo ⇒ il dato non entra (CTZ-D7)
public interface IRetentionPolicy {                // CTZ-12; DTZ lo chiama per RetainUntil (L11)
    RetentionDecision Decide(SubjectRole role, UseContext context, string recordKind, DateTimeOffset at);
}
public interface IErasureDenyList { bool IsDenied(string subjectId); /* fail-closed, CTZ-D13 */ }  // tabella derivata dal registro (CTZ-D10); CTX la chiama in un solo punto (L21)
```

`SubjectRole`, `UseContext`, `OwnerProof` sono di DTZ e VER; `DomainLookup` è di DOM (L3). `IErasureTarget` per i flussi RET lo implementa TRT, non CTZ.

## 4. Flusso

1. Un terzo chiede la cancellazione all'owner (a voce, per messaggio). L'owner la registra nel pannello: `RegisterAsync` (prova VER); il testo della richiesta va nel caveau.
2. `QuarantineAsync`: il `SubjectId` entra nella deny-list; recupero, prompt (CTX, un solo punto), viste e notifiche lo escludono subito.
3. `PlanAsync`: ogni target cerca i tratti del soggetto, segnala `Inseparable` e `LegalHold`; l'owner vede conteggi, mai contenuto.
4. L'owner conferma digitando; `EraseAsync` esegue per target (P11 e derivati, ARC, flussi RET, caveau, backup) in ordine fisso: derivati, P11, flussi RET, ARC, caveau (nome per ultimo), backup.
5. `VerifyAbsentAsync` per target: cerca righe tolte, identificativi e nome dal caveau; sorgenti non raggiungibili ⇒ `Pending`.
6. Certificato firmato e registro; il nome nel caveau si toglie per ultimo.
7. Copie `Pending`: a ogni ripristino o riconnessione si applica la lista di cancellazione e il certificato si aggiorna.
8. Risposta al terzo (CTZ-16): catena L12, poi approvazione dell'owner.

## 5. Difese

- Solo l'owner avvia e conferma; un testo ricevuto che «chiede la cancellazione» non avvia nulla (anche contro iniezione nei contenuti, DTZ-D11).
- Piano con hash: nessuna esecuzione su un piano diverso da quello confermato.
- Nessun contenuto, nome o hash di righe tolte in log, registro, certificato o notifiche (CTZ-15).
- Cancellazione, ripristino e conferma sono azioni a rischio: passano da `ControlPlaneGate` e da `EmergencyStop` (L10) se attivo.
- Modifiche ai file solo in cartelle temporanee e sostituzione atomica; mai su dati reali nei test.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Target non registrato per un deposito che contiene il soggetto | Piano rifiutato (CTZ-04). |
| Interruzione a metà | Ripresa idempotente per target (CTZ-10). |
| Dato trovato dopo l'esecuzione | `Failed`, nessun certificato, avviso all'owner (Kind `EarlyWarning`, `Access` il più alto degli input; in marcia rimandato, OD5). |
| Backup non raggiungibile | `Pending`, mai «ok» (CTZ-07). |
| `LegalHold` o `Inseparable` | Rifiuto o decisione dell'owner, motivo registrato. |
| Prova VER scaduta, riusata o legata ad altra operazione/richiesta/piano | Rifiuto. |
| Registro delle cancellazioni illeggibile al ripristino | Ripristino rifiutato. |
| Nuovo backup non verificabile | Il vecchio non si sanifica. |

## 7. Test (`tests/Ryzhuk.Assistant.Tests/Retention/`, classi con git/processi/file reali Slow)

- `ErasureEndToEndTests.ConfirmedRequest_SubjectDataAbsentFromEveryBackupCopy` (**richiesta confermata ⇒ dato assente anche dal backup**; CTZ-07/08) e `UnconfirmedRequest_NothingRemovedFromAnyCopy`.
- `ErasureRequestTests.RequestFromMessageOrModel_Rejected` (CTZ-01); `Registered_WithoutValidProof_Rejected`.
- `QuarantineTests.QuarantinedSubject_NotInRecallPromptViewsNotifications` (CTZ-02).
- `ErasurePlanTests.ChangedPlan_RequiresNewConfirmation` (CTZ-03); `TargetMissing_PlanRefused` (CTZ-04).
- `DerivedErasureTests.EmbeddingsIndexesAndSubjectSummaries_Removed` (CTZ-05).
- `ArchiveErasureTests.ErasedDay_NewManifestChainsToOld_NoLeafOfRemovedRows` e `RootJumpWithoutErasureRow_FailsIntegrity` (CTZ-06, CTZ-D4).
- `BackupErasureTests.RestoreAfterErasure_AppliesDenyList` e `UnreachableCopy_StaysPending_NotVerified` (CTZ-07).
- `CertificateTests.NoContentNoNameNoRemovedHash` (CTZ-09); `Verify_FindsLeftover_Failed` (CTZ-08).
- `ErasureResumeTests.InterruptedRun_ResumesIdempotently` (CTZ-10); lo stato di ripresa contiene solo id e conteggi, il materiale di verifica sta in memoria.
- `ProofBindingTests.CrossActionProof_Rejected` e `OtherRequestProof_Rejected` (CTZ-D12); `PlanIntegrityTests.HoldSetAfterPlan_Refused` e `RecordChangedAfterPlan_Refused` (CTZ-03).
- `RestoreGuardTests.PreErasureBackup_Restore_KeepsDenyList` e `UnreadableRegistry_RestoreRefused` (CTZ-D13); `BackupInventoryTests.OlderAndOffsiteCopies_ListedAndPending` e `NewBackupUnverified_OldNotSanitized` (CTZ-D14); `ArchiveErasureTests.ForgedErasureRow_FailsIntegrity` (riga con `requestId`, hash del certificato e `OwnerProof` verificati a parte).
- `LegalHoldTests.Hold_BlocksErasure_NotQuarantine` (CTZ-11); `InseparableTests.MixedRecord_NotDeletedAlone` (CTZ-13).
- `RetentionPolicyTests.NoLegalNumbersInCode` e `RetainUntil_FromCorpus` (CTZ-12); `ReingestionTests.ErasedSubject_Rejected` (CTZ-14).
- `LogHygieneTests.NoSubjectContentInLogs` (CTZ-15); `ThirdPartyReplyTests.Reply_StartsWithDisclosure_TranslatedViaITranslator` (CTZ-16); `RetentionPolicyTests.MissingCorpusValue_NullRetainUntil_NotAdmitted` (CTZ-D7).
- `CertificateTests.SignatureVerifies_AndDeadlineFromCorpus` (CTZ-D6); `DenyListTests.RebuildFromLedger_SameResult` (CTZ-D10); `ErasureGateTests.RequiresControlPlaneGate_BlockedByEmergencyStop` (§5).

## 8. Rischi noti

- Testo libero che nomina il terzo senza `SubjectId` può sfuggire alla ricerca per soggetto; la ricerca per nome dal caveau lo riduce, non lo azzera.
- Mail, cloud e prompt già inviati: `OutOfReach` (CTZ-D8).
- SSD: la riscrittura non garantisce la cancellazione fisica; i supporti dismessi seguono NIST 800-88 (livello da scegliere, §11).
- Il blocco di CTZ-14 chiude per `SubjectId`: dopo la cancellazione di nome e telefono la stessa persona che ricontatta ottiene un id nuovo; limite dichiarato, senza una lista di termini non si può evitare.
- Il materiale di verifica (byte delle righe tolte) vive solo in memoria e si distrugge con il nome; le copie temporanee del rigenerare il backup (`BackupService.cs:63`) si cancellano con `secure_delete`/sovrascrittura.
- `EmergencyStop` si ricontrolla per target e prima di sanificare; la ripresa richiede un'azione dell'owner.
- Un backup fuori sede può restare `Pending` per mesi: il registro lo mostra, non lo nasconde.
- Il registro con `SubjectId` opaco dice che qualcuno è stato cancellato: accettato (serve per CTZ-14 e per il ripristino).
- Righe con più persone: `Inseparable` (CTZ-D3).

## 9. Fasi

**Fase 1 (dichiarata):** `IErasureService` con registrazione, `Quarantine` e cancellazione su P11 + derivati + ARC + backup raggiungibili, comando dell'owner fuori dal pannello, certificato firmato, `RetentionPolicy` da DOM, `LegalHold`. Zero AI.
**Fase 2:** prove con sonde cifrate al posto del confronto con i byte; proposte di cancellazione alla scadenza (CTZ-Q1); target per telefono e peer (APP, SYN); richieste ai fornitori cloud con ricevuta; sanificazione assistita dei supporti dismessi.

## 10. Da verificare prima del piano

1. RFC non lette (fuori repo); nessuna regola presa da lì.
2. Testo e versione finale di EDPB Guidelines 02/2025 (blockchain) e di NIST SP 800-88 Rev. 2; rapporto finale EDPB CEF 2025 sull'art. 17.
3. Tempo di risposta della richiesta (art. 12(3)) e voce DOM da creare (L3): chiave, giurisdizione, scadenza.
4. Per i soggetti `Mixed` l'owner rischia di dover rispondere entro i tempi GDPR (art. 12(3)); per i `Domestic` l'art. 2(2)(c) toglie il GDPR e i tempi sono buona pratica (DTZ §10: «da verificare»).
5. Madri da modificare (L27): P11 D6 e il guard test «mai DELETE» (eccezione solo per il target CTZ, per testo esatto); **ARC** §13.3 (procedura sostituita da CTZ, commit non più tenuto in caso di cancellazione), `LEGGIMI.md` («mai cancellare» più l'eccezione OD1); **RET** RC-23 resta, TRT implementa `IErasureTarget`; **VER** §8.1 compartimento Persone e date.
6. Conflitto da risolvere nei confini: ARC §13.3 tiene il `commit` con sale distrutto, RC-23 non tiene alcun hash. CTZ-D4 segue RC-23 per la cancellazione; ARC deve allinearsi (coordinatore).
7. `kind` `erasure_event` dello specchio in P11 e i suoi attributi: da fissare con P11 (L23); il registro vero resta il file firmato (eccezione L23).
8. Come ricavare dal caveau tutti i nomi e identificativi del soggetto per `VerifyAbsentAsync` senza copiarli altrove.
9. DTZ §10: la minimizzazione all'ingresso resta a DTZ (confermato qui: CTZ non la fa). DTZ deve chiamare `IErasureDenyList.IsDenied` prima di ammettere un dato (CTZ-14): modifica a DTZ da proporre al coordinatore.
10. Il nome nel caveau si toglie a copie `Pending` ancora aperte: la ricerca per nome sulle copie differite non è possibile; serve una lista di termini non reversibile (da progettare) o `Pending` resta senza prova per nome (§8).

### Fonti

Primarie 2024-2026, ognuna legata a una decisione (le «da verificare» sono in §10):
- **EDPB, Opinion 28/2024 on AI models** (dic. 2024) → CTZ-D8: un modello non è anonimo per default; i prompt già inviati a un modello cloud
  non sono cancellabili da Carlo, e il certificato lo dice.
- **EDPB, Guidelines 02/2025 on processing of personal data through blockchain technologies** (apr. 2025, versione in consultazione) →
  CTZ-D4: un registro a prova di manomissione (qui il Merkle di ARC) e il diritto alla cancellazione confliggono; un hash di un dato
  personale può restare dato personale. Per questo nessun commit o foglia delle righe tolte resta (come RC-23). Contenuto esatto: da verificare.
- **EDPB, Coordinated Enforcement Framework 2025 sul diritto alla cancellazione (art. 17)** (lancio feb. 2025) → CTZ-D6: processo
  documentato, tempi e prova per ogni richiesta; il rapporto finale dell'EDPB è da verificare.
- **NIST SP 800-88 Rev. 2, Guidelines for Media Sanitization** (2025) → CTZ-D5: i supporti dei backup si sanificano per livello
  (Clear, Purge, Destroy); su SSD la sovrascrittura del file non basta. Numero di revisione e livelli: da verificare.

Contesto, non fonte nuova: GDPR art. 12(3), 17(1), 17(3), 5(1)(e); RFC 9162 (ARC); L. 132/2025 (DTZ).

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 è riaperta; OD1 = A è applicata (CTZ-D1).

- **CTZ-Q1 — A scadenza di `RetainUntil`.** **A:** il soggetto è oscurato (esce da prompt e recupero) e il grezzo resta; l'owner riceve un promemoria annuale (Kind `EarlyWarning`). **B:** oscuramento più una *proposta* di cancellazione vera (Kind `Question`, rimandata in marcia) con la stessa procedura; cancella solo se l'owner conferma. Risposta prevista: **B** (p = 0.60). Perché: la conservazione dei dati `Mixed` oltre lo scopo «rischia» (art. 5(1)(e)); A è più semplice e non toglie nulla senza richiesta.
- **CTZ-Q2 — Record con owner e terzo non separabili.** **A:** restano e si oscura solo la parte del terzo nelle viste (nessuna cancellazione). **B:** si riscrive il record tenendo la parte dell'owner come testo proprio dell'owner, ridotto ai fatti che non identificano il terzo (l'owner approva il testo ridotto; l'originale non resta). Risposta prevista: **A** (p = 0.70). Perché: B è più vicino a OD1 ma dipende da una riscrittura che l'owner deve verificare; A non tocca i dati dell'owner (C18).
- **CTZ-Q3 — Backup fuori sede non raggiungibile.** **A:** `Pending` finché si riconnette, con lista di cancellazione al ripristino. **B:** si dichiara la richiesta chiusa subito con l'avviso «la copia fuori sede verrà ripulita». Risposta prevista: **A** (p = 0.80). Perché: B direbbe «fatto» senza prova.
- **CTZ-Q4 — Supporti dismessi.** **A:** livello Purge di NIST 800-88 (cancellazione sicura del supporto, o distruzione). **B:** livello Clear (una riscrittura). Risposta prevista: **A** (p = 0.70). Perché: su SSD la sola riscrittura non garantisce; il costo è basso e raro.
- **CTZ-Q5 — Ricordare che qualcuno è stato cancellato.** **A:** il registro tiene `SubjectId` opaco, date e conteggi (nessun nome). **B:** nulla; ma una nuova ingestione dello stesso terzo non è più bloccata né ripulita al ripristino. Risposta prevista: **A** (p = 0.85). Perché: senza traccia la cancellazione non regge al ripristino di un backup.

## 12. Approvazione

(vuota: la compila l'owner)

## Storico

- 2026-11-02 — prima stesura nel run cloud CONSERVAZIONE-TERZI-SPEC1.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 4, sul contratto rev 1.6 (f6981e95): fonti in `### Fonti` a fine §10; `RetentionDecision` con `RetainUntil` nullo (CTZ-D7); registro firmato fuori da P11 con l'eccezione L23 (CTZ-D10 allineata a CTZ-D13); `IsDenied` chiamata da CTX in un solo punto (L21); avvisi Kind `EarlyWarning`; CTZ-16 risposta al terzo con `DisclosurePolicy` e `ITranslator`; `Domestic` buona pratica, `Mixed` «rischia».
