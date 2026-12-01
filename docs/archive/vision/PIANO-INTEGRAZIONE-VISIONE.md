> Superseded: plan of 2026-10-15, phase status now in docs/ROADMAP.json; current rules: docs/ROADMAP.json
# Piano integrazione Visione e Requisiti v1.0

Approvato dal proprietario il 2026-10-15 (ordine proposto). Fonte: `docs/vision/RyzhukAssistant_Visione_e_Requisiti_v1.0.docx` (testo: `VISIONE-E-REQUISITI-v1.0.txt`). Integra, non sostituisce, `07_RYZHUK_ASSISTANT_SPEC.md` e `docs/vision/PIANO-FASI-SUCCESSIVE.md`. ID roadmap: V1..V9 = TASK-040..048; fix race worker = TASK-034.

Base: analisi codice 15/10 (missioni, budget per missione, ripresa, policy/autonomia, GitHub/RyzhukOS/MCP/broker, memoria esistono).
Ogni voce = 2-4 slice piccole, ognuna con test + revisione indipendente + gate.

## Prima (in corso, già approvato)
- Pacchetto A (velocità sviluppo) · D1 Salute · fix bug "riavvio" nel worker · 032 backup cifrato + safe mode (serve prima di dati economici)

## Nuove fasi (ordine proposto)
V1 Chat unica italiana — POST /chat + pagina "Chat": un solo interlocutore; capisce se è domanda, ordine o obiettivo; crea missione/lavoro di codice o risponde; usa modello locale (Ollama) o Ryzhuk OS. Tuoi ordini eseguiti nel perimetro, sue iniziative con conferma. Spiegazioni semplici nel pannello.
V2 Obiettivi e piani — obiettivo con metrica, valore target, avanzamento %, criteri; sotto-obiettivi; attività con dipendenze/scadenze/prossima azione; collegati a missioni e lavori esistenti; pagina "Obiettivi" + "Piano".
V3 Budget e contabilità — capitale (100 € iniziali da confermare), spese una tantum/ricorrenti, ricavi incassati vs fatturato, accantonamento; limiti per operazione/giorno/progetto con blocco o conferma; obiettivo Mac Studio con distanza dal traguardo; pagina "Budget". Pagamenti autonomi solo se e nei limiti che il titolare consente (V5).
V4 Memoria di lavoro — registro decisioni (motivi, alternative), riepiloghi sessione + punto di ripresa, preferenze apprese ispezionabili/correggibili/cancellabili (preferenza vs regola vs ipotesi).
V5 Livelli di autonomia 1-4 — mappati sulle modalità esistenti + nuovo livello "ricorrente con limiti" (budget, scadenza, condizioni di arresto); cronologia autorizzazioni; pagina "Permessi".
V6 Ricerca web — ex 026/027 (fonti, scaricamento, protezione SSRF) + analisi opportunità e confronto idee.
V7 Orchestratore + registro unificato — delega a Claude Code / modelli / Ryzhuk OS; ogni messaggio tra agenti con mittente, destinatario, progetto, attività, certezza; limiti di visibilità dichiarati.
V8 Ciclo commerciale — offerta minima, materiali demo, elenco potenziali clienti, bozze messaggi (invio solo con tua approvazione), metriche contatti→conversioni→ricavi.
V9 Profilo/personalità — proposta iniziale, sempre modificabile, mai sopra le tue regole.

## Integrazioni con piano attuale
- D2 tray, D3 "Da decidere", D4 briefing, D5 pagine → assorbiti in V1/V2/V5 (niente doppio lavoro).
- Pacchetto E (follow-up) → a pezzi dentro le slice che toccano gli stessi file.
- Voce/percezione (023-025) → dopo V5. 033 installer → quando torni (tuo).
- Fase G (ottimizzazione) → già parziale (030 costi, 021 modelli), completata dopo V7.

## Tempi realistici
V1-V3: ~2-3 giorni · V4-V6: ~2-3 giorni · V7-V9: ~3 giorni. Totale indicativo 7-9 giorni di lavoro continuo, qualità piena.

