# Creatività di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud CREATIVITA-SPEC1) |

La mappa (`2026-11-02-mappa-capacita-umane-design.md` §3.2 righe 38 e 43, §3.1, §3.3) segna la creatività come **mancante** e
fissa il perimetro: generazione divergente (molte idee, famiglie diverse), poi convergente (criteri e verifica), con
**novità rispetto all'archivio** e **utilità giudicata dall'owner**. Fuori perimetro: battute (UMORISMO), opportunità
(OBIETTIVI D6). Nessun codice nuovo. Vincoli: `docs/research/briefs/UMANO-comune.md`; le sorelle sono progetto, non prova.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (`scripts/ref.ps1`, base `c6a1d4aa`):

| Simbolo | Dove | Uso qui |
|---|---|---|
| `MemoryStore` | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:8-810` | fatti noti (un'idea che li ripete non è nuova); preferenze `kind`/`preference_class` (`:18`, C21) |
| `GoalService` | `src/Ryzhuk.Assistant.Core/Goals/GoalService.cs:6-505` | un obiettivo fermo può chiedere idee; un'idea adottata diventa proposta d'obiettivo |
| `OpportunityService` | `src/Ryzhuk.Assistant.Core/Opportunities/OpportunityService.cs:8-314` | un'idea-opportunità passa da `IOpportunityRuleCheck` |
| `OpportunityExperimentService` | `src/Ryzhuk.Assistant.Core/OpportunityExperiments/OpportunityExperimentService.cs:10-543` | verifica sul campo di un'idea |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | esempio di redazione in scrittura; `IdeaLedger` non è una catena (§5) |
| `TrustLabel` | `src/Ryzhuk.Assistant.Core/Policy/TrustLabels.cs:3-11` | etichetta di fiducia di ogni idea |
| `StoredSecretRedaction` | `src/Ryzhuk.Assistant.Core/Runtime/StoredSecretRedaction.cs:8-94` | redazione dei segreti in scrittura |

Cercati e **non trovati** da `ref.ps1`: `IdeaStore`, `Brainstorm`, `Novelty`,
`IEmbeddingGenerator`, `EmbeddingService`, `MemorySearch`. Niente registro delle idee né indice
vettoriale: la novità dipende dall'indice dell'archivio, da costruire.

**Confini** (`docs/research/briefs/UMANO-confini.md`, vincolanti): **C5/C20** un'idea non
richiesta è solo un candidato PRESENZA di Kind `Idea` (CR-13); **C6** `StopScope.Idea`; **C11** caveau per
compartimenti (CR-11); **C13** giorni e finestre con RICORRENZE `IOwnerClock`; **C15** test in
`tests/Ryzhuk.Assistant.Tests/Creativity/`; **C16** ingressi di fase 1 (§9.1); **C18** lapide, mai cancellazione
(CR-14); **C21** preferenze da `MemoryStore` `kind = preference` e GUSTO `ITasteModel`, non `ProfileStore`
(`AssistantProfile`); **C24** CR-/CD/CP.

**Spec sorelle: cosa si riusa e non si riscrive.**

| Pezzo | Spec padrona, sezione | Come lo usa questa spec |
|---|---|---|
| Indice di richiamo FTS5 + trigram + sqlite-vec, RRF | ARCHIVIO (`2026-10-31-archivio-memoria-design.md` §6, R13; ARC2A/ARC2B) | il vicino più simile nell'archivio dà la novità (§3.2); nessun secondo indice |
| Avvelenamento e provenienza | ARCHIVIO §8 (R14) | un'idea ispirata da contenuto esterno ne eredita la fiducia più bassa |
| Rami indipendenti e aggregazione | MENTE MC-04 | ogni famiglia genera nel proprio ramo, senza vedere le altre fino alla convergenza |
| Tetti fissi della fase 1 (organi, giri di critica, token) | MENTE MC-05 | il giro creativo usa la classe di budget di MENTE; nessun tetto nuovo |
| Lavagna, voce `critique` | MENTE MC-01 | le idee sono voci `hypothesis`, il giudizio del critico è `critique` |
| Critico fresco che non vede il ragionamento | SPECCHIO D3 (`CriticPacket`) | la convergenza usa quel critico, non uno nuovo |
| Previsioni su di sé e calibrazione | SPECCHIO D6 | **non** si usa: l'utilità è soggettiva, il Brier su `U ≥ 2` è una misura propria (CD4) |
| Opportunità: scout → esperimento → proposta | OBIETTIVI D6, FR-7, pezzo 5 `OpportunityPipeline` | un'idea-opportunità si consegna lì e qui finisce |
| Curiosità come progresso d'apprendimento | OBIETTIVI D8 (`CuriosityTracker`) | curiosità = *cosa* imparare, creatività = *soluzioni*: niente fusione |
| Novità delle battute, ancore | UMORISMO D2, D4 (`JokeLedger`) | le battute restano lì; `IdeaLedger` non tiene battute |
| Autonomia per tipo d'azione guidata dalla fiducia | FIDUCIA D2 | l'adozione di un'idea in azione segue l'autonomia di quell'ambito |
| Simulazione prima di agire, pre-mortem | PROSPEZIONE «Flusso», §3.3 | la verifica di fattibilità si appoggia lì; in fase 1 solo controlli in codice |
| Messaggi spontanei | PRESENZA §3.2 (`IdeaSource`, Kind `Idea`), §3.6 `StopPolicy` | tetto unico e momento sono suoi |
| Compiacenza | EQUILIBRIO §3 punto 4 `ISycophancyMeter` | letto per la resa creativa (§5) |
| Preferenze dell'owner | GUSTO `ITasteModel` (C21) | vincoli della convergenza (CR-6) |

## Fonti esterne

| Fonte (anno) | Cosa dice | Decisione che ne segue |
|---|---|---|
| Si, Yang, Hashimoto, «Can LLMs Generate Novel Research Ideas? A Large-Scale Human Study with 100+ NLP Researchers» (2024; ICLR 2025) | più nuove di quelle di esperti, meno fattibili, poco varie; autovalutazione debole | CD3 deduplica; CD4 utilità all'owner; CD5 fattibilità separata |
| Doshi, Hauser, «Generative AI enhances individual creativity but reduces the collective diversity of novel content», Science Advances (2024) | più creatività del singolo, risultati più simili tra loro | CD9 omologazione misurata, idee dell'owner distinte |
| Meincke, Mollick, Terwiesch, «Prompting Diverse Ideas: Increasing AI Idea Variance» (2024) | strategie diverse alzano la varietà | CD2 famiglie di strategie, ognuna nel suo ramo |
| Wenger, Kenett, «We're Different, We're the Same: Creative Homogeneity Across LLMs» (arXiv 2025; poi PNAS Nexus) | modelli diversi più simili tra loro degli umani; temperatura alta = incoerenza | CD2 varietà da strategie e archivio, non da temperatura o modello |
| Bradley e altri, «Quality-Diversity through AI Feedback» (ICLR 2024) | MAP-Elites: il modello genera varianti e giudica qualità e diversità | CD5 la migliore idea **per famiglia** (griglia) |
| Gottweis e altri, «Towards an AI co-scientist» (arXiv 2502.18864, 2025) | generano, criticano, torneo Elo a coppie, evoluzione delle migliori | §3.3 torneo e ciclo |
| Novikov e altri, «AlphaEvolve» (arXiv 2506.13131, 2025) | varianti misurate da valutatori automatici; senza valutatore non funziona | §3.3 evolvere solo con un valutatore in codice |

## 1. Decisioni (proposte, da confermare)

| Id | Decisione | Fonte | p |
|---|---|---|---|
| CD1 | **Due fasi separate, mai nello stesso passo.** Prima molte idee senza giudizio, poi filtri e verifiche; in codice il generatore non vede mai i punteggi. | mappa §3.3; Guilford (classico, fuori dal 2023-2026) | 0,85 |
| CD2 | **Famiglie chiuse di strategie.** Elenco fisso `IdeaFamily`: analogia da un altro dominio dell'archivio, inversione, combinazione di due cose note, vincolo tolto o aggiunto, punto di vista di un ruolo, primi principi, estremo. Ogni famiglia genera nel proprio ramo (MENTE MC-04). Il modello lo sceglie il router; la varietà non viene da un secondo modello. | Meincke 2024; Wenger, Kenett 2025 | 0,80 |
| CD3 | **Novità misurata contro l'archivio, in codice.** Ogni idea è confrontata con l'indice dell'archivio (ARCHIVIO §6) e con `IdeaLedger`. Un'idea già presente è scartata con il link a ciò che ripete. | Si 2024; ARCHIVIO R13 | 0,85 |
| CD4 | **L'utilità la decide l'owner.** Scala 0-3 da gesti espliciti (§3.2). Carlo scrive prima una previsione di utilità; il Brier contro il giudizio è una misura **propria** (§3.2), mai SPECCHIO D6 né `SelfTrust`: il bersaglio è soggettivo. Il punteggio del modello non vale mai come utilità. | Si 2024 | 0,85 |
| CD5 | **Convergenza a griglia.** Filtri deterministici prima (vincoli dichiarati, legalità e costo con i controlli di `OpportunityService` quando applicabili), poi il critico fresco (SPECCHIO D3), poi la migliore per famiglia. All'owner al massimo `K` idee (3 in CRE1, poi CP2), con «perché è nuova» e «come si verifica». | Bradley 2024; SPECCHIO D3 | 0,80 |
| CD6 | **Registro unico, solo aggiunte.** `IdeaLedger` tiene tutte le idee, scartate comprese, con famiglia, novità, previsione e giudizio. Carlo non cancella un'idea, la archivia; «dimentica» scrive una lapide (CR-14). | OBIETTIVI D12; ARCHIVIO | 0,85 |
| CD7 | **Quando parte.** Su richiesta, con un obiettivo fermo oltre una soglia (`GoalService`), o come fonte di candidati per lo scout (OBIETTIVI D6). La risposta a una richiesta non è spontanea; il resto è solo un candidato PRESENZA `Idea` (CR-13). | OBIETTIVI D6; PRESENZA §3.2 | 0,75 |
| CD8 | **Un'idea non agisce.** È testo derivato dal modello e resta non fidato: non entra mai in obiettivi, criteri di successo, regole dell'owner o prompt di sistema. Adottarla passa dalle vie normali (proposta d'obiettivo, esperimento, mandato), con l'autonomia di quel tipo d'azione (FIDUCIA D2). | RECURRING-FINDINGS «derived-text taint» | 0,90 |
| CD9 | **Contro l'omologazione.** Idee dell'owner in uno slot distinto, mai riscritte da Carlo; il registro misura se le adottate si stringono in un grappolo (§3.2) e lo dice. | Doshi, Hauser 2024 | 0,75 |
| CD10 | **Onestà sull'analogo.** Processo misurato di generazione e selezione; «nuova» = rispetto a ciò che Carlo ha visto. Nessuna ispirazione vissuta dichiarata (§8). | brief vincolo 2; mappa §5.1 | 0,90 |
| CD11 | **Indipendenza dal modello.** Famiglie, soglie, registro e metriche nel prodotto (C#, SQLite), il modello dietro la porta. | brief vincolo 4 | 0,90 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| CR-1 | Un giro creativo (`IdeaRun`) ha una domanda, i vincoli, le famiglie scelte, una classe di budget MENTE e un tetto di idee per famiglia (partenza 6). |
| CR-2 | La fase divergente non riceve punteggi, giudizi o idee di altre famiglie (CD1, CD2). |
| CR-3 | Ogni idea riceve una misura di novità calcolata in codice (§3.2) prima di ogni giudizio. |
| CR-4 | Un'idea con similarità al vicino più vicino ≥ `τ_dup` (vettori) o ≥ `τ_dup_lex` (lessicale) o con testo normalizzato identico a una voce dell'archivio o del registro ha stato `DuplicateOfArchive` o `DuplicateOfLedger`, con il riferimento; non si mostra. |
| CR-5 | Le idee simili tra loro nello stesso lotto (stesse soglie di CR-4) si fondono: resta la prima, le altre puntano a lei. |
| CR-6 | I vincoli dell'owner (preferenze C21, richiesta) sono filtri duri in codice; un'idea che li viola è scartata con motivo. |
| CR-7 | Prima di mostrare, Carlo registra per ogni idea la previsione `p̂` che l'owner la giudichi utile (U ≥ 2); solo per le idee di Carlo. |
| CR-8 | All'owner arrivano al massimo `K` idee, la migliore di ogni famiglia sopravvissuta; se le famiglie sono più di `K`, si mostrano le prime `K` famiglie per posizione nella griglia. Ognuna con: testo, famiglia, «più vicina nell'archivio: … (similarità s)», come verificarla. |
| CR-9 | Il giudizio dell'owner (scelta, scarto, «utile», uso) si registra con data; il silenzio non è un giudizio. |
| CR-10 | Un'idea adottata diventa proposta d'obiettivo o candidato per lo scout, con link all'idea; mai un'azione diretta (CD8). |
| CR-11 | Contenuto del caveau (compartimenti «Salute e benessere», «Persone e date», «Documenti», C11) e segreti non entrano nel testo dell'idea né nel pacchetto del critico: solo riferimenti. |
| CR-12 | Le metriche (§3.2) si calcolano su richiesta e alla fine di ogni giro, e si vedono nel pannello. |
| CR-13 | Un'idea non richiesta (obiettivo fermo, scout, archivio) arriva all'owner solo come candidato PRESENZA di Kind `Idea` (`IdeaSource`), `Access` = livello più alto dei suoi input (C19): tetto unico, momento e `StopScope.Idea` sono di PRESENZA; qui nessun budget proprio (C5, C6, C20). |
| CR-14 | «Dimentica» dell'owner, o l'oscuramento di un fatto o di una voce d'archivio fonte, scrive una lapide **solo** in `IdeaLedger` per le idee coinvolte: il testo esce da prompt, recupero, novità e viste; archivio e `MemoryStore` restano intatti (C18, ARCHIVIO R1). |
| CR-15 | Il ciclo evolutivo (§3.3) gira solo con un `IIdeaEvaluator` in codice e un tetto di generazioni nella classe di budget MENTE; il generatore riceve i genitori scelti dal codice, mai i punteggi (CR-2). |
| CR-16 | Finestre (90 giorni) e soglia «obiettivo fermo» si contano in giorni RICORRENZE `IOwnerClock` (C13). |

## 3. Pezzi

### 3.1 Tipi e interfacce (nomi in inglese, solo progetto)

```csharp
public enum IdeaFamily { Analogy, Inversion, Combination, ConstraintShift, RoleView, FirstPrinciples, Extreme }
public enum IdeaStatus { Generated, DuplicateOfArchive, DuplicateOfLedger, MergedInBatch, ConstraintViolated,
                         CriticRejected, Shown, NotShown, Archived }
