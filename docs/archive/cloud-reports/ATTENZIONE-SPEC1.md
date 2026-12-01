## ESITO: COMPLETATO
✅ 7  🟡 0  🔴 0 — spec attenzione scritta e rivista; base task/UMANO-BASE c6a1d4aa, head spec 86444bb4
## SERVE DA TE
Approvare la spec e AP1-AP4 (k=3 fisso; approvazioni fuori dal budget §6.6; stanchezza come costo; inibite visibili): previsione A per tutti
## COSA È CAMBIATO
- docs/superpowers/specs/2026-11-02-attenzione-design.md (nuova, 15 sezioni, 27 KB); docs/DOCUMENTATION_INDEX.md:79 (+1 riga)
## VERIFICHE
- verify.ps1 -Stage build exit 0: BUILD PASS 0 errori 0 warning; ref.ps1 su 18 simboli (6 non trovati, dichiarati)
- verify.ps1 -Stage fast -NoRestore: Failed 0, Passed 8441, Skipped 34 (classi Slow non eseguite: nessuna toccata, diff solo docs)
- gitleaks scan origin/task/UMANO-BASE: no leaks found
## REVISIONE
- revisore-codice: APPROVE (high 0; 2 medium corretti: SwitchCost contato due volte, ambito Fatigue)
- revisore-sicurezza: CHANGES (high 0); M1 canale senza perdite per le Mandatory, M2 tetti per sorgente esterna, L1-L2: tutti corretti
## NOTA
Fonti: Butlin 2023, Goldstein e Kirk-Giannini 2024, Dossa 2024, Liu 2023, Gupta 2024, Kuo 2026. Nessun conflitto con le sorelle. Da proporre a RECURRING-FINDINGS: segnale obbligatorio su bus con perdite; numero del modello che raggiunge una soglia di codice.
