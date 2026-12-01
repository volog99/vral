# SOGGIORNO — rinnovo del permesso di soggiorno e grafo delle dipendenze dei documenti

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | approvata | Carlo (coordinatore), run cloud SOGGIORNO-SPEC1 |

Nessun codice nuovo. Riga #9 del rapporto `docs/research/reports/Lacune di Carlo spec mancanti.md` (riga 47 del file):
«Rinnovo del permesso e grafo delle dipendenze: permesso, residenza, patente, contratto. Si attiva solo su decisione del
capo», priorità condizionale («se il permesso scade si perde il lavoro»). Il brief aggiunge l'iscrizione sanitaria.
Prefisso SOG. Questa spec non possiede righe dei confini; legge L3, L5, L17 e L28 (`LACUNE-confini.md`). «Rev 1.7» =
decisioni del coordinatore 2026-11-03 sui confini (righe L1-L39), citate con il numero di riga.

**OD4 (L28): il modulo è spento di default e lo accende solo l'owner.** Finché è spento nessun componente SOG chiede, deduce o
salva qualcosa sulla cittadinanza o sul titolo di soggiorno dell'owner: la spec non presuppone che l'owner sia extra-UE.
Le deduzioni di altre spec (FRO) non dipendono da SOG (§10.13).

Onestà (vincolo 4): Carlo non «conosce» la legge sull'immigrazione; prepara elenchi e date da voci del corpus con fonte.
Ogni valore legale non verificato è scritto «da verificare»; i casi dubbi vanno a patronato, CAF o avvocato.

## Rapporti con codice e spec esistenti

