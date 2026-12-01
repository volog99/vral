# Registrare tutto, classificare da sé, imparare con prove

Data: 2026-10-31 · Stato: ricerca consegnata; decisioni D1-D13 approvate dall'owner 2026-10-31 · Autore: Carlo (coordinatore) con ricercatori sub agenti

Ryzhuk.Assistant deve trattare la memoria totale come **tre piani sopra l'archivio immutabile già approvato**, ognuno ricostruibile dal piano sotto.

- **Cattura.** I byte grezzi di ogni fonte entrano nella bag BagIt del giorno. Sopra ci stanno una busta CloudEvents uniforme per ogni evento e un modello canonico delle conversazioni, con provenienza fino al byte.
- **Classificazione.** Dieci faccette in un registro SKOS. Le assegnano soprattutto regole deterministiche, il resto classificatori piccoli distillati. Ogni assegnazione è legata alla corsa che l'ha prodotta, quindi si ricalcola senza toccare l'archivio.
- **Conoscenza.** Proiezioni generate nel Sonno, citate e approvate dall'owner: episodi, fatti bitemporali e procedure con evidenza.

Il numero che governa ogni scelta è misurato sul PC dell'owner: **circa 88 MB al giorno, circa 30 GB l'anno grezzi per il solo Claude Code**. È quasi il doppio dei 18 GB l'anno usati finora nella spec dell'archivio (§4.6), che va corretta. Per questo servono indici a livelli e vettori binari, non un solo indice «pieno».

Il secondo fatto misurato è che **Sysmon non è installato e serve admin**. La fase 1 quindi gira senza elevazione e dichiara i propri buchi. Sysmon, USN journal e log di sicurezza diventano decisioni dell'owner per la fase 2.

## Otto fonti AI, quattro livelli di fedeltà, un solo modello canonico

### I numeri misurati

La regola di base resta quella della spec approvata: **prima i byte, poi il significato**. Ogni fonte si copia così com'è in `data\<fonte>\…` del giorno. La forma normalizzata è una proiezione che si può cancellare e rigenerare.

Lo snapshot `claude-projects-2026-10-31` conta **3.231 file e 1,415 GB**. Copre circa 16 giorni (dal 15 al 31 ottobre 2026), perché il resto era già stato cancellato dal default di 30 giorni (misura locale, 2026-10-31).

I sub agenti pesano. **Sul disco ci sono 1.317 trascrizioni `subagents\*.jsonl`**: 1.307 sono nello snapshot, ma il ponte orario ne ha copiate solo 142. Il ponte copia solo i file modificati nelle ultime 48 ore, quindi tutto ciò che resta fermo più a lungo dipende dallo snapshot finché l'archivista non è in produzione.

Oltre a `~/.claude` sul PC ci sono `~/.codex`, `~/.cursor`, `%APPDATA%\Cursor` e `~/.ollama`. Il processo usa anche DeepSeek V4 via API e ChatGPT Plus. **Di Telegram sul disco c'è solo `errors.log`: i messaggi oggi non si conservano da nessuna parte.**

### Dove stanno le trascrizioni di ogni fonte

Le fonti non sono equivalenti. Si dividono in quattro livelli di fedeltà:

- **A**: forma strutturata vista dal modello;
- **B**: strutturata ma con perdite;
- **C**: solo esportazione;
- **D**: solo testo o rapporto finale.

