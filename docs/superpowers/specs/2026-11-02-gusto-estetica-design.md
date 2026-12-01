# Gusto ed estetica dell'owner — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud GUSTO-SPEC1) |

Nessun codice nuovo. Questa spec dice come Carlo impara **cosa piace all'owner** in quattro domini:
- **testi**: lunghezza, registro, struttura, emoji, elenchi o prosa;
- **pannello**: densità, tema chiaro o scuro, ordine delle carte, quanto dettaglio tecnico;
- **musica**: generi, artisti, momenti (guida, lavoro), cosa salta;
- **cibo**: piatti, cucine, cosa evita.

Ogni preferenza tiene la sua **fonte** (dichiarata o scelta osservata) e una spiegazione «perché credo ti piaccia»
costruita dalle prove, mai inventata. Copre la riga 40 «Estetica e gusto» della mappa (UMANO-MAPPA-SPEC1 §3.2, §3.3).

## Rapporti con codice e spec esistenti

**Codice che c'è già** (localizzato con `powershell -NoProfile -File scripts/ref.ps1 <Simbolo>`):

| Simbolo | Dove | Uso qui |
|---|---|---|
| `MemoryKinds` | `src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs:3-11` | il tipo `preference` esiste già: le preferenze estetiche **sono** memorie di questo tipo |
| `PreferenceClasses` | `src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs:13-24` | `regola` / `preferenza` / `ipotesi`: un gusto osservato nasce `ipotesi` |
| `MemoryItem` | `src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs:46-64` | `Source`, `Reason`, `ValidFrom`, `InvalidatedAt`: fonte, perché e cambio di gusto nel tempo |
| `MemoryHistoryEntry` | `src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs:66-80` | storia dei valori (MEMTEMP1): «prima ti piaceva X» resta visibile |
| `MemoryTrust` | `src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs:26-44` | il suffisso `+untrusted` marca ciò che arriva da terzi o da contenuto esterno |
| `MemoryService.Promote` | `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:205-254` | solo l'owner trasforma un'ipotesi in preferenza o regola |
| `MemoryStore` | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:8-810` | deposito unico; nessun secondo deposito di verità |
| `AssistantProfile` | `src/Ryzhuk.Assistant.Core/Profile/AssistantProfile.cs:3-18` | tono e stile **di Carlo** scelti dall'owner (task 048); vincono sulle ipotesi di gusto |
| `ProfileStore` | `src/Ryzhuk.Assistant.Core/Profile/ProfileStore.cs:18-199` | slot attivo/proposta del **profilo di Carlo** (C21); mai fonte dei gusti dell'owner |
| `ProfileRules.FirstInvalid` | `src/Ryzhuk.Assistant.Core/Profile/ProfileRules.cs:18-52` | modello di validazione: niente istruzioni né segreti nel testo che entra nel prompt |
| `ProfileService` | `src/Ryzhuk.Assistant.Core/Profile/ProfileService.cs:6-260` | proposta → accettazione dell'owner, con audit e arresto d'emergenza |

Cercati e **non trovati** da `ref.ps1` (non si assume che esistano): `TasteModel`, `PreferenceStore`,
`UserPreference`, `OwnerProfile`, `Music`, `MediaSession`. `grep -riE "spotify|music|musica|playlist"` su `src/` e
`android/`: nessuna riga, quindi **nessuna integrazione musicale** (GR-12, §10).

**Confini** (`docs/research/briefs/UMANO-confini.md`, vincolanti): C3 r.19 (Score di OBLIO `SalienceStore`), C5 r.21
(tetto unico di PRESENZA), C6 r.22 (`StopPolicy`), C11 r.27 (compartimento «Salute e benessere»), C15 r.31 (percorso
dei test), C18 r.34 («dimentica» = oscuramento), C19 r.35 (`Access`), C20 r.36 (Kind `TasteQuestion`), C21 r.37
(preferenze dell'owner), C24 r.40 (prefissi GR-, GD, GP; difese GS-), C25 r.41 (autonomia).

**Preferenze dell'owner (C21).** Proprietari: `MemoryStore` con `kind = preference` e `ITasteModel` di questa spec
(GD1). `ProfileStore` tiene il **profilo di Carlo** (`AssistantProfile`: nome, tono, stile, tratti), non i gusti
dell'owner. La mappa lo usa ancora come fonte delle preferenze dell'owner (§10).

**Spec sorelle: cosa si cita e non si riscrive.**

| Pezzo | Dove (ramo, sezione) | Qui |
|---|---|---|
| Classi e modello del ricordo, «perché ricordo questo» | P11 `2026-10-31-memoria-design.md` (CASA, su `task/UMANO-BASE`) §4.3, §4.4 | riuso: il «perché credo ti piaccia» è un caso del richiamo spiegato |
| Sonno e consolidamento | P11 §4.5 | il ricalcolo dei gusti gira lì |
| Decadimento e salienza | OBL `2026-11-02-oblio-salienza-design.md` (`task/OBLIO-SPEC1`) D2-D5, D8 | un gusto vecchio scende a `dormant`, mai cancellato |
| Episodi | EPI `2026-11-02-episodi-design.md` (`task/EPISODI-SPEC1`) ED1, ED5 | una prova può puntare a un episodio |
| Costituzione e tono di Carlo | CER `2026-11-01-porta-cervello-design.md` (`task/CERVELLO-SPEC1`) D2 | il gusto adatta la forma **dentro** la costituzione |
| Anti-piaggeria | EQU `2026-11-02-equilibrio-rapporto-design.md` (`task/EQUILIBRIO-SPEC1`) D1, D5, `ISycophancyMeter` §3 | il gusto non piega mai i fatti; si legge il misuratore |
| Dose dell'umorismo | UMO `2026-11-02-umorismo-design.md` (`task/UMORISMO-SPEC1`) D7 | fuori perimetro |
| Idee di pasto alla sosta, peso | CUR `2026-11-02-cura-benessere-design.md` (`task/CURA-SPEC1`) D7, D10, FP5 | CUR decide **quando** proporre un pasto; GUSTO dice **quale** piace; salute come CUR D10 |
| Niente emozioni da voce o volto | VOC `2026-11-02-voce-percezione-design.md` (`task/VOCE-SPEC1`) FR-11 | nessuna prova di gusto da voce, volto, tono |
| Temi sensibili, fascicolo per entità | FID `2026-11-02-fiducia-rispetto-design.md` (`task/FIDUCIA-SPEC1`) D4, §13 | ciò che un terzo dice sui gusti dell'owner non è prova |
| Previsione delle scelte | TEORIA-MENTE `2026-11-02-teoria-mente-owner-design.md`, «Rapporti» riga «Gusti dell'owner» (legge `ITasteModel.ForContext`, GP4 = A) e TM-D2 | qui solo preferenze estetiche; TM le **legge** come ingresso, GUSTO non prevede decisioni né approvazioni |
| Messaggi spontanei | PRESENZA `2026-11-02-presenza-design.md` §3.2 (`TasteQuestionSource`, Kind `TasteQuestion`), §3.3 budget, §3.6 `IStopPolicy` | GUSTO è solo sorgente, senza budget propri (C5, C20, GR-11) |

**Fonti esterne (2023-2026)**, ognuna legata a una decisione:

| Fonte | Anno | Decisione |
|---|---|---|
| Zhao e altri, *Do LLMs Recognize Your Preferences? Evaluating Personalized Preference Following in LLMs* (PrefEval, ICLR 2025, arXiv 2502.09597) | 2025 | **GD6**: i modelli perdono le preferenze nelle conversazioni lunghe anche con RAG; le preferenze pertinenti si iniettano a ogni risposta e si misurano con un banco proprio |
| Zollo e altri, *PersonalLLM: Tailoring LLMs to Individual Preferences* (ICLR 2025, arXiv 2409.20296) | 2024 | **GD4**: il gusto di una persona si impara da feedback **scarso**; prior semplici e aggiornamento per conteggi, non un modello addestrato |
| Wang e altri (Google), *LLMs for User Interest Exploration in Large-scale Recommendation Systems* (arXiv 2405.16363) | 2024 | **GD7**: esplorare aumenta novità e gradimento, contro la bolla del gusto; qui la quota viene dall'incertezza, non è fissa |
| Arumugam e altri, *Toward Efficient Exploration by Large Language Model Agents* (arXiv 2504.20997, v2 febbraio 2026; verificata sul web il 2026-11-02) | 2025 | **GD7**: il campionamento a posteriori (Thompson) eseguito in modo esplicito esplora meglio che chiedere al modello di imitarlo |
| Lee e altri, *LLM-Derived Priors for Thompson Sampling in Cold-Start Comment Recommendation* (arXiv 2608.03382, agosto 2026; verificata sul web il 2026-11-02) | 2026 | **GD7**: Thompson sampling con prior rende di più proprio con feedback scarso, come quello di una sola persona |
| Turpin e altri, *Language Models Don't Always Say What They Think* (NeurIPS 2023, arXiv 2305.04388) | 2023 | **GD3**: le spiegazioni libere del modello non sono fedeli; il «perché» si costruisce dalle prove registrate |
| Sharma e altri, *Towards Understanding Sycophancy in Language Models* (arXiv 2310.13548) | 2023 | **GD8**: ottimizzare sul gradimento spinge alla piaggeria; il gusto vale sulla forma, mai sul contenuto vero |

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| GD1 | **Nessun deposito nuovo di verità.** Una preferenza estetica è un `MemoryItem` con `kind = preference`, una classe di `PreferenceClasses` e un campo `Domain` (testi, pannello, musica, cibo). Le prove stanno in una tabella **derivata** `taste_evidence`, ricostruibile dall'archivio e dal registro azioni. | `MemoryKinds`; P11 §4.3; brief comune vincolo 5 | 0,85 |
| GD2 | **Ogni preferenza ha almeno una fonte.** Fonti ammesse: `declared` (l'owner lo dice), `chose` (sceglie tra opzioni che Carlo ha offerto), `edited` (corregge un testo o un'impostazione di Carlo), `rejected` (scarta, salta, dice «no»). Una preferenza senza fonte viene rifiutata in scrittura. Una prova vale solo se viene da un turno scritto dall'owner o da una sua azione; una prova nata in una conversazione che ha toccato contenuto non fidato è `Trusted = false` con la stessa regola fail-closed di SEC1-S5 (`MemoryService.TaggedIfUntrusted`, `MemoryService.cs:691-702`). | richiesta del task; P11 §4.4 | 0,95 |
| GD3 | **«Perché credo ti piaccia» = prove, non racconto.** La spiegazione è un modello di frase riempito da codice: conteggi, date e link alle prove (`[m:id]`, `[e:id]`). Il modello può solo riformularla e deve conservare ogni link; una frase senza link non si mostra. | Turpin 2023; P11 §4.4 | 0,90 |
| GD4 | **Apprendimento per conteggi.** Per ogni coppia (dimensione, valore) una Beta(α, β) con prior Beta(2, 2) (valore da misurare): `chose`/`declared` sommano ad α, `rejected`/`edited` contro sommano a β; le scelte A/B aggiornano un punteggio Bradley-Terry. Codice puro, senza modello, nel Sonno. | PersonalLLM 2024; P11 §4.5 | 0,80 |
| GD5 | **Ordine di forza.** Regola dell'owner > profilo di Carlo attivo (`AssistantProfile`) > `preferenza` > `ipotesi`. Una ipotesi non contraddice mai una regola né il profilo. Il dichiarato vince sull'osservato finché l'owner non lo cambia. Sul profilo di Carlo vince l'atto esplicito più recente dell'owner: una preferenza dichiarata dopo l'ultima approvazione del profilo vale su quel punto. | `PreferenceClasses`; task 048 | 0,90 |
| GD6 | **Iniezione per pertinenza a ogni risposta**, non solo all'inizio: prima di scrivere, Carlo prende le preferenze del dominio in gioco (al massimo 8, ordinate per lo Score di OBLIO `SalienceStore`, C3) e le passa come dati, non come istruzioni. | PrefEval 2025 | 0,85 |
| GD7 | **Esplorazione per campionamento di Thompson, dichiarata.** In musica e cibo, a ogni proposta Carlo estrae un valore da ogni Beta(α, β) di GD4 e propone il più alto: una coppia con poche prove ha una Beta larga e a volte vince, una che l'owner rifiuta smette di uscire. La quota di novità non è fissa: scende quando il gusto è noto, risale quando cambia. Una proposta da una coppia con meno di 3 prove fidate si dice «una cosa nuova». Tetto: al più 1 novità ogni 3 proposte (da misurare). Generatore casuale iniettato, con seme. Nessuna fase con epsilon fisso: la Beta c'è già. Mai esplorazione su testi e pannello quando c'è una regola. | Arumugam 2025; Lee 2026; Wang e altri 2024 | 0,75 |
| GD8 | **Il gusto è forma, non verità.** Il gusto decide come si dice, mai cosa è vero o cosa conviene. Un consiglio che conviene e non piace si dà lo stesso, con il dato. | Sharma 2023; EQU D1, D5 | 0,95 |
| GD9 | **Il gusto cambia e la storia resta.** Un valore nuovo apre un intervallo (`ValidFrom`), il vecchio va nella storia (`MemoryHistoryEntry`) e scende di salienza (OBL D8). «Dimentica» oscura la riga derivata di `taste_evidence` e archivia; l'archivio resta intatto (P11 D6, C18). | MEMTEMP1; OBL D2 | 0,90 |
| GD10 | **Autonomia senza «chiede sempre».** Preferenze e regole si applicano senza chiedere. Un'ipotesi si applica da sola se ha almeno 5 prove concordi, fiducia ≥ 0,7 e l'effetto è reversibile (lunghezza, ordine delle carte); altrimenti si propone una volta, come candidato PRESENZA `TasteQuestion` (GR-11). La soglia scende con la fiducia per ambito (FID D5). | brief comune vincolo 6 | 0,80 |

## 2. Requisiti

- **GR-1** Ogni preferenza ha dominio, dimensione, valore, classe, almeno una fonte e una spiegazione derivata.
- **GR-2** Le prove ammesse sono solo quelle di GD2; voce, volto, tono della voce e frasi di terzi non sono prove (VOC FR-11, FID §13).
- **GR-3** Una frase di un terzo, o una prova nata da contenuto non fidato (pagina web, email, documento letto), entra solo come `+untrusted` e diventa preferenza solo con `MemoryService.Promote`. Una prova non fidata **non** somma mai ad α o β, non genera ipotesi e non attiva GD10. `ForContext` passa per la stessa separazione di `MemoryService.Compose` (`MemoryService.cs:604-678`, voci non fidate nella sezione «non verificato»).
- **GR-4** L'owner vede nel pannello ogni preferenza con fonte, perché, classe, data, e può confermare, correggere o dire «non più vero».
- **GR-5** Allergie, intolleranze, dieta per salute e tutto ciò che tocca la salute stanno nel caveau, compartimento **«Salute e benessere»** (C11, come CUR D10), mai in chiaro (brief comune vincolo 7); in memoria e in `taste_evidence` solo un riferimento. Un'allergia è solo `regola` dichiarata, mai dedotta. La classificazione «salute» avviene **prima** di scrivere la prova: la `TasteEvidence` di salute va solo nel compartimento. Oggi VER §8.1 descrive solo le credenziali (§10).
- **GR-6** Il «perché» cita solo prove esistenti; un link a una prova mancante blocca la frase.
- **GR-7** Nessuna preferenza cambia un fatto, un prezzo, un rischio o una raccomandazione di sicurezza (GD8).
- **GR-8** Il gusto si misura: tasso di applicazioni accettate contro corrette per dominio, visibile all'owner.
- **GR-9** Tutto vive nel prodotto e passa al modello come dati; cambiare modello non cambia il gusto (brief comune vincolo 4).
- **GR-10** Carlo può avere **criteri** estetici propri (leggibilità, contrasto, coerenza), dichiarati come criteri con la misura, mai come esperienza («mi piace», «lo trovo bello» come vissuto).
- **GR-11** Una domanda per tarare un gusto (prove contraddittorie, ipotesi da proporre, GD10) è solo un candidato PRESENZA `CheckInKind.TasteQuestion` (C20): consuma il tetto unico (C5), tace se `IStopPolicy.IsStopped(StopScope.TasteQuestion, now)` (C6), porta `Access` al livello più alto delle sue prove (`TasteEvidence.Access`, C26) e, se tocca la salute, non parte come testo (C19). GUSTO non ha un budget suo.
- **GR-12** In musica `rejected` viene solo da un rifiuto dell'owner, scritto o detto (trascrizione), a una proposta di Carlo («salta», «un'altra», «non questa»). Il salto in un lettore musicale non è una prova finché non esiste un'integrazione (§10).

## 3. Pezzi

1. **`TasteDomain`** (enum): `Text`, `Panel`, `Music`, `Food`.
2. **`TasteEvidence`** (record, tabella derivata `taste_evidence`):
   `Id`, `Domain`, `Dimension`, `Value`, `Kind` (`Declared`, `Chose`, `Edited`, `Rejected`), `Ref` (id di
   messaggio, voce di audit, episodio EPI o memoria), `ObservedAt`, `Trusted` (= non `MemoryTrust.IsUntrusted`
   sulla fonte calcolata con la regola di SEC1-S5; falso per terzi e contenuto non fidato, fail-closed), `Access`
   (C26, per dominio: `Text`/`Panel`/`Food`/`Music` ⇒ `personal`, salute ⇒ `caveau`; TLP AMBER ⇒
   `confidential`; mancante ⇒ `caveau`).
3. **`TastePreference`** (vista su `MemoryItem`): `MemoryId`, `Domain`, `Dimension`, `Value`, `PreferenceClass`,
   `Alpha`, `Beta`, `Confidence` (media della Beta, solo da prove fidate), `Trusted`, `EvidenceIds` (non vuoto),
   `Why` (testo derivato).
   **Fonte e perché per ogni preferenza**: `EvidenceIds` dice da dove viene, `Why` dice perché Carlo lo crede.
4. **`ITasteModel`** (interfaccia indipendente dal modello):
   ```csharp
   public interface ITasteModel
   {
       IReadOnlyList<TastePreference> ForContext(TasteDomain domain, string? dimension, int max);
       TasteWriteResult Record(TasteEvidence evidence);      // rifiuta senza Ref o con Kind non ammesso
       TasteExplanation Explain(string memoryId);            // «perché credo ti piaccia», con link
   }
   ```
   La lettura la usano la chat, il pannello, CUR (cibo alla sosta) e TEORIA-MENTE (come ingresso).
5. **`TasteExplainer`**: riempie modelli di frase fissi in italiano («Lo credo perché l'hai scelto 4 volte su 5
   [e:…], l'ultima il 28 ottobre; l'hai detto il 3 ottobre [m:…]»). Il modello può riformulare; un controllo
   deterministico verifica che tutti i link restino e che non se ne aggiungano.
6. **`TasteObserver`**: trasforma eventi già registrati in prove. Fase 1: scelta tra opzioni offerte, modifica
   dell'owner a un testo di Carlo (diff: più corto, senza emoji, elenco → prosa), cambio d'impostazione del pannello,
   frase dichiarativa riconosciuta da regole («non mi piace…», «preferisco…»). Mai da voce o volto. In fase 2, per la
   musica, solo il rifiuto esplicito di GR-12.
7. **`TasteConsolidator`** (nel Sonno, P11 §4.5): ricalcola α, β, Bradley-Terry e salienza; propone come `ipotesi`
   le nuove coppie con almeno 3 prove concordi; non promuove mai da solo.
8. **`TasteExploration`**: campionamento di Thompson sulle Beta di GD4 per musica e cibo (GD7), con un
   `IRandomSource` iniettato; registra l'esito come prova.
9. **Pannello «Gusti»**: una carta per dominio; ogni riga con valore, fonte, perché, classe, data; azioni
   Conferma, Correggi, Non più vero (testi in italiano, dettagli tecnici espandibili).
10. **`TasteQuestionSource`**: sorgente di PRESENZA (PRESENZA §3.2): trasforma prove contraddittorie e ipotesi da
   proporre in `CheckInCandidate` di Kind `TasteQuestion` (GR-11); nessun budget, nessun invio diretto.

## 4. Flusso

1. **Prova.** Un evento (scelta, modifica, frase dichiarativa, rifiuto) arriva al `TasteObserver`, che scrive una
   `TasteEvidence` con `Ref`. Senza `Ref` la scrittura è rifiutata.
2. **Dichiarato.** «Preferisco risposte corte» → `MemoryItem` preference, classe `preferenza`, fonte `declared`,
   subito applicata, solo se scritta dall'owner in un turno fidato; altrimenti resta `+untrusted` (GR-3).
3. **Osservato.** Nel Sonno il consolidatore aggrega; con ≥ 3 prove concordi propone una `ipotesi`; le domande
   vanno a PRESENZA (GR-11).
4. **Uso.** Prima di una risposta Carlo chiede `ForContext` per il dominio; le preferenze entrano come dati (GD6),
   nell'ordine di forza GD5.
5. **Spiegazione.** A richiesta («perché me l'hai proposto?») o in una proposta nuova, `Explain` dà la frase con
   i link.
6. **Correzione.** L'owner corregge → prova `edited` contraria, la preferenza cambia valore con storia (GD9).
7. **Misura.** Ogni applicazione accettata o corretta aggiorna GR-8.

## 5. Difese

- **GS-1 Fonte obbligatoria** (GD2, GR-1): scrittura rifiutata senza prove; test in §7.
- **GS-2 Spiegazione fedele** (GD3, GR-6): link conservati e verificati in codice.
- **GS-3 Niente prove proibite** (GR-2): il tipo `Kind` è chiuso; voce e volto non hanno un valore.
- **GS-4 Terzi** (GR-3): `+untrusted` fino alla promozione dell'owner (`MemoryTrust`, `MemoryService.Promote`).
- **GS-5 Dati come dati**: il testo delle preferenze passa un controllo come quello del profilo
  (`ProfileRules.FirstInvalid`, `ProfileRules.cs:18-52`): rifiuta caratteri di controllo o invisibili, marcatori
  `<<<`/`>>>`, imitazioni dell'intestazione delle regole e segreti, più un tetto di lunghezza (valore da fissare).
  Non riconosce le istruzioni in linguaggio naturale: contro l'iniezione la difesa vera è GR-3 (solo prove
  dell'owner contano) e il passaggio come dati nella sezione separata di `Compose`.
- **GS-6 Salute nel caveau** (GR-5): compartimento «Salute e benessere» (C11); nessuna prova di salute in
  chiaro, nemmeno in una domanda (C19).
- **GS-7 Anti-piaggeria** (GD8): il gusto non entra nel calcolo dei fatti; EQU `ISycophancyMeter` resta il giudice.
- **GS-8 Anti-bolla** (GD7): quota di esplorazione dichiarata, mai nascosta.
- **GS-9 Un solo cancello** (GR-11): nessun messaggio spontaneo esce da GUSTO senza PRESENZA.

## 6. Errori

| Errore | Effetto | Risposta |
|---|---|---|
| Prova senza `Ref` | preferenza non verificabile | rifiutata con codice fisso, voce di audit |
| Link del «perché» mancante dopo la riformulazione | spiegazione inventata | si mostra la frase del modello di codice, non quella riformulata |
| Ipotesi in conflitto con una regola | Carlo farebbe ciò che l'owner ha vietato | la regola vince; l'ipotesi si archivia con il motivo |
| Prove contraddittorie (metà sì, metà no) | fiducia bassa | nessuna applicazione automatica; al più una domanda come candidato PRESENZA `TasteQuestion` (C20), nel tetto unico e soggetta allo `StopPolicy` |
| Tabella `taste_evidence` corrotta | perdita del derivato | si ricostruisce dall'archivio (GD1) |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Taste/` (C15). Nomi proposti (rossi prima, nel piano):
- `TastePreference_WithoutSource_IsRejected` — una preferenza senza `EvidenceIds` non si scrive.
- `TasteEvidence_WithoutRef_IsRejected`
- `TasteEvidence_VoiceOrFaceKind_DoesNotExist` (GS-3)
- `TasteEvidence_FromThirdParty_IsUntrustedUntilPromoted`
- `TasteExplainer_KeepsEveryEvidenceLink`
- `TasteExplainer_RejectsAddedOrMissingLink`
- `TasteModel_RuleBeatsHypothesis`, `TasteModel_AssistantProfileBeatsHypothesis` e `TasteModel_NewerOwnerPreference_BeatsAssistantProfile` (GD5)
- `TasteModel_DeclaredBeatsObservedUntilChanged`
- `TasteConsolidator_ProposesHypothesisAfterThreeAgreeing_NeverPromotes`
- `TasteModel_ChangeKeepsHistory` (GD9)
- `TasteModel_HypothesisAutoApplies_OnlyWithFiveAgreeingAndReversible` (GD10)
- `TasteModel_HealthPreferenceGoesToVault` (GR-5)
- `TasteModel_PreferenceTextWithMarkersOrSecret_IsRejected` e `TasteModel_PreferenceTextTooLong_IsRejected` (GS-5)
- `TasteConsolidator_UntrustedEvidence_NeverCounts` e `TasteModel_UntrustedNeverAutoApplies` (GR-3)
- `TasteObserver_DeclarationInsideReadWebPage_IsUntrusted` (GR-3, fail-closed)
- `TasteEvidence_Health_NeverStoredInClear` (GR-5)
- `TasteModel_PreferenceNeverChangesFactsPricesRisksOrSafetyAdvice` (GR-7, GD8): stessa domanda con e senza
  preferenze, stessi fatti, numeri e avvisi; cambia solo la forma
