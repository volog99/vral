> Superseded: list of 2026-10-16, progress now in docs/ROADMAP.json; current rules: docs/ROADMAP.json
# Miglioramenti Ryzhuk Assistant — ricerca 2026-10-16
Fonti: inventario repo (main 2026-10-16, 42/52 task, gate 4124/0) + ricerca web 2025-2026 (Anthropic, OWASP, MCP spec,
CaMeL/DeepMind, Meta, Ollama, OpenTelemetry). ★ = essenziale. Esclusi quelli già presenti (backup cifrato, audit, emergency
stop, safe mode, approvazioni Telegram, routing base, memoria semantica, SSRF guard).
Stato: APPROVATO TUTTO dal proprietario 2026-10-16 ("Approvo tutti i miglioramenti e consigli"). Ordine vincolante in fondo.

## 0. Architettura decisa dal proprietario (2026-10-16) — vincola tutto il resto
"Il locale deve essere il cervello [...] ma per eseguire le task [...] deve usare Claude, chat gpt e qualsiasi altro strumento
utile senza che provi a fare cose complicate che poi fallisce visto hardware piccolo."
- CERVELLO LOCALE (Ollama, piccolo e veloce): memoria e regole, smistamento dei compiti, scelta dell'esecutore, conferme e
  approvazioni, sintesi brevi, estrazione strutturata, controllo dei risultati con verifiche deterministiche, comunicazione con te.
- ESECUTORI ESTERNI: tutto ciò che è ragionamento lungo, codice, ricerca profonda, scrittura di qualità, piani complessi ->
  Claude (Claude Code, API), ChatGPT/OpenAI (API, Codex), altri strumenti/servizi utili. Il locale non "prova prima".
- Chiavi/abbonamenti mancanti (es. OpenAI) -> richiesta a te con costo e beneficio (OPP-DESIGN §5); senza, usa ciò che c'è.

## A. Affidabilità (non sbaglia, non si blocca, non perde lavoro)
A1 ★ Banco di prova della qualità (eval): 50-100 compiti campione con esito verificabile, rieseguiti a ogni modifica e a ogni
   cambio modello; metrica pass^k (stesso compito riuscito k volte su k). Oggi manca del tutto. (Inspect AI/promptfoo come modello)
A2 ★ Esecuzione durevole delle missioni: ogni passo salvato su disco, ripresa dal punto esatto dopo crash/riavvio/spegnimento.
A3 ★ Chiave di idempotenza su ogni azione con effetti (pagamento, invio, pubblicazione): un retry non la ripete mai due volte.
A4 ★ Watchdog per missione: heartbeat, timeout per passo, rilevatore di loop (stesso strumento+argomenti N volte), blocco -> ti avvisa.
A5   Retry con backoff + circuit breaker su Ollama, web, Claude (Polly / Microsoft.Extensions.Resilience).
A6   Verificatore di completamento: un passo è "fatto" solo se un controllo (test, stato, file) lo conferma, non se il modello lo dice.
A7   Eventi persistenti: oggi la cronologia SSE (2000 voci) si perde al riavvio.
A8   Controllo integrità SQLite (WAL + integrity_check) nel doctor e prova di ripristino automatica mensile su cartella temporanea.

## B. Qualità del modello locale (piccolo ma preciso)
B1 ★ Output strutturati: Ollama `format` con JSON schema + temperatura 0 + validazione/ritentativo -> quasi zero JSON rotti dai 4-7B.
B2 ★ Smistatore per complessità (non cascata): regole + classificatore piccolo decidono "semplice -> locale" o "esecuzione ->
   esterno" PRIMA di iniziare; il locale non tenta mai compiti complessi. Si appoggia al routing esistente (042b).
B3   Pochi strumenti per chiamata (5-8, scelti dinamicamente): i modelli piccoli peggiorano con tanti strumenti.
B4   Modello locale scelto per velocità e affidabilità su compiti brevi (smistare, estrarre, confermare), misurato col banco A1.
B5   Autoverifica: seconda passata con checklist sulle risposte importanti.
B6   Lato Claude: prompt caching del prefisso fisso e batch API per lavori non urgenti (-50%).

## C. Memoria e apprendimento
C1 ★ Lezione dopo ogni missione/esperimento (cosa ha funzionato, perché, regola proposta) + consolidamento settimanale
   (unisce doppioni, scarta il vecchio, promuove lezioni ricorrenti a procedure).
C2   Tre memorie distinte: episodica (cosa è successo), semantica (fatti/preferenze con fonte e data), procedurale (procedure/skill).
C3   Ricerca ibrida parole+significato (FTS5 + vettori, sqlite-vec) con riordino: meno ricordi persi.
C4 ★ Protezione dalla memoria avvelenata: ciò che arriva dal web è marcato "non fidato" e non diventa mai regola senza di te.
C5   Il tuo registro "Regole" (OPP-DESIGN §6) come memoria di prima classe, citata in ogni decisione.

## D. Pianificazione e autonomia
D1 ★ Piano esplicito per missione (passi, criteri di successo, strumenti, budget) salvato, rifatto se un passo fallisce.
D2   Passi piccoli adatti al contesto del modello locale; una decisione per chiamata.
D3   Autonomia graduale per tipo di azione: dopo N approvazioni pulite propone di non chiedere più quel tipo (decidi tu), retrocede se incidente.
D4 ★ Ticket "serve un umano" (captcha, KYC, 2FA, firma, fondi) con istruzioni passo-passo e ripresa automatica quando hai fatto.

