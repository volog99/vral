# Regole di comunicazione Coordinatore <-> agenti <-> owner

Bozza del 2026-10-26, versione 2 (allargata: non solo formato e lingua, ma tutto il ciclo della comunicazione).
Non ancora adottata: si applica ai template solo dopo conferma dell'owner.
Le fonti sono quasi tutte di pratica (blog, glossari, documentazione di vendor), pochi studi. Il livello di prova e' indicato per ogni regola: **forte** = studio o dati, **medio** = piu' fonti concordi, **debole** = una fonte o aneddoto.
Colonna "Da noi": **gia'** = lo facciamo, **parz.** = in parte, **no** = manca.

## 1. Formato e vocabolario

| # | Regola | Beneficio | Prova | Da noi | Fonte |
|---|---|---|---|---|---|
| 1 | Vocabolario chiuso per i verdetti: `APPROVE`, `FIX`, `BLOCK`, con severita' `high\|medium\|low`. Vietato "APPROVE WITH FIXES". | Un solo significato: chiude o non chiude. Un bot lo legge senza modello. | (originale) | parz. | - |
| 2 | Rapporto a righe `chiave: valore` (`verdict:`, `finding:`, `criterio N: MET\|UNVERIFIED + test`, `non verificato:`). | Si legge senza interpretare, si estrae con una regex, i rapporti si confrontano. | (originale) | parz. | - |
| 3 | Ogni riferimento e' `file:riga` o un ID di task, mai una descrizione ("il file di prima"). | Nessuna ambiguita', una sola lettura mirata. | (originale) | parz. | - |
| 4 | Campo obbligatorio `non verificato:`. | "Non controllato" non viene scambiato per "passato". | (originale) | no | - |
| 5 | Per i bot: JSON o righe `chiave=valore`, senza prosa. | Zero token in interpretazione, nessun errore di parsing. | (originale) | gia' | - |
| 6 | Messaggi tipizzati: ogni agente dichiara i tipi che accetta e produce (richiesta, risposta, rifiuto, report), come le "performative" FIPA-ACL. | Scambi prevedibili e verificabili. | medio | parz. | [survey](https://arxiv.org/pdf/2401.03428) |
| 7 | Un solo significato per messaggio, campi espliciti, ID di sessione/task/thread in ogni messaggio. | Nessuna domanda di chiarimento, traccia ricostruibile. | medio | gia' | [apxml](https://apxml.com/courses/multi-agent-llm-systems-design-implementation/chapter-3-agent-communication-coordination/structuring-agent-communications) |
| 8 | Schema piccolo e piatto, enum per le opzioni note, un campo "non so / non posso rispettare lo schema". La struttura garantisce la sintassi, non la verita': servono ancora validazione di dominio e retry. | Output affidabile. Il costo in token dello schema di solito e' modesto, ma le fonti si contraddicono sulla verbosita'. | medio | parz. | [Vonage](https://developer.vonage.com/en/blog/the-hidden-token-tax-on-json-schemas), [Modular](https://handbook.modular.com/model-interaction/structured-outputs/), [TaskGen](https://arxiv.org/pdf/2407.15734) |
| 9 | Etichetta di severita' su ogni commento di review, con "blocking" esplicito: `issue (blocking)`, `suggestion (non-blocking)`, `question`, `nit`. I nit non bloccano mai il merge. | Si distingue cio' che blocca da cio' che e' preferenza; i nit non soffocano la review della logica. | medio | parz. | [Conventional Comments](https://graphite.dev/guides/conventional-comments), [Graphite](https://graphite.com/guides/code-review-comment-types) |
| 10 | Intestazione fissa tipo SBAR per le consegne: `stato`, `base`, `esito`, `prossimo passo`. | In sanita' i passaggi strutturati sono associati a meno errori. La cifra "80% degli errori gravi" ha una fonte primaria debole: non citarla. | medio | parz. | [revisione SBAR 2025](https://www.citedrive.com/en/discovery/shift-transition-communication-among-nurses-a-systematic-review-of-scpisbarscp-and-scpsbarscp-based-structured-handover-tools/), [SAEM](https://www.saem.org/cdem/education/online-education/m3-curriculum/communication/effective-and-safe-patient-hand-offs) |
| 11 | Lingua: inglese tra agenti (brief, prompt, identificatori), italiano con l'owner. | Meno token e meno ambiguita' sui modelli. | debole (nostra prassi, non verificata dalla ricerca) | gia' | - |

## 2. Brief e delega

| # | Regola | Beneficio | Prova | Da noi | Fonte |
|---|---|---|---|---|---|
| 12 | Brief autosufficiente: obiettivo, contesto minimo, vincoli, input (percorsi), criteri di successo, formato di consegna. Il subagente non eredita la tua conversazione. | Chi riceve puo' verificare da solo il proprio lavoro. | medio | gia' | [tessl](https://tessl.io/registry/skills/github/aiming-lab/MetaClaw/agent-task-handoff), [aitraining2u](https://www.aitraining2u.com/ccar-f/exercises/scope-a-subagents-context-and-tools-deliberately.html) |
| 13 | Ne' troppo vago ne' con tutto il piano incollato: dai solo il contesto che serve al sotto-task. | Meno rumore e meno token, meno lavoro fuori bersaglio. | medio | gia' | stesse |
| 14 | Nel brief: obiettivo, formato dell'output, strumenti consigliati, confini precisi. Calibra lo sforzo sulla difficolta' (un task semplice non merita 10 agenti). | Meno lavoro duplicato. Nel sistema di Anthropic, lead Opus + subagenti Sonnet ha battuto il singolo agente di oltre il 90% sulla ricerca, a circa 15 volte i token di una chat; vale per task parallelizzabili, meno per codice molto interdipendente. | medio (letto solo via riassunti) | parz. | [Anthropic Engineering](https://www.anthropic.com/engineering/multi-agent-research-system) |
| 15 | Strumenti minimi: sola lettura a chi legge e rivede, scrittura solo a chi implementa. | Meno rischio, meno errori. | debole | gia' | [aitraining2u](https://www.aitraining2u.com/ccar-f/exercises/scope-a-subagents-context-and-tools-deliberately.html) |
| 16 | Il subagente restituisce un riassunto strutturato, non il transcript. | Il contesto del coordinatore resta pulito. | medio | gia' (max 15 righe) | stessa |

## 3. Contesto, memoria, stato condiviso

| # | Regola | Beneficio | Prova | Da noi | Fonte |
|---|---|---|---|---|---|
| 17 | Passa a ogni ruolo solo l'informazione che gli serve, e fatti restituire un report completo, non una chat libera. | Il testo libero perde o deforma i dettagli iniziali dopo molti passaggi. | medio | gia' | [TradingAgents](https://arxiv.org/pdf/2412.20138) |
| 18 | Quattro mosse per il contesto: scrivere fuori dalla finestra (file di note, `STATO.json`), selezionare, comprimere, isolare. | La sessione sopravvive a compattazioni e riavvii senza perdere decisioni. | medio | gia' (STATO.json, handoff, memoria) | [tianpan](https://tianpan.co/blog/2026/02/28/four-strategies-agent-context-engineering), [mer.vin](https://mer.vin/2026/06/context-engineering-for-ai-agents-write-select-compress-isolate/) |
| 19 | Output grandi su disco, in contesto solo percorso e anteprima. | Contesto leggero; un framework salva gli output sopra 20.000 token. | medio | gia' (log di verify) | [agentic-ai docs](https://agentic-ai.readthedocs.io/en/latest/ContextEngineering/strategies/) |
| 20 | Compattazione che conserva decisioni, errori e stato, con la provenienza; mai buttare dati verificati. | Si evita di perdere fatti verificati nel passaggio. | medio | gia' (istruzioni di compattazione) | [tianpan](https://tianpan.co/blog/2026-02-26-context-engineering-memory-compaction-tool-clearing) |
| 21 | Gli agenti non condividono la memoria: si scambiano output minimi e strutturati. Eccezione deliberata e circoscritta per lavori molto accoppiati (es. debug). | Meno contaminazione di contesto. Le fonti non sono d'accordo su questo punto. | debole | gia' | stessa famiglia di fonti |

## 4. Ruoli, flusso, tassonomia dei guasti

Il lavoro piu' solido trovato: Cemri et al., 1600+ tracce su 7 framework, 14 modi di fallimento in 3 categorie. La conclusione: i guasti nascono soprattutto da progettazione del sistema e disallineamento tra agenti, non solo dal limite del modello. Ho letto i primi 100.000 caratteri della versione 3 del paper, non il resto.
Fonte: [Why Do Multi-Agent LLM Systems Fail?](https://arxiv.org/html/2503.13657v3). Prova: **forte**.

| # | Regola (contromisura al guasto) | Beneficio | Da noi |
|---|---|---|---|
| 22 | Ruolo scritto e rispettato (contro "disobey role specification"). Un agente non fa il lavoro di un altro. | Meno sconfinamenti. | gia' (agenti in `.claude/agents/`) |
| 23 | Condizioni di terminazione esplicite: tetti di turni, "Stop:" nel brief (contro "unaware of termination" e "premature termination"). | Niente cicli infiniti e niente chiusure troppo presto. | gia' |
| 24 | Un task, un owner; nessun passo ripetuto: stato in `STATO.json` (contro "step repetition", "conversation reset"). | Nessun lavoro rifatto. | gia' |
| 25 | Chiedere chiarimenti quando manca un dato invece di procedere su ipotesi (contro "fail to ask for clarification"). | Si evita lavoro costruito su un'ipotesi sbagliata. | parz. |
| 26 | Condividere cio' che serve agli altri (contro "information withholding") e rispondere agli input altrui (contro "ignored input"). Per noi: il rapporto elenca i finding aperti e le decisioni. | I revisori e il coordinatore vedono gli stessi fatti. | parz. |
| 27 | Il ragionamento dichiarato deve combaciare con l'azione (contro "reasoning-action mismatch"). Il rapporto cita il comando eseguito e l'ultima riga di risultato. | Si scoprono le dichiarazioni senza riscontro. | gia' (rapporti con comandi e exit code) |
| 28 | Il disegno del flusso conta piu' del prompt: un cambio di workflow (decisione finale a un ruolo) ha dato +9,4% e un controllo dell'obiettivo finale +15,6% nel caso ChatDev; i ritocchi ai prompt erano incostanti. | Meglio cambiare struttura che aggiungere frasi al prompt. | medio |

## 5. Verifica e review

| # | Regola | Beneficio | Prova | Da noi | Fonte |
|---|---|---|---|---|---|
| 29 | Chi scrive non approva da solo (DEC-005). Il revisore e' indipendente, meglio se di un'altra famiglia di modelli. | I modelli tendono a dare punteggi piu' alti al testo che trovano prevedibile e al proprio. Un giudice di un'altra famiglia e' una mitigazione comune. | forte (bias di auto-preferenza) ma l'effetto varia col task | gia' | [NeurIPS 2024](https://neurips.cc/virtual/2024/106181), [LLM-as-judge bias](https://www.promptlayer.com/glossary/llm-as-judge-bias) |
| 30 | Dove si puo', la verifica e' un controllo deterministico (test, gate, lint), non un parere. | Un controllo verificabile decide la correttezza senza bias; un preprint 2026 trova l'auto-preferenza debole quando c'e' un checker. | debole (preprint, solo abstract) | gia' | [Emergent Mind](https://www.emergentmind.com/papers/2606.20093) |
| 31 | Verifica a piu' livelli, non solo test superficiali: controlla contro fonti esterne e durante la generazione. | Contro "no/incomplete/incorrect verification". | forte | parz. | [MAST](https://arxiv.org/html/2503.13657v3) |
| 32 | I passaggi (handoff) sono il punto dove si perde il contesto: un passaggio sbagliato produce una risposta plausibile ma errata, non un'eccezione. Controlla l'output dei passaggi, non solo il tasso di errore. | Si scoprono i guasti semantici che i monitor classici non vedono. | medio | parz. | [Redis](https://redis.io/blog/multi-agent-observability-why-one-trace-is-not-enough/) |
| 33 | Il passaggio non deve troncare o comprimere dati gia' verificati. | Non si perde il lavoro gia' controllato. | debole | parz. | stessa |

## 6. Domande, escalation e aggiornamenti verso l'owner

| # | Regola | Beneficio | Prova | Da noi | Fonte |
|---|---|---|---|---|---|
| 34 | Una domanda alla volta, solo su cio' che serve al passo successivo, con un campo preciso (non "dammi piu' contesto"). Se esiste un default ragionevole: scegli, annota l'ipotesi, vai avanti. | Meno interruzioni all'owner. | medio | gia' | [Microsoft Fluent](https://fluent2.microsoft.design/content-engineering/design-interaction-behavior), [StackAI](https://docs.stackai.com/workflow-builder/core-nodes/stackai/human-in-the-loop) |
| 35 | Classifica le azioni in anticipo: automatiche, con checkpoint, sempre con firma umana. Escala quando la sicurezza e' bassa rispetto all'impatto, per dati contraddittori, regole incerte o azioni irreversibili. | Si chiede all'owner solo quando serve. | medio | gia' (lista "Mai", PROCESSO §10) | [HackerNoon](https://hackernoon.com/how-an-ai-agent-development-company-designs-agents-that-know-when-to-ask-for-human-help), [Geosurge](https://www.geosurge.ai/corpus/gen-4146/agent-assisted-automation/human-in-the-loop-escalation-patterns-for-agent-assisted-automation.html) |
| 36 | Una o due prove di chiarimento prima di passare la mano. Escalare tardi spreca tentativi, escalare presto disturba. Il "1-2" e' una regola pratica, non un dato. | Equilibrio tra autonomia e disturbo. | debole | parz. | HackerNoon |
| 37 | Aggiornamenti di avanzamento solo per lavori lunghi o a piu' passi; conferma l'azione prima di iniziare; chiudi con un solo prossimo passo. | Messaggi brevi e utili. | medio | gia' | Microsoft Fluent |
| 38 | Chi attende un umano deve mettersi in pausa salvando lo stato, con timeout e ripiego (riprovare, azione sicura di default, escalare ad altri). | Niente blocchi eterni. | medio | parz. | [apxml HITL](https://www.apxml.com/courses/building-advanced-llm-agent-tools/chapter-5-advanced-tool-functionality/human-in-the-loop-tools) |
| 39 | Stati di un task nel protocollo A2A: `submitted -> working -> completed / failed / canceled / rejected`, con `input_required` (e `auth_required`) che torna a `working` dopo la risposta. Le fonti elencano da 8 a 9 stati e ortografie diverse: controlla la specifica ufficiale. | Un vocabolario di stato standard e un posto chiaro per "mi serve una decisione". | medio | parz. (STATO.json ha `in_coda`, `lanciata`, `gate`, `unita`...) | [Gravitee](https://www.gravitee.io/corpus/gen-1947/technical-writing/a2a-protocol-reference.html), [discuss.google.dev](https://discuss.google.dev/t/understanding-a2a-the-protocol-for-agent-collaboration/189103) |

## 7. Errori, ritentativi, sovraccarico

| # | Regola | Beneficio | Prova | Da noi | Fonte |
|---|---|---|---|---|---|
| 40 | Conferma di ricezione, timeout e retry limitati; limita la frequenza contro il sovraccarico. | Si evitano messaggi persi, deadlock e picchi. | medio | gia' (ACK cloud, tetto 2 giri) | [chipp.ai](https://chipp.ai/ai/glossary/agent-to-agent-communication) |
| 41 | Prima la causa, poi la correzione: niente retry, sleep o timeout piu' lunghi senza una prova (log, percorso di codice). | Un errore di timing spesso nasconde una race del prodotto. | (nostra regola) | gia' | - |
| 42 | Dopo 2 fallimenti identici si ferma e si riporta. | Niente spreco di token in cicli. | (nostra regola) | gia' | - |

## 8. Tracciabilita' e osservabilita'

| # | Regola | Beneficio | Prova | Da noi | Fonte |
|---|---|---|---|---|---|
| 43 | Un ID di correlazione creato all'ingresso e passato a ogni agente (UUID di workflow) in ogni messaggio, chiamata ed evento, anche nei passaggi asincroni. | Si ricostruisce la catena da qualsiasi punto, niente tracce scollegate. | medio | gia' (ID task, correlation `opp-analysis:`) | [AWS Well-Architected](https://docs.aws.amazon.com/wellarchitected/latest/agentic-ai-lens/agentsec05-bp02.md), [Gravitee](https://gravitee.io/corpus/gen-1399/the-road-and-the-radio/correlation-ids-and-end-to-end-request-tracing-across-ai-agents-mcp-servers-and-llm-gateways.html) |
| 44 | Nei metadati di delega: chi ha delegato, chi ha eseguito, quale skill, quale decisione di autorizzazione. | Catena di custodia: chi ha iniziato, chi ha eseguito, quale regola ha permesso. | debole | parz. (audit del prodotto) | [Gravitee](https://gravitee.io/corpus/gen-2229/ai-observability/agent-to-agent-tracing.html) |
| 45 | Registra tutto il traffico tra agenti. | Tracciabilita' e diagnosi. | medio | gia' (ledger, eventi) | chipp.ai |

## 9. Protocolli e interoperabilita'

| # | Regola | Beneficio | Prova | Da noi | Fonte |
|---|---|---|---|---|---|
| 46 | Due livelli distinti: MCP collega un agente ai suoi strumenti (verticale), A2A collega agenti tra loro (orizzontale). Non usarne uno al posto dell'altro. | Confini chiari, componenti sostituibili. | medio (blog di confronto; date discordanti, verifica sulle specifiche) | parz. (MCP si, A2A no) | [Redis](https://redis.io/blog/mcp-vs-a2a-which-protocol-do-you-need/), [mcpservers](https://blog.mcpservers.org/posts/a2a-vs-mcp) |
| 47 | Una "scheda agente" (Agent Card) per ogni ruolo: cosa fa, quali skill, quale endpoint. Il coordinatore sceglie a chi delegare leggendola. | Delega informata e documentata. | debole | parz. (descrizioni degli agenti) | [mindstudio](https://www.mindstudio.ai/blog/what-is-a2a-agent-to-agent-protocol) |
| 48 | Gli esiti di un task sono "artifact" immutabili. | I risultati non cambiano dopo la consegna. | debole | gia' (rapporti e commit) | Gravitee |

## 10. Apprendimento e memoria dell'organizzazione

| # | Regola | Beneficio | Prova | Da noi | Fonte |
|---|---|---|---|---|---|
| 49 | Postmortem senza colpa: documento scritto, cause di sistema (non persone), ogni azione con un solo responsabile, scadenza e definizione di "fatto". | Se si punisce, la gente smette di segnalare e gli incidenti aumentano. | medio | parz. (LEZIONI.md) | [Rootly](https://rootly.com/incident-postmortems/blameless.md), [Ashby](https://www.ashbyhq.com/blog/engineering/async-remote-postmortems) |
| 50 | Un incidente chiuso produce una riga di lezione e, se si ripete, una regola nella lista dei finding ricorrenti. | I guasti non si ripetono. | (nostra regola) | gia' | - |
| 51 | Registro delle decisioni (ADR): titolo, stato, contesto, decisione, conseguenze. Solo per scelte costose o rischiose da invertire. Gli ADR accettati non si modificano: si sostituiscono con un nuovo record. | Conserva il perche' delle scelte, accelera l'ingresso di nuovi agenti, evita di rifare la stessa discussione. Costo: va tenuto allineato al codice. | medio | gia' (CHANGELOG-DECISIONS.md, DEC-nnn) | [Nygard via carloscuesta](https://carloscuesta.me/blog/writing-architecture-decision-records), [Creately](https://creately.com/creately-system-design/architecture-decision-records-adrs-templates-review/) |

## 11. Costo e velocita'

| # | Regola | Beneficio | Prova | Da noi |
|---|---|---|---|---|
| 52 | Rapporti brevi con tetto di righe (15) e campi fissi. | Meno token ogni turno; i messaggi liberi gonfiano l'uso ([Emergent Mind](https://www.emergentmind.com/papers/2606.05304)). | medio | gia' |
| 53 | Niente AI per cio' che si automatizza: bot, script e watcher, senza polling con modello. | Zero token e zero latenza. | (nostra regola) | gia' |
| 54 | Il multi-agente costa circa 15 volte una chat: usalo dove il lavoro si parallelizza e il valore lo giustifica. | Si evita di spendere token in lavori sequenziali o interdipendenti. | medio ([Anthropic](https://www.anthropic.com/engineering/multi-agent-research-system)) | gia' (tetto cloud 6) |

## 12. Cosa consigliano Anthropic, Cognition, Cursor, OpenAI e la community

Fonti primarie lette per intero: [Best practices for Claude Code](https://code.claude.com/docs/en/best-practices) e [Claude Code power user tips](https://support.claude.com/en/articles/14554000-claude-code-power-user-tips) (Anthropic), [Multi-Agents: What's Actually Working](https://cognition.com/blog/multi-agents-working) (Cognition, aprile 2026). Il resto e' di seconda mano (blog, riassunti, guide di community) e lo segnalo.

### 12.1 Anthropic (documentazione ufficiale)

| # | Regola | Beneficio (motivo dichiarato) | Da noi |
|---|---|---|---|
| 55 | Il contesto e' la risorsa piu' scarsa: le prestazioni calano quando si riempie. Quasi tutte le altre regole discendono da qui. | Meno dimenticanze e meno errori. | gia' |
| 56 | Dai all'agente un controllo che puo' eseguire (test, build, linter, screenshot): senza, "sembra finito" e' l'unico segnale e l'owner diventa il ciclo di verifica. | La differenza tra una sessione che guardi e una da cui puoi andare via. | gia' (gate) |
| 57 | Il rapporto mostra prove (output dei test, comando eseguito e risultato), non affermazioni. | Rivedere la prova costa meno che rifare la verifica, anche per sessioni non osservate. | gia' (comandi + exit code) |
| 58 | Livelli di verifica: nel prompt, come condizione di sessione (`/goal`), come gate deterministico (hook Stop), come secondo parere (subagente che prova a confutare). | Chi lavora non e' chi giudica. | gia' (hook, gate, review DEC-005) |
| 59 | Esplora, poi pianifica, poi codifica, poi commit. Salta il piano se il diff si descrive in una frase. | Evita di risolvere il problema sbagliato; il piano costa, quindi non sempre. | gia' |
| 60 | Prompt specifici: indica file, scenario, vincoli, pattern esistenti da seguire; per un bug descrivi sintomo, posizione probabile e cosa significa "risolto". | Meno correzioni. | gia' (brief) |
| 61 | CLAUDE.md corto: per ogni riga chiediti "se la tolgo, l'agente sbaglia?". Se no, tagliala. Un file troppo lungo fa ignorare le regole. Regole che devono valere sempre vanno negli hook, non nel testo. L'enfasi (`IMPORTANT`) solo su una riga che viene saltata. | Le istruzioni importanti non si perdono nel rumore. | gia' (CLAUDE.md corto, hook) |
| 62 | Tratta CLAUDE.md come codice: rivedilo quando qualcosa va storto, potalo, verifica che il comportamento cambi davvero. Aggiungi ogni errore ricorrente. | Il file compone valore nel tempo. | parz. |
| 63 | Cosa NON mettere nel CLAUDE.md: cio' che si legge nel codice, convenzioni standard, API dettagliate, informazioni che cambiano spesso, descrizioni file per file. Il sapere "a volte utile" va in skill caricate a richiesta. | Meno token ogni sessione. | gia' (skill, rules) |
| 64 | Hook per cio' che deve accadere sempre: format dopo ogni edit, gate Stop, log dei comandi, PostCompact per reiniettare le regole critiche. | Determinismo invece di consiglio. | gia' |
| 65 | Dopo due correzioni fallite sullo stesso punto: `/clear` e un prompt migliore che incorpora cio' che hai imparato. | Il contesto pieno di tentativi falliti peggiora il risultato. | parz. |
| 66 | Subagenti per l'investigazione: leggono molti file in un contesto separato e riportano un riassunto. | Il contesto principale resta pulito. | gia' (`esploratore`) |
| 67 | Revisione avversariale in un contesto fresco: il revisore vede il diff e i criteri, non il ragionamento che ha prodotto il codice. Ma chi e' incaricato di trovare lacune ne trova sempre: di' di segnalare solo cio' che tocca correttezza o requisiti, il resto e' opzionale. | Meno over-engineering e meno cicli di fix infiniti. | parz. (i nostri review spesso chiedono extra "minor") |
| 68 | Writer/Reviewer: una sessione scrive, un'altra rivede; oppure una scrive i test e un'altra il codice. | Un contesto fresco non e' influenzato dal codice appena scritto. | gia' |
| 69 | Un secondo agente rivede il piano "come uno staff engineer" prima del codice. Se il lavoro va fuori strada: ripianifica, non rattoppare. | Si prendono le lacune prima di scrivere codice. | no |
| 70 | Spec autosufficiente per le feature grandi: file e interfacce coinvolti, cosa e' fuori scopo, un passo finale end-to-end di verifica. Lascia che sia l'agente a intervistare te (strumento di domande) e poi scriva `SPEC.md`; esegui in una sessione nuova. | Il tempo speso a precisare la spec rende piu' del tempo passato a guardare l'implementazione. | parz. |
| 71 | Una worktree per task, 3-5 sessioni in parallelo, task che non scrivono sugli stessi file. Nomi chiari, notifiche attive. | Niente collisioni tra i diff. | gia' |
| 72 | Fan-out controllato: genera la lista, prova su 2-3 elementi, correggi il prompt, poi lancia su tutti; ogni worker restituisce `OK`/`FAIL`. | Si scoprono gli errori di prompt a basso costo. | gia' |
| 73 | Permessi: allowlist di comandi fidati e sandbox invece di cliccare "si" dieci volte; un classificatore (modalita' auto) rivede le azioni rischiose. | Dopo il decimo consenso si smette di leggere. | gia' (guard-git, classificatore) |
| 74 | Usa CLI note (`gh`, ecc.) invece di API grezze: sono il modo piu' economico in contesto. | Meno token. | gia' |
| 75 | Tieni una cartella di note aggiornata dopo ogni PR e referenziata dal CLAUDE.md; la memoria automatica resta separata dai file scritti a mano. | La storia del progetto sopravvive tra le sessioni. | gia' (`docs/AI-HANDOFF.md`, memoria) |
| 76 | Ricorda: sono punti di partenza, non leggi. A volte conviene lasciare accumulare contesto o saltare il piano. | Evita la rigidita'. | - |

Anti-pattern elencati da Anthropic: la sessione "lavello di cucina" (task non correlati nello stesso contesto), correggere all'infinito, CLAUDE.md sovraccarico, il divario "mi fido, poi verifico", l'esplorazione senza fine. Rimedi: `/clear` tra task, un prompt migliore dopo 2 correzioni, potare, sempre una verifica, esplorazioni circoscritte o in subagente.

### 12.2 Cognition (Devin): cosa funziona e cosa no con piu' agenti

| # | Regola | Beneficio | Da noi |
|---|---|---|---|
| 77 | Gli agenti che scrivono codice condividono contesto ampio (non solo messaggi): ogni azione porta decisioni implicite che gli altri devono conoscere. | Evita stile e interfacce in conflitto. | parz. (il fix parte da un branch, ma il brief non porta le decisioni) |
| 78 | Le scritture restano a filo singolo: piu' agenti aggiungono intelligenza (analisi, review), non azioni parallele sugli stessi file. Gli sciami di scrittori paralleli creano decisioni in conflitto. | Meno merge dolorosi. | gia' (una task per branch) |
| 79 | Il revisore parte senza il contesto del programmatore. Il programmatore filtra i finding in base alle istruzioni dell'owner, per evitare cicli e lavoro fuori scopo. | Il revisore ragiona sull'implementazione, non sulle assunzioni di chi l'ha scritta. | gia' |
| 80 | "Amico intelligente": un modello forte consultato per i casi difficili. Funziona se il modello principale e' abbastanza forte da capire quando chiedere; con uno debole e' un problema aperto. Passa una copia del contesto completo e domande aperte. | Aiuto mirato dove serve. | parz. (Opus coordina, Sonnet implementa) |
| 81 | Manager e figli: il manager divide, i figli eseguono, il manager sintetizza. Non essere troppo prescrittivo, non assumere che i figli condividano lo stato, i figli riportano le scoperte al manager. | Delega senza perdere le scoperte. | gia' |
| 82 | Le reti di agenti non strutturate che negoziano sono per lo piu' una distrazione. | Non costruirle. | gia' |

Fonte: [Cognition: Multi-Agents: What's Actually Working](https://cognition.com/blog/multi-agents-working), [Don't Build Multi-Agents](https://cognition.com/blog/dont-build-multi-agents) (letto solo via riassunti).

### 12.3 Cursor, OpenAI Codex e la community delle regole per agenti

| # | Regola | Beneficio | Prova | Da noi | Fonte |
|---|---|---|---|---|---|
| 83 | File di regole breve: comandi da eseguire, pattern da seguire, rimando a file di esempio canonici. | Un `AGENTS.md` corto produce risultati migliori di uno esaustivo. | medio | gia' | [Cursor](https://cursor.com/blog/agent-best-practices), [Atlan](https://docs.atlan.com/tags/coding-agents) |
| 84 | Un solo `AGENTS.md` condiviso per tutti gli strumenti; file specifici solo per gli extra di uno strumento. Copiare le stesse sezioni in piu' file porta a divergenza. | Una sola fonte di verita'. | medio | gia' (AGENTS.md autorevole, CLAUDE.md aggiunge solo Claude) | [Towards AI](https://pub.towardsai.net/your-ai-agent-rules-one-source-of-truth-for-cursor-claude-code-and-every-tool-youll-adopt-next-cd7f1353dbbc) |
| 85 | File annidati per cartella o pacchetto; il piu' specifico vince in caso di conflitto. | Regole locali senza gonfiare il file radice. | debole | gia' (`.claude/rules/`) | [Gaurav Tiwari](https://gauravtiwari.org/cursor-rules/) |
| 86 | Lascia che l'agente cerchi il contesto da solo invece di taggare decine di file. | Meno rumore. | debole | gia' | [heyuan110](https://www.heyuan110.com/posts/ai/2026-01-19-cursor-agent-best-practices/) |
| 87 | Tratta Codex come un collega da configurare nel tempo: `AGENTS.md` per le indicazioni durevoli. (Ho visto solo l'indice della pagina OpenAI.) | Miglioramento cumulativo. | debole | gia' | [OpenAI Codex](https://developers.openai.com/codex/learn/best-practices) |

### 12.4 Vibe coder e sviluppatori esperti

Le fonti sono secondarie: non ho trovato post originali di Karpathy o Simon Willison nei risultati. Il consenso e' coerente con Anthropic.

| # | Regola | Beneficio | Prova | Da noi | Fonte |
|---|---|---|---|---|---|
| 88 | Cambia ruolo: dall'autore all'orchestratore. L'umano possiede architettura e qualita', gli agenti l'implementazione ("direttore tecnico", non "DJ dei prompt"). | Qualita' sotto controllo. | medio | gia' | [Vaughan](https://codex.danielvaughan.com/2026/03/29/vibe-coding-vs-agentic-engineering/) |
| 89 | Vibe coding va bene per prototipi usa-e-getta e strumenti interni; in produzione senza design, review e test fallisce in modo prevedibile. | Si sceglie il livello di rigore giusto. | medio | gia' (gate, review) | stessa |
| 90 | Pianifica e fissa i confini prima di scrivere codice. | Meno rifacimenti. | medio | gia' | [Ellen](https://ellen1889.substack.com/p/how-to-vibe-code) |
| 91 | Piccoli batch, commit frequenti, modifiche differenziali (non riscrivere interi file), test scritti dall'agente, test di integrazione prima per guidarlo. | Rollback rapido quando l'agente devia. | medio | gia' | [DEV](https://dev.to/lazypro/master-vibe-coding-ai-powered-workflow-1jmf) |
| 92 | Interrompi presto quando devia ed esci dalle conversazioni circolari. | Meno costo sprecato. | debole | parz. | [Mastra workshop](https://mastra.ai/workshops/vibe-coding-tipstricks-on-how-to-make-moves-2025-04-24) |
| 93 | Rischio "debito cognitivo": costo accumulato di interazioni mal gestite e contesto perso. Si limita con registri, handoff e decisioni scritte. | Il progetto resta comprensibile. | debole | gia' (regole 18, 51) | Vaughan |

## Limiti della ricerca

- Quasi tutte le fonti sono di pratica; solo MAST e la letteratura sul bias di auto-preferenza sono studi veri. La sezione 12 poggia su tre pagine primarie lette per intero (Anthropic x2, Cognition x1); il resto della sezione e' di seconda mano.
- Non ho trovato post originali di Karpathy, Simon Willison o dei thread di Reddit/community: le regole 88-93 vengono da articoli che li riassumono.
- Molte regole Anthropic sono gia' applicate da noi: la colonna "Da noi" serve a vedere dove manca davvero qualcosa (poche righe `no`/`parz.`).
- Il post di Anthropic l'ho visto solo come estratto e riassunti. Ho letto 100.000 caratteri su 161.911 del paper MAST. Prima di citare numeri leggi gli originali.
- Nessuno misura il costo totale per task riuscito, testo libero contro schema.
- Le specifiche A2A e MCP vanno controllate sulle pagine ufficiali: le fonti usano nomi di stato e date diversi.
- Non ho trovato fonti sull'ordine dei messaggi, sulla compressione del linguaggio tra agenti o su "lingue artificiali" tra agenti: la proposta di una lingua dedicata resta senza riscontro. I dati dicono che conta la struttura, non l'idioma.

## Cosa propongo di adottare per primo (basso costo, alto effetto)

1. Regole 1-4, 9 e 10 nei template dei revisori e nei rapporti cloud, con un controllo automatico che rifiuta i rapporti fuori formato. Sono le uniche con stato "no" o "parz." e impatto diretto sulle nostre review.
2. Regola 25 e 26: nel brief un campo "se manca un dato: scegli e annota" e nel rapporto "decisioni prese e finding aperti".
3. Regola 49: aggiungere alla riga di `LEZIONI.md` un responsabile e una scadenza.
4. Regola 67: nei template dei revisori scrivere "segnala solo cio' che tocca correttezza o requisiti; il resto e' opzionale e non blocca". Oggi i nostri review elencano anche "minor optional" che rischiano di generare giri di fix extra.
5. Regola 77: nel brief di un FIX portare le decisioni gia' prese (non solo il branch di base), cosi' chi corregge non le rimette in discussione.
6. Regola 69: far rivedere il piano da un secondo agente prima del codice, solo per task di tipo sicurezza o con piu' di un file sensibile (costo: un giro in piu').
7. Regola 39: valutare `input_required` come stato in `STATO.json` per i task fermi in attesa di una decisione (oggi finiscono in `PERMESSI-DA-DARE.md` / `OWNER-TODO.md`).
