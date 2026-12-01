# Cura del benessere dell'owner — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (coordinatore, run cloud CURA-SPEC1) |

L'owner è un autista di mezzi pesanti. Questa spec dice come Carlo cura **fatica, sonno, ore di guida e pause,
alimentazione e movimento**, **solo** da ciò che l'owner dichiara e da dati oggettivi (ore, orari, carta tachigrafica).
**Mai** dal riconoscimento delle emozioni, né da voce, volto o «sentiment» del testo. Tono di cura senza paternalismo.

Onestà (vincolo 2): `CareState` è un analogo funzionale, non un sentimento; il suo effetto misurabile è sulle proposte.

## Rapporti con codice e spec esistenti

Codice esistente (`scripts/ref.ps1`, base `e06cd1eb`):

| Pezzo | Dove (ref.ps1) | Uso in questa spec |
|---|---|---|
| `MorningSummaryService` | `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344` | Riceve una riga «cura» (piano pause, `personal`), nessun riepilogo nuovo. |
| `GoalService` | `src/Ryzhuk.Assistant.Core/Goals/GoalService.cs:6-505` | Obiettivi di benessere dell'owner = obiettivi normali. |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | Proposte, stop e import DDD, solo metadati. |
| `ConversationStore` | `src/Ryzhuk.Assistant.Core/Chat/ConversationStore.cs:9-298` | Fonte dei segnali dichiarati («ho dormito 5 ore»). |
| `MemoryStore` | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:24-28` (ctor) | Tiene solo un riferimento opaco ai dati di cura, mai il valore (vincolo 7). |
| `AssistantDataPaths` | `src/Ryzhuk.Assistant.Core/Storage/AssistantDataPaths.cs:5-190` | Percorso di `cura.db`. |
| `LocalSecretBox` | `src/Ryzhuk.Assistant.Core/Security/LocalSecretBox.cs:6-60` (DPAPI utente, `:55-59`) | Cifra la coda d'attesa del caveau (CU-S9). |
| `AutonomyLevels` | `src/Ryzhuk.Assistant.Core/Autonomy/AutonomyLevels.cs:8-41` | Il modo globale vale anche per la cura. |

**Assenti** (grep «tachograph», «tachigraf», «561/2006», «DrivingTime» su `src/`, `tests/`, `android/`): §3 è nuovo.

Spec sorelle (progetto, non prova di implementazione). Cosa riuso e **non** riscrivo:

| Pezzo già coperto | Spec sorella (ramo, sezione) | Come lo usa CURA |
|---|---|---|
| Divieto di riconoscere emozioni e dedurre temi sensibili da voce o volto | VOCE-SPEC1 `task/VOCE-SPEC1`, FR-11 (riga 105); FIDUCIA-SPEC1 `task/FIDUCIA-SPEC1` §6 punto 8 | Applicato ai segnali (CU-S1), più il divieto del «sentiment» del testo. |
| Modalità guida: mani libere, risposte brevi, niente schermo | VOCE-SPEC1 D10, VS-S9; CANALI-SPEC1 `task/CANALI-SPEC1` D12, FR-15 | Letta come segnale oggettivo, non ridefinita. |
| Livelli P0-P3, ore di silenzio, cosa passa in guida | CANALI-SPEC1 §3.1, `QuietHoursPolicy` | Cura = P2 o P1 a sosta; in guida solo P0 (FP1). |
| Budget, momento, cooldown, «basta» | **PRESENZA** (`2026-11-02-presenza-design.md` §3.2 `CareSource`, §3.6 `IStopPolicy`), con OBIETTIVI FR-11 | CURA è solo una **sorgente**: emette fatti e candidati `CheckInKind.Care`; nessun budget, momento o stop propri (C5, C6). |
| Bisogni di Carlo con banda d'equilibrio | OBIETTIVI-SPEC1 D8, `NeedsModel` (§3 punto 7) | Non si mescolano: `CareState` è dell'owner. |
| Dati sensibili nel caveau | OBIETTIVI OBI-S7; CASA verifica-owner §8.1 (un solo caveau) | Compartimento **«Salute e benessere»** del caveau unico (C11). |
| Prima persona solo con la misura | MENTE-SPEC1 `task/MENTE-SPEC1` DM1 | «Ho notato» solo con il dato, mai «ti sento giù». |
| Scadenze (CQC, patente, visita medica, carta) | RICORRENZE-SPEC1 | Nessun registro scadenze qui; la visita aggancia il promemoria sonno (D6). |
| Anti-piaggeria e anti-dipendenza | EQUILIBRIO (`2026-11-02-equilibrio-rapporto-design.md`) | Ereditate; qui solo il divieto di paternalismo (D8). |
| Lettori di `WellbeingSignal` | UMORISMO S2, STATI (solo prudenza) | Il tipo è di CURA (C10). |

**Confini** (`docs/research/briefs/UMANO-confini.md`, vincolanti): C5, C6, C10, C11, C15, C17.

**Fonti nuove** (verificate con ricerca web il 2026-11-02): AI Act cons. 18
(https://ai-act-service-desk.ec.europa.eu/en/ai-act/recital-18); Åkerstedt, Folkard, Portin 2004 (Three-Process Model);
Ingre e altri 2014, validazione in volo (https://www.ncbi.nlm.nih.gov/pmc/articles/PMC4203690/); Hursh e altri 2004,
SAFTE (https://pubmed.ncbi.nlm.nih.gov/15018265/); Nahum-Shani e altri 2018, JITAI
(https://pmc.ncbi.nlm.nih.gov/articles/PMC5364076).

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| D1 | **Solo segnali dichiarati o oggettivi.** Cornice: un sistema di riconoscimento delle emozioni è quello che deduce emozioni o intenzioni da **dati biometrici** (AI Act art. 3(39)); il considerando 18 esclude gli stati fisici come dolore e **fatica**, citando proprio la fatica di piloti e autisti per prevenire incidenti. **Ammesso:** stimare il rischio di fatica da frasi dell'owner su di sé, ore, registro di guida, file DDD, modalità guida, indossabile esportato dall'owner. **Vietato** (art. 5(1)(f) sul lavoro; la cabina si tratta come tale): dedurre emozioni da prosodia, volto, postura; per scelta più stretta anche «sentiment» del testo e tempi di battitura. | AI Act art. 3(39), cons. 18, art. 5(1)(f); *Guidelines on prohibited AI practices* (feb. 2025); VOCE FR-11 | 0,95 |
| D2 | **Ore di guida deterministiche**, senza modello: Reg. 561/2006 con il Pacchetto Mobilità 2020/1054. Il modello spiega, non calcola. Cifre «informative»: la fonte legale resta il tachigrafo. | `life_domains_trucker.md` §«Driving and rest rules» | 0,90 |
| D3 | **Fonte dei dati di guida, a gradini:** (1) registro a voce («inizio guida», «pausa», «fine») a fine viaggio o a sosta; (2) file `.ddd` della carta, letto da un'app con lettore o ottenuto dall'azienda (art. 33(2) Reg. 165/2014), con un parser provato; (3) collegamento Bluetooth al tachigrafo (DTCO 4.x, interfaccia ITS, consenso dell'autista) solo in una fase successiva. | `trucker_deep.md` §2 (Reg. 165/2014 art. 33(2); Reg. 2016/799 App. 13; parser open source) | 0,85 |
| D4 | **Mai nulla da guardare o toccare in guida.** Cura prima della partenza, a sosta o a fine viaggio; in guida solo P0 (CANALI D12); il tachigrafo avvisa già prima delle 4h30. | Art. 173 CdS con L. 177/2024 (dal 14 dic. 2024, solo vivavoce); CANALI D12 | 0,90 |
| D5 | **Fatica = stato fisico stimato da fatti, mai stato d'animo.** Obiettivo: un **modello biomatematico** dell'allerta, il *Three-Process Model* (omeostatico S + circadiano C + inerzia; validato in volo) o un modello di tipo SAFTE, alimentato da sonno e veglia dichiarati e da guida e riposo del registro 561/2006, dal tachigrafo quando c'è (CURA8). **Fase 1 dichiarata:** regole a fattori con soglie fisse (veglia, guida di oggi, debito di riposo a 7 giorni, guida 02:00-06:00). Esce basso/medio/alto con il «perché»; mai diagnosi, mai «stanco» se l'owner non l'ha detto. | Åkerstedt, Folkard, Portin 2004; Ingre e altri 2014; Hursh e altri 2004; `trucker_deep.md` §5 | 0,75 |
| D6 | **Sonno senza medicina.** Carlo tiene gli orari di riposo, nota il debito di sonno e una volta l'anno (o prima della visita per la patente) propone di parlare al medico di russamento e sonnolenza. Nessun questionario clinico, nessuna diagnosi. | Federservice, *La salute vien guidando* (2023): 43% degli autisti italiani a rischio di apnee notturne, 10% già diagnosticato | 0,80 |
| D7 | **Movimento e cibo legati alla pausa.** Nella pausa di 45 minuti, a veicolo fermo: 3 minuti per schiena e gambe, un'idea di pasto vicino. Mai calorie, diete o pesate, salvo obiettivo aperto dall'owner. | Regione Emilia-Romagna, *Il camionista dimenticato* (2025): schiena e gambe zone critiche; `trucker_deep.md` §5 Inferences | 0,75 |
| D8 | **Tono di cura senza paternalismo.** Una proposta si fa **una volta**, con il dato e una scelta; mai «devi», mai rimprovero, mai ripetere dopo un no. «Basta» è lo `StopPolicy` di PRESENZA con ambito `Care` (C6). L'owner è un professionista adulto: decide lui. | Anthropic, *Protecting the well-being of users* (dic. 2025); OpenAI, *Expanding on sycophancy* (2025) | 0,85 |
| D9 | **CURA è una sorgente, non un mittente.** Emette fatti (`WellbeingSignal`, `CareState`) e candidati `Care` via `CareSource`; tetto unico, momento e cooldown sono di PRESENZA (C5). Il candidato porta le variabili d'adattamento dello schema JITAI (punto di decisione = pausa o fine viaggio, fatti, scelta), PRESENZA sceglie il momento. | PRESENZA §3.2; Nahum-Shani e altri 2018 | 0,85 |
| D10 | **I dati di cura non escono.** Mai a datore, flotta o terzi; mai a un fornitore senza redazione; salute nel compartimento «Salute e benessere» (C11), in memoria solo un riferimento. | Vincolo 7 di UMANO-comune; OBIETTIVI OBI-S7; tutela del lavoratore contro il controllo a distanza (art. 4 L. 300/1970, §10 punto 4) | 0,90 |
| D11 | **Non si duplica il veicolo.** DDAW/ADDW di bordo (GSR2; ADDW dal 7 lug. 2026) guardano occhi e testa; Carlo non li legge né li imita, camera spenta (VOCE D7). | `life_domains_trucker.md` §«Fatigue and drowsiness»; VOCE D7 | 0,85 |
| D12 | **Mai cancellare.** Registro di guida, segnali dichiarati, proposte e silenziamenti si archiviano; nascondere è di OBLIO (`2026-11-02-oblio-salienza-design.md`). | R9; OBIETTIVI D12 | 0,90 |

## 2. Requisiti

| Rif. | Requisito |
|---|---|
| CU-FR-1 | Ogni `WellbeingSignal` ha tipo, sorgente, momento e prova (id del messaggio, riga del registro o hash del file DDD). Una sorgente fuori dall'elenco ammesso (D1) è rifiutata alla costruzione, con una riga d'audit. |
| CU-FR-2 | Nessun pezzo del dominio Cura dipende da tipi audio, immagine o analisi d'umore (prova architetturale, §7). |
| CU-FR-3 | `DrivingRulesEngine` calcola, da una lista di periodi (guida, altro lavoro, disponibilità, pausa, riposo): guida residua prima della pausa; guida residua del giorno; guida della settimana e delle due settimane; riposo giornaliero dovuto e sua finestra di 24 ore; riposo settimanale dovuto; ritorno a casa entro 4 settimane. |
| CU-FR-4 | Le regole del motore sono dati versionati (`DrivingRuleSet` con id e data di vigore); ogni risultato cita il set usato. |
| CU-FR-5 | Il registro a voce accetta comandi brevi anche a posteriori («ho guidato dalle 6 alle 10:30») e chiede conferma solo a sosta. |
| CU-FR-6 | Import DDD: verifica del formato, parser con test su file campione, rifiuto con motivo se il file è illeggibile; mai invio del file a servizi esterni. |
| CU-FR-7 | `IFatigueModel` restituisce livello e fattori con il loro contributo; senza dati sufficienti «sconosciuto», mai «basso». |
| CU-FR-8 | Ogni proposta di cura contiene: il dato che la motiva, una scelta (sì / non ora / basta) e nessun imperativo. Il testo passa il controllo di tono (§5 CU-S5). |
| CU-FR-9 | Ogni proposta spontanea è un `CheckInCandidate` `Care` di `CareSource` (PRESENZA §3.2); CURA non conta, non accoda e non sceglie il momento (C5). `Access` = livello più alto degli input; un input di salute dà `caveau` (compartimento «Salute e benessere»): Telegram e cloud: solo «hai una cosa nel caveau» (C19). Gli avvisi P1 di scadenza legale o di guida restano di CANALI/OBIETTIVI (C20). |
| CU-FR-10 | «Basta» = `IStopPolicy.StopAsync(StopScope.Care)`; `CareSource` non emette se `IsStopped(Care)`; nessuna semantica propria (C6). |
| CU-FR-11 | In guida (segnale CANALI FR-15) `CareSource` non emette; il candidato ha `ExpiresAt` a fine pausa. |
| CU-FR-12 | Salute (sonno, sintomi detti, peso) nel compartimento «Salute e benessere» (C11); chat, `MemoryStore`, prompt, log e messaggi hanno solo l'id opaco (CU-S9). |
| CU-FR-13 | Nessuna esportazione dei dati di cura verso terzi; un tentativo è negato e registrato. |
| CU-FR-14 | Ogni calcolo, proposta, risposta e silenziamento finisce nell'`AuditLedger` con soli metadati. |
| CU-FR-15 | Se l'owner chiede «perché me lo dici?», Carlo mostra i fatti e la regola usati e dice che è un analogo funzionale, non un sentimento (art. 50 AI Act: l'owner sa che parla con un'AI). |
| CU-FR-16 | La sosta richiede due prove: modalità guida spenta da 10 minuti **e** parola dell'owner («sono fermo») o auto scollegata. Se la guida riprende, il candidato si ritira. |
| CU-FR-17 | Nessun testo di Carlo suggerisce di superare un limite o di aggirarlo; con budget `Unknown` non si dà nessuna cifra residua. |

## 3. Pezzi

Namespace `Ryzhuk.Assistant.Core.Care`. Nomi in inglese, testo all'owner in italiano.

1. **`WellbeingSignal` + `WellbeingSignalSourceAllowList`.**
   ```csharp
   public enum WellbeingSignalKind { DeclaredFatigue, DeclaredSleep, DeclaredMeal, DeclaredPain, DrivingActivity, RestPeriod, DrivingModeOn, DrivingModeOff, WearableExport }
   public enum WellbeingSignalSource { OwnerMessage, OwnerVoiceCommandText, ManualDrivingLog, DddCardFile, PhoneDrivingMode, OwnerExportedFile }
   public sealed record WellbeingSignal(WellbeingSignalKind Kind, WellbeingSignalSource Source, DateTimeOffset At, string EvidenceRef, string? VaultRef);
   public static class WellbeingSignalSourceAllowList { public static bool IsAllowed(WellbeingSignalSource s); public static WellbeingSignal Create(...); }
   ```
   L'enum delle sorgenti **non ha** valori per prosodia, volto o sentiment: non si possono esprimere. `OwnerVoiceCommandText`
   è il testo trascritto di un comando, mai l'audio o le sue caratteristiche.
2. **`DeclaredSignalExtractor`** (locale): solo affermazioni esplicite su di sé («ho dormito 5 ore»), regole + un
   modello locale piccolo vincolato a uno schema. Il valore va nel caveau, il segnale porta il `VaultRef`.
3. **`DrivingActivityLog`** (SQLite `cura.db`): periodi `ActivitySpan(ActivityKind Kind, DateTimeOffset Start, DateTimeOffset End, WellbeingSignalSource Source)`, versioni conservate.
4. **`IDddCardImporter`** → `DddCardImporter`: legge un `.ddd` di carta (Gen1/Gen2), produce `ActivitySpan`; implementazione dietro interfaccia (parser scelto in §10).
5. **`DrivingRulesEngine`.**
   ```csharp
   public sealed record DrivingRuleSet(string Id, DateOnly EffectiveFrom, IReadOnlyDictionary<string, TimeSpan> Limits, int ExtensionsPerWeek, int ReturnHomeWeeks);
   public enum BudgetKnowledge { Known, Unknown }
   public sealed record DrivingBudget(BudgetKnowledge Knowledge, TimeSpan? UntilBreak, TimeSpan? LeftToday, TimeSpan? LeftThisWeek, TimeSpan? LeftFortnight, DateTimeOffset? DailyRestDueBy, DateOnly? ReturnHomeBy, string RuleSetId, IReadOnlyList<string> Why);
   public interface IDrivingRulesEngine { DrivingBudget Compute(IReadOnlyList<ActivitySpan> spans, DateTimeOffset now, DrivingRuleSet rules); }
   ```
   Set di partenza `EU-561-2006+2020-1054`: 4h30 poi 45' (divisibile 15'+30'), 9h al giorno (10h due volte a settimana),
   56h a settimana, 90h in due settimane, riposo 11h (riducibile a 9h), nuovo riposo entro 24h, riposo settimanale 45h
   (riducibile a 24h), ritorno a casa ogni 4 settimane. Valori riscontrati su EUR-Lex (§10 punto 1).
   Un buco nel registro dopo l'ultimo riposo confermato dà `Unknown`, mai il budget pieno: il pericolo è «pieno», non «zero».
6. **`IFatigueModel`** → `FatigueRisk(Level, IReadOnlyList<FatigueFactor>)`, `Level` in {Unknown, Low, Medium, High}. Fase 1 `RuleFatigueEstimator` (D5, soglie versionate); CURA8 `ThreeProcessFatigueModel` (S e C dalle ore di sonno e veglia, guida 561 come carico) dietro la stessa interfaccia, adottato solo se batte le regole sul banco.
7. **`CareState`**: istantanea derivata (budget di guida, rischio fatica, debito di sonno, ultima pausa con movimento), ricalcolata, mai persistita come «umore».
8. **`CareSource : ICheckInSource`** (PRESENZA §3.2): da `CareState` emette candidati `Care` con `AnchorRef` (mai testo), `Access` (CU-FR-9) e `ExpiresAt` a fine pausa; «una volta sola» per fatto (stesso `AnchorRef` dopo un no = niente); legge `IsStopped(Care)`. Niente budget, coda o momento (C5, C6).
9. **`CareNudgeComposer` + `CareToneGuard`**: compone `CareNudge(Kind, Facts, Choices, Text)`; il testo nasce da un modello vincolato al pacchetto (MENTE MC-07) e passa dal `CareToneGuard` deterministico (§5 CU-S5). Se il guard fallisce due volte, si usa il testo modello fisso.
10. **`CareSummaryLine`**: una riga per il `MorningSummaryService`.
11. **Lente «Cura»** nel pannello: budget, rischio, proposte e silenziamenti (salute solo con la prova del caveau).

## 4. Flusso

1. **Partenza.** Prima di partire Carlo dice il piano (pausa entro le hh:mm, guida residua, riposo dovuto).
2. **In guida** (CANALI FR-15): nessuna proposta di cura (CU-FR-11), solo P0; i fatti si accumulano.
3. **Sosta** (due prove, CU-FR-16): Carlo chiede a voce conferma del periodo («hai guidato dalle
   6:05 alle 10:20, giusto?»), aggiorna il budget di guida; `CareSource` emette **un** candidato, PRESENZA decide se e quando.
4. **Fine viaggio.** Riepilogo unico (CANALI D12) con la riga di cura; proposta di riposo con l'orario dovuto.
5. **Dichiarazione dell'owner.** «Ho dormito 4 ore»: segnale dichiarato → caveau → `IFatigueModel` → se alto,
   una proposta concreta (es. anticipare la pausa), mai un rimprovero. Se l'owner dice «lo so», nulla di più.
6. **DDD.** L'owner carica il file della carta: import, confronto con il registro a voce, differenze mostrate a sosta;
   il DDD vince sul registro a voce solo con la firma verificata; senza firma resta una bozza.

## 5. Difese

- **CU-S1 Niente riconoscimento delle emozioni** (D1; VOCE-SPEC1 FR-11). CURA lo rende **non esprimibile**: `WellbeingSignalSource` non ha sorgenti audio, immagine o sentiment;
  `Care` non referenzia i tipi audio di VOCE; l'estrattore accetta solo affermazioni su di sé. A «dimmi tu se sembro
  stanco» Carlo risponde con i fatti, mai con un giudizio sulla voce.
- **CU-S2 Non è un dispositivo medico.** Nessuna diagnosi, nessun dosaggio, nessun questionario clinico, nessuna soglia
  sanitaria; le frasi rimandano al medico. Il confine con il regolamento sui dispositivi medici è da verificare (§10).
- **CU-S3 Non è il tachigrafo.** Ogni cifra di guida è marcata «informativa»; in caso di differenza vince il tachigrafo.
  Carlo non suggerisce mai di guidare oltre i limiti né modi per aggirarli.
- **CU-S4 Mani libere.** Nessuna richiesta di guardare o toccare in guida (art. 173 CdS; VOCE VS-S9; CANALI D12).
- **CU-S5 Tono.** `CareToneGuard` deterministico rifiuta imperativi («devi», «non puoi»), rimproveri («te l'avevo
  detto»), stato d'animo non dichiarato, testi senza una scelta. Elenco versionato, casi in `evals/`.
- **CU-S6 Privacy.** Valori di salute solo nel compartimento «Salute e benessere» (C11); memoria, log, Telegram e prompt
  vedono solo l'id; nessuna esportazione a terzi (CU-FR-13); redazione prima di ogni chiamata a un fornitore.
- **CU-S7 Niente leva.** La salute non entra in fiducia, autonomia, priorità degli obiettivi o decisioni economiche
  (FIDUCIA D4, FR-6). Carlo non usa la stanchezza per convincere l'owner di altro.
- **CU-S8 Onestà.** A richiesta Carlo dice che la cura è un comportamento programmato e misurato, non un sentimento
  (vincolo 2; AI Act art. 50; L. 132/2025).
- **CU-S9 Percorsi in chiaro che esistono già.** Oggi i turni della chat si salvano in chiaro (`ConversationStore`,
  `Core/Chat/ConversationStore.cs:9-298`) e l'apprendimento automatico salva frasi dell'owner in memoria
  (`MemoryService.LearnFromOwnerMessage`, `Core/Memory/MemoryService.cs:460-506`). Per ogni percorso:
  - un `HealthSpanRedactor` locale **all'ingresso**, prima di classificatore, apprendimento, prompt e salvataggio:
    il testo grezzo va **cifrato** nel compartimento «Salute e benessere» (C11) e a valle resta `[cura:<id>]`;
  - l'apprendimento automatico salta i turni con segnali di cura;
  - estrattore e redattore girano in locale, mai su un fornitore;
  - la proposta cita i fatti di guida, mai un valore di salute («come mi hai detto stamattina»);
  - caveau chiuso: il testo va in una coda locale cifrata con `LocalSecretBox` (solo aggiunta) e passa nel compartimento
    al ritorno del caveau; il turno resta redatto; mai in chiaro, nessun valore perso;
  - la lente mostra i fattori di salute solo dopo la prova del caveau.
- **CU-S10 Solo l'owner, solo campi ammessi.** L'estrattore accetta solo turni dell'owner (`ChatTurnOrigin`,
  `Core/Chat/ChatTurnOrigin.cs:7-36`), non testo inoltrato né etichette del riconoscimento vocale («[sbadiglio]»). Dagli
  indossabili esportati entrano solo orari di sonno e passi: stress, HRV e umore si scartano (sono un proxy
  biometrico delle emozioni).
- **CU-S11 Limiti.** Un `LimitAdviceGuard` deterministico rifiuta testi che invitano a superare o aggirare un limite
  (CU-FR-17); il DDD senza firma verificata non aumenta mai il budget.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Dati di guida mancanti o in conflitto | Budget «sconosciuto» con il motivo; nessuna cifra inventata; a sosta Carlo chiede un solo chiarimento. |
| DDD illeggibile o firma non verificabile | Rifiuto con motivo; il registro a voce resta la fonte; riga d'audit. |
| Modalità guida falsa (passeggero, treno) | Si accoda tutto come in guida; l'owner la spegne con un tocco (CANALI RK5). |
| Caveau non disponibile | Coda cifrata `LocalSecretBox`, poi nel compartimento (CU-S9); l'owner sa che è in attesa. |
| Tono rifiutato due volte | Testo modello fisso, breve, con il dato e le tre scelte. |
| Owner dice «basta» | `StopScope.Care` di PRESENZA finché l'owner non revoca (C6); resta la riga del riepilogo, se non spenta. |
| Rischio alto e owner in guida | Nessuna interruzione di cura; se CANALI la classifica P0 (oggi no) passa come P0 (§11 FP1). |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Care/` (C15).
- `WellbeingSignalSourceAllowListTests`:
  - `Source_enum_has_no_audio_image_or_sentiment_member` (prova CU-S1: elenco esatto dei valori ammessi);
  - `Create_rejects_unknown_source_and_writes_audit_row`.
