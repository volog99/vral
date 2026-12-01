ESITO: ✅ spec AIUTO-LEGALE pronta sul ramo task/AIUTO-LEGALE-SPEC1, revisori APPROVE.
SERVE DA TE: rispondere a LEG-Q1..Q3 (§11) all'approvazione; il coordinatore inserisce la riga d'indice.
- FATTO: spec docs/superpowers/specs/2026-11-02-aiuto-legale-design.md (29630 byte). RESTA: inserire la riga d'indice (coordinatore).
- Base task/LACUNE-BASE f6981e95; head dopo le revisioni 578e675f (questo rapporto si aggiunge sopra).
- `python -I scripts/lint-spec.py <spec> --base f6981e95 --owns "" --uses "L3,L4,L6,L11"` exit 0: SPEC OK, nessun WARN.
- `scripts/verify.ps1 -Stage build` exit 0: BUILD PASS 0 errors, 0 warnings. `-Stage fast` NON eseguito: solo documenti; nessuna classe Slow toccata.
- `cloud-gitleaks.sh scan origin/task/LACUNE-BASE` exit 0 prima di ogni push: no leaks found.
- git diff --stat f6981e95: 1 spec (+ questo rapporto); DOCUMENTATION_INDEX non toccato.
- Riga d'indice proposta: `docs/superpowers/specs/2026-11-02-aiuto-legale-design.md` — AIUTO-LEGALE (LEG): segnali che serve un avvocato, termini in RIC, soglia del patrocinio da DOM e confronto con CAL, fascicolo per l'avvocato (bozza).
- Decisioni: LEG-D1 nessun parere legale (IOpinionGuard); LEG-D3 termine registrato subito da DOM+CAL in RIC, anche in marcia; LEG-D4/D6 soglia solo da DOM, cifre esatte da CAL.
- §11: LEG-Q1 fascicolo preparato da solo (A, p=0.7); LEG-Q2 redditi dei familiari non conservati (B, p=0.6); LEG-Q3 condivisione 30 giorni (A, p=0.65). Nessuna OD riaperta.
- Fonti: DM Giustizia 22/4/2025 (GU 159, 11/7/2025); CA Milano NDS 36/2025; L. 132/2025 art. 13; Reg. UE 2024/1689 (2024).
- Codice (ref.ps1): AssistantDataPaths.cs:5-190, EgressSanitizer.cs:11-559, ApprovalStore.cs:49-231, PolicyEngine.cs:5-325. Revisori: revisore-codice VERDICT: APPROVE (3 MEDIUM corretti); revisore-sicurezza VERDICT: CHANGES (1 HIGH) → corretto → VERDICT: APPROVE.
- Aperti (bassi): allegati scansionati da controllare (OCR o conferma owner) per il nome del datore; test LEG-S6 su credenziali.
- Conflitti: §10 propone ruoli DTZ Counterparty/Lawyer (L11), LEG come secondo produttore di `Official` (L24/CPA), Access in ITranslator (L30), operazione Difference in CAL (L4).
