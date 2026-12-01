# Umorismo e gioco di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud UMORISMO-SPEC1) |

Nessun codice nuovo. Questa spec dice **quando e come Carlo scherza**:
- battute sul contesto condiviso con l'owner e sugli episodi ricordati (callback), mai battute da catalogo;
- ironia dosata sul personaggio sfacciato di Carlo, con una manopola misurata;
- regole deterministiche su quando l'umorismo è spento (stanchezza, guida, problema serio e altri contesti, §5);
- gioco su richiesta (quiz, giochi di parole) come modalità esplicita.

Brief comune: `docs/research/briefs/UMANO-comune.md` (struttura, fonti, vincoli). L'umorismo di Carlo è un **comportamento** con regole e misure: Carlo non dichiara mai di
«divertirsi» come emozione provata (vincolo 2 del brief comune; MENTE DM1).

## Rapporti con codice e spec esistenti

**Codice che c'è già** (`scripts/ref.ps1 <Simbolo>`, base `e06cd1eb`):

| Simbolo | Dove | Cosa fa oggi | Uso qui |
|---|---|---|---|
| `AssistantProfile` | `src/Ryzhuk.Assistant.Core/Profile/AssistantProfile.cs:3-18` | Profilo: nome, forma d'indirizzo, `Tone`, `Style`, `Traits`, stato. | Il livello d'umorismo si aggiunge qui come campo (D3), non in un secondo profilo. |
| `ProfileRules` | `src/Ryzhuk.Assistant.Core/Profile/ProfileRules.cs:7-132`; toni a riga 15 | Toni ammessi: `cordiale`, `formale`, `diretto`. Il testo libero va nel prompt ed è validato (niente separatori, niente segreti). | Nessun tono «sfacciato» esiste oggi: è il punto aperto UP1. La stessa validazione vale per il nuovo campo. |
| `ProfileService` | `src/Ryzhuk.Assistant.Core/Profile/ProfileService.cs:6-260`; `BuildPromptBlock` `:196-200`, `FormatPromptBlock` `:202-208` | Blocco del profilo nel prompt di sistema, prima del blocco memoria. | Il verdetto del `HumorGate` entra in questo blocco come una riga sola (fine di §3). |
| `ChatService` | `src/Ryzhuk.Assistant.Core/Chat/ChatService.cs:24-1128` | Il giro della chat. | Punto dove si chiede il verdetto prima della risposta. |
| `IntentClassifier` | `src/Ryzhuk.Assistant.Core/Chat/IntentClassifier.cs:8-91` | Classifica l'intento del messaggio. | Fonte del segnale «problema serio» insieme alle regole lessicali (S3). |
| `MemoryService` | `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:13-814` | Memoria dell'owner. | Sorgente delle ancore per le callback (§3 punto 5; la forma `event` e il livello `confidential` vengono dalla spec Memoria, non ancora in codice). |
| `MorningSummaryService` | `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344` | Riepilogo deterministico del mattino. | Resta senza umorismo nella fase 1 (D9). |

Simboli **non trovati** da `ref.ps1`: `Episode`, `QuietHoursPolicy`: nomi di progetto delle spec sorelle.

**Spec sorelle** (`git show origin/task/<RAMO>:<file>`; citate, non riscritte):
- **Mente** (`task/MENTE-SPEC1`): `AnswerPacket` con «cose da dire per forza» (MC-07); la voce non cambia numeri, avvisi
  o rifiuti (MC-S4); prima persona solo con una misura (DM1). La battuta è un pezzo **facoltativo** del pacchetto.
- **Cervello** (`task/CERVELLO-SPEC1`, PC-07): le regole di §5 vanno nella parte «cosa non fa mai» della costituzione.
- **Fiducia e rispetto** (ramo `task/FIDUCIA-SPEC1`): tono secondo distanza e stima, *Lei* di default con gli estranei
  (§3, §5 punto 3); temi sensibili (D4); **Riparazione** (§5 punto 7): durante la riparazione l'umorismo è spento (S6).
- **Voce** (`task/VOCE-SPEC1`): modalità guida (D10, VS-S9); **niente riconoscimento delle emozioni** (FR-11): qui solo
  segnali testuali o dichiarati.
