# PROC1127C — prova del rosso (`scripts/red-proof.ps1`)

Nuovo script che controlla se i test di una task sanno davvero fallire. Prende il commit `test:` della task e lo prova da solo, prima del codice.
Lo compila in una copia temporanea (il worktree della task non viene toccato) ed esegue solo i test che quel commit ha aggiunto o cambiato.
Ogni test esce come `RED-ASSERT` (compila e fallisce: prova buona), `RED-COMPILE` (non compila: prova debole) o `GREEN` (passa già: non prova nulla).
L'uscita è 0 solo se ogni classe cambiata ha almeno un `RED-ASSERT` e nessun `GREEN` resta senza spiegazione (una riga `regression guard` nel brief).
Si usa da solo oppure dentro il pack di revisione (`review-pack.ps1 -RedProof`); la skill `ciclo-revisione` lo cita al passo 3.

## Cosa è cambiato
- `scripts/red-proof.ps1` (nuovo): `-Repo <worktree> [-Base <ref>] [-Head <ref>] [-Brief <path>]`; uscite 0/1/2; worktree temporaneo staccato, rimosso sempre (`finally`).
  Righe: `RED-ASSERT`, `RED-COMPILE`, `GREEN`, `GREEN-GUARD`, `OLD-PASS count=N` (test vecchi verdi, solo conteggio), `NO-TEST-COMMIT`, `NO-RESULTS`, `NO-RESULTS-CLASS`, ultima riga `RED-PROOF OK|FAIL`.
- `scripts/tests/red-proof-selftest.ps1` (nuovo): repo git usa e getta con uno stub di `verify.ps1` (mai la build vera); casi per ogni esito, per i rilievi di revisione e controllo di pulizia dei worktree dopo ogni caso.
- `scripts/review-pack.ps1`: switch `-RedProof` (spento: pack identico a prima) che aggiunge la sezione `## Red proof`; scelta dell'interprete `powershell.exe`/`powershell`/`pwsh` per pick-reviewer (su Linux si rompeva; Windows invariato).
- `.claude/skills/ciclo-revisione/SKILL.md`: una riga al passo 3.
- `docs/process/riuso/PROC1127C.md`: ricerca di riuso (riuso interno: `Read-Trx` di verify.ps1, `Get-DeclaredTypes` di select-tests.ps1).
- Non toccati: `NEXT.md`, `docs/ROADMAP.json`, `CHANGELOG-DECISIONS.md`, `docs/process/briefs/TESTA.txt`, `scripts/verify.ps1`. `lint-automazioni.ps1`: `AUTOMAZIONI OK` senza registrazione (non è uno script del demone).

## Revisione (revisore-sicurezza, 8 giri; verdetto finale APPROVE, testa 59a6975)
- Giro 1 (454c5d9): trx di un'altra esecuzione letto come proprio (M1), classe con soli Skipped saltata (M2), test vecchi contati (M3), guard troppo largo (L1).
- Giro 2 (64c53c0): forma del diff dipendente da attributi/config (N1), tipi annidati (N2), righe `[` (N3), test a due passate (N4), trx con metodi non dichiarati (N5).
- Giri 3-7 (12ac8e8, 7ad0820, 89ad034, 79684f8, 64c3171): casi del lessico C# riga per riga che davano un `RED-PROOF OK` falso (CR isolati, stringhe verbatim/raw/interpolate su più righe, `#if`, `diff.interHunkContext`, classi non riconosciute, attributi in lista). Correzione strutturale al giro 5: ogni dubbio rende il file `UNPARSED` e allora contano tutti i risultati delle sue classi; conteggio grezzo degli attributi `[Fact]/[Theory]` contro i test del trx (`MISSING-TESTS`).
- Giro 8 (59a6975): APPROVE; scansione dei 607 file di `tests/`: nessuno ha una forma che dia un OK falso.
- Ogni giro di correzione: implementatore nuovo, casi del self-test committati prima e rossi (righe citate nei rapporti).
- Oltre il tetto di 2 giri del `ciclo-revisione`: proseguito perché ogni rilievo era un OK falso dimostrato da una sonda; dopo il giro 7 i casi esotici restano come limiti noti, non bloccanti (lo script è una prova per il revisore, non un gate).
- Scelta: il TEMP del processo figlio NON viene cambiato (su Linux il mutex con nome di .NET e il file del lock di verify stanno lì).

