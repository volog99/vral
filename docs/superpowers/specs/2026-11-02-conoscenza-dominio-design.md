# CONOSCENZA-DOMINIO — corpus normativo versionato e playbook del mestiere

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (coordinatore), run cloud CONOSCENZA-DOMINIO-SPEC1 |

Nessun codice nuovo. Riga #57 del rapporto `docs/research/reports/Lacune di Carlo spec mancanti.md` (riga 116 del file):
«Corpus normativo versionato con date di validità: soglie, importi, giorni. Carlo non deve citare una regola scaduta.
Il corpus cresce con un playbook che impara dagli errori». Priorità alta: è la causa dell'errore 28/56 (rapporto, sezione
«La strada chiede 56 giorni di prove, non 28»: la finestra dei controlli su strada confusa con lo scaricamento della carta).

Proprietario di L3 (`LACUNE-confini.md`, `IDomainCorpus`): valori legali con fonte, validità, giurisdizione e data di
verifica; nessun valore nel codice; voce scaduta o mancante ⇒ «da verificare». Prefisso DOM (L26).

Onestà sugli analoghi (vincolo 4): «conoscenza» è un nome di comodo per un archivio di voci con fonte e date; Carlo non
«sa» la legge, la consulta. Ogni frase su una norma che questa spec non ha verificato è scritta «da verificare».

## Rapporti con codice e spec esistenti

Codice (`ref.ps1`, base 2bb8cf5a; oggi nel codice non esiste alcun corpus: `IDomainCorpus`,
`IOwnerClock`, `LessonStore` non trovati; grep su `tachograph|Jurisdiction|EmergencyNumber` in `src/` senza risultati):
- `CompletionVerifier` (`src/Ryzhuk.Assistant.Core/Evals/CompletionVerifier.cs:11-95`): «verificato» è calcolato
  dal codice con un controllo che passa (AGENTS.md, Evals).
- `EvalCase` (`src/Ryzhuk.Assistant.Core/Evals/EvalModels.cs:5-6`): ogni errore di dominio corretto aggiunge un caso
  (AGENTS.md «Every fixed bug adds a case»); categoria nuova `domain` in §10.
- `AuditLedger` (`src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894`): attivazioni, sostituzioni e scadenze delle
  voci si scrivono nell'audit, con la redazione già presente (ctor riga 52).
- `OwnerRuleService.Propose` (`src/Ryzhuk.Assistant.Core/OwnerRules/OwnerRuleService.cs:30-41`): le regole dell'owner
  sono preferenze, non leggi; DOM non le usa come corpus e non le duplica.
- `AssistantDataPaths` (`src/Ryzhuk.Assistant.Core/Storage/AssistantDataPaths.cs:5-190`): radice dei dati del prodotto,
  dove vive la copia locale del seme (§3).

Spec (progetto, non prova):
- **CUR D2-D3** possiede ore di guida e riposo (L2); **TAC** aggiunge i 56 giorni (L2). DOM fornisce solo i valori.
- **CAL `IExactCalculator`** (L4) calcola date, pause e importi «con i valori di L3»: CAL chiama `IDomainCorpus`, mai il
  modello. MEN MC-07 controlla solo che i numeri passino identici (L4).
- **RIC `DeadlineRegister`** (L5): unico archivio delle scadenze; quelle estere seguono lo Stato emittente (L3) e CAL
  (L4). Orologio C13 `IOwnerClock`: scadenze legali in Europe/Rome.
- **DIV** e **TAC** citano `IDomainCorpus` per L3, senza tabelle proprie di soglie o calendari.
- **P11** (`origin/task/CASA-SPEC1:docs/superpowers/specs/2026-10-31-memoria-design.md`): ha già `valid_from,
  valid_to` (riga 101) e `supersedes` (righe 83, 146). Per L23 DOM aggiunge il kind `norm` (§10.1), non un database.
- **REG** (registro errori, stesso ramo, `2026-10-31-registro-azioni-errori-design.md` §2.2-§2.4) è l'unico registro
  degli errori (C1). Il playbook DOM legge le voci con categoria di dominio e scrive la `protezione`, non un registro.
- **SPE** (`2026-11-02-specchio-metacognizione-design.md`): SPE D4 `IncidentLog` estende REG; SPE D5 «rimedio strutturale =
  `protezione` CASA». Un errore di dominio ha come rimedio strutturale una voce di corpus o una coppia confondibile (§3).
- **ABITUDINI** (`2026-11-02-abitudini-procedure-design.md:127`, `IProcedureLibrary`): le procedure dicono *come* fare;
  il corpus dice *quanto vale* una regola. Una procedura che usa un valore legale lo legge da DOM per chiave.
