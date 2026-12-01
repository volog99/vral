# SENSORI-CABINA — microfono e camera in cabina con terzi presenti

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Claude (run cloud SENSORI-CABINA-SPEC1) |

## Rapporti con codice e spec esistenti

Prefisso SEN. Proprietario di `ISensorGate` (L14). La riga #24 del rapporto («attivi solo col capo presente») è **superata** dall'owner con OD13 (L28): ascolto sempre attivo con parola d'attivazione locale. Il rapporto stesso lo annota come OD13 (lato A: rischio GDPR dei terzi), qui scritto in §8.

- **Codice (ref.ps1, 2026-11-02).** `ISensorGate`, `IDrivingState`, `IOwnerClock` non esistono ancora (nessun simbolo trovato). Esistono: `VoiceMicrophoneSwitch` (`src/Ryzhuk.Assistant.Core/Voice/VoiceMicrophoneSwitch.cs:24-129`, approvazione + arresto + audit), `PerceptionSwitch` (`src/Ryzhuk.Assistant.Core/Perception/PerceptionSwitch.cs:22-92`, stessa forma per la camera), `VoiceState` (`Voice/VoiceState.cs:3-10`), capacità `Capabilities.VoiceMicrophone` (`Capabilities/CapabilityCatalog.cs:18`, rischio Sensitive), `AuditLedger` (usato dai due switch). SEN li **avvolge**: i due switch restano l'approvazione e l'audit; il cancello è sopra.
- **VOC** (sorella, ramo `origin/task/VOCE-SPEC1`, progetto non prova): FR-3 capacità separate e spente, FR-4 arresto, FR-8 «niente audio ambientale salvato», FR-11 «nessun riconoscimento di emozioni», VOC D5 tre modi di attivazione, VOC D6 audio del turno in archivio `privato`, VP-09 `PreRollRing`. SEN non ridefinisce l'anello: lo vincola (SEN-04).
- **CUR D5** (base, `2026-11-02-cura-benessere-design.md`): fatica = stato fisico stimato da fatti; CUR D1 «solo segnali dichiarati o oggettivi». SEN non la modifica (§10).
- **DTZ** (ondata 1, L11 `ThirdPartySubject`): ruolo e base giuridica dei terzi. **CTZ** (L11): conservazione. **TRZ** (L12): frase di dichiarazione verso i terzi. **GUI** (L1): `IDrivingState`. **STP** (L10): `EmergencyStop`. **CLK/VCL/SUO**: passano dal cancello (L14). **DOM** (L3): valori legali, mai nel codice. **EQU C12/FR**: trasparenza all'owner.
- Estensioni solo per ID, mai per riga (L27). Decisioni OD1-OD13 applicate, non riaperte (L28).

## 1. Decisioni

| ID | Decisione | Perché |
|---|---|---|
| SEN-D1 | OD13 si progetta così: **ascolto sempre attivo della sola parola d'attivazione, in locale**; buffer breve in RAM; niente salvato né inviato prima della parola; niente cloud per l'ascolto; indicatore visibile; voci di terzi scartate | decisione dell'owner, non si riapre |
| SEN-D2 | Un solo cancello, `ISensorGate` (L14): nessun canale apre microfono o camera senza `SensorLease` | un solo punto da verificare e da spegnere |
| SEN-D3 | Microfono e camera sono capacità **separate**; il microfono in modo «ascolto» è un'unica capacità distinta dalla cattura del turno | VOC FR-3 |
| SEN-D4 | La camera è **spenta di default**, senza ascolto continuo: si apre solo con una lease dichiarata (scopo, durata), per l'owner e per cose come leggere un documento | proporzionalità; nessuna parola d'attivazione visiva |
| SEN-D5 | Il cancello non deduce mai emozioni né temi sensibili da voce o volto (VOC FR-11). La fatica resta stato fisico stimato da fatti (CUR D5), non da camera | AI Act art. 5(1)(f), cons. 18 |
| SEN-D6 | Fase 1 = rilevatore di parola d'attivazione **già addestrato, eseguito sul dispositivo**, regole a soglia; verifica del parlante come secondo livello (SEN-05) | semplice, dichiarata fase 1 |
| SEN-D7 | **Profilo vocale obbligatorio** per l'ascolto sempre attivo; senza profilo solo il tasto | l'ascolto filtra le voci di terzi (SEN-05); senza profilo non può |

