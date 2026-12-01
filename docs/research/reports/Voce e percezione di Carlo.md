# Carlo parla con la sua voce, il modello resta dietro

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | proposed (rapporto di ricerca, input per VOCE-SPEC1; non è prova di implementazione; non è parere legale) | Carlo (coordinatore, Claude Opus 5.5), da tre note in `docs/research/research_notes/Voce e percezione di Carlo/` |

Lo stato dell'arte 2026 dice tre cose.
1. Il riconoscimento vocale locale in italiano è ormai **alla pari** fra i migliori motori aperti (WER 2,7-3,1% su FLEURS):
   la scelta si fa sulla **velocità misurata** sul PC dell'owner e sul suo modo di parlare.
2. La sintesi locale permette di **progettare una voce nuova** da una descrizione e di riprodurla su motori piccoli:
   la voce di Carlo può essere **un dato suo**, non una proprietà del motore.
3. Il full-duplex nativo è il fronte della ricerca, ma nessun modello aperto unisce italiano, strumenti e regole: la forma
   giusta è la **catena in streaming** con i comportamenti del duplex costruiti nel prodotto.

Legenda delle prove, dalle note: **[verificato]** = fonte cercata in questa sessione; **[dalla memoria]** = da
ricontrollare prima del piano. Tutti i numeri di altri sono stime loro, non misure sul PC dell'owner.

## Il perimetro dato dall'owner

- La regola della PORTA (2026-11-01): «il modello AI e il provider possono cambiare, ma l'assistente no».
- MENTE DM5: la voce di Carlo è un modello locale con gli adattatori di Carlo.
- MENTE DM9: un modello che fallisce identità o sicurezza non fa mai da voce.
- MENTE DM15 e PORTA D3: i dati privati restano locali, e il cloud si usa solo con il sì dell'owner.
- MU B11: telecamere e audio ambientale restano spenti.
- Fascicolo §1: l'owner lavora lontano dal PC e guida Carlo dal telefono.
- Regole R1, R2, R6, R10 e R13 del fascicolo dell'owner.

## Risultati

| Tema | Stato dell'arte 2026 | Nota |
|---|---|---|
| ASR italiano | Qwen3-ASR-1.7B ~2,68%, Whisper large-v3-turbo ~2,77%, Parakeet TDT 0.6B v3 ~3,02% (~7,5× tempo reale contro ~0,8× di turbo), Canary-1B-v2 ~3,10% [verificato] | 1 §1 |
| TTS italiano | Kokoro-82M leggero ma con voto C in italiano. Pocket TTS ha l'italiano, ~200 ms al primo audio su 2 core CPU e clona da un'impronta salvata. Qwen3-TTS VoiceDesign (Apache-2.0) crea voci da una descrizione. Chatterbox Multilingual (MIT) mette una filigrana [verificato] | 1 §2 |
| Duplex | Moshi senza strumenti e con poco ragionamento; Unmute a catena ~400-750 ms; i duplex aperti del 2026 non parlano italiano [verificato] | 2 §1 |
| Turni | Silero VAD sotto 1 ms per blocco; fine turno semantico Smart Turn v3 locale; con il modello si risparmiano 200-800 ms di silenzio [verificato] | 2 §2 |
| Attivazione | openWakeWord: < 0,5 false l'ora e < 5% mancate, con un verificatore per voce [verificato] | 2 §3 |
| Eco | AEC di Windows con riferimento scelto (`IAcousticEchoCancellationControl`, build 22621+) [verificato]; WebRTC AEC3 come ripiego [dalla memoria] | 2 §4 |
| Latenza | Obiettivo comune p50 < 800 ms e p95 < 1.500 ms; collo di bottiglia nel primo token del modello [verificato] | 2 §5 |
| Visione | Qwen3-VL-4B/8B in testa su DocVQA (95,3/96,1); PaddleOCR-VL per l'OCR; UI Automation prima dei pixel [verificato] | 3 §1 |
| Legge | AI Act art. 50 in vigore dal 2 agosto 2026: filigrana leggibile da macchina e dichiarazione dell'audio sintetico [verificato]. Art. 5(1)(f) vieta il riconoscimento delle emozioni; GDPR art. 9 sulla biometria; Codice della strada art. 173 sulle mani libere [dalla memoria] | 3 §2 |
| .NET e Android | sherpa-onnx con API C# e Kotlin, NuGet `org.k2fsa.sherpa.onnx` più il runtime win-x64 [verificato] | 1 §1, 3 §3 |

## Raccomandazioni per la spec (V1-V12)

| ID | Raccomandazione |
|---|---|
| V1 | Catena in streaming nel prodotto (ASR → mente → voce → TTS). Interruzione, eco, fine turno semantico e avvio sul testo parziale si costruiscono qui. Un modello duplex entra solo come organo dietro la porta, dopo l'esame DM9. |
| V2 | ASR a due passaggi: uno veloce in streaming per il turno e uno forte che ripassa l'audio se la confidenza è bassa o prima di scrivere in memoria. I candidati si misurano su un set di prova con la voce dell'owner. |
| V3 | TTS dietro la porta, e la voce come dato: impronta, campioni di riferimento e descrizione, versionati. Ogni motore nuovo diventa la voce di Carlo solo se passa la prova di somiglianza (impronta del parlante) e di qualità. |
| V4 | La voce di Carlo è progettata, non clonata da una persona reale. La clonazione di persone reali è sempre spenta. |
| V5 | Attivazione combinata: premi-per-parlare, parola di attivazione locale e finestra di conversazione dopo la risposta. |
| V6 | Microfono e telecamere spenti di default. L'audio prima dell'attivazione resta solo in un anello in RAM. Nessun audio ambientale salvato. |
| V7 | Visione in ordine di costo: UI Automation, poi OCR, poi modello di visione locale; schermo solo su richiesta e redatto. |
| V8 | Tutto locale prima; audio e immagini private al cloud solo con il sì dell'owner (PORTA D3). |
| V9 | Il telefono è il primo dispositivo vocale, a mani libere quando l'owner guida. |
| V10 | La voce non è mai una prova d'identità (si clona). Il riconoscimento del parlante serve solo da filtro. |
| V11 | Verso terzi Carlo dice di essere un assistente AI, e l'audio che esce ha una filigrana (AI Act art. 50). |
| V12 | Ogni misura (WER, latenze, attivazioni false, somiglianza della voce, RAM e VRAM) è una serie Misure (MU O8), non un tetto. |

## Limiti di questa ricerca

- Le cifre di WER e di latenza vengono da classifiche e blog; molte non sono confrontabili fra loro. Vale solo la misura
  sul PC dell'owner (TASK-023).
- Non ho verificato le licenze di Pocket TTS, Smart Turn e openWakeWord sui file ufficiali: è il punto aperto FP5 della
  spec.
- La transizione al 2 dicembre 2026 dell'art. 50 viene da una sola fonte.
- Non so se il PC dell'owner ha una GPU utile: lo dice la misura (MENTE1 e TASK-023).
