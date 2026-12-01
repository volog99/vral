# OPPORTUNITA-ED-ESPERIMENTI-SPEC1 — rapporto
FATTO: spec #121 (prefisso OPX), `docs/superpowers/specs/2026-11-03-opportunita-esperimenti-design.md`, 20101 byte. RESTA: nulla di bloccante.
- Base 30400024, head f894e751 (poi commit del rapporto).
- `python -I scripts/lint-spec.py … --base 30400024 --owns "" --uses "L4,L8,L23,L24,L27"` → exit 0, `SPEC OK`; 1 WARN controllato (falso positivo: «OPX-D3» in Fonti).
- `bash scripts/cloud-gitleaks.sh scan origin/task/LACUNE-BASE` → no leaks found. `git diff --stat`: solo la spec (+ questo rapporto); DOCUMENTATION_INDEX non toccato.
- Codice localizzato con ref.ps1: Opportunity/OpportunityInput (OpportunityModels.cs:49-76/27-47), OpportunityExperiment (OpportunityExperimentModels.cs:104-123), ExperimentRunner (:73-628), OpportunityExperimentService (:10-543).
- Fonti: Bisbee et al., Political Analysis 2024; Wang et al., arXiv 2402.01908 (2024, rivista da verificare); Reg. UE 2024/1689 art. 50.
- Decisioni: (1) scheda promossa solo con segnali veri da domini indipendenti, simulati = NotEvidence; (2) perdita massima nel mandato MAN, arresto meccanico, nessun tetto nel codice; (3) esito «direzionale» sotto la numerosità minima, mai scale.
- §11: Q1 mandato 300 € e Q2 pubblicazione mista (decisi dal capo 2026-11-03), Q3-Q5 con p.
- Riga d'indice proposta: `docs/superpowers/specs/2026-11-03-opportunita-esperimenti-design.md` — OPX, #121: schede opportunità con segnali veri ed esperimenti con perdita massima nel mandato (bozza).
- Tabella 64 spec: `| 1 | 121 | OPPORTUNITA-ED-ESPERIMENTI | OPX | opportunita-esperimenti | ECO-D2, §4.1, ECO-D10 |`.
- Revisori revisore-codice / revisore-sicurezza: non lanciati (solo documento, nessun percorso di sicurezza); verdetto: non eseguito.
- Aperto: «RPT» interpretato come il rapporto di ricerca (§10 punto 6); #144 e #119 interfacce da proporre ai loro piani; migrazione euro double → centesimi (§10.2). Nessun conflitto con righe Lnn/Cnn. Verifica -Stage build non eseguita (solo documenti).