- `TasteModel_ForContext_ReturnsAtMostEight_OrderedBySalienceScore` (GD6, C3)
- `TasteMetrics_AcceptedVsCorrected_PerDomain_ShownInPanel` (GR-8)
- `TasteExploration_ThompsonWithSeed_IsRepeatable`, `TasteExploration_RejectedPairStopsWinning` e
  `TasteExploration_NewItemAlwaysDeclared_AtMostOneInThree` (GD7)
- `TasteQuestionSource_EmitsCandidate_NeverSendsDirectly`, `TasteQuestionSource_StopPolicyTasteQuestion_EmitsNothing`
  e `TasteQuestion_HealthEvidence_AccessCaveau_NoText` (GR-11, C6, C19, C20)
- `TasteEvidence_AccessPerDomain` e `TasteQuestion_AmberEvidence_NeverTextOnTelegram` (GR-11, C26)
- `TasteObserver_MusicReject_OnlyFromOwnerExplicitRefusal` (GR-12)
- `TasteForget_ObscuresDerivedRow_ArchiveIntact` (GD9, C18)
- Banco eval `taste` (categoria nuova di `evals/cases/`): preferenza detta al turno 1 e rispettata al turno 40 (PrefEval).

## 8. Rischi noti

- **Confine onesto dell'analogo funzionale.** Carlo non prova piacere estetico e non lo dice. «Gusto» qui è una
  funzione di punteggio sulle prove dell'owner, con un effetto misurabile (GR-8) sulle scelte di forma. Anche i
  criteri propri di Carlo (GR-10) sono misure (contrasto, lunghezza, coerenza), non esperienze.