| Fonte | Dove sta il dato | Formato | Livello | Trappola principale per l'adattatore |
|---|---|---|---|---|
| Claude Code locale | `~/.claude/projects/<progetto>/<sessione>.jsonl`, più `subagents\`, `tool-results\`, `.orphaned-*`, `.superseded-*` | JSONL | A | ragionamento spesso ridotto a una firma; segreti in chiaro |
| Claude Code cloud | container distrutto a fine run | tar cifrato (§13.10, ARCCLOUD1) | A dopo ARCCLOUD1 | nessun hook locale; oggi torna solo il rapporto |
| Codex CLI | `~/.codex/sessions/AAAA/MM/GG/rollout-*.jsonl` | JSONL `response_item` / `event_msg` | B | prompt doppi, token cumulativi, tipi nuovi |
| Codex cloud | nessuna esportazione | — | D | resta solo la PR o il rapporto |
| Cursor | `%APPDATA%\Cursor\User\globalStorage\state.vscdb` | SQLite + WAL, `cursorDiskKV` | B | database da decine di GB; `tokenCount` 0 significa «ignoto» |
| Ollama | nessun archivio delle conversazioni | HTTP locale | A solo via proxy | si cattura sul percorso della chiamata |
| DeepSeek API | nessun archivio lato client | HTTP compatibile OpenAI / Anthropic | A solo via proxy | `reasoning_content` da rimandare con gli strumenti |
| ChatGPT Plus | esportazione `conversations.json` | albero `mapping` con rami | C | estrazione automatica vietata dai termini |
| claude.ai | esportazione dei dati | JSON | C | il link scade in 24 ore |

### Le trappole di ogni fonte

**Claude Code** scrive nel JSONL anche prompt di sistema, definizioni degli strumenti e parametri della richiesta. Ha un `cleanupPeriodDays` predefinito di 30 giorni, che l'owner ha già portato a 36500 ([Claude directory reference](https://code.claude.com/docs/en/claude-directory.md)).

Il ragionamento dei modelli Claude 5 è per default `display:"omitted"` e torna solo come firma ([Anthropic, extended thinking](https://platform.claude.com/docs/en/build-with-claude/thinking)). Il censimento locale lo conferma: **1.919 dei 2.302 blocchi di ragionamento sono vuoti**. «Trascrizione completa» deve quindi significare «tutto ciò che il fornitore restituisce, con la visibilità dichiarata», non una ricostruzione. Se Claude Code possa chiedere il ragionamento riassunto non è stato verificato.

**Codex** è il caso tipico dei formati non documentati.

- Lo stesso prompt compare due volte (come `response_item` e come `event_msg`).
- I token sono cumulativi, quindi vanno differenziati.
- Lo schema cambia: sul PC compaiono `world_state` e `token_usage_record`, che le descrizioni pubbliche non riportano ([Daniel Vaughan](https://codex.danielvaughan.com/2026/06/01/codex-cli-session-history-local-search-rollout-format-knowledge-mining/); [txcript, formato codex](https://docs.rs/crate/txcript/latest/source/docs/formats/codex.md)).
- `~/.codex/auth.json` non si archivia mai, come `~/.claude/.credentials.json` e `~/.ollama/id_ed25519`.

**Cursor** tiene le chat in `cursorDiskKV`: `composerData:<id>` alla versione `_v` 17 e `bubbleId:` alla versione 3 ([txcript, cursor-desktop](https://docs.rs/crate/txcript/latest/source/docs/formats/cursor-desktop.md)). Il database cresce senza limite, con casi riportati da **30 a 96 GB** ([forum Cursor](https://forum.cursor.com/t/agent-chat-db-state-vscdb-grows-without-bound-50-bubble-rows-per-visible-message-96-gb-and-climbing/170508)).

Per questo la regola di §4 «file non append-only → copia in `versioni\`» non regge su Cursor: decine di GB al giorno. La posizione di questo rapporto è un'altra.

- Si legge il database con la API di backup online di SQLite.
- Si archiviano **le sole righe nuove o cambiate**, con il valore come byte originali e chiave, `_v` e sha256 in un JSONL del giorno.
- Si fa una sola copia integrale iniziale.

La dimensione locale del database non è stata misurata: va misurata prima del piano.

**Ollama e DeepSeek** non lasciano un archivio leggibile, quindi la cattura deve stare sul percorso della chiamata.

DeepSeek in modalità ragionamento vuole che `reasoning_content` torni indietro quando si usano gli strumenti, altrimenti risponde 400 ([DeepSeek, thinking mode](https://api-docs.deepseek.com/guides/thinking_mode/)). Il proxy di cattura deve quindi essere trasparente al byte, non un normalizzatore.

**ChatGPT e claude.ai** si importano solo dalle esportazioni ufficiali.

- I termini di OpenAI vietano l'estrazione programmatica dall'interfaccia ([copia dei ToU OpenAI](https://open.windriver.com/info/uni-license-list/licenses/openai-tou-20241211.html)), quindi niente scraping.
- L'export di ChatGPT è un albero `mapping` con rami ([khive, mirror-parse](https://docs.rs/crate/khive-pack-session/latest/source/docs/api/mirror-parse.md)).
- Il link di claude.ai scade in 24 ore ([supporto Claude](https://support.claude.com/en/articles/9450526-how-can-i-export-my-claude-data)).

Per questi due servono un promemoria e un'importazione nella cartella `Importati\`.

### Il proxy di cattura

È un reverse proxy .NET (Kestrel) legato solo a loopback, con le rotte `/deepseek`, `/anthropic`, `/openai` e `/ollama`.

- Duplica i byte della richiesta e della risposta, compresi i pezzi SSE con l'ora di arrivo di ciascuno.
- Toglie `Authorization`, `x-api-key` e `api-key` prima di scrivere.
- Lascia le chiavi nei client (modalità pass-through). Se un giorno dovesse iniettarle, le terrebbe in DPAPI.

I prodotti pronti non bastano. LiteLLM per default non salva il contenuto ([LiteLLM, UI logs](https://docs.litellm.ai/docs/proxy/ui_logs)) e ha avuto righe di log vuote ([issue 15641](https://github.com/BerriAI/litellm/issues/15641)). Langfuse perde dati se non si chiama `flush()` ([Langfuse, data model](https://langfuse.com/docs/observability/data-model)).

### Il modello canonico

Nessuno standard copre insieme rami di conversazione e provenienza fino al byte.

- **OTel GenAI** è ancora «Development» e si è spostato in un repository dedicato ([semantic-conventions-genai](https://github.com/open-telemetry/semantic-conventions-genai)). La sua unione di parti (testo, richiesta di strumento, ragionamento, blob, strumento lato server) è comunque il miglior vocabolario per i messaggi.
- **OpenInference** aggiunge gli spazi per firma e contenuto cifrato del ragionamento, i nodi di grafo e i costi ([OpenInference](https://github.com/Arize-ai/openinference/blob/main/spec/semantic_conventions.md)).

La posizione è uno **schema proprio, con mappatura dichiarata verso OTel e OpenInference come esportazione e non come formato di memorizzazione**.

| Entità | Campi essenziali |
|---|---|
| `Conversation` | `fidelity_tier`, `source_format@version`, `parent_conv_id` (fork, sub agente, ripresa) |
| `Message` | `parent_msg_ids[]` (DAG, non lista), `role`, `author`, `parts[]`, `provenance[]`, `ext{}` |
| `Part` | unione stile OTel; `reasoning` con `visibility`, `signature`, `encrypted`, `redacted`; `tool_call` con `args_raw` intatto |
| `Span` | `kind` ∈ agent / llm / tool / handoff / compaction; `usage`; `cost{source: computed / reported, price_table_version}` |
| `Provenance` | `raw_blob_sha256`, `byte_offset`, `byte_length`, `json_pointer`, `adapter@version` |

### Regole di qualità degli adattatori

- **Nessun campo sconosciuto si perde.** Il test è «campi mappati + `ext` == originale».
- Ogni adattatore ha file d'oro ricavati da campioni anonimizzati.
- Ogni record ha un'impronta (tipo più insieme ordinato delle chiavi). Una forma mai vista va in quarantena e blocca la proiezione di quella fonte (fail-closed), invece di essere tradotta male.
- I duplicati si fondono prima per id nativo, poi per hash del contenuto, tenendo tutte le provenienze.
- La spec vieta già di deduplicare Claude Code per `message.id`; l'id di riga resta `uuid`.

## Il registro del PC parte senza admin e dichiara i suoi buchi

### La busta e il «perché»

La busta è **CloudEvents**: la coppia `source` + `id` è unica e fa da chiave di deduplica ([CloudEvents spec](https://github.com/cloudevents/spec/blob/main/cloudevents/spec.md)). Le estensioni sono:

| Estensione | A cosa serve |
|---|---|
| `observedtime` | ora in cui l'evento è stato visto |
| `seq` | ordine di scrittura |
| `sourceid` | id dell'evento nella fonte |
| `traceparent` | traccia distribuita |
| `actor` | chi ha agito |
| `onbehalfof` | per conto di chi (`actedOnBehalfOf` di PROV) |
| `causationid` | evento che ha causato questo |
| `correlationid` | evento o sessione a cui appartiene |
| `outcome` | esito |
| `why` | il perché, a strati |

Le classi OCSF si usano solo come vocabolario dei tipi, non come formato ([OCSF schema](https://schema.ocsf.io/)). Le operazioni di memoria (`create_memory`, `search_memory`, `upsert_memory`) hanno già nomi nelle convenzioni GenAI ([Dash0](https://www.dash0.com/knowledge/opentelemetry-genai-semantic-conventions-explained)).

Il registro azioni approvato resta com'è: `chi` / `cosa` / `perche` / `esito`, file in `Azioni\`. **Si proietta su questa busta senza cambiare formato**: `chi` diventa `actor` e `onbehalfof`, `perche` diventa `why`.

Il campo `why` è un'evidenza a strati, e ogni strato dice da dove viene:

1. l'innesco (`prompt_id` del turno);
2. l'intenzione dichiarata (`description` del comando, task del ramo);
3. la motivazione del modello, verbatim (`last_assistant_message`);
4. un perché derivato, marcato con modello e versione.

Gli hook di Claude Code forniscono i primi tre ([Claude Code hooks](https://code.claude.com/docs/en/hooks)). Un evento del sistema operativo non ha un perché proprio: lo riceve per **correlazione sull'albero dei processi**, con un valore di confidenza. Per esempio, un file scritto da `dotnet.exe`, figlio di `powershell.exe`, lanciato dalla chiamata di strumento `#m412`.