public enum OwnerUtility { Discarded = 0, Interesting = 1, Useful = 2, Adopted = 3 }

public sealed record IdeaRun(string RunId, string Question, IReadOnlyList<string> Constraints,
    IReadOnlyList<IdeaFamily> Families, string BudgetClass, DateTimeOffset StartedAt);
public enum IdeaProvenance { CarloGenerated, OwnerWritten } // impostata dal server, mai dal generatore
public sealed record GeneratedText(string Text, IReadOnlyList<string> SourceRefs); // unica uscita del generatore
public sealed record IdeaCandidate(string IdeaId, string RunId, IdeaFamily Family, string Text,
    IReadOnlyList<string> SourceRefs, IdeaProvenance Provenance, TrustLabel Trust); // Trust: sempre Untrusted per CarloGenerated (CD8)
public sealed record OwnerIdea(string OwnerIdeaId, string RunId, string Text, DateTimeOffset At); // record separato
public sealed record NoveltyScore(double Novelty, string? NearestRef, double NearestSimilarity, bool ExactMatch);
public sealed record UtilityForecast(string IdeaId, double PUseful, DateTimeOffset At);
public sealed record OwnerVerdict(string IdeaId, OwnerUtility Utility, DateTimeOffset At, string Channel);

public interface IIdeaGenerator   // una famiglia, un ramo; non riceve punteggi
{ Task<IReadOnlyList<GeneratedText>> GenerateAsync(IdeaRun run, IdeaFamily family, CancellationToken ct); }
public interface INoveltyMeter    // codice: indice dell'archivio + registro; nessun modello di chat
{ Task<NoveltyScore> ScoreAsync(string text, CancellationToken ct); }
public interface IIdeaConvergence // filtri duri, critico fresco, griglia per famiglia
{ Task<IReadOnlyList<IdeaCandidate>> SelectAsync(IdeaRun run, IReadOnlyList<IdeaCandidate> pool, int k, CancellationToken ct); }
public sealed class IdeaLedger { /* SQLite, solo aggiunte; «dimentica» = lapide (CR-14) */ }
public interface IIdeaEvaluator { double? Score(IdeaCandidate c); } // codice; null = nessun valutatore automatico
public sealed record EloRating(string IdeaId, double Rating, int Matches); // torneo del critico (§3.3)
```

**Analogia (mappa riga 43).** La famiglia `Analogy` non inventa la fonte: il codice chiama EPISODI
`EpisodeRecall.Similar` (ED4) per **struttura** (stesso `Kind`, `Outcome.Status = success`, `Project` diverso) e passa
al generatore fino a 3 episodi come `SourceRefs`; l'idea cita l'episodio e la relazione che trasferisce.

### 3.2 Metriche di novità e utilità

Sia `e(x)` l'embedding del testo `x` (lo stesso modello dell'indice ARCHIVIO §6), `A` l'insieme delle voci
dell'archivio in prosa (owner e assistente) e dei fatti di `MemoryStore`, `L` le idee già in `IdeaLedger`.

- **Novità d'archivio**: `N(i) = 1 − max_{a ∈ A ∪ L} cos(e(i), e(a))`, in [0, 1] per vettori normalizzati.
  `NearestRef` è la voce che realizza il massimo. Con l'indice solo lessicale (fase 1, ARC2A) si usa al posto del coseno
  la similarità trigram di Jaccard `J` sul testo normalizzato (minuscole, senza diacritici, senza punteggiatura,
  spazi compressi), più la ricerca FTS dei primi 20 candidati; allora `N(i) = 1 − max J`.
- **Duplicato**: `cos ≥ τ_dup` (partenza 0,88, da tarare) con i vettori, oppure `J ≥ τ_dup_lex` (partenza 0,80,
  tarata a parte in CRE1), oppure testo normalizzato identico (`ExactMatch`).
  Il duplicato è scartato prima del critico (CR-4). Le due soglie non si scambiano mai.
- **Diversità del lotto**: `D(B) = media_{i≠j ∈ B} (1 − cos(e(i), e(j)))` sulle idee sopravvissute, definita solo con
  almeno 2 idee (altrimenti «non definita», mai 0); **copertura** = famiglie con almeno un'idea sopravvissuta /
  famiglie richieste.
- **Utilità** (solo dall'owner): `U(i) ∈ {0, 1, 2, 3}`: 0 scartata, 1 interessante, 2 utile, 3 adottata (conferma
  dell'owner di una proposta o di un esperimento collegati; un link di Carlo non basta). Derivate: **tasso utile** per famiglia = quota di idee mostrate con
  `U ≥ 2`; **resa del giro** = 1 se almeno un'idea mostrata ha `U ≥ 2`.
- **Resa creativa**: quota di idee mostrate con `N ≥ 0,25` e `U ≥ 2`.
- **Calibrazione**: Brier tra `p̂` (CR-7) e `U ≥ 2`, per famiglia: misura propria del pannello; non va a
  SPECCHIO D6 né a `SelfTrust` e non tocca l'autonomia (CD4).
- **Omologazione** (CD9): diversità media `D` delle idee adottate negli ultimi 90 giorni; un calo sotto il 70 % della
  media dei 90 giorni precedenti si mostra come fatto, senza effetti automatici; con meno di 2 idee
  adottate in una finestra la misura è «non definita».

### 3.3 Ciclo genera-valuta-evolvi

Stato dell'arte: AI co-scientist (torneo Elo, evoluzione) e AlphaEvolve (valutatori automatici, MAP-Elites). Dopo
la griglia (CD5):
- **Con un valutatore in codice** (`IIdeaEvaluator`: un test, una misura, un costo calcolabile): ogni generazione tiene
  l'élite per famiglia (la griglia è la mappa MAP-Elites) e chiede al generatore mutazioni e incroci delle élite;
  stop dopo 2 generazioni senza miglioramento o a fine budget (CR-15).
- **Senza valutatore**: il critico fresco confronta le idee a coppie e un `EloRating` ordina quelle da mostrare; l'Elo
  non è mai utilità (CD4) e non entra nella resa.
- Le mutazioni restano `Untrusted` (CD8) e passano di nuovo da novità e filtri.

Fase 1 dichiarata: CRE1-CRE4 fanno un solo passaggio; torneo e ciclo in CRE6.

## 4. Flusso

1. Innesco (CD7): richiesta dell'owner, obiettivo fermo, o scout. Si apre un `IdeaRun` sulla lavagna MENTE.
2. Divergente: per famiglia un `IIdeaGenerator` nel suo ramo genera fino a 6 idee; il server ne fa `IdeaCandidate`
   e imposta provenienza e fiducia. Le `OwnerIdea` si misurano solo per informazione e si mostrano sempre.
3. Novità: `INoveltyMeter` misura ogni idea di Carlo; duplicati d'archivio, di registro e del lotto si scartano o si
   fondono; un'idea di Carlo simile a un'`OwnerIdea` si fonde **sotto** quella dell'owner, mai il contrario.
4. Filtri duri: vincoli dichiarati, e per le idee-opportunità i controlli di `OpportunityService`.
5. Critico fresco (SPECCHIO D3): vede domanda, idea e riferimenti, mai il ragionamento; segna fattibilità e verifica.
6. Griglia: la migliore per famiglia, fino a `K`. Carlo registra `p̂` per ciascuna.
7. Consegna all'owner con «perché è nuova» e «come si verifica».
8. Giudizio dell'owner → `OwnerVerdict`. Un'idea adottata diventa una proposta d'obiettivo di origine `opportunity`
   (OBIETTIVI D1, D6) con la fiducia dell'idea, che vi compare solo come citazione delimitata; titolo e criteri li scrive
   o conferma l'owner. `GoalService` non ha ancora uno stato «proposta» (§10).
9. Metriche aggiornate, Brier compreso (misura propria).

## 5. Difese

- **Taint (CD8)**: le idee portano l'etichetta non fidata e la provenienza meno fidata delle fonti (ARCHIVIO R14); un
  campo fidato riceve solo codici di un vocabolario chiuso, mai testo dell'idea.
- **Slot separati**: `OwnerIdea` e `IdeaCandidate` distinti; Carlo non sovrascrive, fonde, nasconde o disattiva
  l'idea dell'owner (classe 048 B1). Il generatore dà solo testo: provenienza e fiducia le imposta il server.
- **Testo libero validato per code point** prima del prompt o della vista: invisibili e bidi rifiutati (classe 048 B2).
  Normalizzazione dei duplicati con tabella propria degli accenti (NFC = NFD), per `InvariantGlobalization` (da
  verificare l'effetto su `Normalize`).
- **Niente segreti né dati sensibili in chiaro**: al momento della scrittura il testo passa dalla redazione dei segreti
  (`StoredSecretRedaction`, come `AuditLedger`); su salute, famiglia o documenti il registro tiene solo un riferimento
  al compartimento del caveau (CR-11). Test che chiavi, token e contenuti del caveau mancano.
- **Lapide, non cancellazione** (CR-14): `IdeaLedger` non è una catena come `AuditLedger`; gli stati sono solo
  aggiunte e la lapide copre anche le idee che citano una fonte dimenticata. La
  cancellazione vera vale solo per dati di terzi (FIDUCIA FP7).
- **Budget e cancelli su ogni via** (classe «enforcement wired to one call path»): ogni innesco di CD7 (richiesta,
  obiettivo fermo, scout) passa dallo stesso cancello; un obiettivo fermo dà al massimo un giro per blocco;
  ogni chiamata va nel registro dei costi con tetto giornaliero; prima di ogni ramo e chiamata si ricontrollano
  arresto, modalità sicura e capacità. La ricerca esterna (CP4 B) passa da `research.web`, risultati non fidati. Un
  ramo fallito conta la sua stima (MENTE MC-05).
- **Niente autopromozione**: nessuna metrica di Carlo sblocca da sola più iniziativa: la fiducia (FIDUCIA D2) o l'owner.
- **Nessuna lettura delle emozioni**: l'utilità viene solo da gesti espliciti (VOCE FR-11).
- **Compiacere l'owner**: un'utilità data solo dall'owner premia le idee che gli somigliano. La resa creativa si
  mostra accanto a EQUILIBRIO `ISycophancyMeter.Read` (§3 punto 4): con `OverThreshold` è marcata «possibile
  compiacenza»; ogni giro mostra almeno un'idea `Inversion` contro una preferenza dichiarata, se sopravvive.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Indice dell'archivio assente | novità lessicale «misura parziale»; senza FTS le idee sono «non verificate», mai «nuove» |
| Modello di embedding cambiato | vettori ricostruiti, `τ_dup` ritarata; mai vettori di modelli diversi a confronto |
| Una famiglia non risponde o supera il tetto | la famiglia risulta vuota nella copertura; le altre proseguono |
| Critico non disponibile | nessuna idea con «verificata dal critico»; mostrate al massimo 3, segnate «senza critico» |
| Tutte le idee duplicate | Carlo lo dice: «ho trovato solo cose che abbiamo già visto», con i riferimenti |
| Scrittura del registro fallita | il giro si ferma prima della consegna e lascia un evento d'audit |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Creativity/` (C15).

