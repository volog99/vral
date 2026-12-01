DOCS2B: il controllo dei collegamenti nei documenti ora passa: 0 errori sull'albero vero.
Due soli file sono esenti per nome esatto: CHANGELOG-DECISIONS.md (decisioni immutabili) e il metodo del proprietario, che resta letterale.
I loro collegamenti rotti non spariscono: sono contati e stampati come «LINKS HISTORICAL 8», senza far fallire il controllo.
I problemi di sicurezza (collegamento fuori dal progetto, file illeggibile) fanno fallire anche in quei due file.
Verdict: APPROVE (revisore-sicurezza, round 2 sui commit di fix; Head 1469818; round 1 APPROVE WITH FIXES su 450d600)

## Cosa è cambiato
- `scripts/rz/docs.py`: `HISTORICAL` (due percorsi esatti, una ragione ciascuno), `NOT_MISSING`; `run_links` divide i problemi in un solo passaggio, stampa `LINKS HISTORICAL n` prima della riga finale; codice di uscita 1 solo per i problemi non storici.
- `scripts/rz/tests/test_docs_links.py`: 6 test nuovi (conteggio storico, non nasconde un errore vero, solo percorso esatto, fuori progetto fallisce, illeggibile fallisce, tempo lineare con 40000 collegamenti rotti).

## Evidenza
- Rosso: ed819a9 `AssertionError: 0 != 1 : [... 'LINKS FAIL 2']` (2 test); 28bc1b7 `AssertionError: 10.04 not less than 2.0 : took 10.0s` (lineare).
- Il test «illeggibile» era già verde: mutazione provata (togliere "(unreadable)" da `NOT_MISSING`) → `FAIL: test_unreadable_historical_file_still_fails`, poi ripristinata.
- `python3 -m unittest test_docs_links` (in `scripts/rz/tests`): `OK` (35 test). `unittest discover`: 24 failures / 12 errors / 19 skipped, identici alla base task/DOCS2 (preesistenti su Linux).
- `python3 -I scripts/rz docs --links`: `LINKS HISTORICAL 8`, `LINKS OK 174 files`, uscita 0.
- Review: round 1 1 low-medium (filtro quadratico) e 1 low (illeggibile senza test), entrambi corretti; round 2 APPROVE (test lineare rosso a 28bc1b7 con 8.1 s, mutazione «illeggibile» rossa); nuova riga in `RECURRING-FINDINGS.md`.