Codice (`scripts/ref.ps1`, base f6981e95; indice 23646 simboli). Non esistono oggi: `DeadlineRegister`, `IOwnerClock`,
`CheckInKind`, `AccessClass`, alcun tipo `Caveau`/`Compartment`, alcun interruttore di modulo (grep su
`class \w*(Module|Feature|Toggle)` in `src/`: solo `AutostartToggle`, che non c'entra). Si riusa:
- `AuditLedger` (`src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894`): accensione, spegnimento e conferme dei legami
  del grafo si scrivono con id e hash, mai testo né date del documento.
- `AssistantDataPaths` (`src/Ryzhuk.Assistant.Core/Storage/AssistantDataPaths.cs:5-190`): radice dei dati; SOG non apre
  file propri fuori dal caveau.
- Non si riusano `QuarantinedVault` (`src/Ryzhuk.Assistant.Core/Security/Quarantine/QuarantinedVault.cs:5-110`, è la
  quarantena dei contenuti, non il caveau) né `InfrastructureCredentialStore`
  (`src/Ryzhuk.Assistant.Core/Infrastructure/InfrastructureCredentialStore.cs:7-90`, solo credenziali d'infrastruttura).

Spec (progetto, non prova di implementazione):

| Pezzo | Proprietario | Uso in SOG |
|---|---|---|
| Valori legali | DOM `IDomainCorpus`, L3 (`origin/task/CONOSCENZA-DOMINIO-SPEC1`, §3) | Anticipo di rinnovo, giorni dopo il rinnovo, elenco documenti per tipo di permesso: tutte chiavi del corpus con `CompetenceRule.IssuingState` (DOM-D3). Risposta `ToVerify` ⇒ «da verificare» (DOM-04, DOM-06). Nessun valore in SOG. |
| Scadenze | RIC `DeadlineRegister`, L5 (`2026-11-02-ricorrenze-design.md` §3, RI-3, RIC D3, RIC D6) | Ogni scadenza del grafo è una scheda letta da `IAnchorStore` come ancora `personal_deadline` con `Access` `caveau` e `VaultRef`; avviso, deduplica (RI-5) e proposta d'obiettivo restano di RIC. |
| Documenti | compartimento Documenti del caveau, L17 e C11 | Numeri, foto, tipo di permesso, ricevuta postale e date stanno solo lì. Cittadinanza e residenza dell'owner: un solo record in L17, letto da SOG, PAT e FRO (rev 1.7 riga 3). |
| Orologio | RIC `IOwnerClock`, C13 | Scadenze di documenti in Europe/Rome. |
| Aritmetica di date | CAL `IExactCalculator`, L4 | «scadenza meno N giorni», «rinnovo più N giorni»: mai il modello. |
| Messaggi all'owner | PRE, L24 e C19 | Kind esistenti: `Recurrence` (scadenze, via RIC), `EarlyWarning` (rischi non urgenti), `Question` (conferme). Nessun Kind nuovo. |
| Guida | GUI `IDrivingState.AllowsChannel`, L1 | In marcia gli avvisi brevi aspettano finché `AllowsChannel` è falso; checklist, proposte e dialoghi, la sosta confermata (GUI-D7; `AllowsChannel` vero non la prova, rev 1.7 riga 1; OD5). |
| Viaggio | FRO `ITripContext`, L31 | Solo per l'avviso «viaggio con la sola ricevuta»; la checklist di frontiera e l'EES restano di FRO. |
| Casella ufficiale, SPID/CIE | CPA `IOfficialInbox` L6, regola L7 (`origin/task/CASELLA-PA-SPEC1`, CPA-D2, CPA-D4) | Fase 2: lettere della Questura e consultazione dello stato pratica solo tramite CPA e la sua autorizzazione OD2. |
| Patente estera | PAT (ondata 3, non ancora scritta), L17 e L5 | La conversione della patente è di PAT. SOG tiene solo il nodo «patente» del grafo e il legame con residenza e permesso. |
| Dati di terzi | DTZ, L11; OD3 | Il contratto si nomina come «dipendente a tempo indeterminato»; il nome del datore resta nel caveau. |
| Prova dell'owner | VER `OwnerProof` | Accensione e spegnimento del modulo. |

## 1. Decisioni

| ID | Decisione | Perché / fonte |
|---|---|---|
| SOG-D1 | **Spento finché l'owner non lo accende (OD4).** Un solo punto d'ingresso, l'interruttore unico dei moduli OD4 `IModuleSwitch.IsEnabled(ModuleId)` (L38, rev 1.7 riga 12; SOG non ne ha uno proprio): spento ⇒ registrato solo `ClosedSojournStore`, che rifiuta ogni scrittura senza toccare il caveau (fail-closed, così il rifiuto è verificabile); nessuna sorgente d'avvisi, nessuna domanda, nessuna scheda, nessuna classificazione di messaggi come «soggiorno». L'accensione richiede `OwnerProof` (VER) e si iscrive nell'`AuditLedger` (a carico di L38). | OD4 (L28); rapporto, «Decisioni per l'owner», moduli SOGGIORNO e PATENTE-ESTERA («restano spenti, con il solo scadenziario generico»). |
| SOG-D2 | **Grafo di dipendenze come dati, non codice.** Otto tipi di nodo (permesso, ricevuta postale, passaporto, residenza anagrafica, patente, contratto, iscrizione sanitaria, attestato del conducente). Ogni legame porta un effetto e una chiave DOM; un legame vale solo se la chiave risponde `Valid` **e** l'owner l'ha confermato una volta. Il codice conosce i tipi di effetto, mai le regole. | L3 «nessun valore nel codice»; Dir. (UE) 2024/1233 (2024): il legame contratto→permesso non sembra automatico (cambio di datore e periodi di disoccupazione ammessi; portata e recepimento italiano da verificare, §10.3), quindi va scritto come regola versionata, non come certezza. |
| SOG-D3 | **Il grafo dice quale scadenza ne trascina altre.** Quando un nodo cambia (scade, entra in rinnovo, viene rinnovato o finisce), `IDependencyGraph.Drag` restituisce le scadenze derivate dei nodi a valle, ognuna con il legame che la genera e la citazione DOM. | Rapporto riga #9; RIC D6 (una scadenza è un obiettivo, non solo un avviso). |
| SOG-D4 | **Anticipo dal corpus; con `ToVerify` il default di RIC.** L'anticipo legale del rinnovo viene da DOM per lo Stato emittente. Se DOM risponde `ToVerify` (es. due letture, 60 o 90 giorni) SOG non calcola nessun anticipo con CAL, nemmeno dalle `LastKnown`: usa il default di configurazione del tipo in RIC e scrive «da verificare» (rev 1.7 riga 5, DOM flusso 5). La lettura prudente (il valore più grande fra le `LastKnown`) è una proposta a DOM (§10.14), non una regola di SOG. Un margine di preparazione si aggiunge da configurazione (SOG-Q2). | RIC D3; rapporto, «Da verificare»: «tempi di rinnovo (60 o 90 giorni)»; D.Lgs. 286/1998 art. 5 c. 4, testo vigente da verificare (§10). |
| SOG-D5 | **Carlo prepara, l'owner presenta.** Fase 1: elenco dei documenti, date, promemoria della convocazione, controllo che la ricevuta sia a bordo. Nessuna domanda compilata o inviata, nessun accesso a portali. | Rischio alto e irreversibile (diritto di soggiorno e lavoro); CPA-D4 (sola lettura in fase 1); C25 si rispetta con la crescita di fiducia in fase 2. |
| SOG-D6 | **Giurisdizione dello Stato emittente.** Le chiavi del permesso si leggono con `LookupContext.IssuingState` del nodo, non con lo Stato corrente (la giurisdizione la sceglie la `CompetenceRule` della voce, rev 1.7 riga 5); `ITripContext.Current.CurrentCountry` serve solo all'avviso di viaggio. `Current` nullo ⇒ l'avviso di viaggio parte comunque, in forma generica, alla sosta confermata (GUI-D7). | DOM-D3, L5 (Stato emittente); L31. |
| SOG-D7 | **Fase 2 verso il portafoglio europeo.** Gli attestati (residenza, permesso) arriveranno come credenziali verificabili del portafoglio EUDI/IT-Wallet, dietro la porta di CPA; la fase 1 è l'inserimento manuale dichiarato come tale. | Reg. (UE) 2024/1183 (eIDAS 2, 2024); CPA-D8. |
| SOG-D8 | **Viaggio durante il rinnovo.** Con il permesso in rinnovo e la sola ricevuta, un viaggio pianificato fuori dall'Italia genera un `EarlyWarning` con la chiave DOM sui limiti della ricevuta (da verificare). L'esenzione EES dei titolari di permesso valido (da verificare, §10.12) resta nella checklist di FRO. | Reg. (UE) 2025/1534 (2025), avvio progressivo EES; Reg. (UE) 2017/2226 art. 2(3); D.L. 146/2025 (2025) e legge di conversione n. 179/2025 («decreto flussi», da verificare) sul ruolo della ricevuta, testo da verificare. |
| SOG-D9 | **Legge applicabile a Carlo.** AI Act art. 50(1): verso l'owner la natura di assistente è ovvia, quindi nessuna dichiarazione (vincolo 2); L. 132/2025 (legge italiana sull'intelligenza artificiale): buona pratica in uso personale; SOG in fase 1 non scrive a terzi, quindi nessuna frase TRZ; se il prodotto venisse distribuito «rischia» (§10). GDPR: dati dell'owner in uso domestico, buona pratica; distribuito, il titolo di soggiorno diventa dato ad alto rischio e «rischia». | Reg. (UE) 2024/1689 (2024); L. 132/2025; vincolo 2. |

## 2. Requisiti

- **SOG-01** Con `IsEnabled = false` nessun componente SOG legge, scrive o deduce dati su soggiorno o cittadinanza; i
  messaggi CPA o MU che citano la Questura restano dei loro proprietari senza alcuna etichetta SOG.
- **SOG-02** Accensione e spegnimento (di L38) e `ConfirmEdgeAsync`/`RevokeEdgeAsync` richiedono `OwnerProof` valida e,
  da un canale a verifica debole, la conferma dal telefono (RIC RI-11); senza prova lo stato non cambia. L'audit
  registra solo evento, id e hash.
- **SOG-03** Ogni nodo è una scheda nel compartimento Documenti (L17); fuori dal caveau restano solo id opaco,
  compartimento e data locale della prossima scadenza (RIC RI-3): il tipo di nodo sta nel valore cifrato, perché da
  solo rivela lo status dell'owner.
- **SOG-04** Ogni scadenza di nodo si espone a RIC come ancora `personal_deadline` con `Access` `caveau` e `VaultRef`;
  SOG non tiene un secondo scadenziario (L5).
- **SOG-05** Gli anticipi di un nodo `ResidencePermit` vengono da DOM (chiave dell'anticipo di rinnovo, Stato emittente)
  più il margine di preparazione di configurazione; con `ToVerify` vale SOG-D4 (default RIC, nessun calcolo CAL).
- **SOG-06** All'ingresso nel primo anticipo nasce un avviso `Recurrence` (via RIC) con: tipo di documento, data, giorni
  mancanti calcolati da CAL, elenco dei documenti da preparare (SOG-07), fonte DOM o «da verificare», e il consiglio di
  patronato o CAF per i dubbi.
- **SOG-07** L'elenco dei documenti viene dalla chiave DOM del tipo di permesso; ogni voce dice se il documento è già nel
  caveau e valido alla data prevista di presentazione. Chiave assente ⇒ elenco «da verificare» con i soli documenti del
  grafo legati da `RequiredForRenewal`; mai un elenco scritto nel codice.
- **SOG-08** Il candidato ha `Access` `Caveau`, il più alto dei suoi input (tipo e data vengono da schede del caveau;
  L24, C19): su ogni canale, anche locale, parte solo il testo fisso di C19 «hai una cosa nel caveau» (rev 1.7 riga 4;
  `AccessClass.Unknown = 0` vale `Caveau`), mai tipo o data come testo, mai verso un modello cloud. Tipo,
  data ed elenco (SOG-06) si leggono nel pannello o nell'app del telefono dopo l'apertura del caveau; anche lì il testo
  non contiene numeri di documento, foto, indirizzi o il nome del datore.
- **SOG-09** In marcia ogni avviso breve SOG aspetta finché `IDrivingState.AllowsChannel` (L1) è falso; la checklist del rinnovo, le proposte e i dialoghi vanno alla sosta confermata (GUI-D7, OD5).
- **SOG-10** `IDependencyGraph.Drag` restituisce le scadenze derivate a valle di un nodo cambiato, solo per legami con
  chiave `Valid` e confermati; un legame non confermato produce una `Question`, non una scadenza.
- **SOG-11** Un nodo richiesto per il rinnovo (`RequiredForRenewal`, es. passaporto) che scade prima della data di
  presentazione genera un `EarlyWarning` nello stesso avviso o subito dopo.
- **SOG-12** Il rinnovo registrato del permesso fa partire le scadenze `RenewWithinAfter` (es. dichiarazione di dimora
  abituale) con i giorni da DOM e la data da CAL.
- **SOG-13** La fine annunciata del contratto (`AtRiskIfEnds`) genera un `EarlyWarning` con la finestra dalla chiave DOM
  (disoccupazione ammessa); mai una data di perdita del permesso scritta come certa.
- **SOG-14** Con il permesso `InRenewal` e un viaggio fuori dall'Italia in `ITripContext` vale SOG-D8.
- **SOG-15** Al primo `IsEnabled` falso (L38) SOG applica `DisableMode`: ferma subito ogni avviso e ogni derivazione; le schede restano nel caveau secondo SOG-Q1
  (default: restano, oscurabili su richiesta, C18).
- **SOG-16** Ogni data mostrata dice la sua fonte: voce DOM citata (`CorpusCitation`), inserita dall'owner, o derivata da
  un legame (id del legame).

## 3. Pezzi

Namespace `Ryzhuk.Assistant.Core.Sojourn`. Nomi in inglese; nessun valore legale nei tipi. I tipi di DOM, RIC, PRE,
GUI, FRO e VER si usano con i loro nomi, non si ridefiniscono.

```csharp
public enum SojournNodeKind { ResidencePermit, PostalReceipt, Passport, Residence, DrivingLicence,
    EmploymentContract, HealthEnrolment, DriverAttestation }   // DriverAttestation: Reg. (CE) 1072/2009 art. 5, da verificare
public enum NodeStatus { Valid, InRenewal, Expired, Ended, Unknown }
public sealed record SojournNode(string NodeId, SojournNodeKind Kind, string IssuingState, // ISO 3166-1
    DateOnly? ExpiresOn, NodeStatus Status, string VaultRef);       // valori veri solo nel caveau (L17)

public enum EdgeEffect { ExpiresWith, RenewWithinAfter, RequiredForRenewal, BridgedDuringRenewal, AtRiskIfEnds }
public sealed record DependencyEdge(string EdgeId, SojournNodeKind From, SojournNodeKind To, EdgeEffect Effect,
    CorpusKey RuleKey, bool OwnerConfirmed);                        // CorpusKey di DOM (L3)

public sealed record DerivedDeadline(string TargetNodeId, DateOnly? DueOn, string EdgeId,
    CorpusCitation? Citation, bool ToVerify);                       // DueOn nullo ⇒ «da verificare»
public sealed record GraphWarning(string NodeId, string EdgeId, string ReasonKey);
public sealed record DragResult(string ChangedNodeId, IReadOnlyList<DerivedDeadline> Derived,
    IReadOnlyList<GraphWarning> Warnings, IReadOnlyList<string> UnconfirmedEdgeIds);

public sealed record ChecklistItem(string LabelKey, SojournNodeKind? Node, bool InVault, bool ValidOnSubmission,
    CorpusKey? Source);
public sealed record RenewalPlan(string PermitNodeId, IReadOnlyList<TimeSpan> LeadTimes,
    IReadOnlyList<ChecklistItem> Checklist, bool ToVerify, IReadOnlyList<CorpusCitation> Citations);

public enum DisableMode { KeepEntries, ObscureEntries }             // default da SOG-Q1

// Nessun interruttore né handler di spegnimento (SOG-D1): SOG legge IModuleSwitch.IsEnabled(ModuleId) di L38 prima di
// ogni passo e al primo falso applica DisableMode (rev 1.7 riga 12).
public interface ISojournStore {                                    // sopra il compartimento Documenti
    Task<SojournNode> UpsertAsync(SojournNode node, CancellationToken ct); // a modulo spento: ClosedSojournStore
    Task<IReadOnlyList<SojournNode>> ListAsync(CancellationToken ct);
}
public interface IDependencyGraph {
    IReadOnlyList<DependencyEdge> Edges { get; }
    DragResult Drag(SojournNode changed, DateOnly today);           // today da IOwnerClock (C13)
    Task ConfirmEdgeAsync(string edgeId, OwnerProof proof, CancellationToken ct);
    Task RevokeEdgeAsync(string edgeId, OwnerProof proof, CancellationToken ct);
}
public interface IRenewalPlanner { RenewalPlan Plan(SojournNode permit, DateOnly today); }
public interface ISojournAlertSource {                              // produce candidati PRE (L24), mai invii diretti
    IReadOnlyList<SojournCandidate> Due(DateOnly today);
}
public sealed record SojournCandidate(string NodeId, CheckInKind Kind /* Recurrence | EarlyWarning | Question */,
    string TextKey, string VaultRef, AccessClass Access);  // tipi di PRE (L24); nessun valore in chiaro:
    // il testo si compone al momento della consegna, dal caveau aperto, solo sul canale locale (PRE PR-15)
```

`Plan` e `Drag` chiamano `IDomainCorpus.Lookup(key, new LookupContext(EventDate, null, new Jurisdiction(node.IssuingState), null))` di DOM
(codice ISO convalidato all'inserimento: un codice non valido rende il nodo `Unknown`);
le firme minime `Get`/`Search` di L3 restano quelle dei confini. Le date si calcolano con `IExactCalculator.Evaluate`
(L4). Il seme del grafo (tipi di legame previsti, senza valori) è un file di dati versionato, come il seme di DOM.

## 4. Flusso

1. **Spento (default).** È registrato solo `ClosedSojournStore` (rifiuta ogni scrittura), con `IModuleSwitch` di L38;
   `ISojournAlertSource` e `IDependencyGraph` non esistono. Nessun elemento del pannello chiede la cittadinanza; la voce «Soggiorno» nel pannello dice solo «spento».
2. **Accensione.** L'owner accende dal pannello con prova VER (L38); audit con id. Carlo propone di inserire i nodi (`Question`,
   rimandata alla sosta confermata, GUI-D7).
3. **Inserimento.** L'owner inserisce i documenti (fase 1 manuale; foto lette solo da un modello locale). Ogni scheda va
   nel compartimento Documenti; RIC vede l'ancora (SOG-04).
4. **Legami.** Per ogni legame del seme con chiave DOM `Valid`, Carlo chiede una conferma all'owner (`Question`), una
   volta; confermato ⇒ attivo; `ToVerify` ⇒ resta in attesa e il pannello lo mostra «da verificare».
5. **Anticipo.** Ogni notte RIC ricalcola le occorrenze; all'ingresso nell'anticipo di un permesso, `IRenewalPlanner.Plan`
   compone l'elenco e `ISojournAlertSource` dà il candidato `Recurrence` (SOG-06), che PRE consegna con i suoi vincoli.
6. **Trascinamento.** Cambio di stato di un nodo ⇒ `Drag` ⇒ scadenze derivate scritte come schede (SOG-12) e avvisi
   `EarlyWarning` (SOG-11, SOG-13).
7. **Viaggio.** Evento `ITripContext.Changed` con permesso `InRenewal` ⇒ SOG-14.
8. **Spegnimento.** SOG legge `IsEnabled` prima di ogni passo; al primo falso applica `DisableMode` ⇒ candidati ritirati, derivazioni ferme, schede secondo SOG-Q1.

## 5. Difese

- **SOG-S1** Fail-closed: interruttore illeggibile o stato sconosciuto ⇒ spento.
- **SOG-S2** Nessun valore del caveau entra in un prompt di un modello cloud né in un log; l'estrazione da foto avviene
  solo con un modello locale, e il testo estratto è dato, mai istruzione (iniezione da documento). Ogni valore estratto
  (tipo, date, Stato emittente) entra in `UpsertAsync` solo dopo la conferma dell'owner, campo per campo.
- **SOG-S3** Nessuna azione esterna in fase 1: niente portali, niente SPID/CIE, niente invii; in fase 2 solo via CPA
  con l'autorizzazione OD2 (L7) iscritta in L32.
- **SOG-S4** Niente profilazione: a modulo spento nessun segnale (lingua, documenti, posta) viene usato per dedurre la
  cittadinanza.
- **SOG-S5** Ogni comando che toglie un avviso o cambia una data di permesso segue RIC RI-11 (conferma dal telefono da
  un canale a verifica debole); l'ultimo anticipo legale resta sempre.
- **SOG-S6** Accensione e spegnimento (L38), conferma e revoca dei legami richiedono prova VER (SOG-02): un'iniezione o un
  «spegni soggiorno» da un canale debole non ferma gli avvisi; il modello non aggiunge né toglie legami.

## 6. Errori

| Caso | Comportamento |
|---|---|
| `Lookup` ⇒ `ToVerify` con `LastKnown` non vuota (`Expired`, `Stale`, `CompetenceUnclear`, due letture) | Nessun anticipo calcolato (SOG-D4): default RIC e «da verificare, ultima voce nota non più valida», mai come valore valido (DOM). Scadenze derivate: nessuna data, solo «da verificare» con la regola citata. |
| `Lookup` ⇒ `ToVerify(Unknown)` senza `LastKnown` | Anticipo = default di configurazione del tipo in RIC `DeadlineRegister`, con «da verificare»; nessuna data derivata. |
| Nodo senza data di scadenza | Nessuna ancora; `Question` all'owner alla sosta confermata (GUI-D7). |
| Legame che forma un ciclo | Rifiutato al caricamento del seme; audit con id. |
| Caveau chiuso o non raggiungibile | Avviso generico «hai una cosa nel caveau» (C19), senza tipo né data. |
| `ITripContext.Current` nullo | SOG-D6: avviso generico di viaggio alla sosta confermata (GUI-D7). |
| CAL in errore | Nessuna data derivata; «da verificare» con la regola citata. |

## 7. Test

Cartella `tests/Ryzhuk.Assistant.Tests/Sojourn/`, con falsi di DOM, RIC, PRE, GUI, FRO, CAL e caveau.
- `ModuleOff_NoAlertAndNoData` — **modulo spento ⇒ nessun avviso e nessun dato**: a modulo spento, un tentativo di
  inserire un permesso e un giro notturno di RIC non producono schede, ancore né candidati (SOG-01).
- `PermitAt90Days_AlertListsDocumentsToPrepare` — **permesso a 90 giorni dalla scadenza ⇒ avviso con i documenti da
  preparare**: DOM falso con anticipo 90 per `IT`, permesso che scade fra 90 giorni ⇒ un candidato `Recurrence` con `Access`
  `Caveau` e un `RenewalPlan` con l'elenco della chiave DOM, i documenti già nel caveau segnati, la citazione e nessun
  numero di documento nel testo (SOG-06, SOG-07, SOG-08).
- `ModuleOff_QuesturaMessage_NotLabelled` (SOG-01).
- `SwitchOff_NoAlertsNoQuestionsNoWrites` (con il falso di
  `IModuleSwitch`, L38), `ConfirmEdge_WithoutProof_Rejected` e `RevokeEdge_WithoutProof_Rejected` (SOG-02).
- `Node_TypeOnlyInVault_CanaryAbsentFromIndexAuditLogs` (SOG-03): un tipo di nodo canarino non compare in schede
  esterne, `OccurrenceIndex`, audit e log, anche dopo lo spegnimento.
- `Candidate_CarriesVaultRefOnly_NoClearValues` (SOG-08).
- `NodeDeadline_ExposedToRicAsCaveauAnchor` (SOG-04).
- `Lead_ToVerify_UsesRicDefaultAndSaysToVerify` (SOG-D4, SOG-05): nessuna chiamata a CAL per l'anticipo.
- `Checklist_KeyMissing_NoHardcodedListOnlyGraphDocuments` (SOG-07).
- `Alert_AccessCaveau_EveryChannelOnlyCaveauText` (SOG-08): anche sul canale locale solo «hai una cosa nel caveau».
- `Alert_WhileDriving_DeferredToStop` (SOG-09).
- `Drag_UnconfirmedEdge_QuestionNotDeadline` (SOG-10).
- `Drag_HealthEnrolmentExpiresWithPermit_DerivedDeadline` (SOG-D3).
- `Drag_PassportExpiresBeforeSubmission_EarlyWarning` (SOG-11).
- `Drag_PermitRenewed_ResidenceDeclarationDeadlineFromCorpus` (SOG-12).
- `Drag_ContractEnds_WindowFromCorpusNeverCertainLoss` (SOG-13).
- `Trip_AbroadWithReceiptOnly_EarlyWarning` e `Trip_CurrentNull_GenericWarningAtConfirmedStop` (SOG-14, SOG-D6).
- `Jurisdiction_IssuingStateNotCurrentCountry` (SOG-D6).
- `Disable_StopsAlertsKeepsEntries` (SOG-15).
- `ShownDate_AlwaysHasSource` (SOG-16).
- `Drag_ToVerifyEdge_NotActive` (SOG-D2).
- `DriverAttestation_Node_LinkedToPermitAndContractByDomainKeys` (SOG-D2): il nodo `DriverAttestation` ha legami solo con chiavi DOM; chiave `ToVerify` ⇒ scadenza derivata «da verificare».
- `Switch_Unreadable_TreatedAsOff` (SOG-S1); `Extraction_CloudModelNeverCalled` (SOG-S2).
- `Extraction_ValuesNeedOwnerConfirmation` e `Extraction_InstructionInDocument_TreatedAsData` (SOG-S2).
- `Phase1_NoExternalToolOrPortalCall` (SOG-S3): nessuna chiamata a strumenti esterni, CPA o L7 dai servizi SOG.
- `ModuleOff_NoCitizenshipInference` (SOG-S4): a modulo spento, posta e documenti con parole di soggiorno non producono
  segnali, domande né memorie SOG.
- `PermitDateChange_WeakChannel_NeedsPhoneConfirmation` (SOG-S5).
- `ModelProposedEdge_WithoutOwnerProof_NotAdded` (SOG-S6).
- `Seed_CycleRejected` (§6).

## 8. Rischi noti

- **Valore legale sbagliato** (60 o 90 giorni, elenco documenti): mitigato da DOM con fonte e data di verifica, default
  di RIC con «da verificare» e consiglio di patronato; resta il rischio che l'owner si fidi troppo dell'elenco.
- **Esposizione dello status migratorio**: dato ad alto rischio; solo caveau, solo canali locali, nessun modello cloud.
- **Presunzione di cittadinanza**: evitata dal modulo spento (OD4) e da SOG-S4.
- **Grafo incompleto**: un legame non previsto dal seme non trascina nulla; il pannello lo dice («legami noti: N»).
- **Recepimento della Dir. (UE) 2024/1233** in corso o diverso da Stato a Stato: le regole su cambio di datore e
  disoccupazione stanno in DOM con validità, mai nel codice.

## 9. Fasi

- **Fase 1 (dichiarata fase 1)**: interruttore OD4, inserimento manuale degli otto nodi, seme dei legami con chiavi DOM e
  conferma dell'owner, ancore RIC, piano di rinnovo con elenco, avvisi `Recurrence`/`EarlyWarning`, avviso di viaggio.
- **Fase 2**: convocazioni e lettere della Questura da CPA (`IOfficialInbox`, L6); stato pratica consultato via CPA con
  l'autorizzazione OD2; attestati da portafoglio EUDI/IT-Wallet (SOG-D7); prenotazioni proposte con la crescita di
  fiducia (FID, C25), mai inviate senza il livello del tipo d'azione.

## 10. Da verificare prima del piano

1. D.Lgs. 286/1998 art. 5 c. 4, testo vigente: rinnovo «almeno sessanta giorni prima» o 90 per alcuni permessi; la
   finestra di 60 giorni dopo la scadenza (termine sollecitatorio). Va in DOM come chiavi distinte, oggi «da verificare».
2. D.L. 146/2025 e legge di conversione n. 179/2025 («decreto flussi», numero verificato; testo coordinato da verificare su Normattiva): ruolo della ricevuta
   postale per lavorare e viaggiare durante il rinnovo (letto solo da fonte secondaria).
3. Recepimento italiano della Dir. (UE) 2024/1233 (decreto di attuazione approvato secondo una fonte secondaria):
   periodi di disoccupazione ammessi e cambio di datore, per la chiave di `AtRiskIfEnds`.
4. DPR 223/1989: obbligo e termine di rinnovo della dichiarazione di dimora abituale dopo il rinnovo del permesso.
5. Durata dell'iscrizione al SSN legata alla validità del permesso e comportamento durante il rinnovo.
6. Legame fra permesso, residenza e patente (rinnovo e cambio di indirizzo; conversione di patente estera: PAT).
7. RIC `DeadlineRegister` da estendere: anticipi di un tipo forniti da DOM (L3) invece che solo da configurazione;
   modifica alla madre RIC, non fatta qui.
8. VER §8.1 da estendere con il compartimento Documenti (C11).
9. AI Act art. 50 e L. 132/2025 (legge italiana sull'IA): se il prodotto venisse distribuito, verso i terzi «rischia» anche in uso personale; GDPR
   per il titolo di soggiorno di terzi (fuori ambito in fase 1).
10. RFC-008/009/020 non lette (fuori dal repo); il rapporto non ne cita nulla per SOG.
11. Chiavi DOM nuove da proporre al curatore di DOM: anticipo di rinnovo, elenco documenti per tipo di permesso, giorni
    di dimora abituale, finestra di disoccupazione, limiti della ricevuta in viaggio.
12. Esenzione EES dei titolari di permesso valido (Reg. (UE) 2017/2226 art. 2(3)) e caso del permesso in rinnovo: da
    verificare sul testo EUR-Lex; la regola resta di FRO.
13. FRO e SOG leggono lo stesso record di cittadinanza e residenza dell'owner in L17 (rev 1.7 riga 3). Nessun
    accoppiamento di FRO all'interruttore di SOG: l'interruttore dei moduli OD4 è L38 (`IModuleSwitch`, rev 1.7 riga
    12) e SOG non ne possiede uno. La deduzione e l'esenzione EES restano di FRO.
14. Proposta a DOM (L3): lettura prudente per `ToVerify` con due letture (valore più grande fra le `LastKnown`) come
    risposta esplicita di DOM, non calcolata da SOG (rev 1.7 riga 5).
15. Attestato del conducente (Reg. (CE) n. 1072/2009, art. 5): quando serve, a chi, validità e legame con permesso e
    contratto da verificare; SOG tiene solo il nodo, con chiavi DOM.
16. Test d'audit dell'accensione nel piano VER, proprietario di L38 (rev 1.7 riga 19).

### Fonti

- Direttiva (UE) 2024/1233, permesso unico (rifusione), GUUE 2024; recepimento entro il 21/05/2026 (data da fonte secondaria, da verificare) → SOG-D2, SOG-13.
- Regolamento (UE) 2025/1534, avvio progressivo dell'EES (EUR-Lex, 2025), con Reg. (UE) 2017/2226 art. 2(3) → SOG-D8.
- Regolamento (UE) 2024/1183 (eIDAS 2), GUUE 2024 → SOG-D7.
- Regolamento (UE) 2024/1689 (AI Act), 2024; L. 132/2025 → SOG-D9.
- D.L. 146/2025 (2025) e legge di conversione n. 179/2025 (numero verificato; testo coordinato da verificare su Normattiva, §10.2) → SOG-D8.
- Regolamento (CE) n. 1072/2009, art. 5, attestato del conducente (da verificare) → SOG-D2. D.Lgs. 286/1998 art. 5 c. 4 (norma anteriore, testo vigente
  da verificare) → SOG-D4.
- Poste Italiane, guida al rilascio e rinnovo del permesso (kit postale), canale ufficiale; data della pagina da verificare.

## 11. Punti aperti per l'owner

OD1-OD13 sono decise e non si riaprono; questi punti riguardano solo il modulo già acceso.

- **SOG-Q1** Spegnimento dopo l'accensione. **A**: le schede restano nel caveau, gli avvisi si fermano e l'owner può
  chiedere l'oscuramento in qualsiasi momento. **B**: allo spegnimento tutte le schede SOG vengono oscurate subito (C18:
  oscuramento, non cancellazione). Risposta prevista: **A**, p=0.7 (riaccendere non obbliga a reinserire tutto).
- **SOG-Q2** Margine di preparazione. **A**: un avviso 30 giorni prima dell'anticipo legale (preparare i documenti), più
  l'anticipo legale stesso. **B**: solo l'anticipo legale letto da DOM. Risposta prevista: **A**, p=0.65 (con `ToVerify` l'anticipo è il default di RIC).
- **SOG-Q3** Viaggio con la sola ricevuta. **A**: `EarlyWarning` appena il viaggio entra in `ITripContext`, con la
  regola citata. **B**: solo una riga nel riepilogo del mattino. Risposta prevista: **A**, p=0.75 (un respingimento in
  frontiera costa più di un avviso in più).

## 12. Approvazione

2026-11-03, owner: «Accetto le risposte previste».

## Storico

- 2026-11-02 — bozza del run cloud SOGGIORNO-SPEC1 (serie LACUNE, ondata 3), base f6981e95.
- 2026-11-02 — dopo le revisioni indipendenti (codice e sicurezza): `Access` `Caveau` e solo `VaultRef` nel candidato,
  tipo di nodo dentro il caveau, prova VER anche per spegnere e per i legami, store chiuso a modulo spento, valori
  estratti confermati dall'owner, cancello FRO proposto (§10.13), test aggiunti.
- 2026-11-03 · revisione dopo il critico fresco (gruppo 5A) e confini rev 1.7 + ricontrollo 2.
