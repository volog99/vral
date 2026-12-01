DOCS2: nei documenti restano 8 collegamenti rotti invece di 15; i 7 corretti erano file mai esistiti o generati.
Nessun documento è stato cancellato: nella ricerca del 2026-11-27 i nomi dei file solo proposti non sono più scritti come collegamenti, con una nota datata.
Gli 8 rimasti sono per il coordinatore: 5 in CHANGELOG-DECISIONS.md e 3 nel metodo del proprietario, che non si modifica.
Nessun cambiamento per il proprietario nell'uso di Carlo.
Verdict: APPROVE (revisore-sicurezza, round 2; Head f5820f4)

## Cosa è cambiato
- `docs/process/ricerca/2026-11-27-migliorare-le-fasi.md`: 6 nomi di file proposti e mai creati (`git log --all` vuoto) senza apici inversi; nota DOCS2 nella riga «Stato».
- `evals/README.md:15`: `proposed-status.json` descritto nella cartella generata e ignorata da git `evals/reports/` (`.gitignore:15`).
- Round 1 BLOCK (B1): avevo cambiato 3 percorsi in `docs/process/METODO-DI-LAVORO.md`, testo del proprietario che resta letterale (DOCS1, `METODO-CONFRONTO.md:94`); ripristinato identico alla base. Nuova classe in `RECURRING-FINDINGS.md`.

## Per il coordinatore (non toccati)
- `CHANGELOG-DECISIONS.md:39` e `:144` -> `docs/AI-CODING-AGENT-INTEGRATION.md`: ora `docs/architecture/AI-CODING-AGENT-INTEGRATION.md`.
- `CHANGELOG-DECISIONS.md:56` -> `docs/SELF-ASSESSMENT-BENCHMARKS.md`: ora `docs/architecture/SELF-ASSESSMENT-BENCHMARKS.md`.
- `CHANGELOG-DECISIONS.md:131` -> `docs/superpowers/plans/2026-10-14-approved-coding-agent-tasks.md`: mai esistito; il più vicino è `docs/superpowers/specs/2026-10-13-approved-coding-agent-tasks-design.md`.
- `CHANGELOG-DECISIONS.md:297` -> `scripts/gate-tier.ps1`: mai esistito.
- `docs/process/METODO-DI-LAVORO.md:198,200,201`: percorsi del modello per un progetto nuovo, testo letterale del proprietario: serve un'esenzione nel controllo (task separata) oppure restano.

## Evidenza
- `python3 -I scripts/rz docs --links`: base `LINKS FAIL 15`, HEAD `LINKS FAIL 8` (solo le righe sopra).
- `scripts/check-docs.ps1`: solo `STATUS STALE` su NEXT.md e docs/AI-HANDOFF.md (file del coordinatore, non toccati).
- Solo documenti: nessun build o test necessario.