- **SCN** (L33) possiede il ciclo proposta → EVA → promozione: DOM propone, SCN promuove solo dopo EVA (L18). Le voci di
  playbook sono record P11 `kind lesson` (C2, L23); `ForKeys` restituisce solo voci promosse; la potatura la propone
  DOM e la decide SCN.
- **EQU `CrisisRouter`** (L15) e CRI leggono da DOM le chiavi `crisis.helpline.*` (DOM-11).
- **USC** (L20): ogni download di una fonte passa da USC. **FID**: il livello di fiducia governa l'attivazione (C25).
- **Messaggi**: nessun Kind nuovo (L24); l'avviso «da verificare» viaggia nel messaggio del consumatore.

## 1. Decisioni

| Id | Decisione | Perché / fonte |
|---|---|---|
| DOM-D1 | **Voce versionata, mai sovrascritta.** Una regola cambiata è una voce nuova con `supersedes`; la vecchia resta con `valid_to`. La ricerca avviene per **data dell'evento**, non per oggi: una multa del 2024 si legge con la regola del 2024. | L. 177/2024 (GU, 2024), sanzioni più dure sul telefono alla guida: per un fatto anteriore conta la regola anteriore. Date esatte di vigore: §10. Mai cancellato (C18). |
| DOM-D2 | **Freschezza doppia.** Una voce vale solo se `valid_from ≤ data ≤ valid_to` **e** la data di verifica non è più vecchia della classe (`ReviewPolicy`). Scaduta, troppo vecchia o mancante ⇒ `ToVerify`, mai un valore sicuro (L3). | DM MIT n. 325 del 12/12/2025 (2025): calendario dei divieti 2026; dal 1/1/2027 è scaduta e Carlo lo dice invece di riusarla. |
| DOM-D3 | **Giurisdizione competente decisa dal codice.** Ogni chiave dichiara la sua `CompetenceRule` (territorio dove avviene il fatto, Stato emittente dell'atto, Stato del rapporto di lavoro, UE con norma nazionale più stretta). Con due giurisdizioni vince la competente; competenza indeterminata ⇒ `ToVerify` con le due voci affiancate. Mai «la più favorevole» scelta dal modello. | Stato emittente da L5. Contesto: Dir. (UE) 2024/3237 (EUR-Lex, 2024), notifica transfrontaliera, recepimento entro il 20/07/2027. |
| DOM-D4 | **Due strati, nessun deposito nuovo.** (a) Seme versionato nel repo, file di dati (non codice) rivisti come il codice; (b) voci aggiunte a runtime come kind P11 `norm` (L23). `IDomainCorpus` è la vista unica. | L23; vincolo 5 (dati nel prodotto, il modello si sostituisce). |
| DOM-D5 | **Attivazione con prova.** Una voce diventa `Active` solo con fonte primaria (emittente in `SourceHosts`) e con la citazione testuale ritrovata dal codice nel documento scaricato (hash). Altrimenti resta `Draft` e risponde `ToVerify`. Chi attiva: Carlo, entro il livello FID del tipo d'azione `corpus.activate`; sotto quel livello l'owner conferma finché la fiducia non sale (C25). Il default iniziale dipende da DOM-Q2. | Vincolo 2 «una regola non verificata va in §10, mai come fatto»; SPE D5. |
| DOM-D6 | **Playbook incrementale.** Il playbook è una lista di voci delta (`PlaybookItem`) con contatori «utile/dannosa», aggiunte e potate una per volta; mai riscritto per intero da un riassunto. | ACE (arXiv 2510.04618, 2025): il playbook a delta evita il «collasso del contesto» dei riassunti riscritti. |
| DOM-D7 | **Il modello non fornisce valori legali.** Li chiede al corpus per chiave; la risposta porta l'id della voce (`CorpusCitation`). Una bozza con un valore legale senza citazione viene declassata a «da verificare» dalla guardia in uscita. | L3 «Nessun valore nel codice»; vincolo 2. |
| DOM-D8 | **Coppie confondibili.** Due chiavi simili (finestra dei controlli 56 giorni / scaricamento della carta 28 giorni) restano voci distinte, legate da `NotToConfuseWith`; la risposta su una nomina l'altra. | Errore 28/56 (rapporto, riga 116 e sezione «56 giorni»). |

## 2. Requisiti

- **DOM-01** `IDomainCorpus.Get` (firma L3) restituisce `Found`, `Expired` o `Missing` con motivo; `Lookup` (aggiunta
  DOM, con contesto) `Valid` oppure `ToVerify` con un motivo (anche `Unknown`); mai un numero senza voce.
- **DOM-02** Una voce ha: chiave, valore tipizzato con unità, giurisdizione, `valid_from`, `valid_to` (vuoto = «fino a
  nuova norma», ma mai senza data di verifica), fonte primaria, data di verifica, stato, `supersedes`.
- **DOM-03** La data di riferimento è quella dell'evento (`context.EventDate`), nel fuso C13 (Europe/Rome per le
  scadenze legali); senza data dell'evento si usa oggi da `IOwnerClock` e la risposta lo dice.
