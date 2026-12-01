# CATENA-FORNITURA — pacchetti esterni: lockfile, attesa, SBOM e provenienza

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud CATENA-FORNITURA-SPEC1) |

Spec #130. Carlo installa pacchetti esterni già oggi (progetti dell'owner, classe «libreria esterna» di AES). Questa spec dice **quando un pacchetto può entrare** in un progetto di Carlo: solo con lockfile, senza script d'installazione, dopo un'attesa sulle versioni nuove, con SBOM e provenienza verificata. Fase 1: regole deterministiche sul repo di Carlo, senza servizi nuovi.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (`scripts/ref.ps1 <Simbolo>`, base `30400024`):

| Simbolo / file | Dove | Cosa fa oggi | Uso qui |
|---|---|---|---|
| `CommandAllowlistConfig` | `src/Ryzhuk.Assistant.Core/Broker/CommandAllowlistConfig.cs:8-22`; schema 1.1 «install» riga 210 | Allowlist del broker; `"install"` apre la rete al contenitore (es. `pnpm install --frozen-lockfile`), altrimenti `--network none`. | Punto di applicazione degli script spenti e del lockfile: CFN non apre un secondo percorso. |
| `CommandBroker` | `src/Ryzhuk.Assistant.Core/Broker/CommandBroker.cs:8-378` | Esegue i comandi permessi, con redazione e audit. | Ogni installazione passa da qui. |
| `IExecutionSandbox` | `src/Ryzhuk.Assistant.Core/Broker/IExecutionSandbox.cs:89-104` | Sandbox di esecuzione. | Le installazioni girano senza segreti nell'ambiente (L9). |
| `Directory.Build.props` | righe 22-27 | `NuGetAudit` su tutto; `RestorePackagesWithLockFile` + `RestoreLockedMode` (NUGETLOCK1: NU1004 sulla deriva). | Il lockfile NuGet del repo di Carlo c'è già: CFN non lo rifà, lo prende come modello. |
| `scripts/sbom.ps1`, `dotnet-tools.json` | SBOM1: CycloneDX 6.3.1 fissato | Scrive `bom.json` delle dipendenze NuGet. | Il registratore SBOM di CFN estende questo; i progetti non .NET restano fase 2. |

Non trovati da `ref.ps1`, quindi nomi di progetto: `DependencyAdmission`, `PackageAgeGate`, `InstallScriptPolicy`, `SbomRecorder`, `ProvenanceCheck`, `LockfileCheck` (nessun proposer proprio: gli aggiornamenti passano da `IExtensionRegistry`, CFN-09).

**Sorelle e confini** (progetto, non prova): estende **AGG** (L19, `ISignatureVerifier`: Sigstore / model-signing) e **SSB** (L9: «ECO-D4 e STR ST-S2», segreti fuori dal clone) senza ridefinirli; classe `ExternalLibrary` di **AES** (L36, `IExtensionRegistry`; L27: citata per ID, mai ridefinita). Il rapporto cita STR ST-S6 (RFC non letta). Letti per le correzioni: L1 (GUI `IDrivingState`), L4 (CAL `IExactCalculator`), L8 (MAN), L24 (PRE), citati per ID, mai ridefiniti. Questa spec **non possiede** nessuna riga Lnn.

## 1. Decisioni

