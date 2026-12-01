# RAM Guard — bot che libera RAM chiudendo i processi inutili (design)

Stato: approvato e implementato (RAMGUARD1 done; nota 2026-10-26: `conhost` rimosso dalla deny list dopo la security review, il codice segue questa spec; soglie 85/75) · Data: 2026-10-16 · Task proposto: **RAMGUARD1** (Fase 10, fuori catena)
Approvato dal proprietario in chat (2026-10-16): approccio 1 (script Windows autonomo), DryRun iniziale, deny list nel
codice, **ambito: TUTTI i processi del PC dell'utente, non solo quelli del progetto**, chiusura automatica dei processi inutili.

## 1. Obiettivo e criteri di successo
Avere sempre la massima RAM libera sul PC, soprattutto per sessioni task e gate (il gate completo è stato ucciso dal
sistema per poca memoria). Il bot è **deterministico, senza LLM**.

Criteri di successo:
1. Sotto pressione di memoria il bot chiude, uno alla volta, i processi classificati «inutili» finché la RAM rientra
   sotto la soglia bassa; poi si ferma.
2. Non chiude mai un processo critico, interattivo, in primo piano, con audio attivo o che il proprietario ha protetto.
3. Un processo sconosciuto non viene mai chiuso per la sola euristica nella prima fase (vedi §4, livelli).
4. Ogni azione (anche in DryRun) è tracciata in un file di eventi JSONL senza riga di comando né segreti.
5. Arresto immediato con `ram-guard.off` o `ram-guard.ps1 -Stop`.

## 2. Architettura
Script PowerShell autonomo `scripts/ram-guard.ps1` (+ modulo `scripts/ram-guard/*.ps1`), avviato da attività pianificata
(accesso utente) o dal tray. Non dipende dall'host: funziona anche con l'assistente spento. L'host C# lo vede in sola
lettura (stato e ultimi eventi) — integrazione con pannello e audit = slice successiva, fuori da questa specifica.