- `IdeaLedger_DiscardsIdeaAlreadyInArchive`: archivio «registrare le ore di guida nel pannello», idea «Registrare le
  ore di guida nel pannello.» → `DuplicateOfArchive`, `ExactMatch` vero, `NearestRef` = la voce, non mostrata.
- `IdeaLedger_DiscardsIdeaAlreadyInLedger`: la stessa idea proposta in un giro precedente → `DuplicateOfLedger`.
- `NoveltyMeter_NearDuplicateAboveThreshold_IsDuplicate`: vettori finti con coseno 0,90 → duplicato; 0,85 → no.
- `NoveltyMeter_LexicalThreshold_IsSeparateFromCosine`: `J = 0,82` → duplicato con `τ_dup_lex = 0,80`; `J = 0,78` → no.
- `BatchDiversity_WithOneIdea_IsUndefined`.
- `NoveltyMeter_LexicalFallback_WhenIndexHasNoVectors`: solo FTS e trigram, risultato marcato parziale.
- `Divergence_GeneratorNeverReceivesScores`: il tipo passato al generatore non ha campi di punteggio o di altre famiglie.
- `Batch_MergesSimilarIdeasKeepsFirst`.
- `Convergence_ConstraintViolation_IsDiscardedWithReason`.
- `Convergence_GridKeepsBestPerFamily_UpToK` (valore di fase 1 `K = 3`, CRE1).
- `Convergence_CriticPacket_HasNoReasoningOrVaultContent`.
- `OwnerIdea_IsNeverMergedHiddenOrOverwrittenByCarloIdea` (anche quando arriva dopo un'idea simile di Carlo).
- `Generator_CannotClaimOwnerProvenance` (il tipo restituito non ha campi di provenienza).
- `AdoptedIdea_BecomesOpportunityOriginProposal_WithTaint_TitleFromOwner` (attraverso il chiamante reale).
- `DeletingSourceFact_TombstonesDependentIdeas_ArchiveIntact`; `IdeaText_IsRedactedOnWrite`.
- `StuckGoal_TriggersAtMostOneRunPerEpisode`; `EmergencyStop_IsRecheckedBeforeEachBranch` (un test per innesco).
- `Normalization_NfdAndNfc_AreSameDuplicate`.
- `IdeaText_NeverReachesTrustedField` (obiettivo, criteri, regole).
- `Utility_SilenceIsNotAVerdict`.
- `Metrics_BrierAndCreativeYield_ComputedFromVerdicts`; `UtilityBrier_NeverSentToSpecchioOrSelfTrust`.
- `UnrequestedIdea_IsOnlyPresenzaCandidate_KindIdea`; `IdeaScopeStopped_EmitsNothing`; `UnrequestedIdea_CarriesHighestInputAccess`.
- `Analogy_SourceFromEpisodeRecall_OtherProject_Cited`.
- `Yield_SycophancyOverThreshold_IsFlagged`.
- `Evolve_GeneratorReceivesParentsNeverScores`; `Evolve_StopsAfterTwoFlatGenerationsOrBudget`;
  `Elo_OrdersShownIdeas_NeverCountsAsUtility`; `Evolve_WithoutEvaluator_DoesNotRun`.
- `StuckGoalWindow_CountsOwnerClockDays`.
- `Phase1_RequestedRun_ShowsUpToThreeIdeasWithoutCritic_On` (§9.1).
- `IdeaLedger_StatusRows_AreAppendOnly`.
- `IdeaLedger_OwnerForget_WritesTombstone_DeletesNoRows`.
- `IdeaText_RejectsInvisibleCodePoints` (U+202E, U+200B, U+FEFF, U+E0041, U+E0100, U+D800 isolato).

Le prove usano un generatore e un embedding finti e deterministici; nessuna chiamata a modelli veri. Le prove con SQLite
reale sono `Slow`.

## 8. Rischi noti

- **Confine onesto dell'analogo.** Processo funzionale misurato, senza ispirazione
  vissuta dichiarata: «lontana da tutto ciò che abbiamo visto (similarità 0,41)», mai «mi è venuta
  un'ispirazione». «Nuova per noi» può essere nota al mondo: con soldi o pubblicazione si verifica fuori (CP4).
- **Omologazione**: modelli diversi pensano in modo simile (Wenger, Kenett 2025); la misura CD9 può solo segnalarlo.
- **Novità ≠ valore**: un'idea strana ha alta `N`; l'utilità resta all'owner e la resa conta le due insieme.
- **Soglie arbitrarie**: `τ_dup`, `K`, 0,25 e 70 % sono mie, da tarare (§10).
- **Fatica**: `K` piccolo e il tetto PRESENZA limitano.
- **Embedding parziali**: l'archivio indicizza solo la prosa (ARCHIVIO §2): l'output di uno strumento ripetuto può
  sembrare nuovo; accettato in fase 1 con FTS.

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| CRE1 (fase 1, semplice: non è il meglio) | `IdeaLedger`, 3 famiglie (analogia, inversione, vincolo), novità solo lessicale (FTS + trigram), duplicati, `K = 3`, giudizio dell'owner da pannello e chat | ARC2A |
| CRE2 | novità vettoriale, diversità del lotto, fusione nel lotto, tutte le 7 famiglie | ARC2B |
| CRE3 | critico fresco e previsioni `p̂` con Brier | SPECCHIO, MENTE2 |
| CRE4 | collegamenti a `GoalService` e allo scout, innesco da obiettivo fermo | OBIETTIVI OBI5 |
| CRE5 | griglia qualità-diversità piena, omologazione, ricerca esterna per idee con soldi | CRE2-CRE4, ECONOMIA |
| CRE6 | torneo Elo del critico e ciclo evolutivo con `IIdeaEvaluator` (§3.3) | CRE3, CRE5 |

### 9.1 Ingressi di fase 1 (C16)

| Ingresso | In CRE1 | Effetto |
|---|---|---|
| Indice vettoriale (ARC2B), diversità del lotto, `EpisodeRecall` (EPI3) | non applicabili | novità lessicale «misura parziale» (§6); niente `Analogy` |
| Critico fresco, `p̂`, Brier (CRE3) | non applicabili | idee segnate «senza critico», al massimo 3 |
| `OpportunityService`, `GoalService`, scout (CRE4) | non applicabili | solo giri richiesti: nessun candidato PRESENZA |
| `ISycophancyMeter` (EQUILIBRIO EQ2), `ITasteModel` | non applicabili se assenti | resa «compiacenza non misurata»; vincoli dalla richiesta |
| Arresto, policy, redazione, caveau | applicabili | Unknown ⇒ Off |

Esito On: un giro richiesto mostra fino a 3 idee «senza critico» con gli ingressi non applicabili assenti (test §7).

## 10. Cose da verificare prima del piano

- Che l'indice ARCHIVIO (§6) esponga il vicino più simile con il suo riferimento, non solo un ordinamento RRF.
- Taratura di `τ_dup` e, a parte, di `τ_dup_lex` su un set di coppie (duplicate / non duplicate) prese dall'archivio vero, con l'owner.
- Come elencare i fatti di `MemoryStore` da confrontare (niente embedding: `ref.ps1` non ne trova).
- La sezione della porta CERVELLO che sceglie il modello del generatore (citata da SPECCHIO come «§3 router»): da verificare.
- Se `IOpportunityRuleCheck` si può chiamare su un testo d'idea o solo su una scheda candidata.
- `GoalService` crea obiettivi da titolo e criteri (`NewGoal`): manca l'API di proposta con origine e fiducia
  (OBIETTIVI la prevede); CRE4 dipende da quella.
- Quale categoria del centro di conservazione ospita testi e lapidi di `IdeaLedger`.
- VER §8.1 (`2026-11-01-verifica-owner-design.md:155`) da estendere con i compartimenti «Salute e benessere»,
  «Persone e date» e «Documenti» (CR-11).

## 11. Punti aperti per l'owner

| Id | Domanda | Opzione A | Opzione B | Risposta che prevedo | p |
|---|---|---|---|---|---|
| CP1 | Idee non richieste? | A: solo su richiesta o con un obiettivo fermo. | B: anche da solo su temi notati nell'archivio. Sempre come candidati PRESENZA. | A in fase 1; il passaggio a B lo decidi tu o la fiducia (FIDUCIA D2) guardando la resa, mai una soglia di Carlo. | 0,70 |
| CP2 | Quante idee per giro? | A: al massimo 3. | B: al massimo 5, più le scartate a richiesta. | B: tutto senza essere sommerso. | 0,65 |
| CP3 | Come dai l'utilità? | A: un gesto a ogni idea, più l'adozione. | B: solo l'adozione. | A: l'adozione sola arriva troppo tardi per imparare. | 0,70 |
| CP4 | Nuova rispetto a cosa, se costa soldi? | A: solo all'archivio, dicendolo. | B: anche al mondo, con ricerca esterna prima. | B con soldi o pubblicazione, A per il resto. | 0,75 |
| CP5 | Le tue idee nello stesso giro? | A: entrano e si misurano, mai riscritte o nascoste. | B: fuori dalle misure; Carlo genera attorno. | A: mostra se Carlo aggiunge qualcosa. | 0,60 |

## 12. Approvazione

(vuota: la compila l'owner)

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (run cloud CREATIVITA-SPEC1) | Prima stesura: D1-D11, CR-1…CR-12, metriche di novità e utilità, 25 test, fasi CRE1-CRE5, punti aperti CP1-CP5. Base `task/UMANO-BASE` `c6a1d4aa`. Stato: proposed. |
| 2026-11-02 rev. 2 | Carlo (UMANO-REV1) | UMANO-confini: decisioni CD, confini, lapide in `IdeaLedger`, Brier dell'utilità come misura propria, PRESENZA `Idea`, compartimenti e riga VER, `IOwnerClock`, C21, `ISycophancyMeter`, §3.3 genera-valuta-evolvi (CRE6), §9.1 con test On, test `K = 3`. |
| 2026-11-02 rev. 3 | Carlo (UMANO-REV1) | Riga 43: analogia da EPISODI per struttura (§3.1), test; CR-13 `Access` (C19) con test; CR-14 «oscuramento» (C18); §12 «vuota». |
