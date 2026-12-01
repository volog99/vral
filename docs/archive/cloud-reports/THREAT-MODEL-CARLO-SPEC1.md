## ESITO: CON AVVISI
✅ 7  🟡 1  🔴 0 — spec #101 THM scritta (30211 byte), base 30400024 → task/THREAT-MODEL-CARLO-SPEC1
## SERVE DA TE
Approvare §11: Q1 regola dei due fuori da C25 (A, p=0.7); Q2 rischi accettati rivisti a 6 mesi (A, p=0.65); Q3 registro obbligatorio (A, p=0.75); Q4 registro nel repo (A, p=0.85). Coordinatore: aggiungere `docs/security/` a SECURITY-PATHS prima della fase 1 (§10.19).
## COSA È CAMBIATO
- docs/superpowers/specs/2026-11-03-threat-model-carlo-design.md (nuova, registro T01-T22 su OWASP Agentic + SAIF); questo rapporto. DOCUMENTATION_INDEX non toccato.
- Riga d'indice proposta: `| docs/superpowers/specs/2026-11-03-threat-model-carlo-design.md | THREAT-MODEL-CARLO (#101): modello delle minacce su OWASP Agentic e SAIF, registro T01-T22 con test di copertura | bozza |`
## VERIFICHE
✅ lint-spec.py --uses L9,L10,L19,L20,L25,L32 → exit 0 «SPEC OK», nessun WARN · ✅ verify -Stage build → «BUILD PASS: 0 errors, 0 warnings» · ✅ -Stage fast -NoRestore → «Failed: 0, Passed: 8441, Skipped: 34»; classi Slow non eseguibili qui · ✅ 25 simboli con ref.ps1 (es. ApplyLethalTrifecta PolicyEngine.cs:283-313)
## REVISIONE
revisore-codice: VERDICT: CHANGES, 5 rilievi medi/bassi corretti · revisore-sicurezza: VERDICT: CHANGES (1 alto, minacce mancanti) → corretto, ri-revisione VERDICT: APPROVE
🟡 Aperti: mancano righe nei confini per esecuzione privilegiata UIA (§10.3), regola dei due #102 (§10.4), catena di sviluppo (§10.18)
Decisioni: THM-D1 due tassonomie in un registro; THM-D3 confine solo deterministico; THM-D5 copertura come test. Fonti: OWASP Agentic (2025), SAIF (2023, 2025), arXiv 2510.09023, 2506.08837, 2503.18813 (2025)
## SEGRETI
✅ gitleaks: no leaks found
