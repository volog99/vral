## ESITO: ✅ spec PAT scritta, SPEC OK, due revisori APPROVE, ramo task/PATENTE-ESTERA-SPEC1 pushato.
## SERVE DA TE: ℹ️ rispondere a PAT-Q1..Q3 (§11) e approvare la spec; il coordinatore inserisce la riga d'indice.
FATTO: spec docs/superpowers/specs/2026-11-02-patente-estera-design.md (24513 B, max 30720). RESTA: approvazione owner, riga d'indice dal coordinatore.
Base task/LACUNE-BASE f6981e95; head spec f05a4194 (questo rapporto aggiunge un commit). Diff: 1 file spec + questo rapporto (git diff --stat f6981e95).
Comandi: lint-spec.py --owns "" --uses "L3,L5,L17,L28" exit 0 «SPEC OK», 0 WARN; verify.ps1 -Stage build exit 0 «BUILD PASS 0 errors, 0 warnings»; -Stage fast -NoRestore exit 0 (solo doc, src/tests non toccati); gitleaks scan «no leaks found». Classi Slow non eseguite (nessun codice).
Riga d'indice proposta: | `docs/superpowers/specs/2026-11-02-patente-estera-design.md` | PATENTE-ESTERA (PAT): conversione patente extra-UE art. 135 CdS e scadenze, spenta di default (OD4); bozza |
Decisioni: PAT-D1 spenta, accesa solo con OwnerProof (OD4); PAT-D2 accordo solo da IDomainCorpus (L3) con validità, assente/scaduto ⇒ serve l'esame; PAT-D5 termine art. 135 come ancora in DeadlineRegister (L5) calcolata da CAL.
§11: PAT-Q1 residenza ignota A chiedere p=0.7; PAT-Q2 tutte le categorie A p=0.65; PAT-Q3 piano dei passi come obiettivo A p=0.6.
Fonti: Dir. (UE) 2025/2205 (2025); circolari MIT prot. 9671 e 11782 (2026); MIT accordo Italia-Moldova (2025); Provincia TN scheda conversione (2026). Circolari MIT lette solo da riassunti (sito MIT HTTP 503): §10.7.
Codice: CapabilityCatalog.cs:3-25, CapabilityRegistry.cs:3-12, AuditLedger.cs:16-894, GoalService.cs:6-505, MorningSummaryService.cs:66-344; IDomainCorpus/DeadlineRegister/ModuleCatalog/FeatureFlag non trovati.
revisore-codice: VERDICT: APPROVE (4 low, corretti: PAT-10 «da verificare», Stale/VerifiedOn in §10.2, test PAT-S3).
revisore-sicurezza: VERDICT: APPROVE (2 medium + 2 low, corretti: WithoutExam solo con valore «in vigore» e condizioni Found, OwnerProof anche per spegnimento/residenza/conversione, dedup RIC, test canarino e prompt cloud).
Conflitti: giurisdizione = Stato di residenza, non ITripContext (L31, vincolo 2): PAT-D4; interruttore di modulo comune SOG/PAT da aggiungere ai confini (§10.1); Stale non nella firma L3 (§10.2).
Nuova classe proposta per RECURRING-FINDINGS (dal revisore): guardia solo sullo stato di una voce del corpus che ignora il valore. Hook di stop: segnala src/tests cambiati rispetto a main; verso la base f6981e95 cambia solo docs/. Perché non nel bot: nessuno script nuovo.
