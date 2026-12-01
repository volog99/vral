DOCLINT1L3 — il controllo dei collegamenti nei documenti non guarda più fuori dal progetto: fatto e approvato.
Prima, una cartella del progetto che punta altrove (collegamento o giunzione di Windows) faceva controllare o leggere file fuori dal progetto.
Ora un collegamento che passa da una cartella collegata è segnalato «fuori dal progetto», e le cartelle collegate non vengono più lette.
Per i documenti normali non cambia nulla: sull'albero vero restano gli stessi 15 collegamenti rotti di prima.
Da verificare su Windows: il test con una giunzione vera (qui non si può eseguire).

Verdict: APPROVE (revisore-sicurezza, round 3, head ec2b1bc; review: docs/cloud-reports/DOCLINT1L3-review.md)

## Spec breve
- In `scripts/rz/docs.py`, dopo `_resolve` (contenimento lessicale) e prima di qualsiasi controllo di esistenza: percorrere i componenti da `real_root` verso il bersaglio con `os.lstat`; componente mancante → bersaglio rotto; collegamento simbolico o giunzione (decisione sul risultato di `lstat`: S_ISLNK o FILE_ATTRIBUTE_REPARSE_POINT, valida anche su Python 3.11) → `(outside repo)`, fail-closed.
- Nessuna chiamata al filesystem su percorsi fuori dal progetto; `realpath` non si usa sul bersaglio.
- Round di revisione: anche la scansione (`_md_files`) salta una cartella di primo livello collegata, le sottocartelle collegate e i file .md collegati (stesso `_is_link`), con `followlinks=False`.

## Evidenze
- Commit: 0d01f20 riuso · c7cdb2e spec · bfc9714 test rossi · 2d14fe5 correzione · 94f98d1 e ec2b1bc correzioni della revisione.
- Rossi: «AssertionError: 1 != 0 : ['LINKS OK 1 files']» (criteri 1-2), «1 != 0 : ['LINKS OK 2 files']» (criterio 3); giunzione simulata «LINKS OK 2 files»; cartella di primo livello collegata «LINKS FAIL 1»; sottocartella collegata con `islink` cieco «LINKS FAIL 2».
- cmd: `python3 -m unittest test_docs_links -v` (da `scripts/rz/tests`) → `Ran 36 tests ... OK (skipped=1)` (il saltato è il test Windows con giunzione vera: NON eseguito).
- cmd: `python3 -I scripts/rz docs --links` sull'albero vero → `LINKS FAIL 15` prima e dopo.
- cmd: `python3 -m unittest discover` in `scripts/rz/tests` → 24 failures / 12 errors, identici sul ramo base (preesistenti su Linux, non di questa task).
- cmd: `scripts/verify.ps1 -Stage build` → `BUILD PASS: 0 errors, 0 warnings`; `-Stage fast -NoRestore` → `Passed: 11220, Failed: 0` (nessun C# toccato da questa task).
- Revisione: round 1 CHANGES (giunzioni su Python 3.11, registro sonde, cartella di primo livello collegata), round 2 CHANGES (sottocartelle-giunzione in `os.walk`), round 3 APPROVE.
- Rischio Windows non di sicurezza: se %TEMP% è un percorso corto 8.3, il registro delle sonde dei test può segnalare percorsi interni; eseguire una volta `test_docs_links` sul computer del titolare.
