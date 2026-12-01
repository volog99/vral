# RZLEAKS1 — rz ram leaks (pool del kernel + handle per processo)
ESITO: ✅ fatto, gate verde, revisori senza rilievi bloccanti.
SERVE DA TE: 🟡 provare `rz ram leaks` una volta su Windows (le letture ctypes non sono mai state eseguite) e poi fare il merge.
- Base main 9bbe840; head 7730072 (+ questo report). Branch task/RZLEAKS1.
- verify.ps1 -Stage build: exit 0, "BUILD PASS (184.4s): 0 errors, 0 warnings". -Stage fast -NoRestore: exit 0, "Passed! - Failed: 0, Passed: 7225, Skipped: 34".
- `cd scripts/rz/tests && python -m unittest -q test_ram.LeakTests`: 13 test, OK. Suite rz completa su Linux: le stesse 36 FAIL/ERROR della base (test Windows: path, lancio, auto), nessuna nuova; la riga "OK" finale richiede Windows.
- Red-first: CLI `invalid choice: 'leaks'`, `Ram.__init__() got an unexpected keyword argument 'guard_dir'`, `unknown keys ram_leak_handles`. Mutazione dedup (if True) -> 2 FAIL (test_tick_emits_once..., test_tick_pool_alarm...), ripristinata.
- Criteri 1-6 coperti da LeakTests (leaks_reports..., suspects_strictly_above_threshold, tick_emits_once..., os_failure..., config_bounds, guard_last_reads_at_most_4k..., guard_missing_log...).
- File: scripts/rz/modules/ram.py, config.py, __main__.py, automazioni.toml (voce ram-perdite), rz.example.toml, tests/test_ram.py: 6 file, +359/-5. Supera il tetto di 300 righe (letture ctypes + test).
- Revisori: revisore-codice VERDICT: APPROVE (solo low). revisore-sicurezza VERDICT: CHANGES (solo low, niente di bloccante). Corretti: nomi di processo ripuliti (surrogati, bidi, C1) + test, ctypes.ArgumentError catturato, test sullo stato "unknown" della guardia.
- Aperti (low): guard.installed=true se esiste guard.log (contratto del brief; chiunque può creare il file in ProgramData, ma tocca solo il report); allarme pool emesso come leak_suspect name=kernel_pool pid=0; letture ctypes Windows (GetPerformanceInfo, NtQuerySystemInformation) mai eseguite su Windows: serve una prova locale di `rz ram leaks`.
- Classi RECURRING-FINDINGS: ok lettura limitata, ok nessun testo del log negli eventi, ok orologio finto, ok confini, ok mutazione; nuova classe proposta: i nomi letti dall'OS vanno ripuliti prima di JSON/terminale.
- Slow: nessuna classe Slow toccata. Perché non nel bot: è già nel bot (`rz`).