## E. Sicurezza (protegge te e i tuoi soldi, non limita le opportunità)
E1 ★ Difesa da prompt injection per un agente che legge il web: chi legge contenuti esterni non ha strumenti; chi ha strumenti non
   legge contenuti esterni (Dual-LLM / CaMeL, DeepMind 2025).
E2 ★ Regola del due (Meta) / "lethal trifecta": mai insieme nello stesso passo dati privati + contenuto non fidato + invio all'esterno
   senza la tua approvazione. Facile da mettere nel PolicyEngine.
E3   Gettoni di capacità monouso per azione (host ammesso, importo massimo, destinatario).
E4   Controllo uscite di rete: blocco esfiltrazione via link/immagini nelle risposte.
E5   Segreti mai nel contesto del modello: li inietta lo strato strumenti (DPAPI/Credential Manager).
E6   Test di red-team (casi di injection stile AgentDojo) dentro il banco A1.
E7   Sicurezza MCP: versioni bloccate, allowlist per server, allarme se cambia la descrizione di uno strumento.
E8   Sandbox più forte per lavori di codice e comandi (Windows Sandbox / Docker senza rete).

## K. Esecutori (nuovo, dalla decisione §0)
K1 ★ Registro esecutori: un'unica interfaccia per Claude Code, Claude API, OpenAI API/Codex, altri servizi; per ciascuno
   capacità, costo, limiti, credenziale (nel credential store, mai nel contesto). Il cervello sceglie per tipo di compito e budget.
K2 ★ Pacchetto compito standard verso l'esecutore: obiettivo, contesto minimo dalla memoria, criteri di successo, budget, formato
   risultato; il risultato torna al cervello che lo verifica (A6) e lo salva in memoria.
K3   Fallback tra esecutori (Claude non disponibile/limite raggiunto -> OpenAI -> altro) e confronto qualità/costo per tipo di
   compito, aggiornato dai risultati.
K4   Uso degli abbonamenti già pagati (Claude Code) prima delle API a consumo, dove possibile.

## F. Nuove capacità
F1 ★ Provider di ricerca collegato (SearxNG locale, 045d): oggi la ricerca funziona solo con URL dati a mano.
F2 ★ Client MCP (SDK C# ufficiale): accesso a centinaia di strumenti pronti; e server MCP per farsi usare da Claude Code.
F3 ★ Pagamenti sicuri: carta virtuale con tetto deciso da te, mai la tua carta vera; ogni spesa nel registro (Stripe Issuing / AP2).
F4   Automazione browser via albero di accessibilità (Playwright), profilo isolato per compito.
F5   Email/calendario (Gmail/Graph) in sola lettura, bozze invece di invii finché non approvi.
F6   Voce locale reale: whisper.cpp + Piper/Kokoro + openWakeWord (task 023).
F7   Visione/computer use solo come ultima spiaggia per siti senza API.
F8   Microsoft.Extensions.AI come pipeline unica Ollama+Claude (logging, cache, tracing, function calling).

## G. Soldi ed esperimenti
G1 ★ Lezioni di Project Vend (Anthropic): prezzo minimo fisso, niente sconti non approvati, registro clienti/contabilità,
   revisione periodica da un secondo agente.
G2   Portafoglio di piccole scommesse con perdita massima per esperimento decisa da te.
G3   Controllo ToS/legale automatico prima di automatizzare una piattaforma (evita ban).

## H. Osservabilità e costi
H1 ★ Tracciamento OpenTelemetry GenAI: una traccia per missione (modello, token, strumenti, durata) visibile in locale
   (Aspire dashboard o Phoenix). Si vede perché ha fatto una cosa.
H2   Budget token/EUR per missione e per giorno applicati dal codice, avviso all'80%.
H3   Cache delle chiamate idempotenti LLM/web.
H4   Revisione settimanale dei fallimenti: ogni errore diventa un nuovo compito del banco A1.

## I. Auto-miglioramento
I1 ★ Modifiche a prompt/procedure proposte dall'assistente come diff, accettate solo se il banco A1 non peggiora e tu approvi.
I2   Procedure come skill su file (formato Agent Skills), caricate solo quando servono.

## J. Uso quotidiano
J1 ★ Avvio con un clic + pannello senza token (USE1, già in coda).
J2   Copia di backup fuori dal PC (restic/Kopia, chiave di recupero tenuta da te) + runbook di ricostruzione.
J3   Installer/aggiornamento firmato (033).

## Ordine suggerito (dopo 044b)
USE1 (J1) -> K1/K2 registro esecutori + B2 smistatore + B1 output strutturati -> A1 banco qualità -> E1/E2 difesa injection (prima che legga il web in autonomia) ->
F1 ricerca collegata -> 045e -> A2-A4 durevolezza/watchdog con 047a -> D4 ticket umano + C1 lezioni con 047a -> H1 tracing ->
K3 fallback esecutori -> F2 MCP -> F3 pagamenti (con 047b) -> resto.
