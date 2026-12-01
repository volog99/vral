# Regole Opus/Fable: niente sprechi, errori vicini a zero (owner 2026-10-27)

Fonti: code.claude.com/docs/en/{costs,sub-agents,best-practices,prompt-caching,model-config}.md;
platform.claude.com/docs/en/build-with-claude/prompt-engineering/{prompting-claude-opus-5,claude-prompting-best-practices};
anthropic.com/engineering/{multi-agent-research-system,effective-context-engineering-for-ai-agents}.

## A. Quando usare Opus/Fable (coordinatore)
1. Solo per lavoro che richiede giudizio: sicurezza, src non banale, progettazione, revisione. Ricerca di file/simboli = esploratore Haiku; passi meccanici = script.
2. Niente delega di ciò che si fa in poche chiamate; un subagente invece di tanti per lo stesso lavoro.
3. Modello ed effort decisi al lancio e mai cambiati durante la task (cambio = cache persa). Effort: high di default; xhigh solo sicurezza/design difficile; max mai senza motivo scritto.

## B. Brief (campi obbligatori, controllati da lint-brief)
1. Obiettivo + perché; File esatti con righe (`ref.ps1`/`context-pack.ps1`), mai "esplora il repo".
2. Fuori scope esplicito e frase di confine: "Consegna quanto chiesto, nient'altro; fermati prima di azioni oltre il brief" (Opus 5 tende ad allargare il compito).
3. Fonti/strumenti: quali file leggere, con quale comando cercare; tetto chiamate per tipo: ricerca puntuale 3-10, confronto 10-15, task di codice = Tetti letture/turni.
4. Ancoraggio: ogni affermazione su codice cita `file:riga` letta in questa sessione; "NON TROVATO" è una risposta valida, mai supporre che un simbolo esista.
5. Prova, non parole: ogni criterio chiude con il comando eseguito e la sua riga di esito.
6. Niente "ricontrolla/double-check/verifica due volte" nel testo: Opus 5 verifica già da solo e il comando gonfia i token; la verifica è il comando `Verifica`.
7. Rapporto a forma fissa e corta (<= 15 righe; subagente di ricerca <= 40).
8. Regole dure ripetute nel brief (il subagente non vede la conversazione): già nella parte fissa.

## C. Contesto lungo (niente perdite)
1. Task divise in parti <= 45 min, commit+push per parte; note di avanzamento nel report o in un file della task.
2. Mai leggere file interi grandi, bin/obj/TestResults o log grezzi: grep + Read con offset/limit; output lunghi filtrati da script.
3. Compattazione: la sezione "Compact instructions" di CLAUDE.md resta l'unica fonte.

## D. Cache
1. Prefisso fisso prima, parte variabile in fondo (parte fissa di make-brief identica byte per byte; il prompt cloud uguale fra lanci tranne il blocco TASK). Niente date, git status o ID nelle prime righe di un brief.
2. Lanci in parallelo dello stesso tipo: prima uno, poi gli altri dopo che il primo ha risposto (la voce di cache esiste solo dopo la prima risposta).
3. Server MCP e plugin stabili durante la sessione; restano in caricamento differito.
4. TTL 1h per sessione e subagenti (già in settings: promptCacheTtl/subagentPromptCacheTtl = 1h). Niente DISABLE_PROMPT_CACHING*.
5. Misura: la status line registra cache_read vs cache_creation; se la creazione resta alta, si cerca la causa nell'elenco delle invalidazioni (prompt-caching.md).