## Aggiunta 15/10/2026 — Obiettivo con budget (es. Mac Studio) e limiti del titolare
Richieste del titolare, da integrare nelle voci indicate:
- **Obiettivo + budget** (V2, V3): il titolare assegna un obiettivo (es. Mac Studio) e un budget; l'assistente pianifica come generare il denaro con metodi propri.
- **Sotto-obiettivi automatici** (V2): se l'obiettivo non è raggiungibile subito, l'assistente si fissa traguardi intermedi misurabili e li mostra nella pagina "Obiettivi".
- **Strumenti** (V6): usa ciò che ha; se manca qualcosa lo cerca online, preferendo soluzioni gratuite o open source. Acquisto o iscrizione secondo i limiti del titolare.
- **Richieste al titolare** (V3, V5): denaro o interventi umani vengono richiesti esplicitamente con motivo, costo e beneficio atteso.
- **Modalità budget zero** (V3, V8): se il titolare rifiuta la spesa, l'assistente cerca un percorso alternativo senza spesa e lo registra.
- **Azioni a nome del titolare** (V5): ogni operazione online avviene a nome del titolare, quindi i limiti li decide solo lui. Sono configurabili per tipo di azione (spesa, contatto, pubblicazione, iscrizione, impegno) con soglia, frequenza e "chiedi sempre / consentito nel limite / consentito senza conferma / vietato" (anche illimitato, se il titolare lo sceglie). Nessun blocco tecnico aggiunto oltre a quelli scelti dal titolare; l'assistente non può modificarli; ogni azione finisce nel registro.
- **Modelli locali** (V1, V7): i modelli locali (Ollama) sono utilizzabili per qualsiasi attività dell'assistente, senza filtri o conferme aggiuntive; la scelta del modello è del router/titolare.
- Nessun ricavo garantito; risultati misurati sul denaro realmente incassato.

## Componenti adottati dalla ricerca (15/10/2026, approvato dal titolare)
Fonte: `docs/vision/research/`. Già presenti nel progetto: Microsoft.Extensions.AI 10.10, Microsoft Agent Framework (Microsoft.Agents.AI 1.22), ModelContextProtocol 2.2 (versioni più recenti di quelle citate dalla ricerca).
- V1 Chat: `IChatClient` unico per tutti i modelli; aggiunta OllamaSharp (MIT) come client Ollama; router modelli scelto dal benchmark locale (`C:\Users\volob\.claude\tools\model-bench\RESULTS.md`).
- Benchmark locale 15/10/2026 (RTX 5060 8 GB, italiano, 30 item x2): default chat+tool **qwen3.5:4b** (10/10/10, 0,48 s, 75 tok/s, 100% GPU); fallback qwen3:8b poi ryz-long; ryz-triage solo classificazione/digest (tool 3/10); gemma4:12b e qwen3:14b non interattivi (offload CPU, 2,7-3,4 s). Set saturato: servono casi multi-turno più difficili (eval F9) prima della scelta definitiva. Ollama: KEEP_ALIVE=-1, FLASH_ATTENTION=1, KV q8_0 (F1).
- V2 Obiettivi/piani: grafo obiettivi→sotto-obiettivi→attività in tabelle proprie (SQLite); piani generati dal modello validati con JSON Schema (JsonSchema.Net già presente), eseguiti con i workflow di Agent Framework (pattern plan-and-execute).
- V3 Budget: registro contabile proprio, append-only su SQLite, con prenotazione/conferma e limiti per operazione/giorno/progetto (idee da NetLedger/Kolo.Ledger, nessuna dipendenza).
- V4 Memoria: archivio proprio (decisioni, riepiloghi, preferenze) + embedding locali (qwen3-embedding già installato), agganciato via context provider di Agent Framework; mem0/Letta solo come modello di riferimento; Kernel Memory escluso (archiviato).
- V5 Autonomia/permessi: punti di approvazione (human-in-the-loop) e checkpoint dei workflow di Agent Framework, governati dai limiti impostati dal titolare.
- V6 Ricerca web: Playwright MCP (@playwright/mcp, Apache-2.0) tramite il client MCP esistente, nel contenitore Docker; Microsoft.Playwright come alternativa. SearxNG (AGPL) solo come servizio separato, se servirà.
- V7 Orchestratore: orchestrazioni handoff/sequenziali di Agent Framework; registro unificato dei messaggi tra agenti.
- V8 Ciclo commerciale: idee di ciclo da Auto-Company (MIT), nessun codice copiato senza verifica licenza.
- Esclusi: Semantic Kernel (in manutenzione), Temporal/Durable Task (troppo pesanti), codice AutoGPT (licenza Polyform). Elsa 3 solo se serviranno timer/flussi visuali.

## Metodi di sviluppo adottati
- Pipeline su 2 worktree (task N+1 durante gate/revisione di N) — attivo, regola in `.claude/skills/ryzhuk-task/SKILL.md`.
- Brief con test nominati per ogni criterio + checklist del revisore; revisione di sicurezza attivata per percorsi — attivo.
- Pacchetto A2 (dopo TASK-034): profilo e correzione dei test più lenti; stage di gate mirato sull'area toccata; valutazione dotnet-tia in modalità ombra; hook di controllo a fine lavoro; plugin C# per Claude Code se disponibile.
- Valutazione xUnit v3 + Microsoft.Testing.Platform solo se, dopo A2, il gate resta il collo di bottiglia.
