# Attenzione di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud ATTENZIONE-SPEC1) |

Nessun codice nuovo. Tra le voci della lavagna (MENTE MC-01) un **selettore** sceglie le *k* che contano adesso e
solo quelle si diffondono a tutti i moduli (Global Workspace Theory). Il resto è **inibito con un motivo**, non perso.
Cambiare compito ha un **costo** esplicito. Policy, approvazioni e arresto **non si pesano mai** e arrivano a tutti.

Copre le righe 9, 10, 11 e 46 di `2026-11-02-mappa-capacita-umane-design.md` §3.2, la riga ATTENZIONE-SPEC1 di §3.3
e la «stanchezza» di §5.2. Materiale di progetto, non prova di implementazione.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (localizzato con `powershell -NoProfile -File scripts/ref.ps1 <Simbolo>` sulla base c6a1d4aa):

| Simbolo | Dove | Uso qui |
|---|---|---|
| `PolicyEngine` | `src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:5-325` | inibizione **dura**: il selettore ne legge solo l'esito |
| `CapabilityEmergencyStop` | `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityEmergencyStop.cs:3-63` | `IsActive` e l'evento `Changed`: sorgente della voce obbligatoria «arresto» |
| `ApprovalsService` | `src/Ryzhuk.Assistant.Core/Approvals/ApprovalsService.cs:21-521` | richieste ed esiti di approvazione: voci obbligatorie, mai pesate |
| `AssistantEventBus` | `src/Ryzhuk.Assistant.Core/Runtime/AssistantEventBus.cs:7-178` | trasporto candidato della diffusione (da verificare, §10) |
| `MissionRunner` | `src/Ryzhuk.Assistant.Core/Missions/MissionRunner.cs:17-1469` | il «compito corrente» (focus) quando lavora una missione |
| `MissionCancellationRegistry` | `src/Ryzhuk.Assistant.Core/Missions/MissionCancellationRegistry.cs:6-61` | sospensione di una missione quando il focus cambia |
| `IMissionQueue` | `src/Ryzhuk.Assistant.Core/Missions/MissionQueue.cs:3-36` | coda: fonte dei candidati di tipo `task` |
| `UsageGuard` | `src/Ryzhuk.Assistant.Core/Budget/UsageGuard.cs:40-474` | quota residua: entra nel costo, mai su una `Mandatory` |
| `MorningSummaryService` | `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344` | riepilogo: dove PRESENZA mette le `OwnerBound` non consegnate |
| `PresenceMode` | `src/Ryzhuk.Assistant.Contracts/Enums.cs:66-90` | modalità dell'owner, letta per il costo d'interruzione |

**Non trovati** da `ref.ps1`: `Blackboard`, `MindCoordinator`,
`SalienceEngine`, `InterruptionPolicy`, `EmergencyStopService`, `ApprovalService`. La lavagna e il coordinatore
sono progetto (MENTE), non codice. `IOwnerClock` è progetto di RICORRENZE (non è nel codice).