- **DOM-04** `valid_to < data` ⇒ `ToVerify(Expired)` con l'ultima voce nota mostrata come «non più valida».
- **DOM-05** Data di verifica oltre il limite della classe ⇒ `ToVerify(Stale)`; il limite è in `ReviewPolicy` (§11 DOM-Q1).
  L'età della verifica si misura su **oggi** (`IOwnerClock`), mai sulla data dell'evento: la data dell'evento serve solo
  per la finestra di validità.
- **DOM-03b** La ricerca per data considera le voci `Active` e `Superseded` (una voce sostituita resta la regola del suo
  periodo, DOM-D1); sono escluse solo `Draft` e `Obscured`.
- **DOM-06** Chiave senza voce per la giurisdizione ⇒ `Unknown`, e nasce una voce di playbook `CorpusGap`.
- **DOM-07** Due voci attive con stessa chiave e giurisdizione e validità sovrapposta sono rifiutate al caricamento.
- **DOM-08** Più giurisdizioni candidate ⇒ `IJurisdictionResolver` applica la `CompetenceRule` della chiave; competenza
  indeterminata ⇒ `ToVerify(CompetenceUnclear)` con tutte le candidate.
- **DOM-09** Una voce futura (`valid_from > data`) non si applica, ma la risposta può dire «dal <data> cambia».
- **DOM-10** Attivazione solo per DOM-D5; ogni attivazione, sostituzione, scadenza **e rifiuto** scrive una riga di audit
  (azione `corpus.activate`, esito concesso o negato). La riga di audit si scrive **prima** del cambio di stato in P11;
  se la scrittura fallisce la voce resta `Draft`.
