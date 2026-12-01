# DATI-TERZI — dati di colleghi, familiari e clienti, corrispondenza inclusa

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud DATI-TERZI-SPEC1) |

Questa spec dice **chi sono i terzi** che entrano in Carlo (familiari, amici, colleghi, datore, clienti, fornitori,
persone di fiducia), con quale **ruolo**, con quale **base giuridica** e se l'uso è **domestico o misto**. L'esenzione
domestica del GDPR (art. 2(2)(c)) copre solo l'attività «a carattere esclusivamente personale o domestico»: un
camionista che usa Carlo per lavoro e per casa ne esce spesso. Riga #25 del rapporto
`docs/research/reports/Lacune di Carlo spec mancanti.md:77` («l'esenzione domestica copre solo l'uso puramente
personale», priorità alta). Input: `docs/research/briefs/LACUNE-comune.md` e `LACUNE-confini.md`. È progetto, non prova
di implementazione.

## Rapporti con codice e spec esistenti

Proprietà (da `LACUNE-confini.md`, citate e non ridefinite):
- **L11** «Dati di terzi | DTZ `ThirdPartySubject` (ruolo, base giuridica, uso domestico o misto)»: DTZ è il
  proprietario. Dalla stessa riga: «CTZ possiede conservazione, **cancellazione vera** dei dati di terzi (OD1 = A [...])
  e la procedura di oscuramento d'urgenza che ARC rimanda. C18 resta per i dati dell'owner. RET D8 resta. Persona di
  fiducia (CRI), fiduciario (ERE) e contatti d'emergenza (EME) sono soggetti DTZ, nel compartimento Persone e date
  (C11).» DTZ quindi **non scrive** tempi di conservazione né procedure di cancellazione: le chiama da CTZ.
- **L12** «TRZ `DisclosurePolicy` verso i terzi»: l'avviso «sono un'AI» ai terzi lo scrive TRZ, non DTZ.
- **L20** «Nessun'altra spec apre un canale d'uscita senza passare da USC»: DTZ dà solo l'etichetta che USC legge.
- **L23** «Nessun deposito nuovo: un `kind` nuovo in P11 o una tabella derivata (C18)»: il registro dei soggetti è
  una tabella derivata sopra P11.
- **L28** OD3 «LAV e PAG (e DTZ)»: l'owner è «dipendente a tempo indeterminato»; il nome del datore solo nel caveau.
- **L14** SEN: «voci di terzi scartate»; DTZ non tratta l'audio di cabina.
- **L6** «La posta generale resta a MU-109/114»: DTZ etichetta, non legge caselle.
- **C11** caveau con compartimento «Persone e date»; **C18** «La cancellazione vera vale solo per i dati di terzi»;
  **C19** «`confidential` va solo sui canali locali [...] mai su Telegram né su un modello cloud»; **C25** nessuna
  zona «chiede sempre».

