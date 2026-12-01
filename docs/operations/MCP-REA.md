# Server MCP REA (reverse engineering) nell'assistente locale

Stato: implementato (REA-ASSIST1, 2026-10-27); installazione reale non ancora eseguita su Windows.

**Cosa fa.** REA (`rea-agents` su npm, licenza MIT) è un server MCP di reverse engineering: l'assistente lo usa per analizzare un programma (binari, APK, traffico) e capire come funziona e come usarlo.

**Perché un installer.** La policy di lancio (`McpServerPin.CheckLaunchPolicy`) rifiuta `npx` e gli altri launcher di pacchetti; `node` può eseguire solo uno script che sta dentro `<data>\mcp-servers`. Quindi REA si installa lì, a versione fissata, e si registra come `node <rea.mjs> mcp`.

**Installazione** (Node `^22.23.4 || ^24.22.1 || >=26.12.1`, rete verso il registry npm):
```
powershell -NoProfile -File scripts/mcp/install-rea.ps1 -OwnerRoot "$env:LOCALAPPDATA\RyzhukAssistant\mcp-servers"
```
- `-OwnerRoot` è obbligatorio e deve essere esattamente la cartella `mcp-servers` della data dir dell'host che userà REA; `-Version` (default `6.8.0`) accetta solo `x.y.z`.
- Lo script crea `<OwnerRoot>\rea`, scrive un `package.json` con la sola dipendenza esatta, esegue `npm install --save-exact --no-audit --no-fund --ignore-scripts` (resta `package-lock.json` con gli hash), controlla versione installata e `rea.mjs`, e stampa su stdout solo il JSON per `POST /mcp/servers`. Non chiama l'API e non registra nulla.
- `-NodePath` / `-NpmPath` (facoltativi) scelgono node e npm; senza, usa i primi nel PATH. Il self-test li usa per gli stub.
- Codici di uscita: 0 ok, 1 installazione o controllo fallito, 2 argomenti errati o node non adatto.

**Registrazione.** Il pannello oggi non ha un modulo per i server MCP: si usa l'API. Salva l'output in un file (`| Out-File -Encoding ascii rea.json`: l'output è solo ASCII; `> file` in PowerShell 5.1 scrive UTF-16), aggiungi se vuoi `"tool_allowlist": [...]` con i nomi dei tool REA da permettere (vuota = nessun tool ammesso) e invialo con il token del proprietario a `POST /mcp/servers`; la richiesta passa dal gate di approvazione, che fissa il pin (hash di node e di `rea.mjs`).

**Aggiornamento.** Rilancia lo script con il nuovo `-Version`, poi riapprova sempre (il pin non copre tutto il pacchetto, vedi avvisi): `DELETE /mcp/servers/rea`, poi di nuovo `POST /mcp/servers` con il nuovo descrittore (`refresh` verifica solo il pin esistente: non basta). Controlla prima gli `engines` della nuova versione (`npm view rea-agents@<v> engines`): lo script verifica quelli di 6.8.0.

**Avvisi.**
- Manutentore singolo e numero di stelle anomalo rispetto all'età del progetto: trattalo come codice non verificato, tienilo con allowlist dei tool stretta.
- Non usare `rea-agents setup` né `rea update`: modificano le configurazioni degli agenti (Claude Code, Codex, ...) fuori dal controllo dell'assistente.
- Per default gli script di installazione delle dipendenze non girano: frida (che scarica un binario nativo) resta senza binding e i suoi tool non funzionano; i pacchetti precompilati (node-pty per il terminale) si installano. `-AllowInstallScripts` riattiva gli script: codice non fissato (le dipendenze indirette usano intervalli `^`) che gira con il tuo ambiente prima del gate; usalo solo se ti serve frida.
- Il pin copre solo node e `rea.mjs`, non `dist/` né `node_modules`: dopo ogni reinstallazione fai sempre `DELETE` + `POST` e riapprova, anche se `refresh` passasse.
- Nessun aggiornamento automatico: la versione cambia solo rilanciando lo script.

Self-test: `powershell -NoProfile -File scripts/tests/rea-assist1-selftest.ps1` (stub offline; il caso reale gira solo con node adatto e registry raggiungibile, altrimenti stampa `NOT RUN`).