- **CFN-D1** Un pacchetto entra solo se `DependencyAdmission` dà `Admit`; ogni altro esito è `Refuse` o `Defer`, mai «forse». Il verdetto non lo dà il modello.
- **CFN-D2** Lockfile obbligatorio: senza lockfile impegnato nel repo l'installazione è rifiutata; l'installazione usa il solo lockfile (`--frozen-lockfile` o equivalente).
- **CFN-D3** Script d'installazione (preinstall, install, postinstall e simili) spenti di default; un'eccezione per pacchetto è una proposta con approvazione dell'owner (CFN-S3).
- **CFN-D4** Attesa sulle versioni nuove: una versione più giovane di `MinReleaseAgeDays` è `Defer` (rimandata, non rifiutata). La durata non è nel codice: sta nella configurazione scelta dall'owner (§11 Q1); senza valore configurato tutto ciò che è nuovo è `Defer`.
- **CFN-D5** Provenienza firmata: il legame fra pacchetto e build si verifica con `ISignatureVerifier` di AGG (L19); la provenienza valida **non basta** (CFN-D6).
- **CFN-D6** L'attesa vale anche con provenienza valida: un attacco può pubblicare con provenienza valida (§8; caso primario da verificare: Ultralytics su PyPI, dicembre 2024, in Fonti).
- **CFN-D7** SBOM a ogni build del progetto, conservato col progetto; un SBOM mancante o più vecchio del lockfile blocca la consegna, non l'installazione.
- **CFN-D8** Aggiornamenti come proposta di AES (`ExtensionClass.ExternalLibrary`): PR con test e un revisore diverso dall'autore (DEC-005); mai un aggiornamento diretto sul ramo principale.
- **CFN-D9** Installazioni senza segreti nell'ambiente e fuori dal clone (L9): la rete si apre solo per l'installazione, mai con credenziali del broker.
- **CFN-D10** Applicabilità: uso personale dell'owner, Carlo non è un prodotto immesso sul mercato; le norme UE sul software sono **buona pratica** (§8, §10). Se il prodotto venisse distribuito, la CRA «rischia» di applicarsi (§10 punto 1).

## 2. Requisiti