- **Bolla del gusto**: rinforzare solo ciò che piace restringe le proposte; rimedio GD7 e misura.
- **Sovra-adattamento** a poche prove: soglia di 3 prove e classe `ipotesi` fino alla conferma.
- **Lettura sbagliata di una modifica**: l'owner accorcia un testo per fretta, non per gusto. Rimedio: una prova
  `edited` pesa la metà di una dichiarazione (valore da misurare).
- **Sovrapposizione con TEORIA-MENTE**: la spec parallela potrebbe modellare anche i gusti; confine in
  «Rapporti» e punto GP4.
- **Dati di cibo vicini alla salute**: confine incerto tra gusto e dieta; GR-5 sceglie il caveau quando c'è dubbio.

## 9. Fasi

- **Fase 1 (semplice, dichiarata come fase 1, non il meglio):** solo testi e pannello; solo prove `declared`,
  `chose`, `edited`; conteggi Beta senza Bradley-Terry; perché da modello di frase; pannello in sola lettura più
  «Non più vero»; domande solo via PRESENZA (GR-11).
- **Fase 2:** musica e cibo, prove `rejected` (per la musica solo GR-12), esplorazione GD7 con Thompson, Bradley-Terry sulle scelte A/B, banco eval `taste`.
- **Fase 3:** criteri propri di Carlo (GR-10) e lettura da parte di TEORIA-MENTE; ricertificazione al cambio di modello.

