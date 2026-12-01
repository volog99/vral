# Nota 3 — Visione locale, legge e dispositivi

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | proposed (nota di ricerca per VOCE-SPEC1; non è prova di implementazione; non è parere legale) | Carlo (coordinatore, Claude Opus 5.5) |

Legenda come nella nota 1.

## 1. Modelli di visione locali (schermo, immagini, documenti)

- Sotto i 35B dominano due famiglie: Qwen3-VL e Gemma 3; Qwen3-VL-8B fa 96,1 su DocVQA e Qwen3-VL-4B 95,3, sopra ogni
  Gemma 3 compreso il 27B [verificato, guida secondaria]. Gemma 3 4B ha il miglior supporto nei motori ed è il ripiego per
  4 GB di VRAM [verificato].
- Gemma 4 (26B A4B, 31B, aprile 2026, Apache-2.0) esiste ma senza confronti trovati [verificato].
- OCR dedicato: PaddleOCR-VL è un motore OCR per testo, tabelle, formule e grafici, «assurdamente buono per la taglia»
  [verificato]; MiniCPM-V 4.5 citato come leader dell'OCR di documenti in un'altra guida [verificato].
- Licenze: Qwen3-VL Apache-2.0 [dalla memoria].
- Prima dei pixel: UI Automation dà il testo strutturato delle finestre senza catture (RFC-021 §4, TASK-025 fatto) e costa
  zero modelli (R7, «bot prima dell'AI»).
- Il progetto ha già lo strumento MCP `local_vision` (local-llm) per provare i modelli di visione locali.

## 2. Legge (non è parere legale)

- **AI Act art. 50**, in vigore dal **2 agosto 2026** [verificato]: chi fornisce sistemi che generano audio deve renderlo
  riconoscibile in modo leggibile da macchina (filigrana, metadati); chi usa un audio sintetico che è un deepfake deve
  dirlo in modo percepibile; linee guida finali della Commissione del 20 luglio 2026 e codice di buone pratiche
  volontario [verificato, fonti di studi legali]. Una transizione fino al 2 dicembre 2026 per i sistemi già sul mercato è
  riportata da una sola fonte [verificato, da confermare].
- Art. 50(1) [dalla memoria]: chi parla con un sistema AI deve saperlo, salvo che sia ovvio → conta quando Carlo parla con
  **terzi** (il suo telefono e la sua SIM, fascicolo §5, 2026-11-02).
- **AI Act art. 5(1)(f)** vieta il riconoscimento delle emozioni sul lavoro e a scuola; la spec Fiducia ha già scelto
  «nessun riconoscimento delle emozioni» e «nessuna deduzione di temi sensibili da voce o volto» (Fiducia §6).
- **GDPR**: l'uso puramente personale o domestico è fuori ambito (art. 2(2)(c)) [dalla memoria]; i dati biometrici per
  identificare una persona sono categoria particolare (art. 9) [dalla memoria] → un'impronta della voce dell'owner resta nel
  caveau come dato sensibile (regola dell'owner del 2026-11-02 sui dati sensibili).
- **Telecamere e audio ambientale**: decisione MU B11 «restano spenti» (Ryneš; art. 615-bis c.p. da confermare con un
  legale).
- **Codice della strada art. 173** [dalla memoria]: alla guida il telefono si usa solo a mani libere o con auricolare →
  la voce è il modo **legale** con cui l'owner, autista, parla con Carlo mentre guida.

## 3. Dispositivi e piattaforma

- Windows: API vocali di sistema (`Windows.Media.SpeechRecognition`, SAPI) come ripiego; ONNX Runtime con DirectML per GPU
  di qualunque marca [dalla memoria]; AEC di sistema in modalità comunicazioni (nota 2 §4).
- Android: sherpa-onnx con API Kotlin per ASR, TTS, VAD, parola di attivazione e verifica del parlante, tutto sul
  telefono [verificato]; Pocket TTS italiano di Arm per il telefono [verificato].
- Audio del telefono verso il PC: passa dal canale già abbinato dell'app companion (VERIF: il telefono è una prova
  d'identità), mai da un servizio esterno.

## Fonti
- https://tinyweights.dev/posts/best-local-vision-language-models-2026/
- https://insiderllm.com/guides/vision-models-locally/
- https://www.promptquorum.com/power-local-llm/local-vision-models-llava-ollama-2026
- https://blog.roboflow.com/local-vision-language-models/
- https://playground.roboflow.com/models/compare/gemma-4-26b-a4b-vs-qwen3-vl-30b-a3b-instruct
- https://artificialintelligenceact.eu/transparency-rules-article-50/
- https://www.cooley.com/news/insight/2026/2026-08-03-eu-ai-act-transparency-obligations-take-effect-2-august-2026
- https://labs.cloudsecurityalliance.org/research/csa-research-note-eu-ai-act-article-50-transparency-20260729/
- https://datamatters.sidley.com/2026/06/24/eu-ai-act-transparency-obligations-preparing-for-compliance-by-2-august-2026/
- https://k2-fsa.github.io/sherpa/onnx/csharp-api/index.html
- https://huggingface.co/Arm/pocket-tts-it-mix-precision