## 2. Requisiti

| ID | Requisito |
|---|---|
| SEN-01 | Nessun accesso a microfono o camera fuori da `ISensorGate`; un test architetturale lo prova. |
| SEN-02 | Con la capacità spenta il microfono è chiuso a livello di sistema, non solo ignorato. |
| SEN-03 | Prima della parola il solo trattamento è il rilevatore locale su finestre brevi; l'uscita è l'evento `WakeWordDetected` con `WakeWordDetectedEventArgs(At, Score, DetectorVersion)`, senza audio. |
| SEN-04 | L'anello pre-attivazione (VOC VP-09) serve solo al rilevatore e alla parola; la sua durata è la finestra del rilevatore (SEN-Q3, fase 1: pochi secondi). Vive solo in RAM, in memoria bloccata (`VirtualLock` su Windows, `mlock` su Android) ed esclusa dai minidump (`WerRegisterExcludedMemoryBlock`); si azzera a ogni mancata attivazione, all'arresto e allo spegnimento; mai su disco, in dump, log, swap noto, rete. |
| SEN-05 | Dopo la parola, il turno è confrontato con il profilo vocale dell'owner **in locale**; i segmenti di altre voci sono scartati prima del riconoscimento e non salvati. Resta solo il segnale «altra voce presente» (VOC D6). |
| SEN-06 | L'indicatore è visibile (tray, pannello, app e, in cabina, un segnale fisico se il dispositivo ce l'ha) e `IndicatorOn` è vero ogni volta che una lease è aperta **e** durante l'ascolto della parola. L'indicatore non si spegne da solo senza spegnere il sensore. |
| SEN-07 | Ogni apertura, lease, scarto per voce estranea e chiusura va nell'audit (`AuditLedger`) con scopo e durata, mai con contenuto audio. |
| SEN-08 | L'arresto d'emergenza (STP L10) chiude tutto subito: ascolto, lease, camera. |
| SEN-09 | Niente audio dell'ambiente nei file, negli episodi, nella memoria (P11) né nelle tracce (OBS L22). |
| SEN-10 | Parola ripetuta falsa oltre soglia ⇒ l'ascolto si spegne da solo, resta il tasto, avviso all'owner (VOC §rischi). |
| SEN-11 | In marcia: l'attivazione è consentita come voce (L1/OD5) e SEN chiama solo `IDrivingState.AllowsChannel(ChannelKind.Voice, …)`; senza GUI, `Current` vale `Driving`. Nessuna richiesta di guardare, toccare o leggere (L29). |
| SEN-12 | La lease della camera ha scopo e `Until` obbligatori; scaduta, chiude da sola. Nessuna lease camera senza che l'owner l'abbia chiesta nel turno corrente (fase 1). |
| SEN-13 | I fotogrammi della camera restano solo in RAM per lo scopo della lease; si salva solo il risultato chiesto (documento nel compartimento Documenti, L17). Nessun riconoscimento di volti; un fotogramma con terzi si scarta. |

## 3. Pezzi

Firma di L14 (i membri minimi non si rinominano; SEN può solo aggiungere) e `SensorLease(Kind, Purpose, Until) : IDisposable`. Nomi in `Ryzhuk.Assistant.Core.Sensors`:

```csharp
public enum SensorKind { Microphone, Camera }
public enum SensorState { Off, WakeListening, Leased, Stopped }
public sealed record WakeWordDetectedEventArgs(DateTimeOffset At, double Score, string DetectorVersion) : EventArgs;  // niente audio

public interface ISensorGate
{
    SensorState State(SensorKind kind);                                       // L14
    bool IndicatorOn { get; }                                                 // L14
    event EventHandler<WakeWordDetectedEventArgs> WakeWordDetected;           // L14
    Task<SensorLease?> AcquireAsync(SensorKind kind, string purpose);         // L14
    Task<bool> SetWakeListeningAsync(bool on, string reason);                 // aggiunta SEN
    event EventHandler IndicatorChanged;                                      // aggiunta SEN
}
public interface IWakeWordDetector { IDisposable Start(Action<WakeWordDetectedEventArgs> onDetected); void Stop(); } // on-device only
public interface ISpeakerGate { bool IsOwner(ReadOnlySpan<float> window); }          // local, discards others
public sealed record SensorPolicy(TimeSpan DetectorWindow, int FalseWakesPerHour, bool CameraEnabled);
```

`SensorGate` implementa `ISensorGate` e compone `VoiceMicrophoneSwitch`/`PerceptionSwitch` (approvazione, arresto, audit), `IWakeWordDetector`, `ISpeakerGate` e il `PreRollRing` di VOC. Nessun deposito nuovo (L23). Valori di `SensorPolicy` da configurazione versionata, non nel codice.

## 4. Flusso

1. **Spento** → l'owner accende l'ascolto (capacità approvata, `IndicatorOn`).
2. **Ascolto** → solo `IWakeWordDetector` su finestre brevi; l'anello in RAM si sovrascrive; nessuna uscita.
3. **Parola** → evento `WakeWordDetected` (senza audio); il gate apre una lease «turno», **taglia l'anello all'inizio della parola** (tutto ciò che la precede è azzerato nel gate), passa il resto da `ISpeakerGate` e solo allora consegna a VOC il parlato filtrato. Nulla di precedente alla parola arriva ad archivio, rete o cloud (VOC D6, VOC D9).
4. **Turno** → `ISpeakerGate` filtra anche il seguito: finestra con più voci o dubbia ⇒ scartata (o solo «altra voce presente»); errore o bassa confidenza ⇒ scartata. Il testo va avanti, l'audio del turno segue VOC D6.
5. **Fine turno o timeout** → lease chiusa, anello azzerato, ritorno all'ascolto.
6. **Arresto o spegnimento** → tutto chiuso, `State = Stopped/Off`, audit.
7. **Camera** → richiesta esplicita con scopo e durata, `IndicatorOn`, lease con `Until`, chiusura alla scadenza.

## 5. Difese