File (cartella dati `%LOCALAPPDATA%\RyzhukRamGuard`, sovrascrivibile con `RYZHUK_RAMGUARD_DATA` per i test):
- `ram-guard.json` — configurazione del proprietario (soglie, liste, modalità).
- `events.jsonl` — eventi (append, rotazione a 5 MB, 5 file).
- `state.json` — contatori (kill nell'ultima ora, cooldown per nome).
- `ram-guard.off` — se esiste, il bot non agisce (osserva soltanto).

Unità (funzioni pure dove possibile, testabili senza processi reali):
| Unità | Scopo | Dipende da |
|---|---|---|
| `Get-MemoryState` | % RAM usata, MB liberi | `GlobalMemoryStatusEx` |
| `Get-ProcessFacts` | per ogni processo: nome, pid, percorso, sessione, utente, età, WS/private MB, CPU% recente, finestra visibile, in primo piano, audio, figlio di, servizio, firma | CIM, Win32 |
| `Test-Protected` | deny list fissa + protezioni dinamiche → `Protected(reason)` | facts |
| `Get-UselessScore` | livello e punteggio di inutilità | facts, config |
| `Select-Victims` | ordina e sceglie il prossimo | score |
| `Stop-Victim` | chiusura gentile poi forzata | OS |
| `Invoke-Cycle` | un ciclo: misura → decide → agisce → rimisura | tutto |

## 3. Ciclo e soglie
Ogni 10 s legge la RAM. `usata >= soglia_alta` (default 85%) per 3 letture consecutive → stato «pressione».
In pressione chiude **un solo** processo, attende 3 s, rimisura, ripete. Esce dalla pressione quando `usata <= soglia_bassa`
(default 75%). Isteresi: nessuna azione tra le due soglie. Limiti: massimo 6 chiusure/ora, cooldown 10 min per nome
(un processo che si rilancia da solo viene lasciato stare e segnalato).

## 4. Che cosa è «inutile» (senza LLM)
Si agisce solo su un processo che **non è protetto** (§5) e che rientra in uno di questi livelli, in ordine di fiducia:

- **Livello A — lista del proprietario** (`kill_list`): voci `{name, path?, min_age_min, condition?}`; condizione
  opzionale `orphan` (padre non più esistente) o `no_window`. Sempre ammesse.
- **Livello B — catalogo noto** `scripts/ram-guard/catalog.json` (versionato, rivedibile): categorie di processi in
  background di norma sacrificabili (aggiornatori, launcher in background, servizi cloud-sync di app non in uso, host
  di sviluppo orfani come `testhost`, `vstest.console`, `MSBuild` senza padre, `node` senza padre, `conhost` orfano).
  > **Nota che sostituisce il testo sopra (security review 2026-10-17):** `conhost` e' stato rimosso dal catalogo, perche'
  > chiuderlo uccide in modo indiretto i processi che condividono la stessa console. Solo una voce esplicita di
  > `kill_list` puo' riguardare `conhost`. Il testo originale resta per la storia.
  Ammesse solo se senza finestra visibile e inattive (CPU < 1% su 60 s) o orfane.
- **Livello C — euristica generica** (processi sconosciuti): candidato solo se **tutte** le condizioni: senza finestra
  visibile, non servizio, non in primo piano, nessun audio, nessuna connessione di rete in ascolto, CPU < 0.5% su
  5 min, età > 30 min, WS privato > `heuristic_min_mb` (default 300), avviato dall'utente corrente. Ordinati per MB.
  **Il livello C è spento di default** (`heuristic_enabled=false`): lo attiva il proprietario dopo aver letto il DryRun.

Ordine di sacrificio: A, poi B, poi C; dentro il livello per MB decrescenti.

## 5. Protezioni (non aggirabili dalla configurazione)
Un processo è **mai** toccato se:
- è nella deny list fissa nel codice: processi di sistema (`System`, `smss`, `csrss`, `wininit`, `winlogon`, `services`,
  `lsass`, `svchost`, `dwm`, `fontdrvhost`, `explorer`, `sihost`, `ctfmon`, `taskhostw`), Defender (`MsMpEng`,
  `NisSrv`, `SecurityHealth*`), `WindowsTerminal`, `OpenConsole`, shell dell'utente aperte con una finestra, driver e
  servizi GPU/audio (`audiodg`, `nvcontainer`, ecc.), il bot stesso e il suo processo padre;
- vive nella sessione 0 o appartiene a un altro utente, o è un servizio Windows;
- ha la finestra in primo piano, o una finestra visibile con input negli ultimi 5 min, o sessione audio attiva;
- tiene il lock del gate (`ryzhuk-verify-lock.txt`) o è discendente di un processo di build/test in corso;
- è nella lista `protect` del proprietario;
- è `next dev` o un server in ascolto di cui il proprietario non ha detto di poter fare a meno (la porta in ascolto
  protegge salvo voce esplicita in `kill_list`);
- ha percorso illeggibile (accesso negato) o non verificabile → trattato come protetto.
Una voce di `kill_list` che combacia con la deny list viene **rifiutata all'avvio** (il bot non parte e spiega perché).
Match sempre esatto su nome (case-insensitive) e, se indicato, percorso completo; mai caratteri jolly sul nome.
Dopo la selezione, e **subito prima di chiudere**, il bot rilegge i fatti del pid e ricontrolla nome, percorso e ora di
avvio (un pid riciclato non viene colpito).

## 6. Modalità e arresto
`mode`: `observe` (solo misura e log), `dryrun` (default alla prima installazione: logga cosa chiuderebbe), `active`.
Il passaggio a `active` richiede il comando esplicito `ram-guard.ps1 -Arm` (scrive la config e un evento `armed`).
Chiusura: `CloseMainWindow` + attesa 5 s; se vivo, `Stop-Process -Force`; i figli solo se il padre è in lista.
Con `ram-guard.off` o `-Stop` non agisce. Se l'host è attivo e in arresto di emergenza, il bot resta in `observe`.
Timeout e fallimenti: un errore su un processo viene registrato e il processo va in cooldown; il ciclo non si ferma.

## 7. Evidenza e notifica
`events.jsonl`, una riga per evento: `ts, type (pressure_on|pressure_off|would_kill|killed|kill_failed|skipped|armed|
refused_entry), ram_before, ram_after, name, pid, path, level, reason, mb, outcome`. **Mai** riga di comando, variabili
d'ambiente, titoli di finestra. Notifica Telegram breve in italiano (tg-panel legge `events.jsonl`, nessun LLM):
«Chiuso <nome> (<MB> MB): RAM 91% → 78%». Una sola riga per ciclo di pressione.

## 8. Test (red-first, fuori da processi reali dell'utente)
Self-test `scripts/tests/ram-guard-selftest.ps1` su cartella dati temporanea, `Get-ProcessFacts` sostituibile con
dati finti per i test puri:
1. isteresi e 3 letture consecutive; nessuna azione tra le soglie;
2. deny list vince su kill_list; voce vietata → rifiuto all'avvio;
3. ogni condizione di protezione (primo piano, audio, servizio, altro utente, lock del gate, porta in ascolto,
   percorso illeggibile) impedisce la chiusura;
4. `dryrun` e `observe` non chiudono nulla; `active` chiude solo dopo `-Arm`;
5. livello C spento di default; ordine A→B→C e per MB;
6. rimisura tra i kill; stop appena sotto la soglia bassa;
7. pid riciclato (stesso pid, altra ora di avvio) non viene colpito;
8. cooldown e limite orario; `ram-guard.off`;
9. kill reale solo su un processo figlio finto avviato dal test (`powershell -c Start-Sleep`, nome rinominato in temp);
10. nessun evento contiene riga di comando o titolo di finestra.

## 9. Rischi e mitigazioni
| Rischio | Mitigazione |
|---|---|
| Si chiude un'app che il proprietario stava usando | primo piano/audio/finestra con input recente protetti; livello C spento; DryRun iniziale; `-Arm` esplicito |
| Il catalogo noto è sbagliato per questo PC | catalogo versionato e rivisto; ogni voce con motivo; DryRun lo rivela prima |
| Perdita di dati non salvati | solo processi senza finestra visibile; chiusura gentile prima; app con finestra mai chiuse dai livelli B/C |
| Loop di rilancio | cooldown per nome, limite orario, segnalazione |
| Il bot stesso compromesso/abusato | niente rete, niente input esterno, config in cartella utente, deny list nel codice |

## 10. Fuori ambito
LLM; servizi Windows (non si fermano); pulizia di file; modifiche a Defender; integrazione con `PolicyEngine`, pannello
e audit dell'host (slice successiva); riavvio automatico dei processi chiusi.

## 11. Consegna
Un task, un worktree `.claude/worktrees/ramguard1`. Implementatore `script-implementer` (slice: 1 fatti+protezioni+
classificazione pure; 2 ciclo+azioni+eventi+installazione attività pianificata). Revisione `security-reviewer`
(opus) obbligatoria: termina processi. Gate completo una volta; README sezione «RAM Guard».

## 12. Decisioni aperte per il proprietario
1. Soglie 85% / 75% e 6 chiusure/ora: confermi?
2. Contenuto iniziale di `kill_list` e di `protect` (propongo: kill_list = `dotnet`/`testhost`/`vstest.console`/`MSBuild`/`node`
   orfani; protect = `next dev` di easybook, il tuo editor, browser).
3. Livello C (euristica generica su processi sconosciuti): resta spento finché non hai visto il DryRun per qualche giorno?
