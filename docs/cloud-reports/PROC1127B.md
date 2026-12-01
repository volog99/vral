Ogni incarico per un agente ora riceve al massimo 15 avvisi scelti per la sua area (sicurezza, test, script...), invece delle ultime 8 lezioni a caso.
Tra gli avvisi ci sono sempre i 7 controlli "di base" dell'elenco dei difetti ricorrenti, più quelli che riguardano i file della task.
C'è ora un solo tetto per la grandezza di una task: 400 righe di modifica, test compresi, scritto in un solo posto (PROCESSO.md §3); il numero è una decisione del coordinatore e puoi cambiarlo.
Il controllo prima della revisione (`prepr.ps1`) stampa `DIFF <n>/400` e si ferma oltre il tetto, salvo una riga `Deroga: <motivo>` che il revisore giudica.
C'è una sola regola per le correzioni: primo giro allo stesso agente, dal secondo un agente nuovo; le due skill la citano.

# PROC1127B — brief mirato (studio voce 4) e tetto di diff unico (studio voce 10)

base origin/task/BATCH1127B (1678b21) · branch task/PROC1127B2 (copia lineare di task/PROC1127B, rifatta sul lotto aggiornato) · 26 file, +739/-48 (oltre il tetto, vedi Deroga)

## Cosa è cambiato
- Nuovo `scripts/brief-context.py` (stdlib, deterministico): aree dai `Rule files` e dai file del brief (anche percorsi assoluti POSIX/Windows, file in SECURITY-PATHS → sicurezza); sceglie al massimo 15 righe: tutte le voci `Always` di RECURRING-FINDINGS, fino a 4 lezioni dell'area (più recenti prima), poi voci delle sezioni pertinenti e per parole chiave. Mappa delle parole chiave documentata nello script. Usato da `brief-from-body.py` (`{{ERRORI}}`) e `plan-brief.sh` (al posto delle 15 lezioni e del blocco checklist intero, ~170 righe). La riga `Checklist (...)` sta dentro ErroriNoti (lint-brief la accetta).
- Tetto unico: `Tetto di diff: 400 righe` solo in PROCESSO.md §3 (riuso escluso); citato da TESTA.txt (una riga), template dei brief, plan-brief.sh, skill ryzhuk-task (e ANNEX, storico marcato superato), ciclo-revisione, batch-cloud, RECURRING-FINDINGS, METODO-CONFRONTO, R2.
- `scripts/prepr.ps1`: legge il tetto dalla base (`git show <Base>:docs/process/PROCESSO.md`, mai dal branch), conta righe aggiunte+tolte + file non tracciati, attributi git presi dalla base (`--attr-source`, git ≥ 2.40), binario senza NUL = `DIFF BINARY` (fail closed); `Deroga:` solo nell'ultimo commit sopra la base o nel `-Brief`, maiuscola esatta. Base senza tetto = exit 2. Nei lotti: `-Base task/<BATCH>` (ramo locale).
- `scripts/integration-plan.ps1`: niente più `$Cap` scritto; legge lo stesso tetto da `<Main>:PROCESSO.md` ed esclude il riuso.
- Regola unica di correzione in PROCESSO §3 passo 4 (giro 1 stesso implementatore via SendMessage se vivo; dal giro 2 agente nuovo; dopo 2 giri falliti sullo stesso punto diagnosi/sessione nuova §15); R4, ryzhuk-task e ciclo-revisione la citano.

## Prove (comandi eseguiti)
- `python3 -I scripts/tests/test_brief_context.py` → `Ran 10 tests ... OK`.
- `powershell -NoProfile -File scripts/tests/prepr-selftest.ps1` → `ALL PASS`; `integration-plan-selftest.ps1` → `ALL PASS`; `pv2-agents-selftest.ps1` → `ALL PASS`.
- `scripts/verify.ps1 -Stage build` → `BUILD PASS (134s): 0 errors, 0 warnings` (nessun C# toccato; nessuno script del gate toccato, quindi niente gate completo).
- `scripts/check-docs.ps1`: stesso output della base (avvisi già presenti); `check-instruction-drift.ps1` → `DRIFT OK`.
- `flow1-selftest.ps1`: 2 FAIL già presenti sulla base (non causati da questa task).

## Revisione
- revisore-sicurezza r1 REQUEST_CHANGES (2 medi: conteggio azzerabile con `.gitattributes`; base `origin/main` sbagliata nei lotti; 4 bassi) → fix giro 1 (stessi implementatori) → r2 REQUEST_CHANGES (1 basso-medio: base remota `origin/task/<BATCH>`; 1 opzionale: tetto duplicato in integration-plan) → fix giro 2 (implementatore nuovo) → r3 APPROVE (Head f7ca301) → copia lineare su BATCH1127B (2 conflitti di testo in LEZIONI e RECURRING-FINDINGS, tenuti entrambi i lati) → r4 APPROVE (Head df8a39b; 1 nota bassa applicata: i figli creano anche `task/<BATCH>` locale).
verdict: APPROVE
- Sul ramo lineare (df8a39b): `verify.ps1 -Stage build` → `BUILD PASS (139.1s): 0 errors, 0 warnings`; `-Stage fast -NoRestore` → `TEST PASS fast`, `Failed: 0, Passed: 10657, Skipped: 34`.
- Deroga: questa task introduce il tetto e lo supera (723 righe: due fette + due giri di fix); accettata dal revisore (r2, F4).

## Da controllare su Windows
- `prepr.ps1`, `integration-plan.ps1` e i self-test su Windows PowerShell 5.1 (provati solo con pwsh 7 su Linux); git su Windows ≥ 2.40 (serve `--attr-source`).
- Fino al merge in `main`, `prepr.ps1` con la base di default `origin/main` esce con 2 ("diff cap not found"): atteso, sparisce col merge.

## Errori (registrati)
- Coordinatore: il body citava il segnaposto ErroriNoti nei criteri e lo script lo ha sostituito anche lì → lezione in LEZIONI.md.
- Implementatore: helper PowerShell che ritorna un solo elemento come stringa → lezione. Revisore: heredoc bloccato dall'hook → lezione.
- Nuove classi in RECURRING-FINDINGS: conteggio diff azzerato da attributi git; base di gate remota mentre il ramo è solo locale.
