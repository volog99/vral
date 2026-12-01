# PROC1127D — posti di build e `fast -Changed` (rapporto cloud, 2026-11-27)

Ora le build sulla stessa macchina si mettono in fila: al massimo metà dei core compilano insieme, gli altri aspettano con `WAIT build slot`.
Il ciclo veloce `-Stage fast -Changed` esegue solo le classi di test toccate, ma torna al fast completo se cambia un file di sicurezza.
La revisione di sicurezza ha trovato tre modi di ingannare `-Changed` con nomi di file strani: tutti chiusi, ora la revisione è APPROVE.
Il gate completo ha un solo test rosso, `RepositoryRoadmapFileTests`, che dipende da `docs/ROADMAP.json` (non toccato da questa task): era già rosso.
Nessun push su altri rami, nessuna PR, nessun merge; `NEXT.md`, `ROADMAP.json`, `CHANGELOG-DECISIONS.md` non toccati.

## Cosa è cambiato
- `scripts/verify.ps1`, regione `# ---- PROC1127D build slots`: `-BuildSlots` (default max(1, core/2); `RYZHUK_VERIFY_BUILD_SLOTS` 1..64; valore non valido = exit 2), file `ryzhuk-build-slot-<k>.txt` nella cartella del lock (`CreateNew`), `WAIT build slot (n/N busy)`, `BUILD SLOT TIMEOUT` a `-LockTimeoutMinutes`, posto stantio ripreso solo con pid morto, mai kill; file non regolari (FIFO, link) = occupato. Stage `build`/`fast`/`test`, mai `all`.
- `verify.ps1` `Get-SecurityVerdict` + `Get-ChangedSelection`: liste git `-z --no-renames`; nomi con `-` iniziale, virgolette, `,`, CR/LF/NUL, `\` o ` -> ` = `fallback full (unsafe file name)`; poi `pick-reviewer.ps1` (percorsi `./…`): sicurezza = `fallback full (security path changed)`, errore = `fallback full (security check failed)`; poi `select-tests.ps1` invariato: `FAST CHANGED: <n> classes` / `0 classes (…)` / `fallback full (…)`.
- Nuovi self-test: `scripts/tests/verify-buildslot-selftest.ps1` (35 PASS), `scripts/tests/verify-changed-selftest.ps1` (27 PASS), portabili Linux/Windows.
- Documenti: `docs/process/PROCESSO.md` §5 (una riga ciascuno), `.claude/skills/batch-cloud/SKILL.md` (una riga), `docs/process/riuso/PROC1127D.md`.
- Il controllo dei binari vecchi (GATESTALE1) non è stato implementato qui; il codice nuovo è in funzioni separate per facilitare il merge.

## Revisione (revisore-sicurezza)
- Giro 1 REQUEST_CHANGES (299dac7): iniezione di parametri in pick-reviewer via nomi di file (`-SkillPath:x`), split su virgola, FIFO al posto di un file di posto → FIX1.
- Giro 2 BLOCK (0482561): il parser di `git status` toglieva le virgolette e spezzava su ` -> ` prima della guardia → FIX2 (`-z`).
- Giro 3 APPROVE WITH FIXES (d20370b): backslash ammesso dopo il passaggio a `-z`; rinomina committata senza test → FIX3.
- Giro 4 **Verdict: APPROVE**, Head d40487326de19b06e15e1eb608ee4c935874d32a. Residuo accettato (basso): corsa FIFO tra controllo e apertura, solo con un secondo utente locale su /tmp condiviso; seguito proposto: cartella per utente 0700 per lock e posti. Non verificati (nessun host Windows): Windows PowerShell 5.1 con NUL nell'output nativo, pwsh 7 su Windows.
- Nuove classi di rilievo per `RECURRING-FINDINGS.md`: iniezione di argomenti tramite nomi di file in uno script figlio; guardia che controlla i nomi dopo che il parser li ha già ripuliti; eccezione di escape sopravvissuta al passaggio a output grezzo.

## Verifica
- Self-test sul tip finale: verify-changed ALL PASS (27), verify-buildslot ALL PASS (35), exit 0.
- Gate completo (`scripts/verify.ps1`, su 0482561; i fix successivi toccano solo `-Changed` e i self-test): LINT PASS, BUILD PASS 0 warning, TEST FAIL 1/13640 = `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings` (`missing_field: phases[13].tasks[*].issues[0]` in `docs/ROADMAP.json`), identico al primo gate su 299dac7; preesistente sul ramo del lotto, da sistemare dal coordinatore insieme a ROADMAP.
- `verify-lock-selftest.ps1` (solo Windows) non eseguito.

## Errori
- ERRORE: `pwsh` non è nel PATH di bash in questo container (usare `powershell`) -> primo lancio dei self-test perso.
- ERRORE: brief del fix 2 con un criterio senza prova nominata -> `lint-brief` lo ha fermato; ogni criterio cita la sua prova.
