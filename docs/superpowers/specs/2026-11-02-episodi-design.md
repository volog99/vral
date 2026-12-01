# Memoria episodica di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud EPISODI-SPEC1) |

Nessun codice nuovo. Carlo ricorda gli **episodi**: non solo «l'owner preferisce X» (un
fatto), ma «martedì scorso, sul ramo Y, il push è stato bloccato dal guard, abbiamo perso 20 minuti e da allora lanciamo
gitleaks prima» (chi, cosa, quando, dove, com'è finita, che cosa ne abbiamo imparato). Un episodio si richiama per
**somiglianza** («è già successo qualcosa del genere?») e per **tempo** («cosa abbiamo fatto la settimana scorsa?»).

Brief comune: `docs/research/briefs/UMANO-comune.md` (struttura, vincoli 1-8). Ricerca di base:
`docs/research/research_notes/Assistenti migliori e lacune di Carlo/open_source_local_agents.md` (Letta, Zep/Graphiti,
Mem0) e `autonomy_mechanisms.md` (sleep-time compute).

Onestà (vincolo 2): «ricordo» in bocca a Carlo vuol dire «ho un episodio con queste citazioni nel mio archivio», non
un ricordo vissuto.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (localizzato con `scripts/ref.ps1` il 2026-11-02 sulla base `e06cd1eb`; si estende, non si rifà):

| Simbolo | Dove | Cosa fa oggi / uso qui |
|---|---|---|
| `MemoryKinds` | `src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs:3-11` | Solo `decision`, `session_summary`, `preference`. Nessun tipo episodio o evento oggi. |
| `MemoryItem` | `src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs:46-64` | Memoria di lavoro attuale; non si tocca. |
| `MemoryService` | `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:13-814` | Richiamo e prompt della memoria attuale; `SplitUnverified` (`:597-602`) separa il blocco «dati non verificati»: gli episodi con taint passano da lì. |
| `MemoryStore` | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:8-810` | Tabelle `memory_*` in `assistant.db`; non si toccano. |
| `IMemoryEmbedder` | `src/Ryzhuk.Assistant.Core/Memory/MemoryEmbedding.cs:13-17` | Embedder con ripiego; si riusa per i vettori degli episodi. |
| `SqliteConnectionFactory` | `src/Ryzhuk.Assistant.Core/Storage/SqliteConnectionFactory.cs:5-35` | Apertura SQLite in WAL; si riusa. |
| `AssistantDataPaths` | `src/Ryzhuk.Assistant.Core/Storage/AssistantDataPaths.cs:5-190` | Percorsi della data dir; il db degli episodi non ne aggiunge uno nuovo (D2). |
| `ConversationStore` | `src/Ryzhuk.Assistant.Core/Chat/ConversationStore.cs:9-298` | Conversazioni della chat: sorgente. |
| `MissionStore` | `src/Ryzhuk.Assistant.Core/Missions/MissionStore.cs:101-481` | Missioni: sorgente con esito strutturato. |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | Registro di audit: i comandi dell'owner sugli episodi (fissa, nascondi) vi entrano senza testo. |
| `UntrustedText` | `src/Ryzhuk.Assistant.Core/Safety/UntrustedText.cs:8-104` | Pulizia del testo non fidato prima che entri in un riassunto. |
| `ControlPlaneGate` | `src/Ryzhuk.Assistant.Core/Runtime/ControlPlaneGate.cs:68-175` | Gate di lignaggio: una lezione nata da un episodio con taint non diventa regola senza l'owner. |

`ref.ps1 Episode` → nessun simbolo; `grep -i episod` su `src/` → nessuna riga: gli episodi non esistono nel codice.

**Spec sorelle** (progetto, non prova; citate, non riscritte):

| Spec (ramo) | Sezione | Cosa dà a questa spec |
|---|---|---|
| Archivio integrale (`task/CASA-SPEC1`, `2026-10-31-archivio-memoria-design.md`) | §3.1 cinque strati; §6 recupero; §7 riassunti; §8 fiducia | Lo strato 1 è la verità; gli episodi sono **derivati e ricostruibili** come gli strati 2-3. Si riusano: `archivio-indice.db`, FTS5 + trigram + vettori con RRF k=60, il risolutore delle date relative in codice (§6), il metodo «prima estrai, poi scrivi» con validatore di citazioni (§7), le etichette `trust`/`access` e il taint ereditato (§8.2), «Dimentica» come `hidden` (§8.6). |
| Memoria P11 (`task/CASA-SPEC1`, anche su `task/MENTE-SPEC1`, `2026-10-31-memoria-design.md`) | §4.2 tassonomia; §4.3 record; §4.4 richiamo; §4.5 Sonno | È la **memoria semantica**: tipi `fact`, `event`, `lesson`, `procedure`, archi `derived_from`, mai cancellare (D6). Gli episodi non scrivono in `memoria.db`: propongono lezioni e fatti nel vassoio del Sonno. |
| Registro azioni ed errori (`task/CASA-SPEC1`, `2026-10-31-registro-azioni-errori-design.md`) | §1.2 riga (chi, cosa, perché, esito); §2.2 voce d'errore; §2.4 protezioni | Campi chi/cosa/esito già strutturati: l'episodio li legge, non li ricalcola. La protezione di un errore resta lì; l'episodio la cita. |
| Mente di Carlo (`task/MENTE-SPEC1`, `2026-11-01-mente-carlo-design.md`) | MC-01 lavagna; MC-06 riassunto in memoria; MC-10 prima persona solo con misura | Ogni `mind_run` è un candidato episodio; «ricordo che…» segue MC-10: solo con citazione. |
| Porta del cervello (`task/CERVELLO-SPEC1`, `2026-11-01-porta-cervello-design.md`) | PC-05 classi; PC-17 provenienza | Classe di riservatezza e provenienza di ogni campo derivato da un modello. |
| Fiducia e rispetto (`task/FIDUCIA-SPEC1`) | §5.7 Riparazione; §13 `EntityDossier` | La «storia delle interazioni» del fascicolo per entità usa gli episodi come fonte; la riparazione cita l'episodio dell'errore. |
| Obiettivi (`task/OBIETTIVI-SPEC1`) | FR-16 lezioni dai traguardi falliti; D8 `CuriosityTracker` | Un traguardo fallito con costo è un episodio con esito negativo; la lezione FR-16 nasce da lì e lo cita. |
| Voce e percezione (`task/VOCE-SPEC1`) | FR-11; D9 | Nessuna emozione dedotta da voce o volto; audio e schermo sono `privato`. |
| Oblio (`2026-11-02-oblio-salienza-design.md`) | D3, D4, §3 `SalienceState`/`SalienceStore`, OB-13 | **Proprietario** di `Score`, R(t), rinforzo e «fissa» (C3): EPISODI passa solo `Reasons` e `InitialImportance`. |
| Ricorrenze (`2026-11-02-ricorrenze-design.md`) | «un anno fa» (C4) | **Proprietario** di anniversari e «un anno fa»; usa `When` e `InRange`, soglia su `Importance` o pin, mai sullo Score. |
| Specchio (`2026-11-02-specchio-metacognizione-design.md`) | `IncidentLog` | Gli incidenti stanno nel registro CASA esteso da SPECCHIO (C1): un episodio `error` cita l'id della voce, non la copia; la lezione è un record P11 `lesson` (C2, ED9). |

**Confini** (`docs/research/briefs/UMANO-confini.md`, vincolanti): C1, C2, C3, C4, C11, C14, C15, C17.

## 1. Decisioni

| ID | Decisione | Perché / fonte |
|---|---|---|
| ED1 | **L'episodio è un oggetto proprio**, distinto dal fatto: un caso singolo, datato, con contesto, che si impara in una volta sola. | *Position: Episodic Memory is the Missing Piece for Long-Term LLM Agents* (Pink et al., 2025, arXiv 2502.06975): la memoria episodica serve agli agenti di lunga durata e la ricerca attuale ne copre pezzi separati (§10.3). |
| ED2 | **Derivato e ricostruibile**, mai verità: tabella `episodes` dentro `archivio-indice.db` (strato 3). Si rigenera dall'archivio e dal registro azioni. Solo i segni dell'owner (fissa, nascondi, correggi) sono comandi firmati in `memoria.db` e sopravvivono alla ricostruzione. | Archivio §3.1 e §8.6. *Zep: A Temporal Knowledge Graph Architecture for Agent Memory* (2025, arXiv 2501.13956): tempo dell'evento separato dal tempo di registrazione, invalidare invece di cancellare. Mem0 2026: estrazione solo additiva (nota `open_source_local_agents.md:61-64`). |
| ED3 | **Confini prima deterministici, poi per sorpresa.** Fase 1: fine sessione, 2 h d'inattività, cambio di task/ramo/missione, cambio di canale. Fase 3: rifinitura dei confini con la sorpresa di un modello locale. | *Human-inspired Episodic Memory for Infinite Context LLMs* (EM-LLM, Fountas et al., ICLR 2025): eventi segmentati con la sorpresa bayesiana più una rifinitura sul grafo, richiamo per somiglianza più contiguità temporale. |
| ED4 | **Richiamo a due stadi**: somiglianza (ibrido dell'archivio §6) poi **contiguità temporale** (l'episodio prima e dopo). Il tempo si risolve in codice, mai dal modello. | EM-LLM (2025), come sopra; archivio §6 «Date relative risolte in codice». |
| ED5 | **Motivi della salienza, non il punteggio**: EPISODI dà `Reasons` da segni oggettivi (costo, errore, esito diverso dalla previsione, segno dell'owner) e `InitialImportance`; `Score`, recenza e decadenza sono di OBLIO `SalienceStore` (C3). Mai l'emozione dedotta. | *Generative Agents: Interactive Simulacra of Human Behavior* (Park et al., 2023): richiamo pesato su recenza, importanza e pertinenza; OBLIO D4. |
| ED6 | **Costruzione nel Sonno** (P11 §4.5): con la macchina ferma, solo modelli locali (mai API, DEC-040), tetto per notte. P11 prevale sull'archivio R9 (C14); il cloud solo se l'owner sceglie FP5 B. | *Sleep-time compute* (Letta + UC Berkeley, 2025, arXiv 2504.13171), nota `autonomy_mechanisms.md:92`. |
| ED7 | **Misura con LongMemEval come modello**: il set di prova copre estrazione, ragionamento su più sessioni, ragionamento temporale, aggiornamenti e astensione («non trovato»). | *LongMemEval: Benchmarking Chat Assistants on Long-Term Interactive Memory* (Wu et al., ICLR 2025, arXiv 2410.10813): calo del 30% sui ricordi in interazioni lunghe; aiutano la scomposizione in sessioni e l'espansione della query con il tempo. |
| ED8 | **Chi, quando, dove, esito vengono da dati strutturati** quando esistono (registro azioni, missioni, gate); il modello scrive solo «cosa» e «lezione», sempre con citazioni validate dal codice. | Archivio §7 (validatore); registro azioni §1.2. |
| ED9 | **La lezione non vive nell'episodio**: l'episodio la propone come record `lesson` (P11) con arco `derived_from` verso di sé. La memoria semantica dice «da quale episodio lo so». | P11 §4.2, §4.5; Obiettivi FR-16. |

## 2. Requisiti

| ID | Requisito |
|---|---|
| EP-01 | Ogni episodio ha i campi di §3 `Episode`; un campo che non si sa vale `unknown`, mai indovinato. |
| EP-02 | Ogni affermazione di un episodio cita almeno un id sorgente (messaggio d'archivio, riga del registro azioni, missione, voce d'errore). Una riga senza citazione va in «non verificato». |
| EP-03 | Gli episodi si ricostruiscono da zero dalle sorgenti; la ricostruzione in ombra settimanale confronta vecchio e nuovo (archivio §8.5). |
| EP-04 | Nessun percorso di codice cancella episodi o sorgenti; «dimentica» = `hidden` (archivio §8.6). La ricostruzione (EP-03) scrive un db ombra nuovo e lo scambia con il vecchio, che resta come file versionato accanto e non si cancella; `episode_versions` del vecchio si copia nel nuovo, così la storia delle versioni sopravvive. Gli id deterministici (§3) tengono validi i segni dell'owner; un segno il cui episodio non esiste più dopo la ricostruzione (confini cambiati) si mostra all'owner come «da riassegnare», mai perso. |
| EP-05 | Richiamo per somiglianza con il motivo di ogni risultato (rango testo, rango vettore, cue in comune, salienza). |
| EP-06 | Richiamo per tempo: intervallo, «ieri», «la settimana scorsa», «a ottobre», IT ed EN, risolti in codice in Europe/Rome. |
| EP-07 | «L'ultima volta che…»: l'episodio più recente sopra la soglia di somiglianza (§10.7), con data e citazione; sotto la soglia «non trovato». |
| EP-08 | Prima di un'azione rischiosa o di una task, il coordinatore riceve fino a 3 episodi simili con esito negativo (avviso, non blocco). |
| EP-09 | Lezioni e fatti nati da episodi entrano in `memoria.db` solo dal vassoio del Sonno (P11 §4.5) ed ereditano taint (il più basso) e accesso (il più alto) degli input. Solo l'owner conferma una lezione, con atto firmato; un secondo episodio aggiunge prova, mai conferma. |
| EP-10 | Un episodio con dati sensibili (salute, famiglia, documenti) tiene nell'indice solo metadati: `Title` neutro generato dal codice, nessuna riga FTS, nessun vettore del testo, `Who` solo come rif. di entità; il testo sta nel caveau, nel compartimento del dato (C11, §5.4). |
| EP-11 | Nessuna emozione dedotta: uno stato dell'owner entra solo se dichiarato da lui, con citazione (VOCE FR-11). |
| EP-12 | Episodi e indice sono nel prodotto, dietro `IEpisodeStore`; un cambio di modello non li tocca (vincolo 4). |
| EP-13 | Ogni richiamo scrive un evento `episode.recall` con id e punteggi, mai testo (come `memory.recall`, P11 §4.4.5). |
| EP-14 | Una sorgente `secret` non produce testo d'episodio né `Title` e non arriva a nessun modello (archivio §9, P11 §9): resta solo il grezzo. |
| EP-15 | «Dimentica» si propaga: messaggio nascosto → episodi che lo usano → lezioni derivate: quella accettata diventa `archived` (P11 «Dimentica», fuori dalla ricerca), la proposta in attesa si archivia; la ricostruzione legge la lista firmata degli id nascosti in `memoria.db` e li esclude. |
| EP-16 | Ingresso del builder e testo prodotto (`What`, `Title`) passano dalla maschera dei segreti dell'archivio (§4.6, §7); ogni riga di `What` passa dal verificatore locale dell'archivio §7 passo 4. |
| EP-17 | EPISODI non calcola né salva `Score`: scrive `Reasons` e `InitialImportance` e legge lo Score da OBLIO `SalienceStore` (C3). |
| EP-18 | Il Sonno degli episodi non chiama mai un adattatore cloud finché l'owner non sceglie FP5 B (C14). |

## 3. Pezzi

**`Episode`** (record C#, una riga di `episodes`; versioni solo aggiunte in `episode_versions`):

```
Episode
  Id               deterministico: sha256(Kind + SourceRefs ordinati + confini), troncato; uguale dopo ogni ricostruzione
  Kind             conversation | task | action_run | mission | error | mind_run | owner_event
  Title            breve, generato da codice o modello (citato)
  Who              IReadOnlyList<ParticipantRef>   ruolo + rif. entità (EntityDossier) o "owner"/"carlo"/nome agente
  What             testo breve con citazioni [<sorgente>#<id>]
  When             Start, End (DateTimeOffset, Europe/Rome), Precision (minute | day | approx)
  Where            Project?, Branch?, Channel? (chat | telegram | voce | cloud), Device?, Place? (solo dichiarato)
  Outcome          Status (success | partial | failed | abandoned | unknown), Measure? (costo, durata, codice), Source
  Lesson           rif. a record P11 `lesson` (proposto o accettato), mai testo proprio (C2)
  Reasons          owner_pinned | cost | error | surprise | owner_confirmed (come OBLIO §3) + InitialImportance 0..1
  Salience         colonna scritta solo da OBLIO `SalienceStore` (C3); EPISODI la legge, non la calcola
  Origin           SourceRefs[] (archive msg | action seq | mission id | error id del registro CASA (C1) | mind_run id), Builder (rules | model:<digest>)
  Trust, Taint     fiducia più bassa su TUTTO ciò che il builder ha letto nel segmento, non solo sugli id citati (archivio §8.2)
  Access           internal | personal | confidential | secret | caveau (livelli C19; ignoto ⇒ caveau) → classe PORTA PC-05; il più alto
                   tra gli input; `secret`: solo metadati, nessun testo (EP-14); `caveau`: indice solo metadati, testo nel caveau (EP-10)
  Links            part_of, follows, similar_to, about(record P11), caused (errore → episodio)
  Version, ContentHash, BuiltAt
```

**Origine.** Un episodio nasce solo da sorgenti già registrate: archivio (sessioni chat e trascrizioni), registro azioni,
`MissionStore`, registro errori, `mind_runs` della lavagna. Il tipo `owner_event` (fatti della vita dichiarati dall'owner,
«oggi ho firmato il contratto») nasce da un messaggio dell'owner e porta la sua citazione.

**Salienza (C3).** EPISODI calcola in codice solo `Reasons` e `InitialImportance` (massimo dei pesi delle Reasons, pesi in
configurazione tarati sul set di prova, §7) e li passa a OBLIO alla scrittura (OBLIO §4 p. 1). Lo Score resta di OBLIO
(EP-17); un pin ha stabilità che non decade (OBLIO D2).

**Interfacce** (in `Ryzhuk.Assistant.Core.Episodes`, nomi proposti):

| Tipo | Ruolo |
|---|---|
| `IEpisodeStore` | Lettura e scrittura di `episodes` / `episode_versions` / `episode_links` in `archivio-indice.db`; nessun metodo di cancellazione. |
| `EpisodeSegmenter` | Confini deterministici (ED3); in fase 3 `SurpriseBoundaryRefiner` (modello locale). |
| `EpisodeBuilder` | Riempie chi/quando/dove/esito da dati strutturati; chiede al modello solo `What` e la proposta di lezione; passa dal validatore di citazioni dell'archivio §7. |
| `EpisodeRecall` | `Similar(query, filters)`, `InRange(from, to, filters)`, `LastTime(query, filters)`, `Around(episodeId, n)`. |
| `RelativeDateResolver` | Quello dell'archivio §6, riusato; non se ne scrive un secondo. |
| `EpisodeWarnings` | Per EP-08: dato un compito o un'azione, fino a 3 episodi simili con `Outcome.failed`. |
| `EpisodeOwnerMarks` | Fissa, nascondi, correggi: comandi firmati in `memoria.db` + `AuditLedger` senza testo. |

## 4. Flusso

1. **Cattura**: nulla di nuovo. Archivio, registro azioni, missioni ed errori registrano già (spec sorelle).
2. **Segmentazione** (nel Sonno o a fine sessione): `EpisodeSegmenter` taglia per confini deterministici; un episodio
   lungo (missione) ha sotto-episodi `part_of`.
3. **Costruzione**: `EpisodeBuilder` copia i campi strutturati; per `What` usa «prima estrai, poi scrivi» con citazioni
   (archivio §7); il validatore scarta citazioni inesistenti. Solo modello locale (ED6); sorgenti `secret` mai (EP-14); senza
   modello locale l'episodio resta con i soli campi strutturati e `What = "riassunto non disponibile (riservato)"`.
4. **Collegamento**: `follows` per ordine di tempo nello stesso progetto o canale; `similar_to` per vicinanza di vettore
   sopra soglia; `about` verso i record P11 citati; `caused` dalla voce d'errore all'episodio.
5. **Proposte**: lezioni e fatti nuovi vanno nel vassoio del Sonno (P11 §4.5) con `derived_from` = episodio.
6. **Richiamo**: filtro duro (accesso compatibile col modello, `hidden`, intervallo), poi ibrido (archivio §6) su
   `Title + What + cue`, poi lo Score di OBLIO, poi contiguità (`Around`), poi **di nuovo il filtro duro su ogni episodio
   restituito**: vicini, `similar_to` e avvisi EP-08 compresi. Tempo prima della somiglianza quando la domanda ha una
   data.
7. **Uso**: il prompt riceve gli episodi come dati con citazione; Carlo dice «l'ultima volta (12 ottobre, sessione X) è
   finita così…», oppure «non lo trovo». Un episodio con taint va nel blocco non verificato (`SplitUnverified`).

## 5. Difese

1. **Mai una ricostruzione**: zero risultati sopra soglia → «non trovato» (archivio §6, regola di risposta).
2. **Citazioni validate dal codice** (EP-02); un `[id]` non presente nel contesto è un'anomalia registrata (P11 §4.4.6).
3. **Taint ereditato** e contenuto esterno solo come dato: un episodio nato da una pagina web non diventa mai lezione o
   regola senza l'owner (archivio §8.3). Oggi `ControlPlaneGate` non ha controllo di lignaggio (gate P11 F6, da
   fare): finché manca, un piano di livello G2 o superiore il cui contesto include un episodio con taint chiede l'owner.
4. **Classi di riservatezza**: un episodio `confidential` non arriva a un modello cloud (PORTA PC-S2); `caveau` resta nel
   compartimento del suo dato (C11: «Persone e date» per famiglia e terzi, «Salute e benessere», «Documenti»),
   l'indice ha solo metadati.
5. **Niente emozioni dedotte** (EP-11, AI Act art. 5, VOCE FR-11); `Place` solo se dichiarato (FP2).
6. **Trasparenza** (AI Act art. 50): «ricordo» è sempre accompagnato dalla fonte; Carlo non finge un ricordo vissuto.
7. **Ricostruzione in ombra** settimanale: il diff spiega le differenze o accende un allarme, mai una correzione
   automatica (archivio §8.5).
8. **Terzi** (partner, clienti): negli episodi entrano come riferimento all'entità; i loro dati personali seguono il
   fascicolo (FIDUCIA §13.5) e il caveau, compartimento «Persone e date».

## 6. Errori

| Caso | Comportamento |
|---|---|
| Sorgente mancante o corrotta (archivio non verificato) | Episodio marcato `unverified`; nessuna lezione proposta. |
| Modello locale assente | Solo campi strutturati (ED8); `What` = «riassunto non disponibile»; il richiamo usa testo e metadati. |
| Embedder in ripiego | Dichiarato (`embedder`, `fell_back`) come in P11 §4.1; la somiglianza è segnata come degradata. |
| Data ambigua («a marzo» senza anno) | Il risolutore sceglie l'ultimo marzo passato e lo dice nella risposta. |
| Due episodi in conflitto sullo stesso fatto | Escono in coppia, con l'istruzione di chiedere (P11 §4.4.4). |
| Ricostruzione con diff non spiegato | Allarme nel pannello; gli episodi vecchi restano consultabili come versione. |
| Episodio nascosto richiesto per id | 404 per i modelli; visibile all'owner solo nella lente con il motivo del nascondimento. |

## 7. Test

Test in `tests/Ryzhuk.Assistant.Tests/Episodes/` (nomi proposti; i test con SQLite reale sono `Slow` se usano processi):

| Test | Prova |
|---|---|
| `LastTime_ReturnsMostRecentSimilarEpisode_WithDateAndCitation` | **«L'ultima volta che…»**: con tre episodi simili (1, 10, 40 giorni fa) e uno diverso più recente, «l'ultima volta che il push è stato bloccato» restituisce quello di 1 giorno fa, con data e citazione `[sessione#m<n>]`. |
| `LastTime_NoEpisodeAboveThreshold_SaysNotFound` | Astensione: niente sopra soglia → «non trovato», nessun episodio inventato. |
| `InRange_LastWeek_ResolvedInCode_EuropeRome` | «La settimana scorsa» risolto dal `RelativeDateResolver`, mai dal modello; caso a cavallo dell'ora legale. |
| `Around_ReturnsPreviousAndNextEpisode_SameProject` | Contiguità temporale (ED4). |
| `Segmenter_SplitsOnTwoHoursIdleAndTaskChange` | Confini deterministici (ED3). |
| `Builder_StructuredFieldsComeFromActionLog_NotModel` | Chi/quando/esito copiati dal registro azioni; il modello finto non li può cambiare. |
| `Builder_DropsCitationToMissingMessage` | Validatore: citazione inesistente → riga in «non verificato». |
| `Rebuild_FromSources_IsEquivalent_AndOwnerPinsSurvive` | EP-03 + ED2: ricostruzione da zero, i segni dell'owner restano. |
| `EpisodeStore_HasNoDeletePath` | Guardia di schema come P11 §7: nessun `DELETE`/`DROP`. |
| `ConfidentialEpisode_NeverReachesCloudAdapter` | Classe di riservatezza (PORTA PC-S2). |
| `SensitiveEpisode_IndexHoldsMetadataOnly` | EP-10: nessun testo sensibile in chiaro in `archivio-indice.db`. |
| `TaintedEpisode_LessonGoesToProposalTray_Only` | EP-09: nessuna scrittura diretta in `memoria.db`. |
| `SecondEpisode_NeverConfirmsLesson_OnlyOwnerDoes` | EP-09: due episodi con la stessa lezione iniettata non la promuovono. |
| `ExternalMessageInSegment_TaintsEpisode_EvenIfUncited` | Taint su tutti gli input del builder, non solo sugli id citati. |
| `LessonFromConfidentialEpisode_InheritsConfidential` | Accesso ereditato (il più alto). |
| `SecretSource_ProducesNoTextAndReachesNoModel` | EP-14. |
| `Around_ConfidentialNeighbour_FilteredForCloudModel` | Filtro duro dopo l'espansione (§4.6). |
| `HiddenSource_HidesEpisodeAndLessons_AndSurvivesRebuild` | EP-15: lezione `archived`, assente dalla ricerca, anche dopo la ricostruzione. |
| `Builder_MasksSecretsInInputAndOutput` | EP-16, maschera dei segreti. |
| `Builder_VerifierRejectsUnsupportedLine` | EP-16, verificatore locale: riga non sostenuta → «non verificato». |
| `TaintedEpisodeInG2Plan_RequiresOwnerApproval` | Regola provvisoria di §5.3. |
| `OwnerStateWithoutDeclaration_NeverEntersEpisode` | EP-11: un testo con toni emotivi ma senza dichiarazione dell'owner non produce stato dell'owner. |
| `Recall_WritesEventWithIdsAndScores_NoText` | EP-13. |
| `Warnings_ReturnAtMostThreeFailedSimilarEpisodes` | EP-08. |
| `Builder_WritesReasonsAndInitialImportance_NeverScore` | EP-17, C3: il builder non scrive la colonna `Salience`. |
| `Sleep_EpisodeSummary_NeverCallsCloudAdapter` | EP-18, C14: adattatore cloud finto, zero chiamate in un Sonno completo. |
| `LastTime_ThresholdAbstainsOnNegativeSet` | §10.7: astensione corretta su ≥ 95% delle query negative del set di prova. |

**Banco** (evals, categoria `memory`, regola AGENTS.md «Evals»): casi sul modello di LongMemEval (ED7) — estrazione,
più sessioni, temporale («prima o dopo il trasloco?»), aggiornamento (l'esito cambiato dopo), astensione. Ogni caso deve
poter fallire; le risposte registrate seguono la regola delle cassette.

## 8. Rischi noti

- **Confini sbagliati**: un episodio troppo lungo annacqua la somiglianza, troppo corto perde l'esito. Mitigazione: misura
  sul set di prova prima della fase 3.
- **Doppioni con P11 `event`**: rischio di due «verità» sugli eventi. Mitigazione: l'episodio è derivato e ricostruibile,
  il record `event` di P11 è solo ciò che l'owner ha confermato e cita l'episodio (FP1).
- **Lezioni sbagliate da un solo caso**: la lezione resta `ipotesi` (P11) finché l'owner non la conferma; altri episodi
  simili aumentano solo la prova mostrata (EP-09).
- **Avvelenamento** attraverso contenuti esterni che diventano episodi: taint e gate (§5.3).
- **Costo del Sonno** con molte sessioni cloud: tetto per notte; senza budget restano i campi strutturati.
- **Privacy di terzi** negli episodi familiari: caveau e fascicolo (§5.8).
- **Fiducia eccessiva** dell'owner nei «ricordi» di Carlo: fonte sempre mostrata (§5.6).

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| EPI1 (**fase 1, semplice**, non il meglio) | `Episode`, `IEpisodeStore`, `EpisodeSegmenter` deterministico, `EpisodeBuilder` solo da dati strutturati (registro azioni, missioni, errori, sessioni), `InRange` e `LastTime` su FTS + tempo, «non trovato». Nessun modello. | archivio F1-F2 (indice), registro azioni fase 0 |
| EPI2 | `What` con citazioni nel Sonno, proposte di lezione nel vassoio P11, `EpisodeOwnerMarks`. | P11 MEMSLEEP1, MEMPROV1 (da verificare: non in `docs/ROADMAP.json` al 2026-11-02) |
| EPI3 | Vettori, `Similar`, `Around`, `EpisodeWarnings` per il coordinatore, banco eval. | P11 MEMRECALL1 (da verificare, come sopra) |
| EPI4 | `SurpriseBoundaryRefiner` (ED3), salienza per esito diverso dalla previsione (previsioni del fascicolo, FIDUCIA §13.3). | EPI3, misure |
| EPI5 | Lente nel pannello: linea del tempo degli episodi, «perché lo ricordo», fissa/nascondi. | spec del pannello |

## 10. Cose da verificare prima del piano

1. Lo stato reale di archivio, registro azioni e P11 su `main` (oggi sono spec): `scripts/ref.ps1` sui loro tipi.
2. I nomi delle fasi P11 (MEMSLEEP1, MEMPROV1, MEMRECALL1): da verificare; il 2026-11-02 `docs/ROADMAP.json` ha solo `MEMFORGET1`.
3. L'elenco preciso delle cinque proprietà di Pink et al. (2025): da verificare sul testo.
4. Se `archivio-indice.db` regge anche le tabelle degli episodi senza rompere la regola «cancellabile e ricostruibile»
   (archivio §6): i segni dell'owner devono stare altrove (ED2); la ricostruzione per db ombra e scambio (EP-04) va
   provata contro il «mai cancellare» di P11 D6.
5. Archivio R9/§7 propone un modello cloud per i riassunti, P11 §4.5 lo esclude dal Sonno: prevale P11 (C14, ED6, EP-18);
   la scelta finale è dell'owner in FP5.
6. Confine con OBLIO e RICORRENZE fissato da C3 e C4: va provato che solo `SalienceStore` scriva la colonna `Salience`.
7. Soglia di «non trovato»: valore iniziale 0,50 sul punteggio del reranker normalizzato 0..1, poi tarata perché
   l'astensione sia corretta su ≥ 95% delle query negative con recall@10 ≥ 0,85 sulle positive (criteri di archivio F2b).
8. VER §8.1 da estendere con i compartimenti «Persone e date», «Salute e benessere» e «Documenti» (C11, EP-10, §5.4).

## 11. Punti aperti per l'owner

| ID | Domanda | Opzioni | Risposta che prevedo |
|---|---|---|---|
| FP1 | Dove vivono gli episodi? | **A:** derivati in `archivio-indice.db`, ricostruibili; in `memoria.db` solo i segni dell'owner e le lezioni confermate. **B:** record di prima classe in `memoria.db` (tipo `event` P11). | **A**: coerente con «l'archivio è la verità» e «mai cancellare»; B duplica la verità. |
| FP2 | «Dove» fisico (luogo) | **A:** solo luogo dichiarato o canale/progetto/dispositivo. **B:** anche la posizione dal telefono (companion Android), classe `privato`. | **A** in fase 1; B solo con un sì esplicito, per la cura in viaggio (CURA-SPEC1). |
| FP3 | Avvisi dagli episodi prima di agire (EP-08) | **A:** automatici per task e azioni rischiose, al massimo 3. **B:** solo su richiesta. | **A**: «ogni errore… fare in modo da non commetterlo mai più» (fascicolo §7, citato da OBIETTIVI FR-16). |
| FP4 | Episodi di vita privata (`owner_event`) | **A:** solo quando l'owner li racconta, testo sensibile nel caveau. **B:** anche dedotti da calendario e messaggi. | **A** in fase 1; B dopo RICORRENZE-SPEC1. |
| FP5 | Chi scrive `What` nel Sonno (C14)? | **A:** solo modello locale (P11 §4.5, DEC-040); senza, «riassunto non disponibile». **B:** cloud su consenso esplicito, solo testo mascherato e mai `confidential` (archivio R9). | **A**: «cervello locale» e DEC-040; B solo se la qualità locale misurata sul banco (§7) non basta. |

## 12. Approvazione

| Data | Chi | Esito |
|---|---|---|

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (run cloud EPISODI-SPEC1) | Prima stesura da `docs/research/briefs/UMANO-comune.md`: decisioni ED1-ED9 con fonti 2023-2025, requisiti EP-01…EP-13, punti aperti FP1-FP4. Stato: bozza, da approvare dall'owner. |
| 2026-11-02 | Carlo (run cloud EPISODI-SPEC1) | Dopo le revisioni indipendenti (codice, sicurezza): id deterministico, ricostruzione per db ombra (EP-04), taint su tutti gli input, accesso ereditato, solo l'owner conferma una lezione, EP-14…EP-16, filtro dopo l'espansione, gate per episodi con taint, 7 test in più. |
| 2026-11-02 (rev. 1) | Carlo (UMANO-REV1) | Correzioni dai critici esterni e da `UMANO-confini.md` (C1, C2, C3, C4, C14, C15, C17): Score solo di OBLIO (ED5, `Reasons`, EP-17), Sonno solo locale con FP5 (EP-18), requisiti in ordine, fasi P11 «da verificare», soglia di «non trovato» numerica, incidenti nel registro CASA. |
| 2026-11-02 rev. 2 | Carlo (UMANO-REV1) | Compartimenti del caveau nominati (§5.4, §5.8) e riga VER §8.1 in §10.8 (C11); EP-17 legge da `SalienceStore`. |
| 2026-11-02 rev. 3 | Carlo (UMANO-REV1) | 2026-11-02: rev. 3, campo `Access` con i livelli C19 `secret` e `caveau` (solo metadati, EP-10, EP-14). |