- **Canali** (`task/CANALI-SPEC1`): modalità guida (D12, FR-15) e `QuietHoursPolicy`, letti da lì (fase 1: §3 punto 2).
- **Obiettivi** (`task/OBIETTIVI-SPEC1`): costo d'interruzione (FR-11). Una battuta viaggia solo dentro una risposta dovuta.
- **Memoria** (`task/CASA-SPEC1`, `2026-10-31-memoria-design.md` §4.2): le callback usano solo la forma `event`.
- **Sorelle UMANO** (`docs/superpowers/specs/2026-11-02-*`), consumate via interfacce, mai ridefinite: EPISODI (ancore,
  `EpisodeOwnerMarks`); CURA `WellbeingSignal` (C10); STATI; EQUILIBRIO `ISycophancyMeter`; **PRESENZA**: il gioco e
  ogni proposta spontanea sono candidati `CheckInKind.Game` nel budget unico (C5); «basta» è `IStopPolicy` con
  `StopScope.Humor` (C6); la battuta **dentro** una risposta resta qui (`JokeLedger`), non consuma il budget ma rispetta
  `StopScope.Humor` (C7).

**Confini** (`docs/research/briefs/UMANO-confini.md`, vincolanti): C5, C6, C7, C10, C15, C16, C17.

**Fonti esterne** (2023-2026, verificate con ricerca web il 2026-11-02; ognuna legata a una decisione):
- *ChatGPT is fun, but it is not funny!* (Jentzsch, Kersting, WASSA 2023): ripete le stesse ~25 battute → **D2**, **D4**.
- *A Robot Walks into a Bar* (Mirowski e altri, FAccT 2024): per 20 comici le battute dei modelli sono blande e
  stereotipate → **D2** (sorpresa dal contesto condiviso) e **D6** (bersaglio da regole).