- **CFN-01** `LockfileCheck` verifica che il lockfile esista e sia impegnato; senza, `Refuse` con motivo `no_lockfile`.
- **CFN-02** Il manifesto e il lockfile devono concordare; una deriva è `Refuse` con motivo `lockfile_drift` (come NU1004 oggi).
- **CFN-03** `InstallScriptPolicy` rifiuta l'installazione se il comando non disattiva gli script, o se il pacchetto ne dichiara senza eccezione approvata.
- **CFN-04** `PackageAgeGate` confronta la data di pubblicazione con `MinReleaseAgeDays`; più giovane ⇒ `Defer` con data di riesame; `ReviewAt` si calcola con CAL `AddDays` (L4, CAL-D3, fuso nominato), mai con aritmetica propria né `DateTime.Now`.
- **CFN-05** Una data di pubblicazione non ricavabile dal registro è `Defer` («da verificare»), mai `Admit`.
- **CFN-06** `ProvenanceCheck` chiama `ISignatureVerifier.VerifyAsync` sull'artefatto e sul suo bundle di provenienza; `Valid` falso con politica «provenienza richiesta» ⇒ `Refuse`; assenza di provenienza dove l'ecosistema non la offre ⇒ nota nel verdetto, non rifiuto.
- **CFN-07** `SbomRecorder` scrive un SBOM CycloneDX a ogni build; conserva digest del lockfile e dell'SBOM.
- **CFN-08** Il verdetto elenca tutti i controlli falliti, non solo il primo.
- **CFN-09** Un aggiornamento di dipendenza è una `ExtensionProposal` di classe `ExternalLibrary` presentata con `IExtensionRegistry.ProposeAsync`; la macchina a stati è quella di AES (L36), nessuna seconda.
- **CFN-10** Il revisore dell'aggiornamento è diverso dall'autore e, per i percorsi di sicurezza, passa dal revisore di sicurezza (DEC-005).
- **CFN-11** Ogni verdetto, e ogni installazione, va nell'audit senza valori segreti.
- **CFN-12** Il registro leggibile dalle persone elenca per progetto: pacchetti `Defer` con data di riesame, eccezioni approvate, ultima SBOM.
- **CFN-13** Il verdetto copre ogni voce del lockfile aggiunta o cambiata rispetto al lockfile di base, transitive comprese: età e provenienza per ciascuna; data ignota ⇒ `Defer`. Il lockfile si risolve con l'attesa del gestore (pnpm `minimumReleaseAge`, npm `--before`; da verificare §10 punto 2).
- **CFN-14** `PackageRef.Digest` è obbligatorio e deve coincidere con l'hash di integrità del lockfile e con il soggetto della provenienza; fonti non in elenco dell'owner (tarball, git, `file:`, registro da `.npmrc` o `nuget.config`) ⇒ `Refuse`, motivo `source_not_allowed`; `IPackageRegistryClient` legge solo la configurazione dell'owner, mai quella del progetto.
- **CFN-15** Il lockfile modificato da un compito (anche `package-lock.json`, `yarn.lock`, `packages.lock.json`, `dotnet-tools.json`) conta come cambio di manifesto per l'approvazione esistente del broker: `Admit` non la sostituisce mai.
- **CFN-16** Anche i download fuori dal lockfile (SDK MSBuild, strumenti dotnet, `packageManager` di corepack) passano dallo stesso verdetto o sono `Refuse`.
- **CFN-17** `SupplyChainPolicy` si legge solo dalla configurazione dell'owner; `MinReleaseAgeDays` ≤ 0 è non valido ⇒ come assente (`Defer`); l'eccezione agli script è una lista per pacchetto e versione (CFN-S3), non un booleano.
- **CFN-18** La provenienza richiede l'identità del firmatario attesa (`TrustPolicy` di L19); una versione che perde la provenienza avuta da quella precedente è `Defer` anche con Q4-B.
- **CFN-19** Registri privati, pacchetti a pagamento e scanner a pagamento sono una spesa: passano da ECO `ActionGateway` → `SpendGate` ⇒ MAN `CheckAsync`/`ConsumeAsync` (L8, ECO-D4). Nessun importo né limite nel codice di CFN; senza mandato MAN la spesa è `Refuse`.
- **CFN-S1** Nessun segreto del broker nell'ambiente d'installazione (L9, ECO-D4, STR ST-S2); il clone non contiene credenziali.
- **CFN-S2** L'installazione non esegue codice del pacchetto: nessuno script, nessun `postinstall` implicito.
- **CFN-S3** Un'eccezione agli script è per pacchetto e versione esatta, scade al cambio versione, richiede l'approvazione dell'owner.
- **CFN-S4** Un pacchetto richiesto da un file di progetto non fidato (README, issue, risposta di un modello) non si installa da solo: è una proposta, non un'azione (CFN-D8).
- **CFN-S5** `SbomRecorder` non esegue codice di pacchetti sull'host: gira nel sandbox con `--network none` e senza ripristino, oppure legge il lockfile; mai `dotnet tool restore` o ripristino di un progetto dell'owner sull'host.
- **CFN-S6** README, changelog e metadati del registro mostrati al modello passano da STR `QuarantineReader` come dati, mai come ordini (STR `QuarantineReader`, ID da verificare, §10 punto 9).

## 3. Pezzi

Tipi in `Ryzhuk.Assistant.Core/Supply/` (nomi in inglese); nessuno ridefinisce L19, L9, L27 o L36.

```csharp
enum AdmissionOutcome { Admit, Defer, Refuse }
record PackageRef(string Ecosystem, string Name, string Version, string Digest); // Digest non nullo (CFN-14)
record AdmissionVerdict(AdmissionOutcome Outcome, IReadOnlyList<string> Reasons, ZonedDate? ReviewAt); // CAL AddDays(publishedOn, MinReleaseAgeDays) (CFN-04)
record ScriptException(string Name, string ExactVersion);
record SupplyChainPolicy(int? MinReleaseAgeDays, bool ProvenanceRequired, IReadOnlyList<ScriptException> ScriptExceptions); // da config owner (CFN-17); minuti per pnpm nel suo adattatore
interface ISupplyChainPolicySource { Task<SupplyChainPolicy> GetAsync(CancellationToken ct); }  // unica lettura della politica: config owner, mai del progetto
interface IDependencyAdmission { Task<AdmissionVerdict> EvaluateAsync(string projectPath, PackageRef package, CancellationToken ct); }  // legge la politica da ISupplyChainPolicySource (CFN-17)
interface IPackageRegistryClient { Task<DateTimeOffset?> PublishedAtAsync(PackageRef package, CancellationToken ct); }
interface ISbomRecorder { Task<string> RecordAsync(string projectPath, CancellationToken ct); }  // path of bom.json
```

