# Nota 1 — Riconoscimento e sintesi vocale locali, voce propria

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | proposed (nota di ricerca per VOCE-SPEC1; non è prova di implementazione) | Carlo (coordinatore, Claude Opus 5.5) |

Legenda: **[verificato]** = trovato in una fonte cercata o letta in questa sessione (URL sotto); **[dalla memoria]** =
conoscenza di fondo, da ricontrollare sulla fonte primaria prima del piano. Ogni numero di altri è una stima loro: sul PC
dell'owner vale solo la misura (R6, fascicolo §4 «Niente dati presi da fonti altrui senza adattarli»).

## 1. Riconoscimento vocale (ASR) in italiano

| Motore | Italiano (WER FLEURS) | Velocità | Licenza | Note |
|---|---|---|---|---|
| Qwen3-ASR-1.7B | ~2,68% (classifica Handy, Q8_0) [verificato] | più lento | Apache-2.0 sui pesi (da confermare sul file ufficiale) [verificato] | streaming e non-streaming nello stesso checkpoint; esiste 0.6B; allineatore di timestamp con italiano [verificato] |
| Whisper large-v3-turbo | ~2,77% (stessa classifica) [verificato] | ~0,8× tempo reale in quella prova [verificato] | MIT [verificato] | 99 lingue, 809M parametri; whisper.cpp e Whisper.net per .NET [dalla memoria] |
| NVIDIA Parakeet TDT 0.6B v3 | ~3,02% (Handy), 3% FLEURS sulla scheda del modello, 3,69% CoVoST2, 10,08% MLS [verificato] | ~7,5× tempo reale in quella prova [verificato] | CC-BY-4.0 [dalla memoria] | 25 lingue europee; media Open ASR Leaderboard ~6,18% [verificato, fonte secondaria] |
| NVIDIA Canary-1B-v2 | ~3,10% (Handy) [verificato] | medio | CC-BY-4.0 [dalla memoria] | anche traduzione |
| Kyutai STT | non misurato in italiano qui | streaming nativo, bassa latenza [verificato: pagina Kyutai STT] | CC-BY-4.0 [dalla memoria] | lingue: inglese e francese [dalla memoria] → escluso per l'italiano |
| SAPI / Windows.Media.SpeechRecognition | qualità dipende da Windows | — | di sistema | ripiego sempre disponibile (RFC-021 §3) |

Conclusione: per l'italiano i primi quattro stanno entro mezzo punto di WER fra loro, e le prove non sono confrontabili
(set e quantizzazioni diversi). La differenza vera è la **velocità**: Parakeet è ~9× più veloce di turbo. Lo stato
dell'arte quindi non è «un motore», ma **due passaggi**: uno veloce in streaming per il turno dal vivo e uno forte che
ripassa l'audio quando la confidenza è bassa o quando il testo diventa memoria definitiva. Decide la misura sul PC
dell'owner, con un set di prova fatto con la sua voce, il suo accento e il suo vocabolario (camion, percorsi, nomi del
progetto).

Integrazione .NET: sherpa-onnx ha API C# per ASR streaming e non streaming, pacchetti NuGet `org.k2fsa.sherpa.onnx` più il
runtime nativo `org.k2fsa.sherpa.onnx.runtime.win-x64` della stessa versione (win-x86 aggiornato 2026-04-08)
[verificato]. La versione esatta va fissata nel piano. Lo stesso motore gira su Android con API Kotlin/Java [verificato].

## 2. Sintesi vocale (TTS) locale