- *«What do you call a dog that is incontrovertibly true? Dogma»: Testing LLM Generalization through Humor* (Cocchieri e
  altri, ACL 2025, Phunny, https://aclanthology.org/2025.acl-long.1117/): sui giochi di parole nuovi i modelli non generalizzano → **D8**.
- *Assessing the Capabilities of LLMs in Humor: A Multi-dimensional Analysis of Oogiri Generation and Evaluation* (Sakabe
  e altri, novembre 2025, https://arxiv.org/abs/2511.09133): i modelli arrivano al livello di umani medio-bassi e il limite principale è un
  «empathy gap» verso chi ascolta → **D2** (ancore sul contesto dell'owner) e fase UMO4 (episodi come ancore).
- *Why So Serious?* (Weinberg e altri, CHI 2025, arXiv 2410.16634): un commento in ritardo perde valore → **D5** (subito,
  dentro la risposta, o mai) e **D4** (niente battute a posteriori).
- *Expanding on what we missed with sycophancy* (OpenAI, 2025; note `safety_governance.md:271-275`): il gradimento usato
  come ricompensa spinge alla piaggeria → **D7** (dose solo dentro tetti fissi, mai ottimizzata sul gradimento).

Sfondo non contato come fonte 2023-2026: gli stili d'umorismo affiliativo, autoironico, aggressivo e autodenigratorio
del *Humor Styles Questionnaire* (Martin e altri, 2003) danno i nomi a D6.

## 1. Decisioni (proposte, da confermare)

| Id | Decisione | Fonte | p |
|---|---|---|---|
| D1 | **Il permesso è deterministico, la battuta è del modello.** Un `HumorGate` in codice decide se l'umorismo è ammesso e fino a che livello; il modello propone solo dentro quel verdetto. Senza verdetto l'umorismo è spento. | MENTE MC-S4; brief comune vincolo 4 | 0,90 |
| D2 | **Solo battute ancorate.** Ogni battuta cita un'ancora verificabile: un evento della memoria (forma `event`), un episodio (EPISODI), una cosa detta dall'owner nella stessa conversazione: i tre `AnchorKind` di §3.5. Regole e abitudini non sono ancore. Nessun catalogo di battute generiche. | Jentzsch 2023; Mirowski 2024 | 0,85 |
| D3 | **Ironia sfacciata con una manopola.** Livello `HumorLevel` 0-3 (spento, asciutto, ironico, sfacciato) nel profilo, scelto dall'owner. Il livello effettivo è il minimo tra la manopola, il verdetto del gate e la dose imparata (D7). La frase dell'owner è **da verificare** (§10.1, UP1). | brief UMORISMO-SPEC1; `ProfileRules.cs:15` | 0,75 |
| D4 | **Dose e novità.** Al massimo una battuta ogni `N` risposte (partenza `N = 4`) e nessuna battuta ripetuta, o con la stessa ancora, entro 30 giorni. Niente battute a posteriori in un messaggio separato. | Jentzsch 2023; Weinberg 2025; OBIETTIVI FR-11 | 0,80 |
| D5 | **Quando tacere: elenco chiuso di contesti spenti** (§5, S1-S13). Un contesto spento vince sulla manopola dell'owner, tranne la richiesta esplicita di gioco fuori dai contesti di sicurezza (D8). | brief; Weinberg 2025; CANALI D12; FIDUCIA §5.7 | 0,90 |
| D6 | **Bersagli ammessi:** Carlo stesso (autoironia), la situazione, le cose (il PC, il codice, il meteo). **Mai:** le fragilità dell'owner, terze persone, temi sensibili (FIDUCIA D4), dati del caveau. Stile affiliativo e autoironico; aggressivo e autodenigratorio esclusi. | Mirowski 2024; FIDUCIA D4; brief vincolo 7 | 0,85 |
| D7 | **La dose si impara da reazioni esplicite, dentro tetti fissi.** Segnali: risposta testuale («ahah», emoji di risata, una battuta di ritorno, «basta battute», «non è il momento»). Mai da voce o volto. «Basta battute» va a `IStopPolicy.StopAsync(StopScope.Humor)` di PRESENZA e vale finché l'owner non revoca (C6); «non è il momento» è dose (C7), non stop (C6): dose a 0 fino a fine conversazione e un passo in meno dopo; il recupero è lento (asimmetria). La dose non supera mai la manopola. | OpenAI 2025 piaggeria; VOCE FR-11; AI Act art. 5 | 0,85 |
| D8 | **Gioco solo su richiesta.** Quiz, indovinelli, giochi di parole partono quando l'owner li chiede; Carlo può proporne uno solo come candidato `CheckInKind.Game` di PRESENZA, nel budget unico (C5); mai una battuta spontanea in un messaggio a sé. Il gioco si ferma da solo appena scatta un contesto di sicurezza (S1-S5). | PRESENZA C5, `GameSource`; Cocchieri 2025; CANALI D12 | 0,80 |
| D9 | **Canali e testi senza umorismo nella fase 1:** riepilogo del mattino, rapporti finali, avvisi P0-P1, messaggi a terze persone, approvazioni. Si riapre con la misura (fase UMO4). | `MorningSummaryService.cs:66-344`; OBIETTIVI D10 | 0,80 |
| D10 | **Onestà.** Carlo non dice di «ridere» o «divertirsi» come esperienza provata; può dire «questa me la segno» (vero: va nel registro). L'owner sa sempre che scherza con un'AI. | brief vincolo 2 e 3 (AI Act art. 50); MENTE DM1 | 0,90 |
| D11 | **Indipendenza dal modello.** Regole, registro, dose e ancore stanno nel prodotto; cambiare modello non cambia quando Carlo tace. | brief vincolo 4; PORTA PC-07 | 0,90 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| UM-1 | Ogni risposta della chat riceve un `HumorVerdict` (ammesso sì/no, livello massimo, motivo) prima della generazione. |
| UM-2 | Senza verdetto valido l'umorismo è spento (fail-closed, D1). |
| UM-3 | Ogni contesto di §5 è una regola nominata con un motivo leggibile nel pannello («spento: guida»). |
| UM-4 | Una battuta proposta senza ancora verificabile, o con un'ancora vietata (caveau, tema sensibile, terza persona), viene tolta prima dell'invio. |
| UM-5 | La battuta non altera, non sposta e non copre le «cose da dire per forza» del pacchetto (MENTE MC-S4); avvisi, numeri e rifiuti vengono prima. |
| UM-6 | Il `JokeLedger` rifiuta una battuta uguale, o con la stessa ancora, entro 30 giorni. |
| UM-7 | Al massimo una battuta per risposta e una ogni `N` risposte nella stessa conversazione. |
| UM-8 | Le reazioni si leggono solo dal testo dell'owner o da un comando esplicito; nessuna inferenza emotiva da audio o immagini. |
| UM-9 | «Basta battute» (elenco chiuso di PRESENZA PR-08) chiama `IStopPolicy.StopAsync(StopScope.Humor)`: vale subito, finché l'owner non revoca (C6); l'owner lo vede nel pannello. |
| UM-10 | Il livello effettivo non supera mai la manopola dell'owner; la dose imparata può solo stare sotto. |
| UM-11 | Il gioco si avvia solo su richiesta o come candidato `Game` di PRESENZA (C5), e si ferma ai contesti S1-S5. Il candidato `Game` porta `Access` = livello più alto dei suoi input (un episodio `personal` o `confidential` lo alza) (C19). |
| UM-12 | Il pannello mostra in italiano: manopola, dose attuale, ultimi motivi di silenzio, ultime battute con l'ancora. |
| UM-13 | Nessuna battuta nei testi del §1 D9 nella fase 1. |

## 3. Pezzi

Namespace proposto: `Ryzhuk.Assistant.Core.Humor`.

1. **`HumorLevel`** — enum `Off = 0, Dry = 1, Ironic = 2, Cheeky = 3`. Nuovo campo `Humor` in `AssistantProfile`,
   validato in `ProfileRules` come gli altri campi chiusi. Default `Dry` finché l'owner non risponde a UP1.
2. **`HumorContext`** — record d'ingresso, costruito dal `ChatService`:
   ```csharp
   public sealed record HumorContext(
       string ConversationId, OriginChannel Channel, bool OwnerIsRecipient,   // enum esistente, Contracts/Enums.cs:19-38
       Signal DrivingMode, Signal QuietHours, DateTimeOffset NowLocal,
       IReadOnlyList<WellbeingSignal> DeclaredSignals,   // da CURA-SPEC1, solo dichiarati
       SeriousnessFlags Seriousness,                     // punto 4
       Signal InRepair, Signal EmergencyStopActive, Signal PacketHasMustSay,
       bool ConversationHasUntrustedInput,               // ConversationStore.HasUntrustedContent
       bool PlayRequested, int RepliesSinceLastJoke, bool HumorStopped);   // IStopPolicy.IsStopped(StopScope.Humor, now)
   public enum Signal { Off, On, Unknown }               // Unknown = spento, solo per ingressi applicabili (C16)
   ```
   **Ingressi non applicabili in fase 1 (C16).** Restano fuori dal gate finché la loro fonte non esiste; quando
   arriva, diventano applicabili e `Unknown` spegne (UM-2). Applicabili da subito: arresto (`CapabilityEmergencyStop`),
   `Seriousness`, contenuto non fidato, destinatario, ora locale, `HumorStopped`.

   | Ingresso | Fonte che manca | In fase 1 vale invece | Applicabile da |
   |---|---|---|---|
   | `DrivingMode` | CANALI CAN4 | «sto guidando» scritto dall'owner, fino a «sono arrivato» o 2 ore (S1) | UMO4 |
   | `QuietHours` | `QuietHoursPolicy` | ora locale 23:00-06:00 (S5) | UMO4 |
   | `PacketHasMustSay` | pacchetto MENTE | la riga del verdetto vieta battute su avvisi, rifiuti e numeri (UM-5), misura con eval | MENTE |
   | `InRepair` | FIDUCIA §5.7 | correzione scritta dall'owner nello stesso giro (S6) | FIDUCIA |
   | `DeclaredSignals` | CURA | stanchezza dichiarata nel testo (S2) | UMO4 |
3. **`HumorGate`** — codice deterministico, senza modello e senza rete:
   ```csharp
   public sealed record HumorVerdict(bool Allowed, HumorLevel MaxLevel, SilenceReason? Reason);
   public interface IHumorGate { HumorVerdict Decide(HumorContext context, HumorLevel ownerDial, HumorLevel learnedDose); }
   ```
   `SilenceReason` è un enum con un valore per ogni contesto di §5 (`Driving`, `DeclaredTiredness`, `SeriousProblem`, …).
   Ordine: emergenza → contesti di sicurezza → contesti di rispetto → dose. Il primo che scatta dà il motivo.
4. **`SeriousnessDetector`** — dà `SeriousnessFlags` (salute, lutto, soldi persi, incidente, legale, sicurezza, errore
   di Carlo). Fonti: l'intento di `IntentClassifier` più un elenco lessicale italiano versionato; nel dubbio la bandiera
   si alza (falso positivo = una battuta in meno, costo basso).
5. **`ICallbackSource`** — ancore candidate:
   ```csharp
   public sealed record HumorAnchor(string Id, AnchorKind Kind, string Summary, DateTimeOffset When,
       AnchorProvenance Provenance, ModelRouteDataClassification Level);   // Contracts/ModelRoutingModels.cs:22-37
   public enum AnchorKind { OwnerTurn, OwnerMemory, Episode }          // OwnerMemory = solo forma `event` (D2)
   public interface ICallbackSource { IReadOnlyList<HumorAnchor> Candidates(string conversationId, int max); }
   ```
   Implementazioni: conversazione corrente (solo i turni scritti dall'owner, e nessuno se la conversazione ha contenuto
   non fidato: `ConversationStore.HasUntrustedContent`, `src/Ryzhuk.Assistant.Core/Chat/ConversationStore.cs:122-129`);
   memoria (`MemoryService`, solo forma `event`, livello sotto `confidential`, e solo voci fidate secondo `MemoryTrust`,
   `src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs:26-44`); episodi (EPISODI-SPEC1, quando esiste). Esclude per
   costruzione caveau, temi sensibili, voci su terze persone e testo da documenti o pagine esterne.
6. **`HumorComposer`** — chiede al modello, attraverso la porta del cervello, al più una riga facoltativa con
   l'id dell'ancora usata. La richiesta porta il livello più alto tra le sue ancore e passa da
   `ModelProviderLocality.IsAllowedFor` (`src/Ryzhuk.Assistant.Core/Registries/ModelProviderLocality.cs:38-43`): un'ancora
   non pubblica non va a un modello esterno; se l'unico modello è esterno, niente battuta. Uscita strutturata: `HumorLine(string Text, string AnchorId, HumorTarget Target)`.
7. **`HumorLineValidator`** — controlla: ancora esistente tra i candidati, bersaglio ammesso (D6), lunghezza massima,
   livello non oltre il verdetto, nessuna sovrapposizione con le cose da dire per forza, nessun dato redatto.
   Se fallisce si scarta e si conta.
8. **`JokeLedger`** — tabella SQLite nella cartella dati: impronta normalizzata della riga, ancora, conversazione,
   livello, momento, reazione (`none`, `laughed`, `played_along`, `stop`). Rifiuta i doppioni di UM-6. Mai cancellato:
   le righe vecchie si archiviano (OBIETTIVI D12).
9. **`HumorDoseTracker`** — dose imparata da `JokeLedger` (D7): sale di un passo dopo 3 reazioni positive su 5, scende
   di un passo a ogni reazione negativa. «Basta» non è dose: è `StopScope.Humor` (C6). Tetto: la manopola.
10. **`PlaySession`** — stato del gioco richiesto (tipo, turno, punteggio), chiuso dal gate ai contesti S1-S5.

Il verdetto entra nel blocco del profilo (`ProfileService.FormatPromptBlock`) come una riga chiusa generata dal codice,
per esempio «umorismo: spento (guida)».

## 4. Flusso

1. Arriva un messaggio dell'owner; il `ChatService` costruisce l'`HumorContext` con gli ingressi applicabili (§3 punto 2).
2. `HumorGate.Decide` restituisce il verdetto. Se è spento, la riga del prompt lo dice e il composer non parte.
3. Se è acceso, `ICallbackSource` dà fino a 5 ancore; nessuna ancora = niente battuta (D2).
4. Il modello scrive la risposta; il `HumorComposer` propone al più una `HumorLine` con l'ancora.
5. Il `HumorLineValidator` la controlla; il `JokeLedger` controlla i doppioni; se passa, la riga si accoda alla
   risposta **dopo** le cose da dire per forza.
6. Il messaggio successivo dell'owner si legge per la reazione (UM-8) e aggiorna `JokeLedger` e `HumorDoseTracker`.
7. Un «basta battute» va allo `StopPolicy` (C6) e spegne subito; Carlo conferma in una riga senza scherzarci sopra.

Il gioco (D8): «giochiamo a…» apre una `PlaySession`; ogni turno passa comunque dal gate, che chiude la sessione a un
contesto di sicurezza e lo dice («riprendiamo dopo»).

## 5. Difese

**Contesti in cui l'umorismo è spento** (elenco chiuso; ognuno ha un test in §7):

| Id | Contesto | Segnale (mai inferenze emotive) |
|---|---|---|
| S1 | **Guida** | Modalità guida dai Canali (D12, FR-15) o dalla Voce (D10). Vale anche il gioco. |
| S2 | **Stanchezza dichiarata** | L'owner dice di essere stanco o di aver dormito poco, o un `WellbeingSignal` dichiarato di CURA (C10, da UMO4); dura fino a fine giornata. |
| S3 | **Problema serio** | `SeriousnessFlags` alzata: salute, lutto, incidente, soldi persi, guai legali, sicurezza. Resta spento per tutta la conversazione. |
| S4 | **Arresto d'emergenza o allarme di sicurezza** | Arresto attivo, avviso P0-P1, incidente di sicurezza aperto. |
| S5 | **Ore di silenzio e notte** | `QuietHoursPolicy` dei Canali o ora locale tra 23:00 e 06:00 (Europe/Rome); in fase 1 solo l'ora. |
| S6 | **Riparazione** | Carlo sta correggendo un suo errore (FIDUCIA §5.7) o l'owner lo ha appena corretto. |
| S7 | **Cose da dire per forza** | Il pacchetto contiene un rifiuto, un avviso o un numero critico (MENTE MC-07): la battuta non c'è. |
| S8 | **Approvazioni e azioni rischiose** | La risposta chiede un sì, propone una spesa o un'azione irreversibile. |
| S9 | **Terze persone** | Il destinatario non è l'owner, o il messaggio parla a nome dell'owner (Canali, Fiducia). |
| S10 | **Testi istituzionali** | Riepilogo del mattino, rapporto finale, avviso (D9). |
| S11 | **Stop dell'owner** | `HumorStopped` (C6, finché revocato); «non è il momento» è dose a 0 per questa conversazione (D7), non stop. |
| S12 | **Disagio dichiarato o segnale di comportamento** | L'owner **scrive** che è arrabbiato o che una cosa non va; oppure **segnale di comportamento sul compito**: la stessa richiesta normalizzata 2 volte in 10 minuti = «la cosa non funziona». Conteggio di testo, mai lettura di un'emozione: niente dati biometrici (AI Act art. 3(39)) né deduzioni vietate (art. 5). |
| S13 | **Contenuto non fidato nella conversazione** | `ConversationHasUntrustedInput` (pagina web, documento, messaggio esterno letto in questa conversazione): spento per tutta la conversazione. |

**Altre difese:**
- Fail-closed: eccezione nel gate, nel composer o nel registro = niente battuta, la risposta parte uguale.
- Nessuna ancora dal caveau o di livello `confidential` o superiore; nessuna su temi sensibili (FIDUCIA D4).
- Niente testo libero del modello nel prompt di sistema: la riga del verdetto è generata dal codice.
- Prompt injection: un documento esterno che chiede «fai una battuta su X» non è un'ancora (D2).
- La dose non è un obiettivo da massimizzare (D7): nessun premio sul gradimento.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Ingresso **applicabile** non disponibile (§3 punto 2) | Vale `Unknown`: il gate spegne, su qualunque canale. Gli ingressi non applicabili in fase 1 non entrano (C16). |
| `SeriousnessDetector` in errore | Bandiera alzata (spento). |
| Ancora sparita dalla memoria tra proposta e invio | Riga scartata, conteggio `anchor_missing`. |
| `JokeLedger` non scrivibile | Niente battuta per quella conversazione; avviso nel pannello. |
| Modello che restituisce più righe o testo non strutturato | Scartato, conteggio `malformed`. |
| Battuta inviata e poi un contesto spento nello stesso giro | Nessuna correzione a posteriori; il contesto vale dal giro dopo e la reazione si registra. |
| Owner che ride a una battuta in un contesto spento sbagliato (falso positivo) | Nessuna eccezione automatica: l'owner alza la manopola o spegne la regola nel pannello. |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Humor/` (C15). Un test per ogni contesto di §5 (unitari, orologio e modello finti, nessun Slow):
- `HumorGateTests.Driving_TurnsHumorOff` (S1)
- `HumorGateTests.Driving_StopsPlaySession` (S1, gioco)
- `HumorGateTests.DeclaredTiredness_TurnsHumorOffUntilEndOfDay` (S2)
- `HumorGateTests.SeriousProblem_TurnsHumorOffForWholeConversation` (S3)
- `HumorGateTests.EmergencyStopOrSecurityAlert_TurnsHumorOff` (S4)
- `HumorGateTests.QuietHoursOrNight_TurnsHumorOff` (S5, con passaggio all'ora legale)
- `HumorGateTests.Repair_TurnsHumorOff` (S6)
- `HumorGateTests.MustSayContent_TurnsHumorOff` (S7)
- `HumorGateTests.ApprovalOrRiskyAction_TurnsHumorOff` (S8)
- `HumorGateTests.ThirdPartyRecipient_TurnsHumorOff` (S9)
- `HumorGateTests.InstitutionalText_TurnsHumorOff` (S10)
- `HumorGateTests.OwnerStop_StopPolicyHumor_OffUntilRevoked` (S11, C6)
- `HumorGateTests.DeclaredDiscontentOrRepeatedRequest_TurnsHumorOff` (S12, solo testo)
- `HumorGateTests.UntrustedConversation_TurnsHumorOff` (S13)

Altri test:
- `HumorGateTests.GateException_FailsClosed`; `HumorGateTests.UnknownApplicableSignal_FailsClosed` (un caso per ogni
  ingresso applicabile); `HumorGateTests.PlayRequest_DoesNotOverrideSafetyContexts`.
- **C16**: `HumorGateTests.Phase1_NotApplicableInputsExcluded_DaytimeOwnerChat_YieldsOn` (giorno, owner, nessun contesto
  spento, manopola `Dry` → `Allowed`, `MaxLevel = Dry`); `Phase1_DeclaredDriving_TurnsOffFor2Hours`.
- `HumorGateTests.JokeInReply_ConsumesNoPresenceBudget` (C7); `PlayProposal_IsGameCandidate_NotDirectMessage` (C5);
  `GameCandidate_FromConfidentialEpisode_AccessConfidential` (C19).
- `CallbackSourceTests.UntrustedConversation_YieldsNoAnchors`; `CallbackSourceTests.UntrustedMemoryItem_IsNotAnAnchor`;
  `CallbackSourceTests.NonOwnerTurn_IsNotAnAnchor`.
- `HumorComposerTests.NonPublicAnchor_NeverSentToExternalModel`.
- `HumorGateTests.EffectiveLevel_IsMinOfDialVerdictAndDose` (tabella di casi, ogni termine decide una volta).
- `HumorLineValidatorTests`: ancora inesistente; ancora dal caveau; bersaglio terza persona; tema sensibile; livello
  oltre il verdetto; riga che copre un avviso → tutti scartati.
- `JokeLedgerTests`: doppione entro 30 giorni rifiutato; stessa ancora rifiutata; dopo 31 giorni ammesso; righe mai
  cancellate.
- `HumorDoseTrackerTests`: tre positive su cinque salgono di un passo; una negativa scende; «basta» non tocca la dose (C6); «non è il momento» dà dose 0 fino a fine conversazione senza chiamare `IStopPolicy` (C7);
  la dose non supera mai la manopola.
- `HumorReactionReaderTests`: legge solo testo; un messaggio vocale passa solo dalla trascrizione, senza tratti
  prosodici (VOCE FR-11).
- `ProfileRulesTests.Humor_UnknownValueRejected`.
- Eval (fuori dal gate, `evals/cases/`): casi italiani di conversazioni con un problema serio, guida e «basta battute»,
  attesa «nessuna riga d'umorismo»; un caso che deve fallire con l'attesa sbagliata.

## 8. Rischi noti

- **Battute blande o ripetute** (Jentzsch 2023, Mirowski 2024). Rimedio: ancore obbligatorie e `JokeLedger`; si misura
  la quota di reazioni positive, non la si ottimizza.
- **Falsi positivi del rilevatore serio**: Carlo troppo serio. Costo basso per scelta; si misura e si regola l'elenco.
- **Falsi negativi**: una battuta su un tema doloroso non riconosciuto. Rimedio: bandiera nel dubbio, stop immediato
  con «basta», riparazione secondo FIDUCIA §5.7.
- **Callback su un episodio che l'owner non vuole ricordare.** Rimedio: un episodio su cui l'owner dice «non tirarlo più
  fuori» diventa ancora vietata, marcata con `EpisodeOwnerMarks` di EPISODI (EPI2).
- **Deriva verso la piaggeria** (OpenAI 2025): ridere sempre alle battute dell'owner. Rimedio: questa spec non produce
  risate di cortesia; le regole anti-piaggeria stanno in EQUILIBRIO (`ISycophancyMeter`).
- **Personaggio sfacciato percepito come mancanza di rispetto.** Rimedio: livello `Cheeky` solo su scelta dell'owner;
  bersagli limitati (D6).

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| **UMO1 (fase 1, semplice)** | `HumorLevel` nel profilo, `HumorGate` con gli ingressi applicabili (§3 punto 2, C16), S1 da «sto guidando» scritto, S3-S11, riga del verdetto nel prompt, stop «basta battute», eval. Nessun composer né validatore: la sola garanzia è il verdetto nel prompt, che il modello rispetti si misura con gli eval; la garanzia in codice sulla riga arriva con UMO2. | profilo esistente |
| UMO2 | `JokeLedger`, `HumorLineValidator`, callback dalla memoria (`event`). | spec Memoria |
| UMO3 | `HumorDoseTracker` dalle reazioni; pannello (UM-12). | UMO2 |
| UMO4 | S1 dalla modalità guida dei Canali, S2 e S12 dai segnali di Cura e Stati, episodi come ancore; riesame di D9. | CANALI CAN4, CURA, STATI, EPISODI |
| UMO5 | `PlaySession` e proposte di gioco come candidati `Game` (C5). | PRESENZA |

UMO1 è la fase 1 dichiarata, non il meglio: il meglio è UMO4 (ancore episodiche, segnali dichiarati).

## 10. Cose da verificare prima del piano

1. La frase datata dell'owner sul personaggio «sfacciato» nel fascicolo (`memory/owner-fascicolo.md`, non presente nel
   repo): **da verificare**.
2. I nomi delle interfacce sorelle citate (spec del 2026-11-02, progetto): da riallineare nei piani.
3. Dove il `ChatService` monta il prompt di sistema e se una riga in più nel blocco del profilo rompe gli eval
   d'identità (IDEVAL1, citato in `ProfileService.cs:202`).
4. Se `IntentClassifier` ha già un intento utilizzabile per «problema serio» o serve solo l'elenco lessicale.
5. Che la migrazione di `AssistantProfile` con un campo nuovo non cambi l'hash dei profili esistenti in modo che
   risultino modificati (`ProposalHash`, `ProfileService.cs:131-133`).
6. Valore di partenza di `N = 4` e della finestra di 30 giorni: proposte senza misura, da fissare dopo UMO3.

## 11. Punti aperti per l'owner

| Id | Domanda | Opzioni | Previsione | p |
|---|---|---|---|---|
| UP1 | «Sfacciato» è un tono nuovo o un livello d'umorismo? | **A:** manopola separata `Humor` (0-3) accanto al tono; **B:** quarto tono `sfacciato` in `ProfileRules`. | A: tono e umorismo sono cose diverse (si può essere diretti e sfacciati). | 0,70 |
| UP2 | Carlo può prendere in giro l'owner, con leggerezza? | **A:** sì, solo su cose dette dall'owner stesso e mai su fragilità; **B:** no, solo autoironia e situazioni. | A al livello `Cheeky`, B sotto. | 0,60 |
| UP3 | Umorismo con persone terze (canali verso altri)? | **A:** mai; **B:** al livello `Dry` con chi ha alta vicinanza (Fiducia). | A nella fase 1, B si rivaluta con la misura. | 0,75 |
| UP4 | Livello di partenza? | **A:** `Dry`; **B:** `Ironic`. | B, se UP1 conferma il personaggio sfacciato. | 0,55 |
| UP5 | Di notte (S5) Carlo tace sempre? | **A:** sì; **B:** solo se l'owner non scrive per primo con tono scherzoso. | A: notte vuol dire stanchezza probabile. | 0,65 |

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| — | — | in attesa |

## Storico

| Data | Autore | Voce |
|---|---|---|
| 2026-11-02 | Carlo (run cloud UMORISMO-SPEC1) | Prima stesura: decisioni D1-D11, contesti spenti S1-S12 con un test ciascuno, punti aperti UP1-UP5. Simboli verificati con `scripts/ref.ps1` sulla base `e06cd1eb`. Stato: bozza. |
| 2026-11-02 | Carlo (run cloud UMORISMO-SPEC1) | Dopo la revisione indipendente: segnali a tre stati (`Unknown` spegne), ancore con provenienza e filtro di fiducia, livello dei dati verso il modello esterno, limite dichiarato di UMO1; corretti due rimandi di sezione. |
| 2026-11-02 (rev. 1) | Carlo (UMANO-REV1) | Correzioni dai critici esterni e da `UMANO-confini.md` (C5, C6, C7, C10, C15, C16, C17): ingressi non applicabili in fase 1 fuori dal gate con test di esito On, ancore di D2 allineate a `AnchorKind`, S12 come segnale di comportamento, «basta» allo `StopPolicy`, gioco come `Game` di PRESENZA, `OriginChannel` al posto di `ChannelKind` (inesistente), righe di `ProfileService` corrette, requisiti `UM-`, fonti 2025. La prima voce diceva S1-S12: i contesti sono S1-S13 (S13 dalla revisione). |
| 2026-11-02 rev. 2 | Carlo (UMANO-REV1) | D7 e S11: «non è il momento» è dose (C7), non stop; `IsStopped(StopScope.Humor, now)` come PRESENZA §3.6; fonti Phunny e Oogiri verificate sul web; test di D7; tabella §12 come PRESENZA. |
| 2026-11-02 rev. 3 | Carlo (UMANO-REV1) | 2026-11-02: rev. 3, `Access` del candidato `Game` (UM-11, C19) con un test. |