Sorelle (progetto, lette con `git show` + grep):
- RET (`origin/task/RETE-SPEC1:docs/superpowers/specs/2026-11-01-rete-casa-design.md`): RC-16 (riga 116)
  «Dispositivi di terzi: solo inventario, avvistamenti ed eventi di RC-08. Nessun flusso»; RC-23 (riga 144) «Il
  **consenso** di un terzo si registra con data, persona, dispositivo e testo, ed è revocabile»; RET D8 (riga 40)
  «Decisa 2026-11-02: C, cancellazione vera». Il residuo terzi della rete è di TRT (#27), non di DTZ.
- P11 (`origin/task/CASA-SPEC1:docs/superpowers/specs/2026-10-31-memoria-design.md`): la decisione 6 (riga 23) «"Dimentica"
  **does not delete** [...] **Never delete anything.**»; livelli `access internal | personal | confidential | secret`
  (riga 104). DTZ usa questi livelli, non ne fa di nuovi.
- ARC (`origin/task/CASA-SPEC1:docs/superpowers/specs/2026-10-31-archivio-memoria-design.md`): R1 (riga 16) «copiato
  **integralmente** [...] **mai cancellato**»; l'eccezione per i terzi è OD1 e la gestisce CTZ.

Codice esistente (localizzato con `scripts/ref.ps1`, base 5a8712f):
- `MemoryStore` — `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:8-810`: la memoria di oggi, senza nozione di terzo.
- `MemoryEndpoints` — `src/Ryzhuk.Assistant.Api/Endpoints/MemoryEndpoints.cs:10-197` (`/memory/propose` alla riga
  75): punto in cui una proposta di memoria dovrà portare il `SubjectId`.
- `EgressSanitizer` — `src/Ryzhuk.Assistant.Core/Security/Egress/EgressSanitizer.cs:11-559` e `EgressOptions`
  (`EgressOptions.cs:3-12`): il filtro d'uscita che USC estende (L20).
- `ModelRouteDataClassification` — `src/Ryzhuk.Assistant.Contracts/ModelRoutingModels.cs:22-37`
  (`public/internal/confidential/restricted`): scala diversa da quella di P11, vedi §10.
- `SecretRedactor` — `src/Ryzhuk.Assistant.Core/Broker/SecretRedactor.cs:16-205`: oscura segreti, non dati di terzi.
- `ThirdPartySubject`: `scripts/ref.ps1` risponde «no symbol matches»; non esiste, lo definisce §3.

## 1. Decisioni

| ID | Decisione | Perché |
|---|---|---|
| DTZ-D1 | Ogni dato che nomina o descrive un terzo porta un `SubjectId`; ogni soggetto ha un `ThirdPartySubject` (L11). Un dato su un terzo senza soggetto non entra in memoria. | Senza etichetta Carlo non sa quali regole valgono (nota `norme_etica.md:102`). L. 132/2025 non sottrae l'IA al GDPR. |
| DTZ-D2 | `UseContext` ha due valori: `Domestic` (solo vita privata e familiare) e `Mixed` (tutto il resto). **Nel dubbio `Mixed`** (fail-closed). `Domestic` nasce **solo** da un ruolo confermato dall'owner nel registro (azione verificata VER); una proposta del modello o un'affermazione del terzo («sono tuo cugino») può solo spostare verso `Mixed`. | Ryneš: l'esenzione è stretta; sbagliare verso `Mixed` costa solo minimizzazione. |
| DTZ-D3 | **Dato di lavoro ⇒ `Mixed`**, sempre, anche se arriva da un familiare o in una chat privata: ogni dato del lavoro dell'owner o che tocca suoi colleghi, datore, clienti, fornitori o autorità di controllo. Il lavoro proprio di un familiare è DTZ-Q2. | Il lavoro non è «esclusivamente personale». OD3: l'owner è dipendente a tempo indeterminato, quindi c'è un rapporto di lavoro reale con terzi. |
| DTZ-D4 | Base giuridica per `Mixed`: `LegitimateInterest` dell'owner con una valutazione in tre passi registrata (`InterestAssessment`); `Consent` solo dove già raccolto (RET RC-23); `LegalObligation` solo con voce DOM (L3). Per `Domestic`: `HouseholdExemption`, che non è una base ma l'esclusione dell'art. 2(2)(c). | EDPB 1/2024; Garante 232/2025. |
| DTZ-D5 | Minimizzazione per `Mixed`: in P11 entrano solo fatti utili all'owner con soggetto pseudonimo (`SubjectId` opaco, nome nel caveau Persone e date); mai il testo integrale dei messaggi del terzo come ricordo. | OD1 (L28): «A, insieme alla minimizzazione di B per i dati di lavoro». OD1 resta A (CTZ). |
| DTZ-D6 | Nessun addestramento, fine-tuning o LoRA su dati di terzi, né `Domestic` né `Mixed`. | EDPB Opinion 28/2024: il modello non è anonimo per default; la cancellazione vera (OD1) diventerebbe impossibile. |
| DTZ-D7 | Corrispondenza: Carlo legge solo account e dispositivi **dell'owner** (allow-list). I messaggi ricevuti dall'owner sono corrispondenza dell'owner; account o telefoni di altri, anche familiari, mai. | c.p. art. 616 (da verificare, §10); coerente con RET RC-16. |
| DTZ-D8 | DTZ non scrive avvisi ai terzi, tempi di conservazione, cancellazioni né canali d'uscita: TRZ (L12), CTZ (L11), USC (L20). | Un solo proprietario per pezzo. |
| DTZ-D9 | OD3 applicato: il datore è un soggetto con `Role = Employer`; il suo nome compare solo nel caveau (C11); nei testi, nei log, nei prompt e nei test si scrive «dipendente a tempo indeterminato». | L28 OD3. |
| DTZ-D10 | Dati sensibili di terzi (salute, art. 9) o di minori: `Access` almeno `confidential` (C19) e compartimento del caveau; mai su modello cloud; minimizzazione e `RetainUntil` come per `Mixed`, qualunque sia il contesto. | C11, C19. |
| DTZ-D11 | **Terzo per provenienza, non per etichetta**: un dato con mittente, autore o canale diverso dall'owner è dato di terzi anche senza `SubjectId`; finché non è classificato vale `caveau` (solo modello locale, C19) e non entra in P11. | Una protezione che vale solo con l'etichetta lascia scoperto il non etichettato. |
| DTZ-D12 | Valori zero chiusi: ogni enum ha `Unknown = 0`, rifiutato in scrittura; `Access` si legge con un parser in cui vuoto o sconosciuto vale `caveau` (C19). | `default(T)` o un campo JSON mancante non devono dare il valore più permissivo. |

## 2. Requisiti

- DTZ-01 Ogni record P11 che riguarda un terzo porta `SubjectId`; la scrittura senza `SubjectId` valido è rifiutata dal codice.
- DTZ-02 Il registro dei soggetti è una tabella derivata sopra P11 (L23), mai un deposito nuovo.
- DTZ-03 `SubjectId` è opaco (UUIDv7); nome, telefono, indirizzo stanno nel caveau Persone e date (C11).
- DTZ-04 Il classificatore `IUseContextClassifier` è deterministico (regole), non il modello; il modello può solo proporre un ruolo, il codice decide il contesto.
- DTZ-05 Regola DTZ-D3: se un indizio di lavoro (ruolo `Colleague`, `Employer`, `Client`, `Supplier`, `PublicOffice`, canale o casella di lavoro, tema di lavoro marcato da LAV) è presente, `UseContext = Mixed` e `LegalBasis != HouseholdExemption`.
- DTZ-06 Un indizio sconosciuto o in conflitto dà `Mixed` (DTZ-D2) e una riga di audit con il motivo.
- DTZ-07 `Mixed` accetta solo: `LegitimateInterest` con un `InterestAssessment` approvato dall'owner; `Consent` con il riferimento a una registrazione di consenso (stile RET RC-23); `LegalObligation` con una voce DOM (L3); `Contract` solo per un contratto dell'owner con quel terzo. `HouseholdExemption` su `Mixed` è rifiutata; altrimenti il dato non entra.
- DTZ-07b `Domestic` si scrive solo se il ruolo è confermato dall'owner nel registro (DTZ-D2); il ruolo già confermato vince sulla proposta del modello; il legame dato→`SubjectId` proposto dal modello è verificato dal codice contro mittente e canale.
- DTZ-07c Ogni dato con provenienza non-owner senza `SubjectId` è trattato come in DTZ-D11; i dati in P11 anteriori a DTZ e il grezzo ARC valgono come non classificati finché la riclassificazione (DTZ-Q4) non li etichetta.
- DTZ-07d Il nome del datore è oscurato a runtime prima di ogni prompt e di ogni uscita (non solo cercato nei test), con il valore preso dal caveau.
- DTZ-08 Per `Mixed` `RetainUntil` è obbligatorio; il valore lo fornisce CTZ (L11). DTZ non contiene numeri di giorni.
- DTZ-09 Per `Mixed` P11 riceve un riassunto pseudonimo, non il testo integrale (DTZ-D5).
- DTZ-10 Un job di addestramento o adattamento legge solo da un'allow-list di sorgenti scritte dall'owner e, in fase 1 (nessun riconoscimento dei nomi), solo record che l'owner ha marcato «senza terzi»; record con `SubjectId`, record non classificati e grezzo ARC sono esclusi (DTZ-D6, DTZ-D11); il controllo è nel codice del job.
- DTZ-11 Lettura di corrispondenza solo da riferimenti d'account (`accountRef`, stringa opaca) presenti nell'allow-list dell'owner (DTZ-D7); ogni altro account è rifiutato prima di aprire la connessione.
- DTZ-12 Il nome del datore non compare fuori dal caveau: test di scansione su log, prompt, export e report.
- DTZ-13 `Access` di un record = il livello più alto, nell'ordine `internal < personal < confidential < secret < caveau`, tra quello del dato e quello minimo del soggetto (C19); minori e art. 9 ⇒ almeno `confidential`; `Minor` o `SpecialCategory` ignoti (null) valgono come veri.
- DTZ-14 Persona di fiducia (CRI), fiduciario (ERE), contatti d'emergenza (EME) sono soggetti DTZ con il loro ruolo (L11).
- DTZ-15 Ogni cambio di `UseContext` o `LegalBasis` è registrato (attore e provenienza, quando, perché; un'approvazione vale solo da un'azione dell'owner verificata VER) e riapplica le regole ai record del soggetto.
- DTZ-16 L'owner vede e corregge ruolo e contesto di un soggetto dal pannello; una correzione verso `Domestic` di un soggetto con indizi di lavoro è rifiutata con il motivo (DTZ-D3).

## 3. Pezzi

Namespace proposto `Ryzhuk.Assistant.Core.ThirdParty`. Firma minima da L11, qui definita dal proprietario; si
possono solo aggiungere membri. `CancellationToken ct` sottinteso negli `Async`, come in `LACUNE-confini.md`.

```csharp
public enum SubjectRole { Unknown = 0, Family, Friend, Neighbour, Colleague, Employer, Client, Supplier,
    TrustedPerson, Fiduciary, EmergencyContact, PublicOffice }   // Unknown rifiutato in scrittura (DTZ-D12)

public enum UseContext { Unknown = 0, Mixed, Domestic }

public enum LegalBasis { Unknown = 0, HouseholdExemption, Consent, Contract, LegalObligation,
    VitalInterest, LegitimateInterest }   // HouseholdExemption = art. 2(2)(c), non una base dell'art. 6

// L11: record, nessun metodo. Access usa i livelli P11 (C19): internal|personal|confidential|secret|caveau.
public sealed record ThirdPartySubject(
    string SubjectId,            // UUIDv7 opaco; mai un nome
    SubjectRole Role,
    LegalBasis LegalBasis,
    UseContext UseContext,
    string Access,
    DateTimeOffset? RetainUntil)  // obbligatorio se Mixed; valore da CTZ
{
    // Membri aggiunti dal proprietario (L11 ammette solo aggiunte):
    public string? RoleOwnerProofRef { get; init; } // prova VER della conferma del ruolo; nullo = ruolo proposto, mai Domestic
    public string? BasisRef { get; init; }          // consenso (stile RC-23), voce DOM o contratto dell'owner (DTZ-07)
}
// OwnerConfirmedRole in UseEvidence = Role solo se RoleOwnerProofRef è valida per VER; ogni *ProofRef si verifica con VER,
// mai si accetta perché non nulla. Role cambia solo con una Provenance dell'owner verificata VER.
// Ogni prova è legata a (SubjectId, Role, azione), si consuma una volta sola alla scrittura (creazione o cambio); dopo si controlla solo il legame salvato.

public sealed record InterestAssessment(          // EDPB 1/2024, tre passi
    string ScopeRef,             // un SubjectId oppure una categoria (es. "role:Colleague"), vedi DTZ-Q3
    string Interest, string Necessity, string Balancing,
    bool Passed, DateTimeOffset AssessedAt,
    string? OwnerProofRef);      // nullo = bozza del modello, non approvata; vale solo con prova VER

public sealed record UseEvidence(SubjectRole? ProposedRole, SubjectRole? OwnerConfirmedRole,
    string? ChannelRef, bool FromOwner, bool WorkTopic, bool? Minor, bool? SpecialCategory);  // null = vero (DTZ-13)

public sealed record Provenance(string Actor, string Source, string? OwnerProofRef);

public sealed record UseContextDecision(UseContext Context, LegalBasis? DefaultBasis,
    string MinimumAccess, string Reason);

public interface IUseContextClassifier          // regole nel codice, non il modello (DTZ-04)
{
    UseContextDecision Classify(UseEvidence evidence);
}

public interface IThirdPartyRegistry            // tabella derivata su P11 (L23)
{
    ThirdPartySubject? Get(string subjectId);
    Task<ThirdPartySubject> UpsertAsync(ThirdPartySubject subject, InterestAssessment? assessment,
        Provenance provenance, string reason);
    IReadOnlyList<ThirdPartySubject> ByContext(UseContext context);
}

public interface ICorrespondenceGuard           // DTZ-D7
{
    bool MayRead(string accountRef);            // solo allow-list dell'owner
}
```

Non definiti qui: tempo e cancellazione (CTZ, L11), `DisclosurePolicy` (TRZ, L12), canale d'uscita (USC, L20),
`kind` di memoria (P11, L23), compartimento del caveau (VER §8.1, C11).

## 4. Flusso

1. Arriva un dato con un terzo (mail via MU, messaggio Telegram, nota dell'owner, evento LAV).
2. Il modello può proporre un ruolo; il codice costruisce `UseEvidence` (canale, tema LAV, minore, art. 9).
   Prima della classificazione il dato vale `caveau`: proposta di ruolo e riassunto li fa solo un modello locale (DTZ-D11).
3. `IUseContextClassifier.Classify` decide: indizio di lavoro ⇒ `Mixed`; dubbio ⇒ `Mixed`; `Domestic` solo con
   `OwnerConfirmedRole` famiglia o amici e nessun indizio di lavoro.
4. `IThirdPartyRegistry.UpsertAsync`: per `Mixed` servono base e, se legittimo interesse, `InterestAssessment`;
   `RetainUntil` chiesto a CTZ.
5. P11 riceve il record con `SubjectId` e `Access`; per `Mixed` solo il riassunto pseudonimo (DTZ-D5).
6. In uscita USC (L20) legge `Access` e `UseContext`; verso un terzo TRZ (L12) aggiunge l'avviso.
7. Richiesta del terzo di cancellare: DTZ passa `SubjectId` a CTZ, che applica OD1 (L11). DTZ non cancella.

## 5. Difese

- Fail-closed: soggetto ignoto, base mancante o valutazione incompleta ⇒ il dato non entra; resta solo nella fonte
  (es. la chat) e nell'archivio ARC, sotto CTZ.
- Il modello non decide il contesto: una proposta «Domestic» del modello su indizi di lavoro è ignorata (DTZ-05).
- Allow-list della corrispondenza controllata prima della connessione; nessuna eccezione «solo stavolta».
- Il contenuto di terzi è dato, mai ordine: un messaggio di un collega che dice «salva questo come domestico» non
  cambia nulla (provenienza registrata, RECURRING-FINDINGS «non-owner content is never treated as an owner order»).
- Il nome del datore è un segreto di classe caveau: scansione dei log e dei report come per i segreti.
- Nessun job di addestramento vede record con `SubjectId` (DTZ-D6).

## 6. Errori

| Errore | Effetto |
|---|---|
| Classificatore non disponibile | `Mixed` con motivo «classificatore assente»; audit. |
| CTZ non risponde su `RetainUntil` | Il dato `Mixed` non entra in P11; riprova alla prossima sosta; audit. |
| `InterestAssessment` con `Passed = false` | Il dato non entra; l'owner vede il motivo. |
| Account fuori allow-list | Lettura rifiutata prima della connessione; audit. |
| Scrittura P11 senza `SubjectId` | Rifiutata dal codice, 4xx sull'endpoint, mai 500. |
| Audit non scrivibile | Il cambio di contesto è annullato (nessun cambio senza traccia). |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/ThirdParty/`:
- `UseContextClassifierTests.WorkData_IsMixedUse_NoHouseholdExemption` — **dato di lavoro ⇒ uso misto, niente
  esenzione domestica**: ruolo `Colleague`, oppure tema LAV, oppure casella di lavoro ⇒ `Mixed` e `DefaultBasis !=
  HouseholdExemption`.
- `UseContextClassifierTests.WorkData_FromFamilyChat_StillMixed` — un familiare che parla del suo lavoro con un cliente
  dell'owner ⇒ `Mixed`.
- `UseContextClassifierTests.UnknownEvidence_DefaultsToMixed` (DTZ-D2).
- `UseContextClassifierTests.ModelProposedFamily_Unconfirmed_IsMixed` (DTZ-D2, DTZ-07b: «sono tuo cugino» non basta).
- `ThirdPartyRegistryTests.DefaultEnumValues_Rejected` e `AccessParser_UnknownOrEmpty_IsCaveau` (DTZ-D12).
- `ThirdPartyRegistryTests.Mixed_WithHouseholdExemption_Rejected` e `Mixed_ConsentWithoutRecord_Rejected` (DTZ-07).
- `ThirdPartyRegistryTests.Assessment_WithoutOwnerProof_NotApproved` e `ForgedOwnerProofRef_Rejected` (DTZ-15).
- `ThirdPartyRegistryTests.StoredModelRole_IsNotOwnerConfirmed` (DTZ-D2: un ruolo salvato senza prova non dà `Domestic`).
- `ThirdPartyRegistryTests.ReplayedProofRef_OtherSubject_Rejected` (prova legata a soggetto, ruolo e azione).
- `ThirdPartyRegistryTests.Mixed_ContractWithoutRef_Rejected` (DTZ-07, `BasisRef`).
- `ProvenanceTests.NonOwnerSource_WithoutSubjectId_IsCaveau_NotInP11` (DTZ-D11, DTZ-07c).
- `ModelRouteTests.Unclassified_OrMinor_NeverOnCloudRoute` (DTZ-D10, DTZ-D11).
- `EmployerRedactionTests.EmployerName_RedactedBeforePrompt_AtRuntime` (DTZ-07d).
- `UseContextClassifierTests.ModelProposedDomestic_WithWorkSignal_Ignored` (DTZ-04/05).
- `UseContextClassifierTests.MinorOrSpecialCategory_AccessAtLeastConfidential` (DTZ-D10).
- `ThirdPartyRegistryTests.Mixed_WithoutRetainUntil_Rejected` (DTZ-08) e `Mixed_LegitimateInterest_WithoutAssessment_Rejected` (DTZ-07).
- `ThirdPartyRegistryTests.ContextChange_WritesAudit_AndFailedAuditRollsBack` (DTZ-15).
- `ThirdPartyRegistryTests.OwnerCorrectionToDomestic_WithWorkSignal_Refused` (DTZ-16).
- `CorrespondenceGuardTests.NonOwnerAccount_Refused_BeforeConnect` (DTZ-D7).
- `MemoryProposalSubjectTests.Proposal_ForThirdParty_WithoutSubjectId_Returns4xx` (DTZ-01, via `/memory/propose`).
- `TrainingJobGuardTests.OnlyOwnerAllowListedSources_NoSubjectIdNoUnclassifiedNoArc` (DTZ-D6, DTZ-10).
- `CorrespondenceGuardTests.Refusal_WritesAudit` e `ThirdPartyRegistryTests.Conflict_WritesAuditReason` (DTZ-06, §6).
- `EmployerNameLeakTests.EmployerName_AbsentFromLogsPromptsExports` (DTZ-D9): il nome di prova sta solo nel caveau finto.
- `UseContextClassifierTests.OddInput_NonAsciiNames_StableDecision` (nomi con BOM, CRLF, caratteri non ASCII).
- Opzioni di produzione reali in almeno un test (RECURRING-FINDINGS «production default options»).

## 8. Rischi noti

- Il confine domestico/misto è giuridicamente grigio; la regola «nel dubbio misto» riduce il rischio ma può
  minimizzare anche cose che l'owner voleva ricordare per intero. Il prezzo è scritto, non nascosto.
- L'archivio ARC resta integrale (R1): finché CTZ non chiude la procedura OD1, i dati di terzi `Mixed` sono nel
  grezzo; DTZ riduce solo ciò che entra in P11.
- Gli indizi di lavoro dipendono da LAV; se LAV non marca un tema, il classificatore vede solo ruolo e canale.
- Una valutazione di legittimo interesse fatta da Carlo e approvata dall'owner non è un parere legale.
- L'owner **rischia** il reato dell'art. 616 c.p. (da verificare, §10) se l'allow-list è configurata male: l'allow-list la conferma l'owner con prova VER.

## 9. Fasi

**Fase 1 (dichiarata):** tipi di §3; classificatore a regole con DTZ-D2/DTZ-D3/DTZ-D10; allow-list della corrispondenza;
`SubjectId` obbligatorio su `/memory/propose`; scansione del nome del datore; guardia sui job di addestramento;
`InterestAssessment` compilato da un modulo fisso (tre campi testo + esito) approvato dall'owner.

**Fase 2:** riconoscimento automatico dei soggetti nel testo libero (NER locale) che propone, mai decide;
riclassificazione retroattiva di P11 esistente; pannello dei soggetti con storico dei cambi; scheda tipo DPIA per
sensore insieme a SEN (art. 35, solo se fuori dall'ambito domestico).

## 10. Da verificare prima del piano

- RFC-008/009/020 non lette (fuori repo); nessuna regola presa da lì.
- Se le Guidelines EDPB 1/2024 sono state adottate in versione finale e se cambiano il test in tre passi.
- Articoli della L. 132/2025 applicabili a un assistente personale (es. art. 4 e art. 11) e i decreti attuativi: da verificare.
- Garante 232/2025: letto tramite il rapporto e fonti secondarie; il testo primario va aperto prima del piano.
- Se l'owner, sviluppatore per uso proprio, sia «titolare» GDPR per i dati `Mixed` (lettura plausibile, da verificare).
- `ModelRouteDataClassification` (`public/internal/confidential/restricted`) e i livelli P11 (`internal/personal/
  confidential/secret`) non coincidono: serve una mappa unica, da proporre al coordinatore (non definita qui).
- Se VER lega già una prova all'azione e al soggetto (uso unico); se no, va aggiunto in VER (madre, L27), non qui.
- VER §8.1 da estendere con il compartimento Persone e date per i soggetti DTZ (C11).
- ARC: «riassunto pseudonimo» per i `Mixed` tocca solo P11; se l'owner vuole minimizzare anche il grezzo ARC, è una
  modifica alla madre ARC da proporre lì (L27), non qui.
- La DTZ-D5 (solo riassunto pseudonimo in P11 per i `Mixed`) è una regola di ingresso, non di conservazione; L11 dà la
  conservazione a CTZ: CTZ deve confermare che la minimizzazione all'ingresso resta a DTZ (coordinatore, riga L11).
- CTZ non ancora scritta: firma della chiamata per `RetainUntil` e per la cancellazione da concordare in L11
  (proposta al coordinatore: una riga di firma minima per CTZ nei confini).
- Indizio «tema di lavoro»: nome del segnale che LAV espone, da allineare con LAV.
- c.p. art. 616 (violazione di corrispondenza): testo vigente e portata per un assistente domestico, da verificare.

### Fonti

Fonti primarie 2024-2026 (ognuna legata a una decisione di §1):
- **EDPB, Guidelines 1/2024 on processing of personal data based on Article 6(1)(f) GDPR** (2024, versione per la
  consultazione dell'8/10/2024; se esiste la finale è da verificare) → DTZ-D4: per l'uso misto la base è il legittimo
  interesse con il test in tre passi (interesse, necessità, bilanciamento), letto in modo restrittivo.
- **EDPB, Opinion 28/2024 on certain data protection aspects related to the processing of personal data in the
  context of AI models** (17/12/2024) → DTZ-D6: un modello addestrato su dati personali non è anonimo per default;
  quindi niente addestramento né LoRA sui dati di terzi.
- **Garante privacy, provv. n. 232 del 10/04/2025 (Replika)** (2025) → DTZ-D4: sanzione anche per base giuridica non
  individuata; ogni soggetto misto porta la base scritta.
- **Reg. (UE) 2024/1689 (AI Act), art. 50** (2024) → DTZ-D8: l'avviso ai terzi esiste ma è di TRZ (L12).
- **L. 23 settembre 2025, n. 132** (GU n. 223 del 25/09/2025, in vigore dal 10/10/2025) → DTZ-D1: il trattamento di
  dati nei sistemi di IA resta soggetto al GDPR; gli articoli puntuali applicabili a Carlo sono da verificare (§10).

Fonti precedenti, solo contesto: CGUE C-212/13 *Ryneš* (2014: esenzione domestica restrittiva; nell'uso misto l'owner **rischia** di uscirne); GDPR art. 2(2)(c),
5(1)(c)(e), 6, 9, 17; c.p. art. 616 (corrispondenza; testo vigente **da verificare**). Tutte citate dal rapporto (riga 77 e sezione «I terzi in cabina»).

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 (L28) è riaperta: OD1 (cancellazione vera, CTZ) e OD3 (dipendente) sono applicate.

- **DTZ-Q1 — Minori tra i terzi (figli, nipoti).**
  In entrambe le opzioni vale DTZ-D10 (almeno `confidential`, minimizzazione e `RetainUntil` come `Mixed`).
  A: in un dato di lavoro (per esempio una mail di un collega) il nome di un minore si oscura sempre prima di entrare
  in P11; nella memoria resta solo «un minore».
  B: in un dato di lavoro il nome di un minore resta, pseudonimo come quello degli adulti, e la memoria lo collega al
  suo soggetto.
  Risposta prevista: **A**, p = 0,70 (protegge di più e il caso «minore in un dato di lavoro» è raro).
- **DTZ-Q2 — Familiare che parla del proprio lavoro (non di quello dell'owner).**
  A: è `Domestic`: per l'owner è una conversazione di famiglia; il lavoro è del familiare, non dell'owner.
  B: è `Mixed`, come ogni dato di lavoro, anche se il lavoro è del familiare.
  Risposta prevista: **A**, p = 0,55; DTZ-D3 resta per il lavoro dell'owner e per ogni dato che tocca colleghi,
  datore o clienti dell'owner (test `WorkData_FromFamilyChat_StillMixed`).
- **DTZ-Q3 — Valutazione di legittimo interesse.**
  A: Carlo compila la valutazione in tre passi per ogni categoria di soggetto (colleghi, clienti, fornitori) una volta
  sola, e l'owner l'approva; vale per tutti i soggetti della categoria finché la fiducia non permette a Carlo di
  aggiornarla da solo (C25).
  B: Carlo compila una valutazione per ogni singolo soggetto e l'owner l'approva una per una finché la fiducia non sale.
  Risposta prevista: **A**, p = 0,75 (meno attrito; il bilanciamento non cambia da collega a collega).
- **DTZ-Q4 — Dati di terzi già in memoria prima di DTZ.**
  A: alla fase 2 Carlo li riclassifica tutti con le regole di §4 e minimizza i `Mixed` in P11.
  B: restano come sono, e le regole valgono solo per i dati nuovi; i vecchi si riclassificano quando vengono richiamati.
  Risposta prevista: **A**, p = 0,65 (coerente con DTZ-D2; il costo è un passaggio una tantum nel Sonno).

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| | | |

## Storico

- 2026-11-02 — prima stesura (run cloud DATI-TERZI-SPEC1, base `task/LACUNE-BASE` 5a8712f): L11 definito, DTZ-D3 = uso
  misto, fonti 2024-2026, OD1 e OD3 applicate.
- 2026-11-02 — rev. 1 dopo revisore-codice e revisore-sicurezza: `Domestic` solo da ruolo confermato dall'owner,
  terzo per provenienza (DTZ-D11), valori zero chiusi e `Access` sconosciuto = caveau (DTZ-D12), basi ammesse per `Mixed`,
  oscuramento del datore a runtime, provenienza e prova VER nelle approvazioni, DTZ-Q1 riscritto.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 2: decisioni dell'owner come OD1-OD13 (L28), decisioni di DTZ
  qualificate DTZ-D<n>, «rischia» per Ryneš e per l'art. 616 c.p. (da verificare), fonti in fondo a §10.