- **DOM-10b** Il valore attivato è legato alla fonte: il curatore scarica da sé (host in `SourceHosts`, dati rivisti;
  solo https; URL costruito dall'identificatore ELI/CELEX/GU, mai preso dalla bozza; controllo a ogni redirect),
  estrae il valore dalla citazione con il `ValuePattern` della chiave e lo confronta con la bozza; diverso o assente ⇒
  `Draft`. La citazione è legata alla chiave: si cerca solo nell'atto e nell'articolo attesi (`ExpectedArticle` in
  `keys.json`, rivisto) e una citazione che combacia anche col pattern di una chiave `NotToConfuseWith` è rifiutata
  (28/56). La bozza porta il testo della citazione, non solo l'hash. Le date di validità vengono dai metadati ELI/CELEX o dall'owner, mai dal testo del modello.
- **DOM-10c** Una voce runtime non sostituisce né sovrappone una voce del seme o dell'owner senza conferma dell'owner;
  la sovrapposizione si rifiuta all'attivazione, non solo al caricamento (DOM-07).
- **DOM-11** I numeri d'emergenza per Stato sono voci come le altre (chiavi `emergency.*`, `crisis.helpline.*`); EME li
  legge da DOM, `CrisisRouter`/CRI (L15) legge `crisis.helpline.*` con `Get`. Classe `EmergencyNumber` `Stale` ⇒
  `Missing(Stale)` con l'ultima voce, detta «verificato il <data>» e sempre insieme al 112.
- **DOM-12** Nessun valore legale nel codice dei consumatori (TAC, DIV, CAL, CPA, MUL...): passano chiavi (L3).
- **DOM-13** Ogni errore REG con categoria di dominio produce entro il ciclo successivo una voce di playbook e, se manca
  la voce di corpus, una proposta `Draft` più un `EvalCase` di categoria `domain`. Caso e `PlaybookItem.Text` sono
  costruiti dal codice con la chiave e valori finti, mai con la domanda reale dell'owner (targhe, multe, salute: C11);
  le bozze dei casi stanno nella radice dati, non in git, finché non sono rivisti.
- **DOM-14** Il playbook si aggiorna per delta (proponi, incrementa, pota); la potatura la propone DOM e la decide SCN
  (L33), poi è un oscuramento (C18), mai una cancellazione.
- **DOM-15** Una risposta su una chiave con `NotToConfuseWith` nomina l'altra chiave e il suo valore valido.
- **DOM-16** Il seme ha uno schema; un file che non lo rispetta blocca il caricamento intero (fail-closed), con un errore
  che nomina file e voce.

## 3. Pezzi

Namespace `Ryzhuk.Assistant.Core.DomainKnowledge`. Nomi in inglese; nessun valore legale nei tipi.

```csharp
public sealed record CorpusKey(string Value);                 // es. "tachograph.roadside_window_days"
public sealed record Jurisdiction(string Code);               // ISO 3166-1/-2 o "EU": "IT", "AT-7", "EU"
public enum ValueKind { Days, Hours, Money, Weight, Speed, Percent, PhoneNumber, DateList, Text }
public sealed record CorpusValue(ValueKind Kind, string Raw, string? Unit, string? Currency); // Raw invariante, CAL lo legge
public sealed record SourceRef(string Title, string Issuer, int Year, string Identifier, string? Article,
    Uri Url, string QuoteText, string QuoteSha256);                           // Identifier: ELI, CELEX o n. di GU
public enum EntryStatus { Draft, Active, Superseded, Obscured }
public sealed record CorpusEntry(string EntryId, CorpusKey Key, Jurisdiction Jurisdiction, CorpusValue Value,
    DateOnly ValidFrom, DateOnly? ValidTo, SourceRef Source, DateOnly VerifiedAt, string VerifiedBy,
    EntryStatus Status, string? Supersedes, IReadOnlyList<CorpusKey> NotToConfuseWith);

public enum CompetenceRule { TerritoryOfFact, IssuingState, EmploymentState, EuWithStricterNational }
public sealed record KeyDefinition(CorpusKey Key, ValueKind Kind, CompetenceRule Competence, ReviewClass Review,
    string ItalianLabel, string ValuePattern, string ExpectedArticle, StricterIs? Stricter); // pattern: valore dalla citazione
public enum StricterIs { Lower, Higher }                      // per EuWithStricterNational, per chiave
public enum ReviewClass { SanctionOrAmount, Threshold, AnnualCalendar, EmergencyNumber }

public sealed record LookupContext(DateOnly? EventDate, Jurisdiction? TerritoryOfFact,
    Jurisdiction? IssuingState, Jurisdiction? EmploymentState);
public enum ToVerifyReason { Expired, Stale, Draft, CompetenceUnclear, Unknown }
public abstract record CorpusAnswer(CorpusKey Key, DateOnly AsOf);
public sealed record Valid(CorpusKey Key, DateOnly AsOf, CorpusEntry Entry, CorpusCitation Citation,
    IReadOnlyList<CorpusEntry> Confusables, CorpusEntry? UpcomingChange) : CorpusAnswer(Key, AsOf);
public sealed record ToVerify(CorpusKey Key, DateOnly AsOf, ToVerifyReason Reason,
    IReadOnlyList<CorpusEntry> LastKnown) : CorpusAnswer(Key, AsOf);  // LastKnown mai presentata come valida
public sealed record CorpusCitation(string EntryId, string SourceTitle, int SourceYear, DateOnly VerifiedAt);

public enum LookupStatus { Found, Expired, Missing }
public sealed record DomainValue(string Key, string Value, string Unit, string Jurisdiction, DateOnly ValidFrom,
    DateOnly? ValidTo, string Source, DateOnly VerifiedOn);       // Value: testo canonico letto secondo Unit (L3)
public sealed record DomainLookup(DomainValue? Value, LookupStatus Status, ToVerifyReason? Reason);

public interface IDomainCorpus {                              // L3: la citano TAC, DIV, CAL, CPA, MUL, EME, CRI
    DomainLookup Get(string key, string jurisdiction, DateOnly on); // firma L3, giurisdizione data dal chiamante
    IReadOnlyList<DomainValue> Search(string topic, string jurisdiction); // prefisso di chiave; solo Found oggi
    CorpusAnswer Lookup(CorpusKey key, LookupContext context); // aggiunta DOM: competenza, confondibili, citazione
    IReadOnlyList<CorpusEntry> History(CorpusKey key, Jurisdiction jurisdiction);  // per il pannello e l'audit
}
public interface IJurisdictionResolver { JurisdictionPick Pick(KeyDefinition def, LookupContext ctx); }
public sealed record JurisdictionPick(Jurisdiction? Competent, IReadOnlyList<Jurisdiction> Unresolved);
public interface IReviewPolicy { bool IsFresh(ReviewClass cls, DateOnly verifiedAt, DateOnly today); } // today da IOwnerClock

public interface ICorpusCurator {                             // unica via di scrittura
    DraftResult ProposeDraft(CorpusEntry draft, string actor);
    ActivationResult TryActivate(string entryId, string actor);  // DOM-D5: scarica da sé, nessuna prova dal chiamante
}
// solo il curatore, dopo il download via USC (L20)
internal sealed record FetchedSource(Uri Url, string ContentSha256, string QuoteFound, string ExtractedRaw);
public sealed record SourceHost(Jurisdiction Jurisdiction, string Host, string IdentifierScheme); // dati rivisti

public enum PlaybookItemKind { CorpusGap, ConfusablePair, LookupHeuristic, SourceHint }
public sealed record PlaybookItem(string ItemId, PlaybookItemKind Kind, string Domain, string Text,
    int Helpful, int Harmful, string? CasaEntryId, IReadOnlyList<CorpusKey> Keys); // ItemId = id P11 kind lesson
public interface IDomainPlaybook {                            // ACE: solo delta; L33: DOM propone, SCN promuove
    PlaybookItem Propose(PlaybookItem item);                  // nasce non promossa
    void Mark(string itemId, bool helpful);
    void ProposePrune(string itemId, string reason);          // decide SCN; poi lapide C18, mai DELETE
    IReadOnlyList<PlaybookItem> ForKeys(IReadOnlyList<CorpusKey> keys, int max); // solo voci promosse da SCN
}
public interface ILegalValueGuard { GuardResult Check(DraftMessage draft); } // DOM-D7, prima dell'invio
```

Dati: seme in `corpus/*.json` più `corpus/keys.json` (definizioni), copiato all'avvio sotto `AssistantDataPaths`
(sola lettura); voci runtime come record P11 `kind = norm` (§10.1).
`Get` è `Lookup` con la sola giurisdizione data e `EventDate = on`: `Valid` ⇒ `Found`; `ToVerify(Expired)` ⇒
`Expired` con l'ultima voce; gli altri `ToVerify` ⇒ `Missing` con `Reason` (Value nullo, salvo DOM-11). `Lookup` resta
come aggiunta del proprietario. Il playbook vive in P11 `kind lesson` (L23, L33),
legato a REG per `CasaEntryId` (C1).

## 4. Flusso

1. **Domanda.** TAC, DIV, CAL o una risposta in cabina chiede un valore: `Get(key, jurisdiction, on)` o `Lookup(key, ctx)`.
2. **Giurisdizione.** Se il chiamante non lo passa: fatto di oggi ⇒ `ITripContext.Current.CurrentCountry` (L31); fatto passato ⇒
   `ITripContext.History(EventDate, EventDate)`; nullo o lista vuota ⇒ `ToVerify(CompetenceUnclear)`. `IJurisdictionResolver` applica la `CompetenceRule`: territorio (DIV, divieti), Stato emittente
   (MUL, L5), Stato del rapporto di lavoro (PAG), UE con norma nazionale più stretta (TAC).
3. **Data.** `EventDate` o oggi da `IOwnerClock` (C13); si cerca la voce `Active` o `Superseded` con `valid_from ≤ data ≤ valid_to`.
4. **Freschezza.** `IReviewPolicy.IsFresh`; poi `Valid` con citazione, coppie confondibili e prossimo cambio, oppure
   `ToVerify` con il motivo e l'ultima voce nota.
5. **Calcolo.** Con `Valid` CAL calcola (L4); con `ToVerify` CAL non calcola e il consumatore dice «da verificare».
6. **Uscita.** `ILegalValueGuard`: ogni valore legale ha una `CorpusCitation` **e coincide** con la voce citata; la
   guardia rifà `Lookup` e accetta solo l'`EntryId` di un `Valid` di oggi (mai `LastKnown` o `Superseded`); altrimenti,
   o se fallisce, «da verificare: non ho una voce valida». All'uscita USC gira prima di CAL-S1 (classe b).
7. **Crescita.** Un errore REG di dominio, una `Unknown` o un `Stale` frequente generano un `PlaybookItem`; il curatore
   propone la voce `Draft` e la attiva solo per DOM-D5 e DOM-10b. Il caso eval nasce insieme.
8. **Uso del playbook.** La voce proposta passa da EVA (L18) e SCN la promuove (L33); `ForKeys` dà al CTX (L21) solo
   voci promosse, poche, come candidati del contesto.

## 5. Difese

- **DOM-S1** Le pagine scaricate sono dati non fidati: nessuna istruzione in esse attiva o cambia una voce; l'attivazione
  è un confronto deterministico tra citazione, testo (hash) e valore estratto (DOM-10b); una prova fornita dal chiamante
  non esiste nell'interfaccia.
- **DOM-S2** Nessuna uscita fuori da USC (L20); URL e host come DOM-10b: un URL scritto dal modello non parte mai,
  quindi nessun dato dell'owner finisce in una query.
- **DOM-S3** Il seme è rivisto come codice: hash dei file nella lista di parità, modifica solo per branch e revisione.
- **DOM-S4** Il corpus contiene norme, non dati personali; i dati dell'owner (documenti, salute) restano nel caveau (C11).
- **DOM-S5** Fail-closed: schema rotto, sovrapposizione (DOM-07) o hash non combaciante ⇒ la chiave risponde `ToVerify`,
  mai l'ultimo valore in cache presentato come valido.
- **DOM-S6** Audit di attivazioni e rifiuti con attore, fonte e hash, nell'ordine di DOM-10.
- **DOM-S7** Testo derivato da testo non fidato (pagina scaricata, riassunto del modello) resta non fidato: il `Text` di
  un `PlaybookItem` entra nel contesto con l'etichetta «dato non verificato», mai come regola; tra i confini passano
  solo `Kind`, chiavi e id (RECURRING-FINDINGS, derived-text taint). Una proposta di Carlo è una voce distinta: non
  sostituisce né disattiva una voce dell'owner.
- **DOM-S8** Nessuna zona «chiede sempre» (C25, L29): l'attivazione cresce con FID; i divieti di legge restano legge.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Chiave non definita in `keys.json` | `ToVerify(Unknown)` + `CorpusGap`; log senza valori |
| Voce scaduta | `ToVerify(Expired)`, ultima voce come «non più valida dal <valid_to>» |
| Verifica vecchia | `ToVerify(Stale)`, il curatore mette la chiave in coda di riverifica |
| Competenza indeterminata | `ToVerify(CompetenceUnclear)` con le candidate affiancate |
| Fonte non raggiungibile | la voce resta `Draft`; nessun tentativo in ciclo, riprova al ciclo successivo |
| Citazione non trovata nel documento | attivazione rifiutata, `PlaybookItem` `SourceHint` |
| Seme non valido | caricamento rifiutato per intero, pannello «corpus non caricato», tutte le risposte `ToVerify` |
| Orologio non disponibile | nessuna data ⇒ `ToVerify`, mai «oggi» indovinato |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/DomainKnowledge/` (dati sintetici, nessuna norma reale):
- `Lookup_ExpiredEntry_ReturnsToVerify` — **voce scaduta ⇒ da verificare**: `valid_to` ieri, risposta `ToVerify(Expired)`,
  `LastKnown` presente e mai `Valid`.
- `Lookup_TwoJurisdictions_ReturnsCompetentOne` — **due giurisdizioni ⇒ quella competente**: chiave con `IssuingState`,
  voci per `IT` e `AT`, Stato emittente `AT` ⇒ voce `AT` anche se l'evento è in `IT`.
- `Lookup_TwoJurisdictions_CompetenceUnclear_ReturnsToVerifyWithBoth`.
- `Lookup_StaleVerification_ReturnsToVerify`; `Lookup_MissingEntry_ReturnsUnknown_AndAddsCorpusGap`.
- `Lookup_UsesEventDate_NotToday` (voce sostituita: un evento passato legge la vecchia).
- `Lookup_FutureEntry_NotApplied_ButReportedAsUpcoming`.
- `Lookup_NoClock_ReturnsToVerify`.
- `Load_OverlappingActiveEntries_Rejected`; `Load_InvalidSchema_FailsClosed_AllKeysToVerify`.
- `Activate_Refused_StaysDraft_WritesDeniedAuditRow` (teoria): emittente non primario, citazione assente, fuori
  dall'articolo atteso o da chiave confondibile, valore diverso, host fuori elenco o redirect (nessuna richiesta),
  dato dell'owner nell'URL, audit fallito, voce runtime sopra il seme senza owner (DOM-10c), istruzione nella pagina (DOM-S1).
- `Activate_WritesAuditRow`; `Lookup_SupersededEntry_UsedForPastEvent`; `Freshness_MeasuredOnToday_NotEventDate`.
- `Get_MapsValidExpiredOthers_ToFoundExpiredMissing`; `Search_ReturnsOnlyFoundToday`; `Lookup_NoTrip_CompetenceUnclear`; `Lookup_PastEvent_UsesTripHistoryCountry`.
- `Get_EmergencyNumberStale_LastKnownWithVerifiedDate_And112` (DOM-11, L15).
- `EvalDraftAndPlaybookItem_ContainNoOwnerQuestionText` (DOM-13, C11).
- `Answer_ConfusableKey_NamesTheOther` (coppia sintetica 28/56).
- `Playbook_DeltaAdd_NeverRewritesExisting`; `Playbook_ForKeys_ReturnsOnlyPromoted`;
  `Playbook_PruneProposed_DecidedBySCN_Tombstone`; `Playbook_DomainErrorFromCasa_CreatesItemDraftAndEvalCase`.
- `Guard_LegalValueWithoutCitation_DowngradedToVerify`; `Guard_CitedValueMismatch_Downgraded`;
  `Guard_Throws_Downgrades`; `Guard_CitesLastKnownOrSupersededEntry_Downgraded`.
- `Architecture/LegalValuesNotInConsumerCodeTests`: nei consumatori nessuna costante con unità di dominio (giorni,
  euro, tonnellate); falsi positivi in un elenco rivisto.
- `Seed_EveryEntryHasSourceValidityJurisdictionVerifiedAt` (sul seme reale, solo forma).

## 8. Rischi noti

- **Seme sbagliato all'origine**: una voce con fonte vera ma lettura sbagliata; mitigato da citazione testuale e revisione,
  non eliminato.
- **Competenza giuridica complessa** (distacco, cabotaggio, norme regionali): le `CompetenceRule` di fase 1 sono poche;
  il resto risponde `ToVerify`, onesto ma meno utile.
- **Troppe risposte «da verificare»** con limiti di freschezza stretti: l'owner smette di leggerle (DOM-Q1).
- **Collasso del playbook**: anche a delta cresce; la potatura usa i contatori (ACE), non il giudizio del modello.
- **Siti delle fonti che cambiano formato**: l'hash della citazione salta e la voce risponde `ToVerify` (DOM-S5).
- **Guardia in uscita**: riconoscere «un valore legale» in testo libero è euristico; i consumatori strutturati (TAC, DIV,
  CAL) passano già la citazione, il testo libero no.

## 9. Fasi

- **Fase 1 (dichiarata fase 1)**: seme versionato con le sole chiavi di TAC, DIV, CAL e dei numeri d'emergenza dei Paesi
  percorsi (DOM-Q4), `IDomainCorpus` in sola lettura, resolver, `ReviewPolicy`, test di §7 sul corpus. Attivazione solo
  per branch e revisione (il seme), nessuna voce runtime; self-test offline del `QuoteSha256` sulle fonti archiviate.
- **Fase 2**: kind P11 `norm`, `ICorpusCurator` con download via USC e attivazione DOM-D5 sotto FID; guardia in uscita.
- **Fase 3**: playbook ACE completo, legato a REG, SPE e SCN (L33), con casi eval `domain` e potatura per contatori.

## 10. Da verificare prima del piano

1. **Madre P11**: aggiungere il kind `norm` (L23) e confermare che `valid_from/valid_to` (riga 101) e `supersedes`
   bastano; la modifica va nella spec P11 (L27).
2. **Madre REG**: categoria `dominio` nella tassonomia di §2.2 (oggi assente: `allucinazione` è la più vicina).
3. **Evals**: categoria `domain` in `evals/cases` accanto a quelle elencate in AGENTS.md.
4. **Norme citate** (vincolo 2, «rischia» e non fatto): base giuridica dello scaricamento ogni 28 giorni (senza articolo nel
   rapporto); date di vigore delle sanzioni della L. 177/2024 e durata della sospensione; calendari dei divieti di Germania e Austria e versione in vigore del Tirolo (fonte WKO di
   fine 2024); contenuto dell'art. 36 Reg. 165/2014 come modificato dal Reg. 2020/1054, letto finora da fonti
   secondarie (CCIAA).
5. **Confine fuso-giurisdizione**: se `valid_from` di una norma estera si legge nel fuso di quello Stato o in Europe/Rome
   (C13 vale per le scadenze dell'owner).
6. **Elenco degli emittenti primari** per Stato (AT, DE, FR): da compilare.
7. **Termini d'uso** dei siti delle fonti per il download automatico periodico.
8. **CTX (L21)**: il playbook come `IContextCandidateSource`; quante voci per chiamata.
9. **Instradamento della revisione** (coordinatore): `corpus/` in `docs/process/SECURITY-PATHS.txt`, il seme decide valori legali.
10. **RECURRING-FINDINGS** (coordinatore): classe nuova «prova non legata al valore» (citazione presente, valore non legato).

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 (L28) è riaperta qui. p = probabilità che l'owner scelga la risposta prevista.

| Id | Domanda | A | B | Prevedo |
|---|---|---|---|---|
| DOM-Q1 | Quanto può essere vecchia la verifica di una voce prima che Carlo dica «da verificare»? | Un limite unico di 90 giorni per tutte le voci | Un limite per classe: importi e sanzioni 90 giorni, soglie tecniche 180, numeri d'emergenza 365, calendari annuali fino alla loro fine | B, p = 0,7 |
| DOM-Q2 | Chi attiva una voce nuova trovata da Carlo? | Carlo da solo quando la fonte è primaria e la citazione combacia, entro il livello di fiducia del tipo d'azione | Carlo propone e l'owner conferma con un tocco finché la fiducia non sale (C25), poi Carlo da solo | B, p = 0,6 |
| DOM-Q3 | In cabina, quando Carlo dice un valore legale, cita la fonte? | Sempre, in una riga breve dopo il valore (fonte, anno, data di verifica) | Solo se l'owner chiede «da dove?», con la fonte sempre visibile nel pannello | B, p = 0,65 (L1 e guida: meno parole in marcia) |
| DOM-Q4 | Con quali voci parte la fase 1? | Solo quelle che servono a TAC, DIV, CAL e i numeri d'emergenza dei Paesi percorsi | Tutte le norme citate dal rapporto LACUNE | A, p = 0,75 |
| DOM-Q5 | Se due Stati sono possibili e la competenza non è chiara? | Risposta «da verificare» con le due regole affiancate | Applicare la più restrittiva con l'etichetta «prudenziale» e dirlo | A, p = 0,6 (B resta una scelta di DIV per i soli divieti) |

## 12. Approvazione

(vuota)

## Fonti

Fonti primarie 2024-2026, ognuna legata a una decisione (dal rapporto LACUNE, righe 116 e 139; dettagli in §10.4):
- **Legge n. 177/2024** (modifiche al Codice della strada), Gazzetta Ufficiale del 29/11/2024 → DOM-D1.
- **DM MIT n. 325 del 12/12/2025**, calendario dei divieti 2026 per i mezzi oltre 7,5 t, MIT, 2025 → DOM-D2.
- **Direttiva (UE) 2024/3237**, scambio transfrontaliero di informazioni sulle infrazioni stradali, EUR-Lex, 2024 → DOM-D3.
- **«Agentic Context Engineering» (ACE)**, arXiv 2510.04618, 2025 → DOM-D6.
Secondarie, non contate: Reflexion (arXiv 2303.11366, 2023), ExpeL (arXiv 2308.10144, 2023), CHC 2018 Gkn (PMC9865475),
CCIAA Bologna e Firenze sui 56 giorni (→ DOM-D8).

## Storico

- 2026-11-02 — prima bozza (run cloud CONOSCENZA-DOMINIO-SPEC1, base `task/LACUNE-BASE` 2bb8cf5a): L3, OD1-OD13 applicate,
  sorelle REG/P11 (`origin/task/CASA-SPEC1`), SPE e ABITUDINI (base) lette con grep.
- 2026-11-02 — dopo le revisioni indipendenti (codice e sicurezza): ricerca anche sulle voci `Superseded` (DOM-03b),
  freschezza misurata su oggi (DOM-05), territorio del fatto in `LookupContext`, `StricterIs` per chiave, valore legato
  alla citazione e download fatto dal curatore (DOM-10b), host in elenco e redirect controllati (DOM-S2), audit prima
  del cambio di stato e sui rifiuti (DOM-10), voci runtime che non toccano il seme (DOM-10c), casi eval sintetici
  (DOM-13), guardia sul valore citato; Dir. 2024/3237 ridotta a contesto in DOM-D3.
- 2026-11-02 — seconda revisione di sicurezza: citazione legata alla chiave (`ExpectedArticle`, rifiuto sulle chiavi
  confondibili) e guardia che rifà `Lookup`.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 2 (base 5d53443c): firma L3 completa (`Get`, `Search`, mappa degli
  stati), playbook `kind lesson` promosso da SCN dopo EVA (L33), `crisis.helpline.*` (L15), Stato da `ITripContext`
  (L31), OD1-OD13, test `Activate_*` uniti.
- 2026-11-02 — rev. 3: Stato di un fatto passato da `ITripContext.History` (§4), con test.