- **SEN-S1** Il gate è l'unico che tocca i dispositivi; l'accesso diretto è vietato da un test d'architettura.
- **SEN-S2** Nessun dato audio prima della parola esce dal processo del rilevatore: nessuna rete, nessun disco, nessun log (la redazione dei log non basta: l'audio non entra nel logger).
- **SEN-S3** Il rilevatore è un componente locale con modello pinnato (hash); un aggiornamento passa da AGG, non dal cloud dell'ascolto.
- **SEN-S4** Una lease non si eredita né si passa ad altri componenti; `Dispose` chiude.
- **SEN-S5** Falsa attivazione: la finestra dopo la parola è piccola, la soglia versionata, il numero di false misurato (SEN-10).
- **SEN-S6** Un'istruzione detta da un terzo o trasmessa dalla radio non è un comando: dopo la parola vale solo la voce dell'owner (SEN-05). Il confronto del parlante è un **filtro di riservatezza, non autenticazione**: una registrazione o una voce clonata potrebbe passare; azioni irreversibili o esterne restano sotto approvazione e livello di identità (VOC, VER).
- **SEN-S7** Telefono e PC: stesso cancello; il canale di rete porta solo audio del turno già attivato.
- **SEN-S8** Buffer di cattura e del rilevatore: non in pool, azzerati al rilascio, in memoria bloccata (`VirtualLock`, `mlock`) ed esclusi dai minidump (`WerRegisterExcludedMemoryBlock`).

## 6. Errori

| Caso | Comportamento |
|---|---|
| Rilevatore non disponibile | ascolto spento, resta il tasto, avviso; mai ripiego sul cloud |
| Profilo vocale mancante | il turno è accettato solo con tasto premuto; senza profilo, niente ascolto sempre attivo |
| Lease scaduta | chiusura e audit; la richiesta si ripete |
| Microfono occupato dal sistema | gate in `Off`, errore visibile |
| Indicatore non disponibile | il sensore **non** si apre |
| Arresto durante il turno | turno scartato, anello azzerato |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Sensors/`:

- `SensorGateTests.PreWakeAudio_NeverReachesDiskOrNetwork` — **audio prima della parola ⇒ mai su disco né in rete**: un file system e un trasporto finti registrano ogni scrittura e invio; dopo mille finestre senza parola, zero byte. Test rosso per primo (SEN-04, SEN-S2).
- `SensorGateTests.AfterWake_NoPreWakeBytes_InArchiveOrTransport` — con attivazione avvenuta, nessun byte precedente alla parola nell'archivio né nel trasporto (SEN-04).
- `SpeakerGateTests.ReplayedOwnerVoice_NotTreatedAsAuthentication`; `…OverlappingVoices_Dropped`; `…OnError_DropsAudio`.
- `PreRollRingTests.ClearedOnMissedWake_Stop_AndOff`; `…DoesNotAppearInDumpOrLogs`; `PreRollRingTests.Buffer_IsLocked_AndExcludedFromMinidump` (SEN-04, SEN-S8).
- `SensorGateTests.Camera_OffByDefault_NoLeaseWithoutPurposeAndUntil` (SEN-12).
- `SensorGateTests.CameraFrames_NotPersisted_ExceptRequestedDocument` (SEN-13).
- `SensorGateTests.VoiceUsesAllowsChannel_Only_UnknownStateIsDriving` (SEN-11); `…NoProfile_NoAlwaysOnListening` (SEN-D7).
- `SensorGateTests.IndicatorOn_WheneverListeningOrLeased`; `…SensorDoesNotOpen_WhenIndicatorUnavailable`.
- `SpeakerGateTests.OtherVoiceSegments_AreDropped_BeforeAsr` (SEN-05).
- `SensorGateTests.EmergencyStop_ClosesEverything` (SEN-08).
- `SensorArchitectureTests.NoDirectDeviceAccess_OutsideGate` (SEN-01).
- `SensorGateTests.NoEmotionInference_ApiSurface` (SEN-D5, VOC FR-11): nessun tipo `Emotion*` nell'API pubblica.
- `WakeFalseRateTests.ExceedingThreshold_TurnsListeningOff` (SEN-10).
- Test Slow: dispositivo reale, da non eseguire nel cloud.

## 8. Rischi noti

- **GDPR (rischio scritto, OD13).** In cabina ci sono terzi (secondo autista, passeggero, persone vicino al mezzo). Un microfono sempre in ascolto li «tratta» anche se non salva nulla: l'esposizione si riduce, non si annulla. Mitigazioni: trattamento locale e in RAM, nessun salvataggio prima della parola, scarto delle voci estranee, indicatore, spegnimento facile. La base giuridica, la trasparenza e l'esenzione per uso domestico (GDPR art. 2(2)(c)) in un mezzo dell'azienda sono **da verificare** (§10). L'OD13 lato A dava questo rischio come motivo per non farlo: l'owner ha deciso altrimenti, il rischio resta in carico.
- **Luogo di lavoro.** Un sistema che deduce emozioni sul lavoro rischia il divieto dell'art. 5(1)(f) dell'AI Act; la parola d'attivazione non lo è (OD13), la fatica stimata da fatti nemmeno (cons. 18). Si rischia se una funzione futura deducesse stati d'animo dalla voce: vietato (SEN-D5).
- **Controllo a distanza.** In Italia l'art. 4 dello Statuto dei lavoratori (L. 300/1970) limita strumenti da cui derivi controllo a distanza; l'uso di un dispositivo personale in mezzo aziendale è **da verificare**.
- **Falsi positivi.** Attivazioni da radio o terzi: SEN-S6, SEN-10.
- **Anello in RAM.** Un dump di memoria potrebbe contenere pochi secondi di ambiente: finestra minima, memoria bloccata ed esclusa dai minidump (SEN-04), test sui dump; limiti di `VirtualLock` e `mlock` da verificare (§10).
- **Voci di terzi e audit.** Il confronto con il profilo tocca anche la voce dei terzi (art. 9 se identifica): nessuna identificazione di terzi, solo «non è l'owner». L'audit conta gli scarti per lease, senza orari per persona; conservazione CTZ. Linee guida EDPB 02/2021 sugli assistenti vocali: da verificare (§10).
- **Profilo vocale.** È un dato biometrico (GDPR art. 9) se serve a identificare: solo nel caveau (C11), locale, cancellabile; base giuridica **da verificare**.

## 9. Fasi

- **Fase 1 (dichiarata).** `SensorGate` con l'ascolto della parola in locale, anello in RAM, indicatore, audit, arresto, profilo vocale come secondo livello, camera su richiesta esplicita.
- **Fase 2.** Modello di verifica del parlante e del rilevatore migliorati sul banco (EVA), indicatore fisico in cabina, suoni non vocali (SUO, OD11) solo con una propria `SensorLease`, oppure come rilevatore locale con le regole di SEN-03 e SEN-04 (solo evento, niente audio).
- **Fase 3.** Stima della fatica con segnali del mezzo (non della camera di Carlo) solo se CUR e l'owner lo vorranno; non ora.

## 10. Da verificare prima del piano

1. Testo e numero della Comunicazione della Commissione sulle linee guida delle pratiche vietate (2025): numero esatto e punti su luogo di lavoro, motivi di sicurezza.
2. Base giuridica per il trattamento di terzi in cabina (art. 6(1)(f) GDPR, interesse legittimo?) e se il trattamento «solo in RAM, senza salvare» sia trattamento ai fini del GDPR: da chiedere a un legale; il rapporto lo segna come rischio, non lo scioglie.
3. Esenzione per uso domestico (GDPR art. 2(2)(c)) per un mezzo aziendale.
4. Art. 4 L. 300/1970 e accordo con il datore di lavoro per dispositivi in cabina; il nome del datore di lavoro non compare (OD3).
5. Dispositivi pronti per la parola d'attivazione locale (modello, licenza, lingua italiana, tasso di false attivazioni): non misurato.
6. Modello di verifica del parlante locale: accuratezza in cabina rumorosa, non misurata.
7. Conflitto da chiarire con VOC D6: l'audio del turno va in archivio `privato`; SEN scarta prima le voci estranee. VOC va allineata (§10 di VOC, non modificata qui).
8. CUR D1 e CUR D5: la fatica da camera (stima dai movimenti del volto) non è prevista; se servirà, serve una nuova decisione CUR.
9. Pezzi di GUI (`IDrivingState`, L1) e STP (`EmergencyStop`, L10) non esistono ancora: SEN li usa quando ci sono.
10. Nessun pezzo condiviso mancante nei confini (L14 è completo).
11. `WerRegisterExcludedMemoryBlock` (versioni di Windows supportate) e limiti di memoria bloccata (`VirtualLock`, `RLIMIT_MEMLOCK` per `mlock` su Android): da verificare.
12. Come scartare un fotogramma con terzi (SEN-13) senza riconoscere volti: rilevamento di presenza, non identificazione; metodo e accuratezza non misurati.
13. Fonte primaria 2024-2026 sul target-speaker VAD o sulla verifica del parlante sul dispositivo (SEN-D6): ECAPA2 (2024) copre gli embedding; il resto è da verificare.

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 è riaperta. Restano solo i dettagli (il profilo vocale obbligatorio è SEN-D7):

| ID | Punto | A | B | Risposta prevista |
|---|---|---|---|---|
| SEN-Q1 | Indicatore in cabina | **A**: segnale sullo schermo del telefono e sul tray, più un breve suono all'accensione e allo spegnimento | **B**: serve un segnale fisico (luce) sul dispositivo, senza il quale il microfono non si apre | **A** per la fase 1, **B** in fase 2 (p=0,70) |
| SEN-Q2 | Camera | **A**: spenta, si apre solo quando lo chiedi, per una cosa precisa, con durata | **B**: sempre accesa in cabina con parola d'attivazione visiva | **A** (p=0,90) |
| SEN-Q3 | Durata della finestra del rilevatore | **A**: pochi secondi, quanto basta per rilevare la parola; ciò che la precede si azzera (SEN-04) | **B**: più lunga, per rilevare meglio, ma si ascolta di più l'ambiente | **A** (p=0,85) |
| SEN-Q4 | Secondo autista o passeggero | **A**: con più voci, l'ascolto resta attivo ma gli altri sono scartati e Carlo lo dice quando serve | **B**: con un secondo autista presente l'ascolto si spegne e resta solo il tasto | **A** per ora, **B** su tuo comando (p=0,60) |

## 12. Approvazione

(vuoto, da compilare dall'owner)

## Fonti principali

- Regolamento (UE) 2024/1689 (AI Act), art. 3(39), art. 5(1)(f), considerando 18, art. 50 — 2024: SEN-D5, SEN-D1 (la parola d'attivazione non è riconoscimento delle emozioni).
- Commissione europea, *Linee guida sulle pratiche di IA vietate* — 2025: fatica come stato fisico (da verificare numero e punti, §10.1); SEN-D5, §8.
- EDPB, *Opinion 28/2024 on certain data protection aspects related to the processing of personal data in the context of AI models* — 2024: valutazione dell'interesse legittimo e della minimizzazione; SEN-D1 e §8 (base giuridica da verificare).
- Legge 23 settembre 2025, n. 132 (disposizioni in materia di IA) — 2025: cornice italiana, da verificare per il trattamento in cabina; §8.
- Regolamento (UE) 2016/679, art. 2(2)(c), art. 5, art. 9: §8 e SEN-05.
- Thienpondt e Demuynck, *ECAPA2: A Hybrid Neural Network Architecture and Training Strategy for Robust Speaker Embeddings* (arXiv 2401.08342; ASRU 2023) — 2024: stato dell'arte degli embedding del parlante per la verifica in locale (SEN-D6, SEN-05). Una fonte primaria 2024-2026 sul target-speaker VAD sul dispositivo non è stata trovata: **da verificare** (la ricerca ha dato solo Personal VAD 2.0, Ding e altri, arXiv 2204.03793, 2022).
- EDPB, *Guidelines 02/2021 on virtual voice assistants* (versione 2.0 del 7 luglio 2021) — 2021: assistenti vocali, riconoscimento del parlante, terzi presenti (SEN-05, §8).

## Storico

- 2026-11-02 — bozza SEN dal run SENSORI-CABINA-SPEC1: OD13 applicata, cancello `ISensorGate` (L14), rischio GDPR in §8, test «audio prima della parola ⇒ mai su disco né in rete» in §7.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 3: SEN-Q5 diventa SEN-D7 (profilo vocale obbligatorio), `ISensorGate` con `SetWakeListeningAsync`, `WakeWordDetectedEventArgs` e `IndicatorChanged`, anello = finestra del rilevatore (SEN-Q3), SEN-13 fotogrammi, SEN-11 `AllowsChannel`, memoria bloccata e fuori dai minidump, SUO con lease propria o rilevatore, fonti su verifica del parlante ed EDPB 02/2021, intestazioni con il punto, fonti prima dello Storico, OD13.
- 2026-11-02 — rev. 3 dopo il ricontrollo: SEN-Q3 A coerente con SEN-04.
