Rapporto COLLAUDO1B (in italiano semplice).
Ho corretto i difetti trovati dalla revisione di COLLAUDO1A e ho aggiunto i 12 scenari "da proprietario" al giro.
Sull'assistente vero (dati finti, Linux): 11 scenari VA, 1 SALTATA (la chat, perche' manca il modello locale), 0 NON VA.
Alla fine di ogni giro l'arresto di emergenza e' ripreso, la modalita' di prima e' tornata e la scrittura della memoria e' di nuovo accesa (letture finali nel catalogo).
Non provato: Windows PowerShell 5.1, il PC vero, la creazione di una missione vera (serve un archivio git consentito e un agente di codice).

# Dettagli tecnici
Commit: 0418ce24 `fix: COLLAUDO1A review` (giro di correzioni, prima), poi il commit degli scenari.
File: scripts/collaudo/scenari.psd1 (nuovo, solo dati), collaudo-lib.ps1 (motore degli scenari, utilita' di processo), tour-proprietario.ps1, scripts/collaudo-pc.ps1, scripts/tests/collaudo-selftest.ps1 (71 controlli, ALL PASS).

## Correzioni della revisione (ognuna vista rossa, poi verde)
- MAGGIORE 1 (il giro non prova nulla se la chiave e' rifiutata o risponde un altro): dopo l'attesa si ricontrolla HasExited e GET /status con la chiave deve dare 2xx, altrimenti il giro si ferma; fase 4 NON VA se nessuna pagina da' 2xx. Rosso: `FAIL phase-4-verdict-needs-at-least-one-VA-and-no-NON-VA -- threw: The term 'Get-CollaudoEsitoGiro' is not recognized`; `FAIL tour-writes-no-token-file-and-checks-the-host-is-alive-and-answers-2xx -- returned False`.
- MAGGIORE 2 (cartella temporanea): niente file della chiave, attesa dell'uscita del processo (WaitForExit 5 s) e rimozione con nuovi tentativi, scadenza propria del giro (-DurataMassimaSec = timeout fase - 120 s) cosi' il timeout dell'orchestratore non lo uccide prima della pulizia. Rosso: `FAIL remove-dir-retries-until-the-files-are-released -- threw: The term 'Remove-CollaudoDir' is not recognized`, `FAIL stop-tree-waits-until-the-process-is-really-gone`, `FAIL deadline-helper-fires-only-after-the-limit`.
- MINORE 3 (variabili ereditate): Clear-CollaudoEnv toglie ogni RYZHUK_ASSISTANT_* all'inizio di orchestratore e giro. Rosso: `FAIL env-scrub-runs-first-in-collaudo-pc.ps1 -- clear -1 set -1`, `FAIL env-scrub-removes-every-RYZHUK_ASSISTANT-variable...`.
- MINORE 4 (smokeFatto): solo se la fase 3 e' VA (Get-CollaudoCostruito). Rosso: `FAIL phase-3-green-is-the-only-way-to-skip-the-build-in-phase-4 -- threw: ... Get-CollaudoCostruito`.
- MINORE 5 (-Uscita con spazio e barra finale, WindowStyle): ConvertTo-CollaudoArgomento + ConvertTo-CollaudoFullPath tolgono la barra; WindowStyle solo su Windows (Test-CollaudoWindows). Rosso: `FAIL argument-quoting-plain-spaces-quotes-and-trailing-backslash -- threw: ... ConvertTo-CollaudoArgomento`, `FAIL child-receives-a-path-with-a-space-and-a-trailing-separator-intact`, `FAIL windowstyle-flag-follows-the-platform-not-just-not-IsLinux`.
- MINORE 6 (lettura del corpo con timeout): Task.Wait con il tempo che resta. UNVERIFIED in rosso: su .NET Core il token di annullamento di SendAsync ferma gia' anche la lettura, quindi il controllo `http-stalled-body-honours-the-request-timeout` passa anche col codice vecchio; la correzione serve a .NET Framework (Windows PowerShell 5.1), che qui non c'e'.
- MINORE 7 (timeout dei figli e dati veri): `child-timeout-kills-the-child-and-the-grandchild` prova la morte di figlio e nipote (Linux: Get-CollaudoFigli cammina l'albero con pgrep -P). Rosso con mutazione (albero non fermato): `gid=29577 alive=True` (nipote ancora vivo). Il giro non parte mai sulla cartella vera nei test: opzione -SoloVerifica che esce prima di creare o avviare qualsiasi cosa; rosso: `FAIL tour-solo-verifica-on-a-fake-dir-exits-0-and-creates-nothing -- exit 0 TOUR pagine 97...` (col vecchio codice il giro partiva davvero).
- MINORE 8 (solo nota): DatiProva che e' una cartella madre di quella vera, un nome corto 8.3 o una giunzione non e' rifiutato (solo prova interna); i registri dei figli su 5.1 sono OEM ma letti UTF8 (accenti storti negli estratti).

## Scenari (giro completo, porta 8842, stessa riga di comando di COLLAUDO1A)
Pagine: 97, VA 91, RISPOSTA ATTESA 5, NON VA 1. Scenari: VA 11, NON VA 0, SALTATA 1.
| N. | Scenario | Esito |
|---|---|---|
| 1 | Salute e stato | VA |
| 2 | Arresto di emergenza e ripresa con la modalita' di prima (manual, stop, ripresa, manual, poi supervised) | VA |
| 3 | Ricordi: crea, cerca, correggi, dimentica (archivio), ripristina | VA |
| 4 | Permessi veri: scrittura memoria spenta (403 con messaggio italiano), riaccesa | VA |
| 5 | Prova un permesso | VA |
| 6 | Approvazioni e decisioni (nega e approva su voci create dallo scenario) | VA |
| 7 | Missioni: elenco, rifiuto di un archivio non consentito (422); creazione vera SALTATA (serve archivio git e agente) | VA con 1 passo saltato |
| 8 | Riepiloghi: mattino, settimana, perche' di un'approvazione; perche' di una missione SALTATO | VA con 1 passo saltato |
| 9 | Registro: filtri, nessuna voce trust.* | VA |
| 10 | Fiducia | VA |
| 11 | Spesa: tetto e previsione | VA |
| 12 | Chat | SALTATA: nessun modello locale richiesto |

Prima di aggiustare il catalogo erano NON VA il 3 e il 4 (forma sbagliata dei dati: la preferenza vuole `preference_class`; il corpo di PATCH /permissions perdeva la lista di un solo elemento). Sono errori del catalogo, corretti (il secondo con un test: `capture-is-substituted-in-the-path-the-body-and-keeps-a-one-element-array`).
Risultato del prodotto da riportare: GET /memory risponde 503 `ryzhuk_os_unavailable` (dipende da Ryzhuk OS, assente nel cloud). Sono RISPOSTA ATTESA: GET /memories/search e /working-memory/search (422 senza testo), GET /identity/diff (400), GET /policies/simulate (400 senza parametri), /assistant/login (403).
Nessun passo ha chiesto una prova del proprietario: PATCH /permissions, DELETE /emergency-stop e approva sono andati con la chiave del proprietario su questo assistente (nessuna zona configurata).

## Verifiche
- `powershell -NoProfile -File scripts/tests/collaudo-selftest.ps1`: ALL PASS (71 PASS).
- Mutazioni viste rosse sul motore: Pulizia ignorata, `FAIL a-failing-step-stops-the-scenario-but-the-cleanup-steps-still-run`; passo Salta contato NON VA, `FAIL SALTATA-is-never-counted-as-NON-VA`.
- Dopo il giro: pgrep Ryzhuk.Assistant.Host vuoto, nessuna cartella /tmp/ryzhuk-collaudo-*, nessuna stringa lunga tipo chiave in giro-lettura.* e rapporto.
- La cartella dati vera su Linux (~/.local/share/RyzhukAssistant) esiste ma i file sono datati 11:35-11:46, prima dei miei giri (12:4x): non e' opera mia.
- prepr: DIFF 431/400 (oltre il tetto: motore, catalogo e controlli nuovi); unico motivo del FAIL.
- I controlli "a testo" (il giro non scrive file di chiave, usa Get-CollaudoEsitoGiro, ordine di Clear-CollaudoEnv) leggono il sorgente: sono deboli; il comportamento vero e' provato dal giro completo.

## Resta
- Windows PowerShell 5.1 e PC vero: NON ESEGUITO. Fase 1 (verify completo): NON ESEGUITA. Fase 3 su Linux: non rilanciata.
- Missione vera e "perche'" di una missione: SALTATI qui, da provare sul PC con un archivio consentito.
- Chat (scenario 12): da provare con -ModelloLocale.

ERRORE: ho provato -SoloVerifica sul vecchio giro: i parametri sconosciuti di uno script senza CmdletBinding finiscono in $args e il giro e' partito davvero -> prima di un seam nuovo verificare che il parametro esista.
ERRORE: ordine delle chiavi di una hashtable non deterministico in un confronto di JSON -> confrontare con Contains.
Perche' non nel bot: collaudo senza modello, passo gia' script.
Checklist: default produzione = giro completo ok; segreti assenti = grep sul giro + masking nel test del Markdown ok; failure path = a-failing-step... ok; cancellazione/concorrenza = timeout dei figli ok; input strano = argomenti con spazio e barra ok; conteggi audit n/a; red-first ok (sopra, MINORE 6 UNVERIFIED); filtro vuoto n/a; guard-git n/a.
