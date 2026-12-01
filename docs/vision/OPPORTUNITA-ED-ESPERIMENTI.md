# Opportunità ed esperimenti — definizione

Definizione delegata dal proprietario il 2026-10-16 («Definisci tutto tu… deve trovare lui quelle più interessanti e provare»).
Decisione del coordinatore; estende `docs/archive/vision/PIANO-INTEGRAZIONE-VISIONE.md` V2/V3/V5/V6/V8. Vedi DEC-028.
Stato: §1-2 implementati da TASK-045e (registro, scout, punteggio); §3-§6 sono progetto per TASK-047a/047b; §7 vincola tutto.
Questo documento è input di progetto, non prova di implementazione.

## 1. Che cosa è un'opportunità
Un modo concreto e legale di produrre ricavo INCASSATO (mai «fatturato» o «potenziale») che l'assistente può eseguire in gran
parte con le proprie capacità (software, automazioni, contenuti digitali, ricerca) o con risorse che richiede (§5).
Categorie (elenco aperto; lo scout può aggiungerne di nuove che rispettino le regole):
1. servizi su commissione (automazioni, siti per piccole attività, bot Telegram, integrazioni AI, script) tramite piattaforme freelance;
2. prodotti digitali (template, strumenti, plugin, estensioni, mini-SaaS, dataset) su marketplace;
3. contenuti (guide, mini-corsi, newsletter a pagamento) costruiti su ciò che l'assistente sa già fare;
4. concorsi e bounty a premio (bounty open source, competizioni dati/ML, hackathon con premi).

Proprietario 2026-10-16 (sostituisce bozze precedenti): «Tu non impostare nessun limite. Insegnerò io il buon senso secondo le mie
regole.» Il coordinatore NON fissa soglie, esclusioni o tetti. I limiti vengono solo dal registro delle REGOLE DEL PROPRIETARIO (§6).
Unico pavimento fisso (non un limite di business, ma integrità di costruzione): l'assistente non compie atti illegali né inganna o
froda persone. In codice è `OpportunityLegalityFloor` (elenco deterministico di tipi di attività palesemente illegali o ingannevoli,
dopo normalizzazione Unicode), eseguito come `IOpportunityRuleCheck`; le regole del proprietario (047a) si aggiungono come altri check.

## 2. Come le trova e le ordina (scout, settimanale + su richiesta)
Ricerca web (stack 045; SearxNG locale, Docker avviato su richiesta) -> candidate -> punteggio deterministico 0-100 salvato con i
link di evidenza. Il LLM propone i valori, la formula decide; ogni valore mostra la sua fonte.

Formula (`OpportunityScore.Compute`): `denom = max(1, costo + ore_proprietario × 15)`; `ratio = ricavo_90g × probabilità / denom`;
`base = 100 × ratio / (ratio + 1)`; `punteggio = base × 1/(1 + giorni_al_primo_euro/90) × (0,5 + 0,5 × fit) × (1 − 0,5 × rischio)`,
arrotondato a 2 decimali, limitato a 0-100. La scomposizione è mostrata al proprietario.

Regole di costruzione (sicurezza, SEC1): il testo del web è non fidato e passa SOLO da `QuarantinedExtractor` (schema chiuso,
interi limitati); i link di evidenza vengono dal report della ricerca, mai dal modello; servono almeno 2 domini distinti; le
domande di ricerca sono modelli fissi nel codice; lo scout non contatta nessuno, non spende, non si registra a nulla.
Registro: SQLite (`assistant.db`), storico delle variazioni di punteggio solo in aggiunta (trigger che impediscono UPDATE/DELETE).
Stati: candidate / shortlisted / rejected / experimenting (quest'ultimo solo via 047a). API solo proprietario.
Le prime 5 vanno nel pannello («Opportunità») e nel riepilogo del mattino.

## 3. Come le prova (047a) — esperimento = missione di livello 4 entro i limiti 044b
Esperimento = ipotesi, metrica di successo (EUR incassati o proxy misurabile come cliente pagante / risposta qualificata), budget,
scadenza e condizioni di stop scelti dall'assistente entro le regole del proprietario. Proposto con approvazione/rifiuto a un tocco
(pannello + Telegram). Le azioni a nome del proprietario (spesa, contatto, pubblicazione, iscrizione, impegno) vengono richieste
una per una con motivo, costo e beneficio atteso finché nessuna regola del proprietario le copre (stato iniziale: nessuna regola,
quindi chiede). Se il proprietario nega la spesa: percorso a budget zero. Alla scadenza: mantieni / scala / chiudi con i numeri;
decisione e lezione in memoria di lavoro; i risultati alimentano il punteggio successivo. Ogni esperimento appartiene a un obiettivo
(es. Mac Studio) e la pagina del budget mostra la distanza dal traguardo.

## 4. Ordine dei task
045e scout + punteggio + registro + pannello/riepilogo -> 047a esperimenti (entità, approvazione, limiti, mantieni/scala/chiudi)
-> 047b ciclo commerciale (offerta minima, materiale demo, elenco prospect, bozze di messaggi inviate solo con approvazione,
contatti->conversioni->incassato) -> 046 orchestratore. Ognuno 2-4 slice; security-reviewer per 047a/047b.

## 5. Richieste al proprietario (presenza umana, capitale, strumenti, software, account, qualsiasi cosa)
L'assistente non tratta mai una risorsa mancante come vicolo cieco: apre una richiesta con cosa serve, perché (quale opportunità/
esperimento), istruzioni passo-passo in italiano (cosa cliccare/firmare/dire, quanto tempo), costo, beneficio atteso, scadenza e
alternativa in caso di rifiuto. Tipi: human_action, capital, tool_or_software, access, other. Risposta a un tocco sì / no /
parziale (pannello «Richieste» + bottoni Telegram); ogni risposta è in audit e in memoria di lavoro. Su no/parziale o nessuna
risposta entro la scadenza continua da solo con la migliore alternativa gratuita/open source/a budget zero e registra la scelta;
può richiedere di nuovo solo con nuove evidenze. Implementato in 047a insieme agli esperimenti (security-reviewer).

## 6. Registro delle regole del proprietario («buon senso» insegnato dal proprietario)
Le regole le scrive solo il proprietario (pannello «Regole» + Telegram /regola), in italiano semplice, ciascuna con id, testo,
ambito, data; l'assistente trasforma ogni regola in un controllo strutturato (mostrato al proprietario per conferma prima
dell'applicazione), lo applica a punteggio, esperimenti, richieste e azioni, cita l'id della regola quando agisce o rifiuta e, se
una situazione non è coperta, chiede e propone una nuova regola. Il proprietario può modificare/revocare ogni regola; storico in
audit; mai scritte dall'assistente. Costruito in 047a con §5 (security-reviewer).

## 7. Chi esegue (proprietario 2026-10-16, vincolante; vedi `docs/archive/vision/MIGLIORAMENTI-2026-10-16.md` §0)
Il modello locale è solo il cervello (memoria, regole, instradamento, scelta dell'esecutore, approvazioni, riassunti brevi,
verifica). Ricerca di scouting, offerte, contenuti, codice e ogni passo complesso girano su esecutori esterni (Claude Code/API,
OpenAI/ChatGPT, altri strumenti), mai tentati prima in locale. Chiavi/abbonamenti mancanti -> richiesta al proprietario (§5).
