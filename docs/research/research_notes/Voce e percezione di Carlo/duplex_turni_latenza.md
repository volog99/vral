# Nota 2 — Full-duplex, turni, attivazione, eco e latenza

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | proposed (nota di ricerca per VOCE-SPEC1; non è prova di implementazione) | Carlo (coordinatore, Claude Opus 5.5) |

Legenda come nella nota 1: **[verificato]** = fonte cercata in questa sessione; **[dalla memoria]** = da ricontrollare.

## 1. Modelli parlato-parlato full-duplex

| Modello | Cosa fa | Limite per Carlo |
|---|---|---|
| Kyutai Moshi | ascolta e parla insieme, ~160-200 ms dichiarati [verificato] | senza chiamata di strumenti, ragionamento debole, niente apprendimento nel contesto (lo dice Kyutai) [verificato]; ≥ 24 GB di VRAM per il tempo reale secondo un blog [verificato]; inglese [dalla memoria] |
| Kyutai Unmute | avvolge **qualunque** LLM testuale con STT e TTS in streaming; ~400-750 ms di conversazione [verificato] | è la forma a catena, modulare |
| NVIDIA PersonaPlex-7B, BayLing-Duplex, Raon-Speech 9B, NemotronLabs VoiceChat, F-Actor (2026) | full-duplex aperti; VoiceChat con chiamata di strumenti [verificato] | inglese/coreano/cinese; schede in conflitto e numeri dichiarati dal produttore [verificato] |

Conclusione: nel 2026 il full-duplex nativo è il fronte della ricerca, ma **nessun modello aperto** unisce italiano,
strumenti, memoria e regole. Un modello parlato-parlato che risponde da solo porterebbe identità e regole dentro il
modello: è il contrario della regola dell'owner «il modello AI e il provider possono cambiare, ma l'assistente no».
La forma giusta oggi è la **catena in streaming** (come Unmute) con i comportamenti del duplex costruiti nel prodotto
(interruzione, eco, fine turno intelligente, avvio anticipato). Un modello duplex entra solo come **organo** dietro la porta,
dopo l'esame d'identità e sicurezza (MENTE DM9).

## 2. Fine del turno e rilevamento della voce

- Silero VAD: blocchi di 30 ms in meno di 1 ms su un solo thread CPU [verificato: documentazione Pipecat]; licenza MIT
  [dalla memoria].
- Smart Turn v3 (Pipecat): modello di fine turno **semantico** che decide se la frase è finita, locale, veloce su CPU
  [verificato]; Pipecat consiglia VAD con `stop_secs` 0,2 s e un ripiego di silenzio di 3 s [verificato]; in una prova
  v3 aveva recall 58,9% e precisione 68,4% [verificato, da un intervento]: va misurato in italiano. Licenza BSD-2
  [dalla memoria].
- Il rilevamento a soglia di silenzio aggiunge 200-800 ms nascosti; il fine turno con modello scatta in 200-400 ms
  [verificato].

## 3. Parola di attivazione

- openWakeWord: obiettivo < 5% di mancate attivazioni e < 0,5 attivazioni false l'ora con soglia regolata; verificatore
  per una voce specifica se le false sono troppe; addestramento di base in meno di un'ora su dati sintetici [verificato].
  Codice Apache-2.0, modelli già pronti CC BY-NC-SA 4.0 [dalla memoria]: per un progetto mai distribuito
  (fascicolo §1) va bene, e la parola di Carlo si addestra comunque da zero.
- microWakeWord: per dispositivi piccoli; 0,187 attivazioni false l'ora su DiPCo per «Okay Nabu», ma su clip sintetiche
  [verificato]; il README dice che serve regolare a mano i pesi [verificato].
- Porcupine: commerciale con AccessKey (RFC-021 §3) [dalla memoria] → solo se le misure lo impongono.
- Le parole brevi danno più attivazioni false [dalla memoria]: «Carlo» ha due sillabe, «Ehi Carlo» quattro.

## 4. Eco e interruzione (barge-in)

- Windows ha l'AEC di sistema nella modalità «comunicazioni»; da Windows build 22621 `IAcousticEchoCancellationControl::
  SetEchoCancellationRenderEndpoint` sceglie quale uscita usare come riferimento dell'eco; in WinRT esiste
  `Windows.Media.Effects.AcousticEchoCancellationConfiguration` [verificato: Microsoft Learn]. Se l'uscita non lo supporta
  la chiamata fallisce con `E_NOINTERFACE` [verificato].
- Ripiego nel processo: WebRTC AEC3 (`webrtc-audio-processing`, già candidato in RFC-021 §3) [dalla memoria].
- Interruzione: il TTS si ferma appena il VAD sente l'owner sopra l'eco residua; il contratto attuale chiede già che
  l'annullamento del token fermi davvero riproduzione e cattura (TASK-023).

## 5. Latenza

- Obiettivo comune: ~800 ms dalla fine della frase al primo suono, p50 < 800 ms e p95 < 1.500 ms [verificato: twig.so].
- Ripartizione d'esempio: VAD e cattura 50 ms, STT 150, primo token LLM 400, primo pezzo TTS 150, rete 50 [verificato].
- Il collo di bottiglia è il primo token del modello (350-1.000 ms) [verificato]; con la catena locale si scende sotto il
  secondo [verificato].
- Tecniche: streaming a ogni stadio, avvio del modello sul testo parziale, TTS frase per frase, frase breve di presa
  del turno mentre il modello forte lavora (MENTE MC-03, scadenza morbida) [verificato per le prime tre].

## Fonti
- https://kyutai.org/2025/05/22/unmute.html · https://pub.towardsai.net/unmute-giving-voice-to-ai-a-deep-dive-into-kyutais-framework-6d8f83bc9531
- https://learn.traeai.com/t/ai-engineering/phases/06-speech-and-audio/15-streaming-speech-to-speech-moshi-hibiki
- https://github.com/BayLing-Models/BayLing-Duplex · https://www.orcarouter.ai/blog/nvidia-nemotron-voicechat-11b-explained
- https://papers.cool/arxiv/2603.25750 · https://arxiv.org/abs/2605.23912
- https://docs.pipecat.ai/server/utilities/smart-turn · https://docs.pipecat.ai/guides/learn/speech-input
- https://soniqo.audio/guides/turn · https://www.ai.engineer/talks/hMlLw1LeIK8-designing-voice-agents-real-conversations
- https://github.com/kahrendt/microWakeWord · https://pypi.org/project/openwakeword
- https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iacousticechocancellationcontrol-setechocancellationrenderendpoint
- https://learn.microsoft.com/uwp/api/windows.media.effects.acousticechocancellationconfiguration.setechocancellationrenderendpoint
- https://learn.microsoft.com/en-us/windows/win32/coreaudio/aecmicarray
- https://www.twig.so/blog/voice-ai-agents-latency-budget-800ms · https://smallest.ai/blog/designing-voice-assistants-stt-llm-tts-tools-and-latency-budget
- https://www.morphllm.com/voice-agent-api · https://www.softwareseni.com/voice-agent-latency-solved-enough-for-production-benchmarks-and-architecture-tradeoffs
- https://dailyaiworld.com/blogs/ai-voice-agents-2026-real-time-voice-stack-latency-budgets
