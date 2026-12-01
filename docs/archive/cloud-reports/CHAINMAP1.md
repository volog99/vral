## ESITO: CON AVVISI
✅ 6  🟡 2  🔴 0
## SERVE DA TE
Criterio 3 del brief: vale solo il file di revisione più recente, o tutti? Basta un prefisso Head di 7 caratteri, o serve lo sha intero come in gate.py?
## COSA È CAMBIATO
base 00b1abc → head del codice 16822c5: scripts/integration-plan.ps1 (+140, solo lettura, solo ASCII), scripts/tests/integration-plan-selftest.ps1 (+157)
## CRITERI
✅ 1 params · ✅ 2 chain_order, independent_chains · ✅ 3 ready, no_file, head_mismatch, reject, forged_review, oversize_review · ✅ 4 over_cap · ✅ 5 unknown_branch · ✅ 6 read_only. Rosso prima: "FAIL params -- codes 64/64/64/64"; mutazioni rosse per over_cap e forged_review
## VERIFICHE
✅ selftest exit 0 ALL PASS · ✅ verify -Stage build exit 0 BUILD PASS 0 errors 0 warnings · ✅ -Stage fast -NoRestore exit 0 Passed 7456 Failed 0 · ℹ️ classi Slow e Windows PowerShell 5.1 non eseguite (container Linux, pwsh 7)
## REVISIONE
revisore-codice: VERDICT: APPROVE · revisore-sicurezza: VERDICT: APPROVE al 3° giro (corretti: righe divise come gate.py, output solo a fine calcolo, regex solo ASCII). 🟡 Aperti 2 medi, decisione tua: file più recente, prefisso Head di 7 caratteri; il brief li chiede, ma rz batch rifiuterebbe
## SEGRETI
gitleaks scan origin/main: no leaks found, prima di ogni push
