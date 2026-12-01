# Piano COLLAUDO1 — collaudo completo dell'assistente sul PC del proprietario (2026-11-28)

Richiesta del proprietario (2026-11-28): «dopo accendo il PC e voglio che fai tutti i test dell'assistente direttamente sul PC; prepara un piano e il progetto per eseguire questa analisi; devi usare l'assistente e provare ogni sua funzionalità come se fossi io».

## In breve (per il proprietario)
- Claude si collega al tuo PC (solo alla cartella del progetto) e fa girare il collaudo da solo; tu devi solo accendere, aprire l'app Claude e approvare il collegamento.
- L'assistente viene acceso **su dati finti** in una cartella temporanea, con una porta diversa e una chiave nuova: i tuoi dati veri (`%LOCALAPPDATA%\RyzhukAssistant`) non vengono né letti né toccati, e l'assistente che usi tu, se è acceso, resta com'è.
- Nessun modello a pagamento: la chat si prova solo con i modelli locali, se sul PC ce ne sono; altrimenti quei passi risultano «saltati».
- Alla fine trovi un rapporto in italiano semplice: per ogni funzione «va», «non va» (con il motivo) o «saltata», più le foto del pannello. Ogni «non va» diventa un lavoro da fare.

## Cosa fai tu
1. Accendi il PC, apri l'app Claude desktop: Impostazioni → Claude Code → Remote Control, e condividi la cartella del progetto RyzhukAssistant (non la cartella utente).
2. Quando Claude chiede di collegarsi, approvi.
3. Lasci il PC acceso circa 2 ore (la prova completa dei test da sola dura 45–60 minuti).
4. Alla fine, se vuoi, fai i pochi controlli «a occhio» che il rapporto elenca (sono quelli che un programma non può giudicare, per esempio se un testo si legge bene).

## Fasi
| Fase | Cosa | Come | Durata |
|---|---|---|---|
| 0 | Preparazione | il coordinatore fa `git fetch` e una copia pulita di `main` in una cartella di lavoro del collaudo (`git worktree`, nessuna modifica ai tuoi file); poi `scripts/collaudo-pc.ps1 -Fase 0`: versioni di .NET, Node, Git, Chrome/Edge, spazio su disco e RAM | 5 min |
| 1 | Tutti i test su Windows | `scripts/verify.ps1` completo, comprese le classi `Slow` che girano solo su Windows (mai provate nel cloud) | 45–60 min |
| 2 | Autoprove degli script | tutti gli `scripts/tests/*selftest*` e i test Python di `scripts/rz`, compresi `proc6-selftest` e il test delle giunzioni di `test_docs_links` | 10 min |
| 3 | Prova del pannello | `scripts/smoke-panel.ps1` con Chrome o Edge veri, con le foto di ogni lente | 5 min |
| 4 | Giro «da proprietario» | `scripts/collaudo/tour-proprietario.ps1`: assistente acceso su dati finti; prima ogni pagina di lettura (tutte le rotte `GET` della tabella del filtro di fiducia, senza parametri), poi gli scenari del proprietario nel catalogo `scripts/collaudo/scenari.psd1` | 15–20 min |
| 5 | Rapporto | `docs/collaudo/2026-11-28-pc.md` (italiano semplice, VA / NON VA / SALTATA per funzione, prime righe dell'errore, foto in `docs/collaudo/foto/`), poi un lavoro per ogni «non va» | 10 min |

## Scenari del giro «da proprietario» (fase 4)
Ogni scenario è una sequenza di richieste come le farebbe il pannello, con il controllo del risultato:
1. Salute e stato: `/health`, stato dell'assistente, battito.
2. Arresto di emergenza e ripresa: ferma, controlla che le azioni vengano rifiutate, riprendi con la modalità di prima.
3. Ricordi: crea, cerca (anche «perche» → «perché»), correggi, «Dimentica» (deve archiviare, mai cancellare), ripristina; due ricordi contraddittori → «in conflitto».
4. Permessi reali: spegni la scrittura della memoria → il salvataggio è rifiutato con il messaggio in italiano; riaccendi.
5. «Prova un permesso» (simulazione della regola, senza eseguire).
6. Approvazioni e decisioni: elenco, approva e rifiuta su elementi creati dallo scenario.
7. Missioni: crea un piano «da confermare», conferma, controlla lo stato.
8. Riepiloghi: mattino (carte), settimana, «Perché?» di una missione.
9. Registro delle azioni: `GET /audit` con filtri; le voci di fiducia non compaiono.
10. Fiducia: stato del filtro e delle zone.
11. Spesa: tetto e previsione.
12. Chat: una domanda semplice, solo se c'è un modello locale (`-ModelloLocale`); altrimenti SALTATA.
13. Pannello (fase 3 più passi guidati): chat al centro, «Mentre dormivi», «Piano da confermare», palette Ctrl K, scheda Approvazioni, scheda Salute.

## Regole di sicurezza (sempre)
- Variabili `RYZHUK_ASSISTANT_DATA`, `RYZHUK_ASSISTANT_PORT`, `RYZHUK_ASSISTANT_MISSIONS_DIR` (e le altre cartelle) puntate a una cartella temporanea nello stesso processo; il collaudo rifiuta di partire se la cartella dati coincide con quella vera.
- Si fermano solo i processi avviati dal collaudo (per PID); la cartella temporanea si cancella alla fine.
- Nessuna chiamata a modelli esterni o a pagamento; nessun workflow GitHub (DEC-033).
- Il rapporto non contiene la chiave, percorsi della cartella utente o testi dei ricordi veri.

## Progetto (cosa si costruisce prima, nel cloud)
- COLLAUDO1A: `scripts/collaudo-pc.ps1` (orchestratore delle fasi 0–5, parametri `-Fase` (le fasi da fare), `-ModelloLocale`, `-Uscita`) e `scripts/collaudo/tour-proprietario.ps1` con la passata su tutte le rotte di lettura e il rapporto; autoprova in una cartella usa e getta.
- COLLAUDO1B: il catalogo `scripts/collaudo/scenari.psd1` con gli scenari 1–12, ognuno provato contro un assistente vero su dati finti nel cloud (Linux) prima del PC.
- Revisione indipendente (revisore-codice) e merge in `main`, così sul PC basta `git pull`.

## Esito
| Data | Esito |
|---|---|