**Confini** (`docs/research/briefs/UMANO-confini.md`, righe «Proprietario», vincolanti): **C5/C20** PRESENZA è l'unico
cancello verso l'owner: qui si ordina il lavoro interno e si dà un punteggio, le voci per l'owner diventano candidati
PRESENZA; **C6** `StopPolicy` di PRESENZA, ambito `Humor` incluso; **C3** lo Score dei ricordi è di OBLIO
`SalienceStore` (qui `AttentionScore`, un'altra cosa); **C11** caveau per compartimenti; **C13** `IOwnerClock` di
RICORRENZE; **C15** test in `tests/Ryzhuk.Assistant.Tests/Mind/Attention/`; **C16** ingressi di fase 1 (§9.1);
**C18** nessuna cancellazione; **C19** `Access` del candidato; **C22** «Modello della situazione» (§3.4); **C24** AT-/AD/AP.

**Spec sorelle** (stessa cartella; citate, non riscritte):

| Sorella | Sezione | Cosa si riusa | Cosa aggiunge questa spec |
|---|---|---|---|
| MENTE (`2026-11-01-mente-carlo-design.md`) | §3 MC-01..MC-05; §4 MC-10 | lavagna solo-aggiunte, tipi di voce, budget B0-B3, scadenze, tetti fissi | punteggio e selezione; la lavagna **non cambia schema** (AD3) |
| STRUMENTI (`2026-11-02-strumenti-azioni-design.md`) | §6.6 Budget di attenzione | «un numero massimo di domande al giorno, deciso dall'owner e misurato. Tutto ciò che non è urgente va nel riepilogo» | nessun contatore qui: §6.6 conta le domande **dentro** il tetto di PRESENZA (C20, PRESENZA PR-16) |
| OBIETTIVI (`2026-11-02-obiettivi-autonomia-design.md`) | OBIETTIVI FR-11; §3 `InterruptionPolicy` | urgenza, valore, costo d'interruzione verso l'owner | la stessa terna ordina le voci **interne** |
| PRESENZA (`2026-11-02-presenza-design.md`) | §3.2 `CheckInCandidate`, §3.3 tetto unico, §3.6 `IStopPolicy`, PR-16, PR-17 | cancello unico, budget, momento, stop per Kind | le voci `OwnerBound` vincenti diventano `CheckInCandidate` (AD5) |
| SPAZIO (`2026-11-02-spazio-luoghi-design.md`), RICORRENZE (`…ricorrenze…` D9 `RhythmContext`), CURA (`…cura-benessere…` D2) | luoghi, soste, ritmi, ore di guida | i fatti della situazione | li legge e li compone (§3.4); non li calcola |
| UMORISMO (`2026-11-02-umorismo-design.md`) | D5, §5 S1-S13 | elenco chiuso dei contesti in cui tacere | contesti spenti → `ContextSilenced`; stop `Humor` → `OwnerStopped` (AT-15) |
| STATI (`2026-11-02-stati-interni-design.md`) | D6; §3 `Load` | gli stati rendono solo più prudenti | `Load` alto abbassa *k* (AT-11) |
| OBLIO (`2026-11-02-oblio-salienza-design.md`) | D4, D9, D10 | Score dei **ricordi** (C3) e primo piano di K ricordi | `AttentionScore` è delle **voci di lavoro**; un ricordo entra come `evidence` con lo Score di OBLIO come «valore», mai ricalcolato |
| SPECCHIO (`2026-11-02-specchio-metacognizione-design.md`) | §4, MC-01 `critique` | il critico fresco scrive voci `critique` | un `critique` bloccante è `Mandatory` (AD2) |

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| AD1 | **Attenzione = instradamento, non esperienza.** Carlo non dice «sono distratto»; dice «ho messo da parte X: 0,31, sotto la soglia 0,45». | mappa MD6 e §5.1; *Consciousness in Artificial Intelligence* (Butlin, Long e altri, 2023) | 0,95 |
| AD2 | **Due classi di voce.** `Mandatory` (arresto d'emergenza, esito di `PolicyEngine`, richiesta o esito d'approvazione, revoca di capacità, `critique` bloccante) **salta il punteggio**, non conta in *k* e si diffonde sempre a tutti nello stesso ciclo, senza perdite e in ordine fisso (arresto > revoca > policy > approvazione); dinieghi uguali ripetuti si fondono. La diffusione **informa**, non protegge: ogni modulo ricontrolla da sé arresto, policy e approvazioni. `Scored` (tutto il resto) passa dal selettore. | brief ATTENZIONE-SPEC1; mappa §3.3; AGENTS.md «fail-closed» | 0,95 |
| AD3 | **La salienza vive in una tabella derivata** (`mind_attention`, chiave = id della voce), ricostruibile dalla lavagna; lo schema di MC-01 non cambia e la lavagna resta solo-aggiunte. | mappa §10 (domanda aperta); OBLIO D10 (derivato ricostruibile) | 0,85 |
| AD4 | **Pochi posti: *k* = 3 voci `Scored` per ciclo nella fase 1.** Uno spazio piccolo basta e uno più grande non aiuta; un contesto lungo peggiora l'uso delle informazioni nel mezzo. | Dossa e altri 2024; Liu e altri 2023 (§ Fonti) | 0,75 |
| AD5 | **Un solo cancello: PRESENZA.** Una voce `Scored` `OwnerBound` che vince non esce: diventa un `CheckInCandidate` (PRESENZA §3.2) con il Kind della sua sorgente, l'`Access` più alto dei suoi input (C19) e l'`AttentionScore` come informazione. Se e quando interrompere l'owner lo decide solo PRESENZA, con il tetto unico; il contatore STR §6.6 conta le domande **dentro** quel tetto, non accanto (C20, PRESENZA PR-16). Le voci interne non consumano nulla. | UMANO-confini C5, C20; STR §6.6 | 0,90 |
| AD6 | **Inibizione con motivo, vocabolario chiuso.** Ogni voce `Scored` non diffusa riceve un `InhibitionRecord` con un codice tra: `BelowK`, `BelowFloor`, `Superseded`, `PolicyVetoed`, `ContextSilenced`, `OwnerStopped`, `SwitchCostTooHigh`, `Stale`, `ScorerError`. Nessun testo libero dal modello nel motivo. | RECURRING-FINDINGS «derived-text taint» (vocabolario chiuso); mappa riga 10 | 0,90 |
| AD7 | **Inibizione morbida e reversibile.** Un'inibita resta sulla lavagna; torna candidata a ogni ciclo e può vincere se il punteggio sale. Dopo `Stale` (scadenza dura MC-03 passata) non torna più. L'inibizione dura resta solo di `PolicyEngine`. | mappa riga 155 «inibizione dura: resta di `PolicyEngine`» | 0,90 |
| AD8 | **Costo del cambio di compito.** Un candidato di un altro compito vince solo se supera il focus di δ più il costo di ripresa (contesto, passi aperti): l'attenzione non oscilla. | Gupta e altri 2024 (task-switch); Kuo e altri 2026 via PRESENZA D3 | 0,80 |
| AD9 | **Stanchezza come costo crescente.** Più un giro dura nello stesso focus, più costa proseguire senza punto di ripresa; oltre una soglia vince la voce «riassumi e fissa un checkpoint». Misura, non fatica provata. | mappa §5.2 riga «Stanchezza»; MENTE MC-05 (solo tetti fissi) | 0,70 |
| AD10 | **Calcolo senza modello.** Punteggio, *k*, costo del cambio e inibizione sono codice deterministico; il tempo viene da `IOwnerClock` di RICORRENZE (C13), mai da `DateTime.Now`. Il modello può proporre urgenza e valore solo come numeri limitati, mai alzare la classe di una voce. | PRESENZA D7; PROCESSO §15 (script prima dell'AI) | 0,85 |
| AD11 | **Trasparenza.** La lente «Mente» (MENTE §6) mostra a ogni ciclo le voci diffuse, le inibite con il motivo e il focus; l'owner può forzare una voce in cima («guarda questo») o vietarne una. | AI Act art. 50; AGENTS.md «Owner panel» | 0,85 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| AT-01 | Ogni voce nuova della lavagna è classificata `Mandatory` o `Scored` da regole in codice sul tipo e sulla sorgente, mai dal modello. Tipo o sorgente sconosciuti, o classificatore in errore: `Mandatory` se la sorgente è di sicurezza (arresto, capacità, policy, approvazioni), altrimenti la voce resta fuori dal ciclo con evento d'errore. «Bloccante» di un `critique` è un campo chiuso validato in codice, non una frase del critico. |
| AT-02 | Una voce `Mandatory` si diffonde a tutti i moduli registrati nello stesso ciclo, prima di qualunque calcolo, e non conta in *k*. |
| AT-03 | L'arresto d'emergenza (`CapabilityEmergencyStop.Changed` = `true`) produce una voce `Mandatory`; finché `IsActive` è vero il selettore non avvia nessuna diffusione `Scored` e non fa ripartire quelle già in coda. |
| AT-04 | Il punteggio di una voce `Scored` è quello di §3.2; il risultato ha componenti salvate (numeri), non testo. |
| AT-05 | Per ciclo si diffondono al massimo *k* voci `Scored` sopra la soglia minima `Floor`; *k* parte da 3 (AD4). |
| AT-06 | Ogni voce `Scored` non diffusa ha un `InhibitionRecord` con codice del vocabolario chiuso (AD6) e i numeri che lo giustificano. |
| AT-07 | Un candidato di un compito diverso dal focus vince solo se `Score(c) ≥ Score(focus) + δ + SwitchCost(c)`; altrimenti `SwitchCostTooHigh`. Eccezione: un candidato alla scadenza dura cambia il focus senza margine, ma solo se la scadenza è fissata in codice o dall'owner (`mind_runs`, MC-01), mai da un numero proposto dal modello. |
| AT-08 | Una voce `OwnerBound` che vince diventa un `CheckInCandidate` di PRESENZA (AD5) e qui finisce: niente contatore proprio, niente invio diretto. Le `Mandatory` verso l'owner (approvazioni) seguono le regole P0/P1 di PRESENZA §3.3. |
| AT-09 | Una voce con verdetto negativo di `PolicyEngine` non è mai `Scored` vincente: si inibisce `PolicyVetoed` e l'esito diventa voce `Mandatory`. |
| AT-10 | I contesti spenti di UMORISMO D5 inibiscono le voci di gioco con `ContextSilenced`; non toccano le voci `Mandatory`. |
| AT-11 | `Load ≥ 0,70` (STATI §3) abbassa *k* di 1 (minimo 1); nessuno stato alza *k*. |
| AT-12 | La tabella `mind_attention` si ricostruisce dalla lavagna e dagli eventi; nessun metodo la usa per cancellare voci. |
| AT-13 | Ogni ciclo scrive un evento `mind.attention.cycle` con id delle voci, punteggi, motivi, focus, *k*; mai il testo delle voci. |
| AT-14 | L'owner può forzare (`Pin`) o vietare (`Mute`) una voce dalla lente; `Mute` non vale per le voci `Mandatory`. «Dimentica» su una voce è un `Mute` con lapide in `mind_attention`: lavagna e archivio restano intatti (C18). |
| AT-15 | Prima del punteggio ogni voce di gioco (UMORISMO, Kind `Game` o battuta dentro una risposta) interroga `IStopPolicy.IsStopped(Humor, now)` e quella del suo Kind (PRESENZA §3.6, C6); se fermata è inibita `OwnerStopped`. Nessuna semantica di stop propria. |
| AT-16 | Il modello della situazione (§3.4) entra solo in `InterruptionCost` e nei veti; un fatto `Unknown` di un ingresso applicabile vale il caso più prudente (C16, §9.1). |

## 3. Pezzi

### 3.1 Tipi (namespace proposto `Ryzhuk.Assistant.Core.Mind.Attention`)

```csharp
public enum EntryClass { Mandatory, Scored }
public enum InhibitionCode { BelowK, BelowFloor, Superseded, PolicyVetoed,
                             ContextSilenced, OwnerStopped, SwitchCostTooHigh, Stale, ScorerError }

public sealed record AttentionInputs(double Urgency, double Value, double Novelty,
                                    double InterruptionCost, bool OwnerBound, string TaskId);
public sealed record AttentionScore(string EntryId, double Total, double Urgency, double Value,
                                   double Novelty, double InterruptionCost, double SwitchCost);
public sealed record InhibitionRecord(string EntryId, InhibitionCode Code, double Score, DateTimeOffset At);
public sealed record AttentionCycle(long Seq, string? FocusTaskId, int K,
                                    IReadOnlyList<string> Broadcast, IReadOnlyList<InhibitionRecord> Inhibited);

public interface IEntryClassifier   { EntryClass Classify(BlackboardEntryRef entry); }
public interface IAttentionScorer   { AttentionScore Score(AttentionInputs input, FocusState focus); }
public interface IAttentionSelector { AttentionCycle Select(IReadOnlyList<Candidate> candidates, FocusState focus); }
public interface IWorkspaceBroadcast{ void Publish(AttentionCycle cycle); }   // a tutti i moduli registrati
public sealed class AttentionCheckInSource : ICheckInSource { /* PRESENZA §3.2: propone le OwnerBound vincenti */ }
```

`BlackboardEntryRef`, `Candidate`, `FocusState`: riferimenti (id, tipo, sorgente, compito) a voci MC-01; il contenuto
resta solo sulla lavagna. Nessuna dipendenza da provider di modelli.

### 3.2 Punteggio e *k*

Per una voce `Scored` *c*, con ogni componente in 0..1:

`Score(c) = 0,40·Urgency + 0,30·Value + 0,15·Novelty − 0,15·InterruptionCost − Fatigue(c)`

Il costo del cambio **non** è dentro `Score`: entra una sola volta, nel confronto di AT-07
(`Score(c) ≥ Score(focus) + δ + SwitchCost(c)`).

- **Urgency**: dalla scadenza della voce o del compito (MC-03: scadenza morbida e dura); 1 alla scadenza dura.
- **Value**: valore stimato per gli obiettivi attivi (OBIETTIVI D1); per un ricordo, il punteggio di OBLIO D4.
- **Novelty**: 1 − somiglianza massima con le voci già diffuse negli ultimi N cicli (evita di ripetere).
- **InterruptionCost**: solo per voci `OwnerBound`, dal modello della situazione (§3.4) con la stima di OBIETTIVI
  FR-11; per le voci interne vale 0.
- **SwitchCost(c)**: 0 se *c* è del compito in focus; altrimenti `0,10 + 0,05·min(passi aperti del focus, 4)`.
- **Fatigue(c)**: solo per le voci del compito in focus (tranne la voce di checkpoint): 0 fino a 20 turni nello stesso
  focus, poi cresce di 0,01 a turno fino a 0,20 (AD9). Così abbassa il vantaggio del focus e non le altre voci.
- **Voce di checkpoint** («riassumi e fissa un punto di ripresa»): nasce quando `Fatigue > 0`, è del compito in focus,
  ha `Value = 0,60`, `Urgency = Fatigue / 0,20`, `Novelty = 1`, nessun costo d'interruzione e nessuna `Fatigue`; a 0,20
  vale 0,73, sopra `Floor`.
- I pesi sono della fase 1 e si salvano come configurazione firmata; la calibrazione è fase 2 (§9).

**Selezione.** Si scartano prima i veti (policy, contesti spenti, stop, `Mute`), poi si ordina per `Score`; vincono le
prime *k* sopra `Floor = 0,45`. *k* = 3, meno 1 con `Load` alto (AT-11). Il margine δ per cambiare focus è 0,10.

**Verso l'owner.** *k* limita le voci **interne** per ciclo. Le `OwnerBound` vincenti vanno a PRESENZA come
candidati (AD5): tetto unico, momento, stop e contatore STR §6.6 sono lì (C20).

**Mai pesati.** Le `Mandatory` (AD2) non hanno `AttentionInputs`: lo scorer per costruzione non le riceve.

### 3.3 Posto nella catena

```
voce nuova su lavagna (MC-01) ─► IEntryClassifier
   ├─ Mandatory ─────────────────────────────► IWorkspaceBroadcast (subito, fuori da k)
   └─ Scored ─► veti ─► IAttentionScorer ─► IAttentionSelector (k, Floor, δ)
                                  ├─ vincenti ─► IWorkspaceBroadcast
                                  │     └─ OwnerBound ─► AttentionCheckInSource ─► cancello PRESENZA (unico)
                                  └─ inibite ─► InhibitionRecord (mind_attention)
```

### 3.4 Modello della situazione

Mappa riga 46 (consapevolezza della situazione, Endsley 1995), assegnata da C22. Qui si **compongono** fatti
calcolati da altre spec, senza crearne:

```csharp
public enum Tri { Yes, No, Unknown }
public sealed record SituationModel(Tri Driving, Tri AtStop, string? PlaceRef, double? Load,
    string? RhythmPhase, PresenceMode Mode, DateTimeOffset At);   // At da IOwnerClock (C13)
public interface ISituationModel { SituationModel Current(); }
```

- **Guida**: segnale CANALI FR-15 letto via CURA (`DrivingRulesEngine`, D2); **sosta e luogo**: SPAZIO (`IPlaceStore`,
  luoghi dichiarati); **ritmo**: RICORRENZE `RhythmContext` (D9); **carico**: STATI `Load`; **modo**: `PresenceMode`.
- Solo riferimenti (`PlaceRef` è un id opaco, mai coordinate o nome); niente GPS in un prompt (SPAZIO).
- Uso: alza `InterruptionCost` (guida `Yes` o `Unknown` → 1) e attiva i veti; non decide l'invio, che resta di PRESENZA.
- **Fase 1 semplice dichiarata**: solo percezione (livello 1 di Endsley) da fatti dichiarati: `PresenceMode`, luogo
  detto dall'owner, `Load`; guida e sosta restano `Unknown` finché CANALI FR-15 e SPAZIO GPS non esistono. Comprensione
  e proiezione (livelli 2-3: «tra 20 minuti finisce la pausa») sono fase ATT4.

## 4. Flusso

1. Un modulo scrive una voce sulla lavagna (MENTE MC-01); l'host è l'unico scrittore.
2. Il classificatore la marca. Se `Mandatory`, `IWorkspaceBroadcast.Publish` la manda a tutti subito.
3. A ogni ciclo (nuova voce o tic dell'orologio) il selettore rilegge l'arresto: se attivo, fine del ciclo.
4. Si raccolgono i candidati `Scored` non scaduti, si applicano i veti, si calcola il punteggio.
5. Si scelgono le prime *k* sopra `Floor`, con la regola del cambio (AT-07); le altre ricevono il motivo.
6. Le vincenti si diffondono; quelle `OwnerBound` diventano candidati PRESENZA (AD5) e qui finiscono.
7. Il ciclo scrive `mind.attention.cycle` e aggiorna la lente «Mente».

## 5. Difese

- **AS-1 Arresto sempre diffuso.** L'arresto arriva come `Mandatory` anche con *k* = 0, tetto PRESENZA finito, `Load`
  alto o selettore in errore; il selettore rilegge `IsActive` a ogni ciclo e prima di ogni pubblicazione `Scored`
  (RECURRING-FINDINGS, «re-check at each step»).
- **AS-2 Niente promozione per iniezione.** Testo esterno (email, pagine, SMS) non diventa `Mandatory` né alza
  urgenza o valore oltre la sorgente: la classe si decide in codice (RECURRING-FINDINGS, «derived-text taint»). Fase 1:
  urgenza e valore proposti dal modello per voci esterne tagliati a 0,60; al massimo 1 vittoria `OwnerBound` per
  sorgente esterna nel giorno dell'`IOwnerClock`, così una raffica non riempie il tetto di PRESENZA.
- **AS-3 Un solo cancello.** Nessun pezzo qui scrive all'owner: domande di missione, check-in e avvisi non richiesti
  escono solo da PRESENZA (C20); la risposta in chat a una sua domanda non è un'interruzione. Test dai chiamanti veri
  (RECURRING-FINDINGS, «enforcement wired to one call path»).
- **AS-4 Gli stati frenano soltanto.** `Load` riduce *k*; nessuno stato lo aumenta né tocca la classe (STATI D6).
- **AS-5 L'owner vince.** `Pin` e `Mute` sono regole firmate; `Mute` su una voce `Mandatory` è rifiutato e registrato.
- **AS-6 Riservatezza.** Gli eventi e la tabella contengono id e numeri, mai testo; i dati del caveau non entrano.
  Una voce che rimanda a un dato sensibile porta solo l'id opaco e il compartimento della fonte (C11: «Salute e
  benessere» per CURA, «Persone e date» per RICORRENZE) e l'`Access` più alto (C19). ATTENZIONE non salva nulla nel caveau.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Scorer in eccezione | Fail-closed: nessuna voce `Scored` diffusa in quel ciclo, tutte `ScorerError` (codice, nessun testo dell'eccezione nell'evento); le `Mandatory` passano lo stesso. |
| `mind_attention` illeggibile | Si ricostruisce dalla lavagna; finché manca, *k* = 1 e solo il focus corrente. |
| PRESENZA assente o spenta | Le `OwnerBound` restano candidati non consegnati (nessun invio diretto) e vanno nel riepilogo; le `Mandatory` (approvazioni) seguono P0/P1. |
| `StopPolicy` illeggibile | Le voci di gioco sono `OwnerStopped` (fail-closed); le altre proseguono. |
| Orologio indietro | Scadenze e `Stale` sul tempo monotono; un ciclo ripetuto non restituisce budget. |
| Diffusione lenta o persa | Le `Mandatory` su canale senza perdite (non sul bus a coda limitata di `AssistantEventBus`, che scarta le più vecchie); ogni modulo ricontrolla da sé arresto e policy. Le `Scored` restano candidate. |
| Classificatore in errore | Come AT-01: sorgente di sicurezza → `Mandatory`; altre → fuori dal ciclo, evento d'errore. |

## 7. Test

Classi in `tests/Ryzhuk.Assistant.Tests/Mind/Attention/` (C15); orologio finto dietro `IOwnerClock`.

- Arresto (AS-1): `EmergencyStop_AlwaysBroadcast_EvenWhenKIsZero`; `EmergencyStop_AlwaysBroadcast_WhenScorerThrows`;
  `EmergencyStop_Active_BlocksNewScoredBroadcastsUntilReset`; `EmergencyStop_NotCountedInK_AndNotInPresenzaCap`.
- Mai pesati: `PolicyDenial_IsMandatory_NeverReachesScorer`; `ApprovalRequest_IsMandatory_BypassesFloorAndK`.
- Punteggio e *k*: `Selector_BroadcastsAtMostK_AboveFloor`; `Load_High_LowersKByOne_NeverBelowOne`;
  `Score_StoresComponentsAsNumbers_NoText`.
- Costo del cambio: `SwitchCost_KeepsCurrentFocus_WhenGainBelowMarginPlusCost`; `SwitchCost_GrowsWithOpenSteps_CappedAtFour`;
  `SwitchCost_Switches_WhenCandidateUrgencyReachesHardDeadline`; `Focus_DoesNotFlap_AcrossAlternatingCandidates`.
- Stanchezza: `Fatigue_ZeroBeforeTwentyTurns_ThenCapped`; `Fatigue_PromotesCheckpointEntry_InLongRun`;
  `Fatigue_AppliesOnlyToFocusTaskEntries`; `SwitchCost_CountedOnceInSwitchComparison`.
- Veti e owner: `PolicyDenied_ScoredEntry_InhibitedWithPolicyVetoed`; `SilencedContext_HumorEntry_InhibitedContextSilenced`;
  `Pin_PutsEntryInBroadcast_WithinK`; `MindAttention_RebuiltFromBlackboard_MatchesLastCycle`;
  `ScorerThrows_AllScoredInhibitedScorerError_MandatoryStillBroadcast`.
- Inibizione: `Inhibited_HasClosedReasonCode`; `Inhibited_ReturnsWhenScoreRises`; `Stale_NeverReturns`.
- Cancello unico (C20): `OwnerBound_Winner_BecomesPresenzaCandidate_NeverSentDirectly`;
  `OwnerBound_Candidate_CarriesHighestInputAccess`; `MissionQuestion_IsPresenzaQuestion_NotOwnCounter` (dal
  chiamante vero); `NoPresenza_OwnerBoundGoesToMorningSummary`.
- Stop (C6): `HumorEntry_StopPolicyHumorScope_InhibitedOwnerStopped`; `StopPolicyUnreadable_HumorEntryStopped`.
- Situazione: `Situation_DrivingUnknown_MaxInterruptionCost`; `Situation_PlaceRef_IsOpaqueId_NoCoordinates`.
- Fase 1 (C16): `Phase1_NotApplicableInputsAbsent_InternalEntryStillBroadcastOn` (ingressi di §9.1 assenti, esito On); `Forget_IsMuteTombstone_BlackboardIntact`.
- Sicurezza: `InjectedEmail_CannotRaiseUrgencyOrBecomeMandatory`; `Mute_OnMandatory_IsRejectedAndAudited`;
  `CycleEvent_ContainsNoEntryText`; `CycleEvent_ScorerThrows_ContainsNoExceptionMessage`;
  `EmergencyStop_DeliveredUnderMandatoryFlood_SlowSubscriber`; `InjectedEmail_CannotTriggerHardDeadlineSwitch`;
  `InjectedEntries_CannotExhaustPresenzaCap`; `Classifier_UnknownSafetySource_FallsBackToMandatory`.

## 8. Rischi noti

- **Confine onesto.** Il selettore realizza due indicatori GWT di Butlin e altri (2023); Goldstein e Kirk-Giannini
  (2024) ne deducono una possibile coscienza. Qui non si dichiara né si nega coscienza o fatica:
  Carlo parla di punteggi e motivi (AD1, mappa §5.1).
- **Pesi sbagliati.** Pesi fissi possono soffocare voci utili: motivi visibili, `Pin`, calibrazione in fase 2.
- **Fame di una voce.** Una voce sempre seconda non vince mai: l'urgenza cresce verso la scadenza dura.
- **Due numeri confusi.** *k* (per ciclo, interno) e il tetto PRESENZA (per giorno, owner): la lente li
  mostra separati.
- **Costo del cambio troppo alto.** Un'urgenza vera potrebbe attendere (δ + costo massimo = 0,10 + 0,30): un
  candidato alla scadenza dura cambia il focus senza margine (AT-07).

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| ATT1 (fase 1, semplice) | Classificatore, scorer a pesi fissi, *k* = 3, `Floor`, inibizione con motivo, arresto sempre diffuso, `AttentionCheckInSource`, situazione dichiarata (§3.4), test di §7 | MENTE2 (lavagna), PRESENZA PRES1 |
| ATT2 | Costo del cambio e stanchezza collegati a `MissionRunner` e `MissionCancellationRegistry` | ATT1 |
| ATT3 | Lente «Mente»: ciclo, inibite, `Pin`/`Mute` | ATT1, MENTE §6 |
| ATT4 | Calibrazione dei pesi e di *k* con un bandit contestuale (Thompson sampling) sotto veti e tetti fissi, o con un esperimento micro-randomizzato, come PRESENZA D11; esito misurato: voci inibite poi utili, falsi allarmi. Situazione ai livelli 2-3 (§3.4) | ATT1-ATT3, 30 giorni di dati |

La fase 1 è la versione semplice dichiarata, non il meglio: pesi fissi e *k* fisso.

### 9.1 Ingressi di fase 1 (C16)

| Ingresso | In ATT1 | Effetto |
|---|---|---|
| `InterruptionPolicy` (OBIETTIVI FR-11) | non applicabile: non c'è | `InterruptionCost` dal solo §3.4; le `OwnerBound` vanno a PRESENZA, che senza di lei le mette nel riepilogo |
| Guida (CANALI FR-15), sosta (SPAZIO GPS) | non applicabili | `Unknown` → costo massimo per le `OwnerBound`; nessun effetto sulle voci interne |
| Contatore STR §6.6 | non applicabile: senza simbolo | lo conta PRESENZA quando nasce |
| `Load` (STATI) | applicabile se presente | assente: *k* = 3, mai più alto |
| Arresto, policy, approvazioni, `StopPolicy` | applicabili | Unknown ⇒ Off (fail-closed) |

Esito On in fase 1: una voce interna sopra `Floor` si diffonde con gli ingressi non applicabili assenti (test in §7).

## 10. Cose da verificare prima del piano

- Se `AssistantEventBus` è adatto alla diffusione interna o serve un canale proprio (oggi serve anche la UI).
- Le domande di missione di STR §6.6 usano il Kind PRESENZA `Question` (PRESENZA §3.2, PR-16) e il suo StopScope.
- Se `InterruptionPolicy` (OBI) nasce prima di ATT1; se no, le voci `OwnerBound` vanno tutte nel riepilogo (§9.1).
- Se le approvazioni contano nel tetto PRESENZA (punto AP2).
- VER §8.1 (`2026-11-01-verifica-owner-design.md:155`) da estendere con i compartimenti «Salute e benessere» e
  «Persone e date» (C11): qui sono solo letti per riferimento.
- Che `IOwnerClock` (RICORRENZE RI-9) e `ISituationModel` abbiano le fonti di §3.4 quando ATT1 parte.
- La scala dei turni per `Fatigue` sulle missioni vere (20 è una stima, da verificare con i log).

## 11. Punti aperti per l'owner

| Id | Domanda | Opzioni | Risposta prevista |
|---|---|---|---|
| AP1 | Quante voci alla volta? | **A**: *k* = 3 fisso in fase 1, poi un valore dalle misure firmato dall'owner. **B**: *k* adattivo da subito senza firma. | A (p 0,80): «calcolo senza modello», MENTE MC-05 |
| AP2 | Le richieste d'approvazione consumano il tetto unico di PRESENZA (con le domande di STR §6.6)? | **A**: no, sono `Mandatory`, escono sempre e si contano a parte. **B**: sì, consumano 1 come una domanda. | A (p 0,75): un'approvazione bloccata fermerebbe il lavoro; PRESENZA §3.3 tratta così P0/P1 |
| AP3 | Stanchezza come costo crescente dei giri lunghi? | **A**: sì, misura che spinge al checkpoint, mai fatica dichiarata. **B**: no, solo i tetti di MENTE MC-05. | A (p 0,80): mappa MP1 A |
| AP4 | L'owner vede le voci inibite? | **A**: sì, nella lente con motivo e numeri, chiuse per default. **B**: no, restano negli eventi. | A (p 0,85): trasparenza (AGENTS.md) |

## 12. Approvazione

(vuota: la compila l'owner)

## Fonti esterne

| Fonte (anno) | Decisione |
|---|---|
| *Consciousness in Artificial Intelligence*, Butlin, Long e altri (2023, arXiv 2308.08708) | AD1, §8: gli indicatori GWT sono lista di controllo, non prova |
| *A Case for AI Consciousness: Language Agents and Global Workspace Theory*, Goldstein e Kirk-Giannini (2024, arXiv 2410.11407) | §8: il passo che questa spec non fa |
| *Design and evaluation of a global workspace agent embodied in a realistic multimodal environment*, Dossa e altri (2024, Frontiers in Computational Neuroscience) | AD4: uno spazio più grande non aiuta |
| *Lost in the Middle: How Language Models Use Long Contexts*, Liu e altri (2023, arXiv 2307.03172) | AD4: poche voci diffuse invece di tutto il contesto |
| *LLM Task Interference: An Initial Study on the Impact of Task-Switch in Conversational History*, Gupta e altri (2024, EMNLP 2024, arXiv 2402.18216) | AD8: un cambio di compito nella storia peggiora le prestazioni |
| *Developer Interaction Patterns with Proactive AI: A Five-Day Field Study*, Kuo e altri (2026, arXiv 2601.10253), già citata da PRESENZA D3 | AD8: i confini di un'attività costano meno di metà attività |

## Storico

- 2026-11-02 — prima stesura (run cloud ATTENZIONE-SPEC1, base `task/UMANO-BASE` c6a1d4aa): decisioni AD1-AD11,
  requisiti AT-01..AT-14, punti aperti AP1-AP4. Stato: bozza, da approvare dall'owner.
- 2026-11-02 — correzioni dalle revisioni indipendenti (codice e sicurezza): costo del cambio contato una volta,
  stanchezza solo sul focus, codice `ScorerError`, canale senza perdite per le `Mandatory`, scadenza dura solo da
  codice o owner, tetti per sorgente esterna, ripiego `Mandatory` del classificatore; test aggiunti.
- 2026-11-02 rev. 2: allineamento a UMANO-confini (C3, C5, C6, C11, C13, C15, C16, C18, C19, C20, C22): le
  `OwnerBound` vincenti diventano candidati PRESENZA (AD5, AT-08, AS-3), STR §6.6 conta dentro il tetto unico; stop
  `Humor` (AT-15); `AttentionScore`; §3.4 «Modello della situazione»; §9.1 ingressi di fase 1 con test On; ATT4 con
  bandit o MRT (PRESENZA D11); `IOwnerClock`; «dimentica» = lapide; compartimenti e riga VER §8.1 in §10.
- 2026-11-02 rev. 3: `IsStopped(Humor, now)` (AT-15); domande STR §6.6 con Kind PRESENZA `Question` (§10);
  prefissi OBIETTIVI FR-11 (C24).