`DependencyAdmission` compone `LockfileCheck`, `InstallScriptPolicy`, `PackageAgeGate`, `ProvenanceCheck` (che usa `ISignatureVerifier`) e `SbomRecorder` (stesso formato di `scripts/sbom.ps1`, ma nel sandbox senza rete, CFN-S5). `MinReleaseAgeDays` nullo = tutto `Defer` (CFN-D4). `IPackageRegistryClient` è l'unico punto con rete, e non porta credenziali.

## 4. Flusso

1. Carlo o un compito chiede un pacchetto; il broker non esegue ancora l'installazione.
2. `DependencyAdmission.EvaluateAsync`: lockfile (CFN-01, CFN-02) → script (CFN-03) → età (CFN-04, CFN-05) → provenienza (CFN-06).
3. `Admit`: il broker esegue l'installazione dal lockfile, senza script e senza segreti (CFN-D9); `SbomRecorder` aggiorna l'SBOM.
4. `Defer`: nessuna installazione; il pacchetto entra nel registro con la data di riesame (CFN-12); al riesame si rivaluta.
5. `Refuse`: motivi nel verdetto. L'elenco di `Defer` e rifiuti arriva all'owner come `Report` (resoconto periodico) o `EarlyWarning` (rischio non urgente, es. fonte non ammessa), con `Access` il più alto degli input e minimo `Personal` (L24). Nessun Kind nuovo (§10 punto 6).
6. Un aggiornamento è una proposta AES (CFN-09); se serve un consenso o un'approvazione (aggiornamento, eccezione agli script, patch di sicurezza) è una `Question` alla sosta confermata (GUI-D7); in marcia si rimanda (L1, OD5).

## 5. Difese

- **Worm con provenienza valida** (CFN-D6): l'attesa resta anche con firma valida; caso Ultralytics/PyPI (da verificare) in Fonti. Che Shai-Hulud pubblicasse con provenienza valida non è verificato.
- **Typosquatting e pacchetto proposto da un modello** (CFN-S4): mai installazione automatica da un testo non fidato.
- **Script nascosti in dipendenze transitive** (CFN-S2): il lockfile fissa l'albero, gli script restano spenti per tutto l'albero.
- **Furto di segreti all'installazione** (CFN-S1): niente segreti nell'ambiente; rete solo per `install`.
- **Deriva fra manifesto e lockfile** (CFN-02): rifiuto, come NU1004.
- **Eccezione che dura troppo** (CFN-S3): scade al cambio versione.
- Nessuna difesa dichiara «sicuro»: il verdetto dice cosa è stato controllato.

## 6. Errori

