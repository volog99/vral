## ESITO: CON AVVISI
✅ 5  🟡 2  🔴 0 · base 93943bc (task/LEAKGUARD1) · head: 04babd0 + questo report
## SERVE DA TE
Su Windows: `powershell.exe -NoProfile -File scripts/tests/leak-guard-selftest.ps1` (criterio 4: ALL PASS, uscita 0). Qui non c'è 5.1: C7 ACL, T5, T6 e la pulizia girano solo lì.
## DETTAGLI
- ✅ Self-test (pwsh su Linux): uscita 0, "all PASS". Prima del fix R1 era rosso (exit 0, task registrato). La mutazione con Modify nella maschera fa FAIL C7 mask; togliere l'unregister fa FAIL R1.
- ✅ verify -Stage build: BUILD PASS, 0 errori, 0 warning. -Stage fast -NoRestore: exit 0. Classi Slow non eseguite.
- ✅ C7: la maschera ora usa gli stessi bit di scrittura dell'installer, con controllo statico. T5, T6 e la pulizia usano DirectoryInfo Get/SetAccessControl(Access).
- ✅ Installer: in una reinstallazione toglie il task vecchio prima della copia. Se il controllo dopo la copia fallisce, cancella copia e cartella file per file (niente se la cartella è un link), poi esce con 1. Il messaggio inizia con "after the copy".
- 🟡 Comportamento cambiato su richiesta del revisore (HIGH): se una reinstallazione fallisce, il guard non è più schedulato (fail closed).
- File: scripts/leak-guard/install-leak-guard.ps1 (+15/-2), scripts/tests/leak-guard-selftest.ps1 (+32/-5).
- Revisione: revisore-codice VERDICT: APPROVE. revisore-sicurezza: prima VERDICT: CHANGES (HIGH: task vecchio registrato dopo la cancellazione della cartella, 2 MEDIUM, 1 LOW), tutti corretti; dopo il nuovo giro VERDICT: APPROVE.
- 🟡 Aperto LOW: nessun test per "cartella diventata link tra i due controlli" (manca un seam; solo un admin può farlo).