## Verifiche
- Self-test: `powershell -NoProfile -File scripts/tests/red-proof-selftest.ps1` → `ALL PASS`, uscita 0 (alla testa finale).
- Esecuzione reale (build vera) sul commit `test:` 3e2e08c del ramo TESTSPEED2 (merge f86f1b6): alla testa finale 59a6975: 4 file `UNPARSED`, 82 `GREEN`, `OLD-PASS count=28`, `RED-PROOF FAIL`, uscita 1; worktree temporaneo rimosso. Esito corretto: quei commit `test(speed):` velocizzano test esistenti, non sono un rosso.
- `powershell -NoProfile -File scripts/verify.ps1 -Stage build` → `BUILD PASS (115.6s): 0 errors, 0 warnings` (testa finale 59a6975).
- `-Stage fast` NON eseguito: il ramo non cambia `src/`, `tests/` né `android/`.
- `scripts/prepr.ps1` → `PREPR OK` (serve un `main` locale da `origin/main`).

## Dimensione
- Diff della task: 5 file, +1037 righe (script 527 righe, self-test 448): ben oltre il tetto di ~400 righe, per i 7 giri di correzione. Candidata a una semplificazione futura (vedi la prima lezione).

## Limiti noti (dal giro 8)
- Euristiche C# basate su righe: test ereditati da una classe base in un file non cambiato, stringhe verbatim/raw su più righe → possibile `FAIL` su una task corretta, mai un `OK` falso.
- Un commit `test:` che ha solo cancellazioni conta tutti i metodi del file come cambiati.
- Falso `MISSING-TESTS` (fail closed) su 5 file reali con espressioni come `[MemoryForms.Fact, ...]` (es. `tests/Ryzhuk.Assistant.Tests/Memory/MemorySchemaV2Tests.cs:148`): rilievo opzionale O1, non corretto.
- `[SkippableFact]`/`[SkippableTheory]` (46 file) non contati; un test cambiato saltato a runtime (solo Windows su Linux) non viene stampato.
- Un file `UNPARSED` (es. con `"""`) stampa `GREEN` per tutti i test verdi delle sue classi: nell'esecuzione reale 4 file su 5 lo erano.
- Forme esotiche (trucchi del lessico, alias degli attributi xUnit, Unicode insolito): elencate nella revisione, non bloccanti.

## Lezioni
- Un'euristica testuale su C# non eguaglia mai il compilatore: per uno strumento di prova decidere presto il ripiego "non analizzabile = tutto conta", invece di rincorrere i casi (7 giri spesi).
- Un controllo fail closed su testo grezzo va provato anche sull'albero reale `tests/`, non solo su sonde sintetiche.
- Un file temporaneo condiviso (trx) di un'altra esecuzione non va mai letto come risultato proprio: identità piena + ambiguità = fallimento.
- Un verdetto che salta un elemento senza dati da contare deve fallire, non passare.
- L'uscita di `git diff/show` dipende da attributi e configurazione: negli script usare `--no-color --no-textconv --no-ext-diff --text`.

## Copia lineare PROC1127C2 (2026-11-27, sul lotto `task/BATCH1127C`)
- Ramo `task/PROC1127C2` da `origin/task/BATCH1127C`, commit della task ricopiati in ordine. Unico conflitto: `.claude/skills/ciclo-revisione/SKILL.md` passi 3-5; tenuto il testo di PROC1127B (una sola regola dei giri di correzione, PROCESSO §3 passo 4) più la frase di red-proof al passo 3. `review-pack.ps1`, `red-proof.ps1` e self-test identici alla versione approvata.
- Self-test `ALL PASS` (uscita 0); `verify.ps1 -Stage build` → `BUILD PASS (117.5s): 0 errors, 0 warnings`; fast NON eseguito (nessun cambio in `src/`, `tests/`).
- Revisione mirata della risoluzione (revisore-sicurezza): APPROVE. Compatibile col `verify.ps1` del lotto (guardia binari vecchi, posti di build, `-NoLint`, `-StageBelowMB`). Nota facoltativa: un timeout dei posti di build compare come `RED-COMPILE` (la prova fallisce comunque).