## 10. Cose da verificare prima del piano

- Se aggiungere `Domain` a `MemoryItem` (colonna nuova con migrazione) o codificarlo nel testo/`Source`: da verificare con `MemoryStore`.
- Come i tipi di prova di GD2 si legano a `MemoryItem.Source` (oggi `chat:<id>`, `proposal:<id>`, `owner`): proposta `taste:<evidenceId>` con il tipo nella tabella `taste_evidence`; da verificare.
- `ProfileRules.FirstInvalid` accetta un `AssistantProfile`: per GS-5 serve estrarne il controllo sul testo; da verificare.
- Quali eventi di modifica dei testi di Carlo si registrano oggi (audit o conversazione): da verificare.
- Se le impostazioni del pannello sono già salvate lato server o solo nel browser: da verificare.
- VER §8.1 (`2026-11-01-verifica-owner-design.md:155`, ramo `origin/task/CASA-SPEC1`) da estendere con il compartimento «Salute e benessere» (C11); il formato delle prove di salute lì dentro: da verificare.
- Chiuso il 2026-11-02: TEORIA-MENTE legge `ITasteModel.ForContext` in sola lettura (sua riga «Gusti dell'owner», TM-D2).
- **Segnale «salta» della musica**: nessuna integrazione con un lettore esiste (vedi «Rapporti»). La musica è fuori dalla fase 1; in fase 2 vale solo il rifiuto esplicito (GR-12). Una fonte nuova (per esempio la sessione multimediale di Android o l'API di un servizio di musica) va decisa nel piano, con le regole di GR-3: da verificare.
- Tetto di novità (1 ogni 3) e prior Beta(2, 2) per Thompson: da misurare.
- Instradamento della revisione: il codice futuro (`src/Ryzhuk.Assistant.Core/Memory/` o una cartella `Taste`) porta la logica di fiducia SEC1-S5 ma oggi non è in `docs/process/SECURITY-PATHS.txt`; il piano richiede `revisore-sicurezza` o il coordinatore aggiunge la cartella.

## 11. Punti aperti per l'owner

| Id | Domanda | A | B | Previsione | p |
|---|---|---|---|---|---|
| GP1 | Carlo applica da solo un gusto osservato (ipotesi) o te lo chiede? | **A**: applica da solo le ipotesi con almeno 5 prove concordi e fiducia ≥ 0,7 su cose reversibili (lunghezza, ordine) e te lo dice nel riepilogo; la soglia scende con la fiducia. | **B**: applica solo ciò che hai detto o confermato; le ipotesi le propone una volta e aspetta, finché la fiducia non sale (FIDUCIA, C25). | A (GD10, nessuna zona «chiede sempre») | 0,75 |
| GP2 | Musica e cibo: quanto «nuovo» nelle proposte? | **A**: le novità le sceglie il campionamento di Thompson sulle tue risposte (più incertezza, più novità), dette sempre come tali, al più 1 ogni 3 proposte. | **B**: niente esplorazione, solo ciò che già ti piace, salvo quando chiedi «qualcosa di nuovo». | A (GD7) | 0,70 |
| GP3 | Carlo può dire un suo giudizio estetico (per esempio «questo pannello è poco leggibile»)? | **A**: sì, come criterio con la misura (contrasto, lunghezza, coerenza), mai come esperienza vissuta, e il tuo gusto vince. | **B**: no, Carlo segue solo il tuo gusto e non esprime criteri propri. | A (GR-10) | 0,80 |
| GP4 | Chi è padrone dei gusti se TEORIA-MENTE li modella anche lei? | **A**: GUSTO è padrone delle preferenze estetiche; TEORIA-MENTE le legge da `ITasteModel` per prevedere le scelte. | **B**: TEORIA-MENTE assorbe i gusti come una parte del modello dell'owner e questa spec si riduce al pannello e al «perché». | A (mappa §3.3, nessun duplicato) | 0,80 |
| GP5 | Allergie e dieta: dove? | **A**: nel caveau, solo come regola che dici tu, mai dedotte. | **B**: in memoria normale come preferenze di cibo. | A (vincolo 7) | 0,90 |

## 12. Approvazione

(vuota: la compila l'owner)

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (run cloud GUSTO-SPEC1) | Prima stesura: decisioni G1-G10, requisiti GR-1..GR-10, punti aperti GP1-GP5; base `task/UMANO-BASE` c6a1d4aa. Stato: bozza, da approvare dall'owner. |
| 2026-11-02 rev. 2 | Carlo (UMANO-REV1) | Da `UMANO-confini.md` e dai critici: compartimento «Salute e benessere» (GR-5, GS-6, §10); domande come candidato PRESENZA `TasteQuestion` con `StopPolicy` (GR-11, §6); test per GR-7, GD6, GR-8; fonti dentro «Rapporti»; GD7 con Thompson sampling (fonti 2025-2026 verificate); musica: «salta» solo esplicito (GR-12, §10); `ProfileStore` = profilo di Carlo (C21); decisioni GD1-GD10 e difese GS- (C24). |
| 2026-11-02 rev. 3 | Carlo (UMANO-REV1) | `Access` su `TasteEvidence` per dominio (C26) con test; GD5: vince l'atto esplicito più recente dell'owner; tolta la nota superata sulla mappa (§10); §12. |