| Errore | Esito |
|---|---|
| Registro non raggiungibile | `Defer`, motivo `registry_unreachable` |
| Lockfile illeggibile | `Refuse`, `lockfile_unreadable` |
| `ISignatureVerifier` in errore | `Defer` se provenienza richiesta; nota altrimenti |
| `MinReleaseAgeDays` non configurato | `Defer` per ogni versione nuova |
| SBOM non scrivibile | la consegna si ferma, l'installazione già fatta resta; audit |
| Ecosistema non supportato | `Refuse`, `ecosystem_unsupported` (fase 1: NuGet e npm/pnpm, da verificare §10 punto 3) |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Supply/` (le classi con git/processo reali sono `Slow`).

| Test | Prova |
|---|---|
| `Admission_NoLockfile_Refused` | pacchetto senza lockfile ⇒ installazione rifiutata (CFN-01) |
| `Admission_LockfileDrift_Refused` | manifesto e lockfile discordi ⇒ `Refuse` (CFN-02) |
| `Admission_YoungerThanMinAge_Deferred` | versione più giovane dell'attesa ⇒ rimandata con `ReviewAt` (CFN-04) |
| `Admission_OlderThanMinAge_Admitted` | versione più vecchia, controlli ok ⇒ `Admit` |
| `Admission_NoMinAgeConfigured_Defers` | durata assente ⇒ `Defer`, nessun valore di ripiego nel codice (CFN-D4) |
| `Admission_PublishDateUnknown_Deferred` | data non ricavabile ⇒ `Defer` (CFN-05) |
| `InstallScripts_NotDisabled_Refused` | comando senza script spenti ⇒ `Refuse` (CFN-03) |
| `InstallScripts_ExceptionExpiresOnVersionChange` | eccezione valida solo per la versione esatta (CFN-S3) |
| `Provenance_ValidButYoung_StillDeferred` | provenienza valida e versione giovane ⇒ `Defer` (CFN-D6) |
| `Provenance_Invalid_RefusedWhenRequired` | `Valid` falso con politica richiesta ⇒ `Refuse` (CFN-06) |
| `Provenance_AbsentWhereEcosystemLacksIt_NoteOnly` | niente provenienza dove non esiste ⇒ nota (CFN-06) |
| `Verdict_ListsAllFailedChecks` | più controlli falliti ⇒ tutti i motivi (CFN-08) |
| `Install_EnvironmentCarriesNoSecrets` | l'ambiente d'installazione non ha segreti del broker (CFN-S1) |
| `Sbom_WrittenPerBuild_WithLockfileDigest` | SBOM prodotto con digest del lockfile (CFN-07) |
| `Sbom_OlderThanLockfile_BlocksDelivery` | SBOM vecchio ⇒ consegna ferma (CFN-D7) |
| `Update_IsProposedAsExternalLibrary` | un aggiornamento passa da `ProposeAsync` con classe `ExternalLibrary` (CFN-09) |
| `Update_ReviewerDiffersFromAuthor` | autore e revisore diversi (CFN-10) |
| `Update_FromUntrustedText_NotInstalled` | pacchetto citato da testo non fidato ⇒ solo proposta (CFN-S4) |
| `Admission_TransitiveYoungVersion_Deferred` | voce transitiva nuova e giovane ⇒ `Defer` (CFN-13) |
| `Admission_DigestMismatchOrForeignSource_Refused` | digest diverso o fonte non in elenco ⇒ `Refuse` (CFN-14) |
| `Admission_LockfileEditedByTask_DoesNotClearApproval` | lockfile cambiato ⇒ l'approvazione del broker resta (CFN-15) |
| `Admission_NonPositiveMinAge_TreatedAsMissing` | attesa ≤ 0 ⇒ `Defer` (CFN-17) |
| `Provenance_DroppedAfterPriorVersion_Deferred` | provenienza persa ⇒ `Defer` (CFN-18) |
| `Sbom_RecorderRunsWithoutNetworkOrRestore` | SBOM senza rete né ripristino sull'host (CFN-S5) |
| `Audit_VerdictRecordedWithoutSecrets` | audit del verdetto senza valori segreti (CFN-11) |
| `Registry_ListsDeferredExceptionsAndLastSbom` | il registro per progetto elenca `Defer` con data di riesame, eccezioni approvate, ultima SBOM (CFN-12) |
| `Download_OutsideLockfile_SameVerdictOrRefused` | SDK MSBuild, strumento dotnet o `packageManager` di corepack fuori dal lockfile ⇒ stesso verdetto o `Refuse` (CFN-16) |
| `Spend_PaidRegistryOrScanner_GoesThroughSpendGate` | registro privato o scanner a pagamento ⇒ `SpendGate` → MAN; senza mandato `Refuse`; nessun importo nel codice (CFN-19) |
| `Metadata_ShownToModel_PassesQuarantineReader` | README, changelog e metadati al modello passano da `QuarantineReader` come dati (CFN-S6) |
| `Admission_ReviewAt_ComputedWithCalAddDays` | `ReviewAt` coincide con il risultato di CAL `AddDays`, nessun `DateTime.Now` (CFN-04) |
| `Admission_PolicyReadFromOwnerSource_NotFromCaller` | `EvaluateAsync` non riceve la politica; la legge da `ISupplyChainPolicySource` (CFN-17) |
| `Notify_DeferAndRefuse_ReportOrEarlyWarning_AccessAtLeastPersonal` | lista `Defer`/rifiuti ⇒ `Report`/`EarlyWarning`, `Access` il più alto degli input, minimo `Personal`; consensi ⇒ `Question` alla sosta confermata (L24, GUI-D7) |

## 8. Rischi noti

- **Attesa troppo corta o troppo lunga**: una corta lascia passare compromissioni brevi; una lunga ritarda anche le correzioni di sicurezza. Mitigazione: eccezione approvata per una patch di sicurezza (§11 Q2).
- **Provenienza valida non è sicurezza**: prova da dove arriva il pacchetto, non che il contenuto sia buono (CFN-D6).
- **Dipendenze transitive** senza data di pubblicazione propria (alcuni gestori non coprono le transitive: da verificare §10 punto 4).
- **SBOM ≠ analisi**: elenca, non giudica.
- **Norme (buona pratica per Carlo, da verificare)**: il Reg. (UE) 2024/2847 (CRA) riguarda i prodotti con elementi digitali messi a disposizione sul mercato; Carlo è uso personale: buona pratica. Se il prodotto venisse distribuito, la CRA «rischia» di applicarsi (distribuzione e SBOM di Allegato I, parte II, punto 1; date di applicazione da verificare). AI Act: non rilevante qui.

## 9. Fasi

**Fase 1 (dichiarata)**: verdetto deterministico su lockfile, script, attesa; SBOM con lo strumento già nel repo; provenienza dove `ISignatureVerifier` la offre; aggiornamenti come proposte AES. Ecosistemi: NuGet e npm/pnpm.
**Fase 2**: Gradle/Android (blocco dipendenze e verifica dei checksum, da verificare), Python, SBOM firmato e confronto fra SBOM successivi, attestazioni SLSA per i build di Carlo stesso, rilevazione di pacchetti anomali con regole misurate su EVA (L18).

## 10. Da verificare prima del piano

1. Applicabilità della CRA se Carlo fosse distribuito; date e formato dell'SBOM dagli atti delegati.
2. Valore e unità del parametro di attesa per ogni gestore (pnpm in minuti, npm in giorni secondo fonti secondarie: leggere la documentazione ufficiale).
3. Ecosistemi del repo di Carlo oggi: NuGet è bloccato (NUGETLOCK1); npm/pnpm nel contenitore d'installazione; Android/Gradle assente da questa verifica.
4. Se le dipendenze transitive rispettano l'attesa nei gestori scelti.
5. Disponibilità della provenienza per i pacchetti NuGet; `ISignatureVerifier` (L19) non ha ancora un'implementazione (AGG).
6. Kind del messaggio all'owner (L24): CFN non ne propone di nuovi e usa `Question` (consensi, alla sosta confermata GUI-D7), `Report` ed `EarlyWarning` (liste di `Defer` e rifiuti), `Access` il più alto degli input e minimo `Personal`; conferma di PRE.
7. Emendamento ad AES: `ExternalLibrary` deve dichiarare `DependencyAdmission` come pre-controllo del titolare (modifica alla madre, mai ridefinita qui).
8. Sovrapposizione con SMC (spec sec-mcp, STR §7): AES-19 (spec banco) manda `ExternalLibrary` anche lì; riconciliare chi controlla il lockfile con integrità: CFN dà il verdetto che SMC-18 consuma; modifica a SMC proposta qui (SMC-18 chiama `IDependencyAdmission`), da fare nella spec SMC.
9. Lettura di RFC non letta (STR ST-S6) e di AGG/SSB quando saranno sulla base.
10. Proposte per i confini (a = riga L45; b e c = aggiunte a L4 e L1): (a) `ExternalLibrary`: CFN pre-controllo (`IDependencyAdmission`), SMC-18 consumatore, titolare AES; (b) L4: date e durate del codice con CAL `AddDays`; ogni importo `Money` (CAL-D4), CFN non ne ha perché la spesa passa da MAN (CFN-19); (c) L1: chiarire che «avviso breve rimandato finché `AllowsChannel` è falso» vale solo per `Report` ed `EarlyWarning`, mentre una `Question` aspetta la sosta confermata (GUI-D7); CFN non propone `ChannelKind` nuovi.

### Fonti

- Regolamento (UE) 2024/2847, Cyber Resilience Act, 2024: Allegato I parte II punto 1 → SBOM (CFN-D7, CFN-D10).
- Documentazione pnpm, «Mitigating supply chain attacks» / `minimumReleaseAge`, 2025 (non letta direttamente, via ricerca): attesa sulle versioni nuove → CFN-D4.
- Ultralytics, pacchetto PyPI, dicembre 2024: versioni compromesse pubblicate dalla pipeline legittima (da verificare: fonte primaria non letta) → CFN-D6.
- Campagna Shai-Hulud sui pacchetti npm, 2025 (changelog Vercel «Shai-Halud Supply Chain Campaign», fonte secondaria; avviso CISA da verificare): worm sui pacchetti; la provenienza valida nei pacchetti colpiti è da verificare → rischio per CFN-D4, non prova di CFN-D6.
- ENISA, «Technical Advisory — Software Bill of Materials» v1.10, 2026 (non letto; v1.10 da verificare): formato e contenuto SBOM → CFN-07.
- ECMA-424, CycloneDX, 2024 (da verificare): formato dell'SBOM → CFN-07, già in uso con `sbom.ps1`.

## 11. Punti aperti per l'owner

Fino alla risposta valgono le decisioni di §1 (default prudente: script spenti, attesa sempre applicata, provenienza non sostitutiva).

- **CFN-Q1 — durata dell'attesa.** A: 3 giorni per ogni versione nuova (72 ore, l'opinione del rapporto). B: 7 giorni, più prudente, più lento per le correzioni. Risposta prevista: A, p=0.5 (B p=0.4).
- **CFN-Q2 — patch di sicurezza.** A: l'attesa vale sempre, nessuna eccezione. B: una patch che chiude una vulnerabilità nota si ammette prima con approvazione esplicita dell'owner alla sosta confermata (GUI-D7). Risposta prevista: B, p=0.7.
- **CFN-Q3 — script d'installazione.** A: spenti sempre, nessuna eccezione. B: spenti, con eccezione per pacchetto e versione esatta approvata dall'owner. Risposta prevista: B, p=0.75.
- **CFN-Q4 — provenienza assente.** A: dove l'ecosistema la offre e manca, rifiuto. B: dove manca, solo nota nel verdetto, l'attesa resta. Risposta prevista: B, p=0.6.
- **CFN-Q5 — ecosistemi della fase 1.** A: NuGet e npm/pnpm. B: solo NuGet. Risposta prevista: A, p=0.65.

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — creata dal run CATENA-FORNITURA-SPEC1, base `30400024`.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G12 (CFN MED Kind owner, MED policy/Digest, MED MAN/ST-S6, MED Shai-Hulud/ENISA, LOW ReviewAt/§10.8/test CFN-12 CFN-16/DependencyUpdateProposer)
- 2026-11-03 — rev. 1.1 — LOW del ricontrollo G12 sul delta, applicati dal coordinatore.
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