### Quali fonti servono admin

| Fonte | Admin | Fase | Volume stimato (non misurato) |
|---|---|---|---|
| Agente utente: finestra in primo piano, inattività, istantanee dei processi | no | 1 | basso |
| `EventLogWatcher` con segnalibro sui canali Operational leggibili dall'utente | no (canale per canale, da verificare con `wevtutil gl`) | 1 | variabile |
| `FileSystemWatcher` sulle cartelle scelte, più scansione | no | 1 | basso dopo i filtri |
| Sysmon (eventi 1, 3, 11, 22, 23), profilo Balanced | sì | 2 | processi 5k-50k/giorno; rete 10k-200k/giorno |
| USN journal | sì | 2 | 100k-2M grezzi, 1-20 MB/giorno filtrati |
| PowerShell 4104 con Protected Event Logging | sì | 2 | 1k-100k/giorno |
| Security 4688, Defender 1116 / 1117 / 5001 / 5007 | sì (4688 senza criterio dà riga di comando vuota) | 2 | basso |

Sysmon dà `ProcessGuid`, la chiave che rende possibile la correlazione affidabile ([Sysmon, Microsoft Learn](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon)). Dal 2026 Windows 11 lo offre come funzionalità facoltativa, attivabile con `Dism /Online /Enable-Feature /FeatureName:Sysmon` ([KB5077241](https://support.microsoft.com/kb/5077241)). **Sulla build 26300 dell'owner la presenza della funzionalità non è verificata**, perché il controllo richiede elevazione. La configurazione consigliata è il profilo Balanced di [sysmon-modular](https://github.com/olafhartong/sysmon-modular).

Gli altri log di sistema hanno i loro limiti.

- L'evento 4688 senza il criterio dedicato registra una riga di comando vuota ([evento 4688](https://learn.microsoft.com/en-us/previous-versions/windows/it-pro/windows-10/security/threat-protection/auditing/event-4688)).
- Il 4104 può contenere segreti negli script, quindi va con Protected Event Logging ([about_Logging_Windows](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_logging_windows)).
- Gli eventi di Defender coprono rilevamenti e modifiche alla protezione ([Microsoft Defender, troubleshooting](https://learn.microsoft.com/en-us/defender-endpoint/troubleshoot-microsoft-defender-antivirus)).

### Le API fragili e il layout

Due API si scelgono per la loro fragilità nota.

- **`FileSystemWatcher`** ha un buffer massimo di 64 KB e trabocca ([InternalBufferSize](https://learn.microsoft.com/en-us/dotnet/api/system.io.filesystemwatcher.internalbuffersize)). Lavora solo con la scansione di riconciliazione, come la spec fa già per le trascrizioni.
- **USN journal**: `journal ID` e `LowestValidUsn` rendono rilevabile un buco ([change journals](https://learn.microsoft.com/en-us/windows/win32/fileio/change-journals); [journal identifier](https://learn.microsoft.com/en-us/windows/win32/fileio/using-the-change-journal-identifier)). Per questo è la fonte giusta per i file in fase 2.

TraceEvent/ETW in tempo reale richiede admin e perde eventi sotto carico ([TraceEvent guide](https://github.com/microsoft/perfview/blob/main/documentation/TraceEvent/TraceEventProgrammersGuide.md)). La scelta è `EventLogWatcher` con segnalibro, più canali ingranditi per tenere 2-3 giorni.

L'architettura ha due processi:

- il servizio archivista, che leggerà EventLog, Sysmon e USN in fase 2;
- un agente nella sessione dell'owner, perché finestra e inattività sono visibili solo lì.

Entrambi scrivono JSONL CloudEvents in `data\pc\<produttore>.events.jsonl` del giorno, così gli eventi del PC entrano nel sigillo, nella catena e nel Merkle come ogni altra riga. Il nome `Eventi\` resta riservato agli eventi PREMIS dopo il sigillo.

Appunti, schermo e audio sono **spenti per default**. Screenpipe, il riferimento open source, usa 0,5-3 GB di RAM e 20-30 GB al mese ([screenpipe](https://github.com/screenpipe/screenpipe)): incompatibile con i 5-6 GB liberi misurati e con l'obiettivo di 6.000 MB.

### Le fonti fuori dal PC

**Telegram.** La Bot API tiene gli aggiornamenti 24 ore e non ha un metodo per la storia ([Telegram Bot API](https://core.telegram.org/bots/api)). Il bot deve scrivere ogni aggiornamento in append **prima** di confermarlo con l'offset, e registrare i propri messaggi in uscita. Oggi questo non avviene, ed è il buco più facile da chiudere.

**GitHub.** La API degli eventi vede solo 30 giorni o 300 eventi ([GitHub events](https://docs.github.com/en/rest/activity/events)). Servono interrogazioni con ETag dei timeline per repository, dentro il limite di 5.000 richieste l'ora ([rate limits](https://docs.github.com/en/rest/using-the-rest-api/rate-limits-for-the-rest-api)). Sono chiamate REST, non Actions, quindi non costano minuti (DEC-033).

### Id, tempo e buchi

**Id.** Ogni evento ha un UUIDv7 ([RFC 9562](https://www.rfc-editor.org/rfc/rfc9562.html)) da `Guid.CreateVersion7()`, ordinato sui byte big-endian.

**Tempo.** Ogni evento tiene `time` grezzo con offset, `observedtime` e lo scarto `skew_ms`.

**Buchi.** Ogni fonte ha:

- un cursore con epoca;
- un battito con visti / scritti / persi / mascherati / ritardo;
- una riconciliazione. Per esempio: numero di `tool_use` contro eventi degli hook, `git rev-list` contro commit visti, `wevtutil gli` contro record letti.

Ogni discrepanza diventa un evento `net.ryzhuk.capture.gap`. Ogni giorno la bag riceve un **rapporto di copertura**: per ogni fonte, cosa c'è, cosa manca e perché. È la differenza tra «registro tutto» e «so cosa non registro».

## Dieci faccette versionate tengono la classificazione sempre attuale

### Niente cartelle manuali

La ricerca PIM sconsiglia l'archiviazione manuale.

- Su 345 utenti e oltre 85.000 azioni di ritrovamento, chi organizzava la posta in cartelle non ritrovava meglio di chi cercava ([Whittaker, CHI 2011](https://researcher.ibm.com/publications/am-i-wasting-my-time-organizing-email-a-study-of-email-refinding)).
- In Stuff I've Seen la data era l'ordinamento più usato, le query erano lunghe in media 1,6 parole e **il 53% degli oggetti cercati aveva più di un mese** ([Dumais, SIGIR 2003](https://www.cs.odu.edu/~sampath/courses/w17/cs599/papers/SISCore-SIGIR2003-Final.pdf)).

La classificazione serve quindi a filtrare e navigare, non a riporre. Il tempo è la faccetta primaria, coerente con la cronologia `Anno › Mese › Giorno` della lente Memoria.

### Le dieci faccette

Lo schema è a faccette nello spirito PMEST di Ranganathan ([Colon classification](https://en.wikipedia.org/wiki/Colon_classification)), con **dieci faccette**: oltre questo numero l'interfaccia diventa un modulo da compilare.

| Faccetta | Esempi di valori | Chi assegna | Cambia nel tempo? |
|---|---|---|---|
| Tempo | giorno, ora, sessione | codice | no |
| Attore | owner, coordinatore, sub agente, cloud, bot, sistema | codice (busta) | no |
| Fonte e luogo | claude-code, codex, cursor, pc/sysmon, cartella, host | codice | no |
| Tipo | messaggio, comando, modifica, commit, evento OS, decisione | codice (impronta) | no |
| Progetto e artefatto | repo, task `ARC1A`, file | regole + alias | sì (fusioni) |
| Attività | progettare, implementare, rivedere, cercare, configurare | regole, poi classificatore | sì |
| Argomento | concetti del registro, al massimo 3 per oggetto | classificatore + LLM locale | sì |
| Esito | ok, errore, bloccato, modo di guasto | codice + classificatore | sì |
| Sensibilità | `internal` … `secret` | rilevatori, solo verso l'alto | sì (solo sale) |
| Fiducia e provenienza | `owner`, `assistant`, `tool`, `external` | codice (§8 della spec) | no |

Sette faccette su dieci sono deterministiche. Solo Argomento, Attività ed Esito hanno bisogno di apprendimento, ed è lì che serve il versionamento.

Il ciclo di vita stile PARA (attivo, in pausa, archiviato) è un attributo del Progetto, non una faccetta. Gli id brevi stile [Johnny.Decimal](https://johnnydecimal.com/documentation/areas-and-categories) servono come notazione leggibile dei concetti.

### Il registro SKOS

Il registro dei concetti è **SKOS in forma relazionale** ([SKOS reference](https://www.w3.org/TR/skos-reference/)) con quattro tabelle:

- `concept`;
- `concept_label`: etichette pref / alt / hidden, in italiano e inglese;
- `concept_rel`;
- `concept_note`.

Le fusioni usano `dct:isReplacedBy` come i thesauri del Getty: **un id di concetto non si cancella mai**, si reindirizza. Gli eventi si modellano come [schema.org/Action](https://schema.org/Action) e le derivazioni come PROV.

### Ogni assegnazione si ricalcola

La classificazione resta attuale perché nessuna assegnazione è scritta per sempre. Due tabelle bastano:

- `classifier_run(id, method, model, model_digest, prompt_hash, taxonomy_version, …)`;
- `assignment(item_id, facet, concept_id, run_id, confidence, status current|superseded, human_confirmed)`.

**Una nuova versione del classificatore o della tassonomia produce una nuova corsa.** Le assegnazioni vecchie passano a `superseded` e restano consultabili. I reindirizzamenti si risolvono in lettura, quindi una fusione non riscrive milioni di righe. Il ricalcolo va dal più recente al più vecchio, giorno per giorno, solo quando il PC è inattivo.

### La pipeline: dal grande modello al piccolo

La pipeline segue TnT-LLM ([TnT-LLM](https://arxiv.org/abs/2403.12173)):

1. un LLM induce la tassonomia da un campione;
2. etichetta qualche migliaio di oggetti;
3. le etichette si distillano in una regressione logistica sugli embedding, con accuratezza intorno a 0,75 nel lavoro originale.

È l'unica strada compatibile con 30 GB l'anno: **il grande modello lavora una volta sul campione, il piccolo classificatore lavora per sempre sul flusso**. I modelli piccoli addestrati battono i grandi in zero-shot sulla classificazione di testo ([arXiv 2406.08660](https://arxiv.org/html/2406.08660v2)).

Le entità passano da una catena, nell'ordine:

1. regola;
2. tabella di alias;
3. GLiNER2 su CPU ([GLiNER2](https://github.com/fastino-ai/GLiNER2)) o spaCy `it_core_news_lg`, F 0,884 sulle entità ([Hugging Face](https://huggingface.co/spacy/it_core_news_lg));
4. LLM locale;
5. owner.

### Come evolve la tassonomia

TaxoAdapt ed EvoTaxo propongono nuovi rami quando il corpus cambia ([TaxoAdapt](https://arxiv.org/abs/2506.10737); [EvoTaxo](https://arxiv.org/abs/2603.19711)). Qui **ogni modifica è solo una proposta**, e passa dal vassoio Proposte della lente come ogni altra (§13.6, nessun tetto giornaliero).

Il segnale di deriva è misurabile. Quando la quota di «altro» o di assegnazioni a bassa confidenza supera una soglia su una settimana, il Sonno propone di rivedere quel ramo. Ogni nuova versione del classificatore deve superare un insieme d'oro etichettato dall'owner prima di diventare `current`.

### Gli errori degli agenti

Il registro errori approvato ha la sua tassonomia fissa (`git-guard`, `brief`, `test-falso-verde`…), che non cambia. Gli si affiancano due faccette in più:

- **il modo di guasto MAST**: 14 modi, kappa 0,88. Nel corpus originale i più frequenti sono la ripetizione di passi (15,7%) e lo scollamento tra ragionamento e azione (13,2%) ([MAST](https://arxiv.org/abs/2503.13657));
- **un `fault_locus`** ∈ modello / harness / ambiente / brief / umano ([Model or Harness?](https://alphaxiv.org/abs/2607.28802)).

La seconda faccetta conta molto per la protezione: un errore dell'harness si chiude con un hook, uno del brief con un template.

## Tre livelli di indice reggono 30 GB l'anno su 6 GB di RAM

### Quanto pesa FTS5

Il motore è quello della spec: FTS5 con `unicode61 remove_diacritics 2`, trigram, vettori e fusione RRF k=60. Cambia la scala. Le misure di FTS5 su 1.636 MiB di testo danno un indice di **743 MiB con `detail=full`, 340 con `column`, 134 con `none`** ([SQLite FTS5](https://www.sqlite.org/fts5.html)).

Con 30 GB l'anno di grezzo, e anche solo una parte di testo indicizzabile, un indice unico `detail=full` diventa decine di GB in pochi anni. Il trigram ha bisogno di `detail=full` per la ricerca di sottostringhe. Questa stima non è misurata sul corpus reale: la quota di testo indicizzabile per byte di JSONL va misurata in ARC2A.

### I tre livelli

| Livello | Finestra | Testo | Vettori | Dove vive |
|---|---|---|---|---|
| Caldo | ultimi 90 giorni | FTS5 `detail=full` + trigram completo | float o int8, HNSW | RAM su richiesta |
| Tiepido | 90 giorni - 2 anni | FTS5 `detail=column` | binari 1024d, rescoring int8 | disco |
| Freddo | oltre | FTS5 `detail=none` + tabella identificatori/percorsi con trigram | binari 256d, mappati in memoria | disco |

La tabella piccola di identificatori e percorsi tiene la ricerca di frammenti di percorso valida su tutta la storia, come chiede il criterio di ARC2A. Così il trigram completo resta solo nel livello caldo.

### I numeri dei vettori

La quantizzazione binaria riduce i vettori di 32 volte e conserva circa il **92,5-96%** della qualità con rescoring; int8 conserva il 97-99% ([Hugging Face, embedding quantization](https://huggingface.co/blog/embedding-quantization)). Per 30 milioni di frammenti:

- binario 256d: circa **0,96 GB**;
- int8 1024d: circa **30,7 GB**.

Il primo sta nella RAM libera dell'owner, il secondo no.

Qwen3-Embedding-0.6B ottiene 64,33 su MMTEB contro 59,56 di bge-m3 ([Qwen3-Embedding-0.6B](https://huggingface.co/Qwen/Qwen3-Embedding-0.6B)) e resta la scelta della spec. EmbeddingGemma-300m (61,15) è il ripiego se la RAM non basta ([EmbeddingGemma](https://huggingface.co/google/embeddinggemma-300m)). Qwen3-Reranker-0.6B ottiene 66,36 su MMTEB-R contro 58,36 di bge-reranker-v2-m3 ([Qwen3-Reranker-0.6B](https://huggingface.co/Qwen/Qwen3-Reranker-0.6B)).

Con 5-6 GB liberi, **i modelli si caricano solo per una query o nel Sonno e si scaricano subito dopo**: mai residenti.

### I motori vettoriali

| Motore | Stato | Posizione |
|---|---|---|
| sqlite-vec ([repo](https://github.com/asg017/sqlite-vec)) | pre-v1; ANN solo nell'alpha ([0.1.10-alpha](https://github.com/asg017/sqlite-vec/releases/tag/v0.1.10-alpha.1)) | va bene in fase 1 con ricerca esatta sui binari |
| USearch ([repo](https://github.com/unum-cloud/usearch)) | pacchetto NuGet e viste mappate in memoria | strada di fase 2 per il livello freddo |
| Vec1 di sqlite.org ([Vec1](https://sqlite.org/vec1.html)) | v0,8 | da rivalutare quando matura |
| DuckDB VSS ([docs](https://duckdb.org/docs/2.0/core_extensions/vss.html)) | sperimentale, l'indice deve stare in RAM | scartato |
| Qdrant ([memory consumption](https://qdrant.tech/articles/memory-consumption/index.md)) | crolla se il grafo non sta in RAM | scartato |
| Lucene.NET ([4.8.0-beta00018](https://lucenenet.apache.org/download/version-4.8.0-beta00018.html)) | ancora beta | scartato |

### Indici versionati e query

Gli indici si aggiornano per cattura delle modifiche, con un `index_cursor` sulla sequenza dell'archivio. Si ricostruiscono **in parallelo e si scambiano blu-verde**: un indice nuovo diventa attivo solo dopo aver superato il set di valutazione.

La lingua delle query è quella di §13.8: `da:`, `tipo:`, `progetto:`, `dopo:`, `prima:`, `"frase"`, `-escludi`. Si estende alle nuove faccette (`fonte:`, `esito:`, `argomento:`, `attore:`) e si compila in un albero sintattico e poi in SQL con parametri.

Nella modalità «Chiedi» il modello locale non scrive mai SQL. Produce solo l'albero sintattico, vincolato da uno schema JSON tramite gli output strutturati di Ollama ([Ollama, structured outputs](https://registry.ollama.ai/blog/structured-outputs)). Il codice valida l'albero e lo esegue. Le date restano risolte in codice (§6 e §13.8).

La valutazione usa da 150 a 300 query personali. Misura recall@50 per il recupero, nDCG@10 per l'ordine e p50/p95 per la latenza. Il p95 si misura separatamente per ogni livello, perché una query su due anni non deve pagare la latenza del livello freddo se non lo tocca.

## La conoscenza nasce da proiezioni ricostruibili, non da riscritture

### Cinque memorie, una sola fonte

Le tassonomie recenti della memoria degli agenti distinguono forme, funzioni e dinamiche ([Memory in the Age of AI Agents](https://arxiv.org/abs/2512.13564)). La distinzione classica tra memoria di lavoro, episodica, semantica e procedurale viene da CoALA ([CoALA](https://arxiv.org/abs/2309.02427)). Su Ryzhuk diventano **cinque proiezioni dello stesso archivio**, ognuna con citazioni agli id dell'archivio e quindi ricostruibile:

1. **Nucleo**: profilo e regole dell'owner, sempre nel prompt.
2. **Episodi**: viste e riassunti citati della spec.
3. **Fatti**: `memoria.db` di P11.
4. **Procedure**: lezioni e modi di fare.
5. **Grafo delle entità**: indice per il recupero associativo.

Il dato più utile per decidere quanto investire viene da Letta: **un agente con soli file e ricerca testuale ha ottenuto il 74,0% su LoCoMo, contro il 68,5% di Mem0** ([Letta, benchmarking agent memory](https://www.letta.com/blog/benchmarking-ai-agent-memory)). La fase 1, con archivio, viste e FTS, è quindi già una base competitiva, non un ripiego.

I sistemi strutturati guadagnano altrove.

- Mem0 riduce la latenza p95 del 91% e i token di oltre il 90% ([Mem0](https://arxiv.org/abs/2504.19413)).
- Zep/Graphiti, con fatti bitemporali, guadagna fino al 18,5% su LongMemEval ([Zep](https://arxiv.org/abs/2501.13956)).
- LightMem riduce i token fino a 38 volte e le chiamate fino a 117 volte ([LightMem](https://arxiv.org/abs/2510.18866)).

Il guadagno sta nel costo e nella coerenza temporale, cioè proprio dove un modello locale da 8-16K token soffre.

Un'avvertenza sui benchmark: un audit di LoCoMo ha trovato **il 6,4% delle risposte di riferimento sbagliate** ([Penfield Labs](https://dev.to/penfieldlabs/we-audited-locomo-64-of-the-answer-key-is-wrong-and-the-judge-accepts-up-to-63-of-intentionally-33lg)). Per questo vale solo il set privato dell'owner.

### Coerenza: fatti con due tempi e dipendenze esplicite

Un fatto ha due tempi:

- quando era vero (`valid_from`, `valid_to`);
- quando il sistema lo ha saputo (`recorded_at`, `superseded_at`).

È il modello bitemporale di Graphiti. Su Ryzhuk va proposto come estensione dei record P11, non come modifica delle sue decisioni. Un fatto smentito non si cancella: si chiude, e la sezione «Superato» dei riassunti della spec lo rende visibile.

La coerenza tra fatti è il punto debole misurato dell'intero campo. MemoryAgentBench trova **al massimo il 7% di riuscita nella risoluzione di conflitti a più passaggi** ([MemoryAgentBench](https://arxiv.org/html/2507.05257v3)), e LongMemEval misura cali di accuratezza intorno al 30% sulla memoria lunga ([LongMemEval](https://arxiv.org/abs/2410.10813)).

La posizione è non affidare la coerenza al modello: **ogni record derivato dichiara gli id da cui dipende**, e chiudere un fatto marca «da rivedere» tutti i derivati che lo citano. È la stessa regola di eredità della fiducia della spec (§8.2), applicata alla validità.

### Il grafo e la gerarchia del tempo

Per il recupero associativo («cosa c'entra X con Y») HippoRAG 2 usa Personalized PageRank su un grafo di entità e passaggi. Guadagna circa il 7% sui compiti associativi senza perdere sui fatti semplici ([HippoRAG 2](https://arxiv.org/abs/2502.14802)). LazyGraphRAG mostra che non serve riassumere il grafo in anticipo ([Microsoft Research](https://www.microsoft.com/en-us/research/blog/lazygraphrag-setting-a-new-standard-for-quality-and-cost/)): costruire solo il grafo di entità con la catena di §3 costa poco, e la sintesi si fa al momento della domanda.

La gerarchia giorno / settimana / mese / anno è utile ma deve restare **estrattiva**. La spec vieta i riassunti di riassunti (R9), quindi il modello alla RAPTOR, che riassume i riassunti, non si adotta. Si adotta la sua struttura ad albero con selezione di punti chiave già validati.

### Competenza: procedure che imparano dagli esiti

La competenza viene dalla memoria procedurale.

- **ReasoningBank** distilla lezioni sia dai successi sia dai fallimenti, e migliora proprio perché usa i secondi ([ReasoningBank](https://arxiv.org/abs/2509.25140)).
- **ACE** mostra che riscrivere un playbook intero lo fa collassare, mentre aggiornamenti a delta lo fanno crescere, con un guadagno del 10,6% ([ACE](https://arxiv.org/abs/2510.04618)).
- La riflessione periodica di Generative Agents ([Generative Agents](https://arxiv.org/abs/2304.03442)) è il meccanismo con cui il Sonno risale dagli episodi alle lezioni.

Una voce procedurale ha questi campi: `kind`, `trigger`, `body`, `scope`, `evidence` (id dell'archivio), contatori di successo e fallimento, `status`.

La fonte più ricca c'è già: **il registro errori approvato produce per costruzione coppie «errore, protezione con prova rossa»**. Ogni voce `prevenuto` diventa una procedura candidata, e ogni `ricaduto` ne decrementa la fiducia.

Il Sonno è il posto giusto per tutto questo: il calcolo nel tempo di inattività riduce di circa 5 volte quello necessario al momento della domanda ([Sleep-time compute](https://arxiv.org/abs/2504.13171)).

### Il budget del contesto

| Blocco | Token | Posizione nel prompt |
|---|---|---|
| Nucleo | 0,5-1K | in testa |
| Procedure pertinenti | 0,5-1,5K | dopo il nucleo |
| Fatti | 0,5-1K | dopo le procedure |
| Episodi con citazioni | 2-4K | in coda, vicino alla domanda |

Per un modello locale da 8-16K token questa è la ripartizione. L'ordine conta, perché i modelli perdono le informazioni a metà contesto ([Lost in the Middle](https://arxiv.org/abs/2307.03172)) e degradano già molto prima del limite dichiarato ([Chroma, Context Rot](https://research.trychroma.com/context-rot)). La regola pratica è: **meno contesto e più citazioni**, perché ogni affermazione si può riaprire con `open`.

### Avvelenamento e confini

Una memoria totale è anche una superficie d'attacco totale.

- MINJA inietta ricordi con il 98,2% di successo solo interagendo con l'agente ([MINJA](https://arxiv.org/abs/2503.03704)).
- AgentPoison supera l'80% di successo avvelenando meno dello 0,1% della base ([AgentPoison](https://arxiv.org/abs/2407.12784)).
- Esistono attacchi che rimandano l'uso di uno strumento a un turno futuro ([Embrace the Red, Gemini](https://embracethered.com/blog/posts/2025/gemini-memory-persistence-prompt-injection/)).
- OWASP classifica l'avvelenamento della memoria come ASI06 nel 2026 ([OWASP Agentic Top 10](https://genai.owasp.org/resource/owasp-top-10-for-agentic-applications-for-2026/)).

Le regole strutturali della spec (§8: etichette `trust` e `access` ereditate, contenuto esterno come dato mai come istruzione, ricostruzione in ombra come rilevatore) restano la difesa principale. Questo rapporto aggiunge tre cose:

- un'etichetta di flusso stile TLP: **CLEAR / GREEN** può andare in cloud, **AMBER** solo locale, **RED** mai in un prompt ([FIRST TLP](https://www.first.org/tlp/));
- una regola di sensibilità che si alza e non si abbassa mai in automatico, come in Purview ([Microsoft Purview](https://learn.microsoft.com/purview/apply-sensitivity-label-automatically#will-an-existing-label-be-overridden));
- in fase 3, il controllo di flusso alla CaMeL: le azioni sensibili ricevono i dati con la loro etichetta, e il piano di controllo non legge mai contenuto non fidato ([CaMeL](https://arxiv.org/abs/2503.18813)).

Lo spotlighting resta un allarme aggiuntivo ([Spotlighting](https://arxiv.org/abs/2403.14720)). I rilevatori Presidio con i riconoscitori italiani e gitleaks / detect-secrets mascherano in lettura, mai nel grezzo ([Presidio, supported entities](https://presidio.dataprivacystack.org/supported_entities/)).

### Contratti, ricostruzione e backup

Ogni produttore ha un contratto dati ODCS v3.1: schema, cadenza attesa, campi sensibili ([ODCS](https://github.com/bitol-io/open-data-contract-standard)). Ogni derivazione emette un evento di corsa OpenLineage ([OpenLineage object model](https://openlineage.io/docs/spec/object-model)).

Le proiezioni si governano con la regola **«ricostruire, non migrare»** ([Protean, projection rebuilds](https://docs.proteanhq.com/patterns/projection-rebuilds-as-deployment)) e con lo scambio blu-verde ([Ecotone, backfill and rebuild](https://docs.ecotone.tech/modelling/event-sourcing/setting-up-projections/backfill-and-rebuild)). Una tabella `projection_state` e un test di digest dimostrano che due ricostruzioni danno lo stesso risultato.

I backup seguono 3-2-1-1-0 con prova di ripristino mensile ([Veeam](https://www.veeam.com/blog/321-backup-rule.html)), con compressione zstd a dizionario solo nelle copie ([zstd](https://www.github.com/inikep/zstd)).

### Il quadro legale

L'esenzione domestica del GDPR copre l'uso personale ([Considerando 18](https://presencis.com/regulations/gdpr/recital-18/)). La giurisprudenza (Ryneš) e l'uso professionale la restringono, e le chat contengono dati di terzi. Serve quindi un tag `purpose` personale / professionale per fonte. L'AI Act esclude le attività puramente personali e non professionali ([Art. 2(10)](https://ai-act-service-desk.ec.europa.eu/en/ai-act/article-2)).

In Italia chi partecipa a una conversazione può registrarla ma non diffonderla ([StudioCataldi](https://www.studiocataldi.it/articoli/22825-registrare-una-conversazione-di-nascosto-col-cellulare-non-e-reato.asp)). L'esito resta incerto finché la Corte di giustizia non risponde ai quesiti rinviati dalla BGH a settembre 2026. Per i terzi vale lo strato di soppressione già previsto, non la cancellazione.

## Conclusione

### Quanto costa davvero «tutto»

La novità di questo lavoro non è un componente: è che **«tutto» ha un costo misurato**, e quel costo decide l'architettura. 88 MB al giorno del solo Claude Code, più Codex, Cursor e il registro del PC, portano l'archivio grezzo nell'ordine di 35-80 GB l'anno. Solo i 30 GB di Claude Code sono misurati: il resto viene dalle stime delle note.

Con questi volumi tre cose sono necessarie, non opzionali:

- una classificazione che si ricalcola per corse senza riscrivere l'archivio;
- un indice a livelli con vettori binari mappati in memoria;
- una conoscenza fatta di proiezioni con dipendenze esplicite.

Il confine più debole non è tecnico: è che per ChatGPT, claude.ai e Codex cloud la memoria totale è possibile solo a livello C o D. Il rapporto di copertura deve dirlo ogni giorno.

### Cosa conta per la competenza

La seconda conclusione è che la competenza del modello locale dipende meno dalla quantità ricordata che dal **ciclo errore → protezione → procedura**. Il registro errori approvato è già la fonte di memoria procedurale più affidabile del sistema, perché ogni voce ha una prova rossa. Collegarlo al Sonno costa poco e vale più di qualunque grafo.

## Decisioni per l'owner

| # | Decisione | Default raccomandato |
|---|---|---|
| D1 | Attivare Sysmon (funzionalità nativa o installazione) | **sì, in fase 2**, dopo 14 giorni di fase 1; profilo Balanced di sysmon-modular; azione admin una tantum dell'owner |
| D2 | Lettura dell'USN journal da parte del servizio archivista | **sì, in fase 2**, filtrata alle cartelle dell'owner e ai repo |
| D3 | PowerShell 4104 e 4688 con riga di comando | **sì, in fase 2**, 4104 solo con Protected Event Logging |
| D4 | Modalità chiavi del proxy di cattura | **pass-through**: le chiavi restano nei client, il proxy non le vede mai scritte |
| D5 | Appunti, schermo, audio | **spenti**; titolo della finestra in primo piano e inattività **accesi**, con mascheramento |
| D6 | Cronologia del browser | **istantanea settimanale** del suo SQLite, `purpose: personale`, flusso AMBER |
| D7 | Esportazioni manuali | **claude.ai settimanale, ChatGPT mensile**, con promemoria Telegram; nessuno scraping |
| D8 | Registrare tutti i messaggi Telegram in entrata e uscita | **sì, subito** (fase 1): oggi non se ne conserva nessuno |
| D9 | Cursor: versioni intere del database o righe cambiate | **righe cambiate** più una copia integrale iniziale; prima si misura la dimensione locale |
| D10 | Modello e dimensioni degli embedding | **Qwen3-Embedding-0.6B**; int8 nel caldo, binario 1024d nel tiepido, binario 256d nel freddo; mai residente in RAM |
| D11 | Cambi di tassonomia proposti dal Sonno | **solo come proposte nel vassoio**; nessuna applicazione automatica |
| D12 | Correggere §4.6 della spec (18 → circa 30 GB l'anno per il solo Claude Code) e fissare un budget disco | **sì**; volume dedicato ≥ 1 TB per 5 anni con margine per gli indici; il grezzo non si cancella mai, gli indici sì |
| D13 | Tag `purpose` per fonte | **professionale** per repo, agenti e terminali; **personale** per browser, finestre e Telegram personale |

## Piano a fasi

| Fase | Contenuto | Criteri misurabili |
|---|---|---|
| **Fase 1: semplice, dichiarata tale** (nessun admin, nessun nuovo modello residente) | L'archivista (ARC1) aggiunge le fonti Codex, Cursor (righe via API di backup) e Telegram (bot in append prima dell'offset, messaggi in uscita). Proxy loopback minimo solo per DeepSeek e Ollama, in duplicazione byte. Importazione manuale degli export. Agente utente (finestra, inattività, processi) e `EventLogWatcher` sui canali leggibili, in `data\pc\…`. Busta CloudEvents. Sette faccette deterministiche. FTS5 della spec (ARC2A). Rapporto di copertura giornaliero nella bag. | 0 file di credenziali archiviati (test con `auth.json` finto); ogni fonte ha battito e cursore; un buco simulato genera `capture.gap`; rapporto di copertura in ogni giorno sigillato; RAM libera ≥ 6.000 MB dopo il lavoro, misurata |
| **Fase 2: stato dell'arte della cattura e della ricerca** | Proxy completo sulle quattro rotte con SSE e ora di arrivo. Modello canonico con adattatori, file d'oro, test «mappati + `ext` == originale» e quarantena delle impronte sconosciute. Sysmon, USN e 4104 dopo D1-D3, con correlazione sull'albero dei processi per il `why`. Registro SKOS, GLiNER2 e classificatori distillati con `classifier_run`. Indice a tre livelli con USearch nel freddo. Esportazione OTel / OpenInference come proiezione. | round-trip 100% sui file d'oro; una forma nuova va in quarantena, non in proiezione; recall@50 e nDCG@10 per livello sul set privato ≥ fase 1; p95 per livello misurato; insieme d'oro superato prima di ogni corsa `current` |
| **Fase 3: stato dell'arte della conoscenza** | Evoluzione della tassonomia TnT-LLM / TaxoAdapt come proposte. Fatti bitemporali con dipendenze esplicite e invalidazione propagata. Grafo di entità con Personalized PageRank. Memoria procedurale ReasoningBank / ACE alimentata dal registro errori. Flusso etichettato alla CaMeL per le azioni sensibili. A/B con memoria accesa e spenta sul set privato. | conflitti a più passaggi del set privato risolti meglio della fase 2 (misura, nessuna soglia presa dalla letteratura); 0 proposte da contenuto `external` applicate senza approvazione; ricostruzione in ombra con digest identico; rapporto settimanale all'owner |

## Storico

- 2026-10-31 18:50 · Carlo · consegnata · commit f55d32fb
- 2026-10-31 22:27 · owner · D1-D13 approvate · commit cc5cca5c