| Motore | Italiano | Prestazioni | Licenza | Clonazione / voce nuova |
|---|---|---|---|---|
| Kokoro-82M | sì, due voci (`if_sara`, `im_nicola`) con voto complessivo **C** nella scheda ufficiale [verificato] | ~100× tempo reale su GPU, molto leggero [verificato, fonte commerciale] | Apache-2.0 / MIT secondo le fonti [verificato] | niente clonazione; voci fisse |
| Kyutai Pocket TTS (100M) | sì, anche la variante più grande `italian_24l` [verificato] | ~200 ms al primo pezzo d'audio, ~6× tempo reale su 2 core CPU (MacBook Air M4) [verificato] | da confermare sul repo [non verificato] | clona da un file WAV; l'impronta della voce si salva in safetensors e si ricarica subito [verificato]; build italiana di Arm a precisione mista per il telefono [verificato] |
| Qwen3-TTS (0.6B, 1.7B, gennaio 2026) | sì [dalla memoria] | 1.7B quantizzato ~2,6 GB [verificato] | Apache-2.0, pesi compresi [verificato] | **VoiceDesign**: crea una voce nuova da una descrizione testuale, senza persona reale [verificato] |
| Chatterbox Multilingual (0.5B, 23 lingue) | sì [verificato] | — | MIT [verificato] | clona da audio breve; filigrana PerTh inclusa in ogni audio, verificabile con la libreria `perth` [verificato] |
| Kyutai TTS 1.6B | inglese e francese [dalla memoria] | 220 ms dal primo token al primo audio [verificato] | — | escluso per l'italiano |
| Piper | — | — | — | escluso da ADR-119 (archiviato, nessun binding .NET), RFC-021 §3 |

Conclusione: Kokoro è il più leggero ma in italiano ha voto C, quindi **non basta come voce definitiva** (R13). Lo stato
dell'arte 2026 permette di **progettare** una voce nuova (Qwen3-TTS VoiceDesign) e di **riprodurla** su motori piccoli
che accettano un'impronta di voce (Pocket TTS sul PC e sul telefono). Così la voce di Carlo diventa un **dato suo**
(impronta + campioni di riferimento), non una proprietà del motore: è la stessa regola della PORTA applicata al suono.

## 3. Voce propria, clonazione ed etica

- Il contratto attuale `ITtsEngine` dice «never a cloned voice» (`src/Ryzhuk.Assistant.Core/Voice/VoiceContracts.cs`).
  Una voce **progettata** da descrizione non clona nessuna persona reale: è compatibile con quella regola.
- Clonare una persona reale richiede il suo consenso [verificato: nota sulla clonazione di Qwen3-TTS] e crea rischio di
  impersonazione verso terzi e di attacco alle verifiche vocali di banche e servizi [dalla memoria].
- Chatterbox mette una filigrana in ogni audio [verificato]: è la pratica di riferimento per marcare l'audio sintetico.
- Somiglianza fra due voci: si misura con impronte del parlante (ECAPA-TDNN, CAM++ 192 dimensioni, Apache-2.0, già
  esportato per sherpa-onnx e usato su Android) [verificato]; la soglia si fissa con le misure.

## Fonti
- https://models.handy.computer/languages/it
- https://openwhispr.com/it/blog/parakeet-vs-whisper-vs-nemotron
- https://pinggy.io/blog/best_open_source_self_hosted_speech_to_text_models/
- https://pasqualepillitteri.it/en/news/28184/local-voice-ai-text-to-speech-speech-to-text
- https://huggingface.co/handy-computer/Qwen3-ASR-1.7B-gguf
- https://huggingface.co/handy-computer/Qwen3-ASR-0.6B-gguf
- https://kyutai.org/next/stt · https://kyutai.org/next/tts
- https://k2-fsa.github.io/sherpa/onnx/csharp-api/index.html
- https://www.nuget.org/packages/org.k2fsa.sherpa.onnx.runtime.win-x64
- https://github.com/kyutai-labs/pocket-tts · https://pypi.org/project/pocket-tts/ · https://huggingface.co/Arm/pocket-tts-it-mix-precision
- https://kyutai.org/blog/2026-01-13-pocket-tts
- https://simonwillison.net/2026/Jan/22/qwen3-tts · https://betterstack.com/community/guides/ai/qwen3-tts/
- https://huggingface.co/ResembleAI/chatterbox/blob/main/README.md
- https://offlinetts.com/voice/im-nicola/ · https://k2-fsa.github.io/sherpa/onnx/tts/pretrained_models/kokoro.html
- https://huggingface.co/Aivo/speaker-diarization-models
- https://tts.ai/blog/open-source-text-to-speech-guide-2026/ (fonte commerciale, usata solo per le licenze)