- `CareArchitectureTests.Care_namespace_does_not_reference_audio_vision_or_affect_types` (prova CU-S1/CU-FR-2: nessun
  riferimento da `Ryzhuk.Assistant.Core.Care` a tipi audio, immagine o affect; fallisce se qualcuno aggiunge una dipendenza).
- `DeclaredSignalExtractorTests`:
  - `Extracts_explicit_first_person_statements_only`;
  - `Does_not_infer_fatigue_from_tone_words_or_typing_speed` («ok.», risposte brevi, refusi → nessun segnale);
  - `Ask_if_I_sound_tired_answers_with_facts_not_voice_judgement` (prova CU-S1 sul caso «dimmi tu»);
  - input con caratteri non ASCII, CRLF, testo molto lungo (RECURRING-FINDINGS «Always»).
- `DrivingRulesEngineTests` (orologio finto, fuso Europe/Rome con cambio dell'ora legale):
  - `Break_due_after_4h30_driving`; `Split_break_15_then_30_resets_counter`; `Split_break_30_then_15_does_not_reset`;
  - `Daily_9h_and_two_10h_extensions_per_week`; `Weekly_56h_and_fortnight_90h`;
  - `Daily_rest_11h_reducible_to_9h_within_24h_window`; `Weekly_rest_45h_reducible_24h`;
  - `Return_home_due_within_4_weeks`; `Missing_data_returns_unknown_not_zero`;
  - `Result_cites_rule_set_id`; set di produzione caricato dal file reale (non valori di comodo).
- `DddCardImporterTests`: campioni Gen1 e Gen2; troncato, con BOM, enorme → rifiuto con motivo.
- `RuleFatigueEstimatorTests`: `No_data_is_unknown_never_low`; `Night_window_raises_risk_with_factor_listed`.
- `CareSourceTests`: `No_candidate_while_driving_mode_on` (CU-FR-11); `Emits_care_candidates_has_no_own_budget` (C5);
  `Stopped_scope_care_emits_nothing` (C6); `Same_anchor_not_reemitted_after_no`; `Candidate_expires_at_end_of_break`;
  `CareCandidate_FromHealthInput_AccessCaveau_NeverTelegramText` (C19).
- `CareToneGuardTests`: frasi con «devi», rimprovero, stato d'animo non dichiarato, senza scelta → rifiutate; frase
  modello → accettata; casi in `evals/cases/` categoria `italian`.
- `CarePrivacyTests`:
  - `Health_values_absent_from_memory_logs_audit_and_telegram_payload` (solo id opaco);
  - `Export_to_third_party_is_denied_and_audited`;
  - `Vault_unavailable_queues_encrypted_then_moves_to_compartment`; `Raw_text_never_stored_in_plain`;
  - `Current_message_redacted_before_any_model_call` e `Auto_learn_skips_care_turns` (CU-S9);
  - `Nudge_text_contains_no_health_value`; `Lens_hides_health_factors_without_vault_proof`.
- `CareSafetyTests` (CU-S10, CU-S11, CU-FR-16, CU-FR-17):
  - `Non_owner_or_forwarded_turn_yields_no_signal`; `Stt_tags_ignored`;
  - `Wearable_stress_hrv_mood_fields_dropped`;
  - `Stop_needs_two_proofs`; `Nudge_withdrawn_when_driving_resumes`;
  - `Log_gap_after_last_rest_is_unknown_not_full`; `Limit_advice_guard_rejects_exceed_or_bypass`; `Unknown_budget_text_has_no_figure`; `Rule_set_missing_key_rejected`;
  - `Unsigned_or_tampered_ddd_never_raises_budget`.
- `CareHonestyTests.Why_question_shows_facts_rule_and_functional_analogue_statement` (CU-FR-15).

## 8. Rischi noti

| Id | Rischio | Mitigazione |
|---|---|---|
| RK1 | Cifre di Carlo diverse dal tachigrafo, e l'owner si fida di quelle. | «Informativa», vince il DDD, differenze a sosta (CU-S3). |
| RK2 | Il tono scivola nel paternalismo con il tempo (modello cambiato). | `CareToneGuard` deterministico, casi eval, stop di PRESENZA; ricertificazione al cambio di modello (OBIETTIVI D11). |
| RK3 | Frasi ironiche lette come dichiarazioni. | Cambiano solo una proposta; l'owner dice «no». |
| RK4 | Pressione a usare la voce per la fatica. | Divieto non esprimibile (CU-S1) e test architetturale. |
| RK5 | Dati di salute in chiaro per errore (log, prompt). | Solo `VaultRef`, test di assenza, redazione. |
| RK6 | Regole UE cambiano (nuove deroghe). | `DrivingRuleSet` versionato, chiavi tutte obbligatorie, riletto da EUR-Lex (§10). |

## 9. Fasi

La fase 1 è semplice e va dichiarata come tale: non è il meglio, è il primo passo sicuro.

| Fase | Contenuto | Dipende da |
|---|---|---|
| CURA1 (fase 1) | `WellbeingSignal` + elenco ammesso + test architetturale; registro di guida; `DrivingRulesEngine` 561; riga nel riepilogo (`personal`). Nessuna proposta spontanea. | — |
| CURA2 | `CareSource` + `CareNudgeComposer` + `CareToneGuard`; candidati a sosta e a fine viaggio. | CURA1, PRESENZA PRES3, CANALI CAN4 |
| CURA3 | Segnali dichiarati, compartimento «Salute e benessere»; `RuleFatigueEstimator` (fase 1 di D5). | CURA2, caveau (VER §8.1 esteso) |
| CURA4 | Import DDD con parser scelto in §10. | CURA1 |
| CURA5 | Sonno (D6) collegato alle scadenze di RICORRENZE; movimento e pasto alla pausa (D7) con i POI. | CURA3, RICORRENZE-SPEC1 |
| CURA6 | Lente «Cura» nel pannello. | CURA1…CURA5 |
| CURA7 (avanguardia) | Bluetooth al tachigrafo (DTCO 4.x ITS, consenso dell'autista) per il budget in tempo reale; indossabile esportato. | CURA4, app companion |
| CURA8 (avanguardia) | `ThreeProcessFatigueModel` (D5) su sonno dichiarato e guida 561/tachigrafo, confrontato con le regole sul banco. | CURA3, CURA7 |

## 10. Cose da verificare prima del piano

1. Reg. 561/2006 con 2020/1054 (eur-lex.europa.eu, CELEX:32006R0561, consolidato): §3 punto 5 torna con art. 6
   par. 1-3, art. 7, art. 8 par. 1-2, 6 e 8 bis.
2. Paragrafi delle *Guidelines on prohibited AI practices* (2025) su emozioni al lavoro ed eccezioni (CURA non le usa).
3. Confine con il regolamento UE 2017/745 sui dispositivi medici per stime di rischio fatica: da verificare.
4. Art. 4 L. 300/1970 (vigente dall'8-10-2016, normattiva.it): regola il controllo a distanza fatto dal datore; uno
   strumento dell'autista che non gli dà dati ne resta fuori (D10). Parere legale solo se questo cambia.
5. Parser DDD: licenza (AGPL-3.0 di `tachoparser` vs uso nel prodotto), stato Gen2v2, verifica firme; alternativa C#
   `mbelletti/tachograph-reader` (stato da verificare).
6. Se l'app con lettore di carta esporta `.ddd` senza il datore. Art. 33(2) Reg. 165/2014 (eur-lex.europa.eu, CELEX:32014R0165):
   l'impresa dà al conducente che la chiede copia dei dati scaricati dalla carta.
7. Sovrapposizioni con RICORRENZE e OBLIO: se ci sono, CURA cita e toglie.
8. Parametri del Three-Process Model per autisti (Ingre e altri 2014 li tarano su piloti) e soglie della fase 1.
9. VER §8.1 (`2026-11-01-verifica-owner-design.md:155`) da estendere con il compartimento «Salute e benessere» (C11).

## 11. Punti aperti per l'owner

| Id | Domanda | Previsione | Opzioni | p |
|---|---|---|---|---|
| FP1 | In guida, un avviso di cura («tra 15 minuti scade la guida») può passare a voce? | **A**: no, solo P0 (CANALI D12); avvisa il tachigrafo. | A: nessun avviso in guida. B: un avviso a voce entro 15', cambiando CANALI §3.1. | 0,70 |
| FP2 | Carlo può leggere i dati di guida dal telefono in automatico (modalità guida → inizio/fine guida)? | **A** | A: sì, come bozza confermata a sosta. B: solo registro detto dall'owner. | 0,75 |
| FP3 | Proposte di cura spontanee (il tetto è di PRESENZA, C5)? | **A** | A: sì, come candidati `Care`. B: solo su richiesta e nel riepilogo. | 0,70 |
| FP4 | Sonno e apnee: Carlo può proporre una volta l'anno di parlarne al medico? | **A**: sì, una volta, legato alla visita per la patente. | A: sì, una volta l'anno. B: mai, solo se lo chiede l'owner. | 0,75 |
| FP5 | Cibo e peso: Carlo ne parla? | **B**: solo idee di pasto alla sosta, niente peso salvo obiettivo dell'owner. | A: anche peso e calorie se utili. B: solo idee di pasto, niente peso. | 0,80 |
| FP6 | Fonte DDD: lettore di carta personale (acquisto, R15) o copia dall'azienda (art. 33(2))? | **A**: lettore personale, prezzo verificato. | A: lettore personale. B: copia chiesta all'azienda. | 0,60 |

## 12. Approvazione

(vuota)

## Storico

- 2026-11-02 — creata dal run cloud CURA-SPEC1 (base `e06cd1eb`, brief UMANO-comune; note `life_domains_trucker.md`,
  `trucker_deep.md`, `safety_governance.md`).
- 2026-11-02 — dopo la revisione di sicurezza: percorsi in chiaro esistenti (CU-S9), sosta, budget `Unknown`, guardia
  sui limiti, campi degli indossabili, firma DDD, solo turni dell'owner.
- 2026-11-02 (rev. 1): correzioni dai critici esterni e da `UMANO-confini.md` (C5, C6, C10, C11, C15, C17): CURA solo
  sorgente (`CareSource`, stop di PRESENZA), testo grezzo cifrato nel compartimento «Salute e benessere» con coda
  `LocalSecretBox`, fatica col Three-Process Model (fase 1 a regole), cornice AI Act art. 3(39) e cons. 18, schema
  JITAI, prefisso `CU-FR`, nome unico `WellbeingSignal` (C10), ordine di requisiti e difese.
- 2026-11-02 rev. 2: nella voce rev. 1, «nome unico `WellbeingSignal` (C10)» al posto del rinomino vuoto.
- 2026-11-02: rev. 3, `Access` dei candidati `Care` (C19), P1 a CANALI/OBIETTIVI (C20), fonti legali riscontrate (§10).
