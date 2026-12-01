# CONTRATTO-ESEGUIBILE-SPEC1 — rapporto
FATTO: spec `docs/superpowers/specs/2026-11-03-contratto-eseguibile-design.md` (30132 byte, prefisso CEX), base task/LACUNE-BASE 30400024, testa spec f5faa0ec. RESTA: decisione dell'owner su CEX-Q1-Q3, riga L40 e SECURITY-PATHS (coordinatore).
Comandi: `lint-spec.py … --base 30400024 --owns "" --uses "L26,L27,L28"` exit 0 «SPEC OK», nessun WARN; `verify.ps1 -Stage build` exit 0 «BUILD PASS: 0 errors, 0 warnings»; `-Stage fast -NoRestore` exit 0 «Failed: 0, Passed: 8441, Skipped: 34»; gitleaks scan «no leaks found». Classi Slow: nessuna toccata.
File: `git diff --stat 30400024`: 1 file, 312 inserimenti (la spec) più questo rapporto; DOCUMENTATION_INDEX non toccato.
Riga d'indice proposta: `| docs/superpowers/specs/2026-11-03-contratto-eseguibile-design.md | CONTRATTO-ESEGUIBILE (CEX): regole LACUNE in un TOML + controlli in lint-spec.py; regole di giudizio al critico | bozza |`
Riga per la tabella delle 64 spec: `| 7 | 147 | CONTRATTO-ESEGUIBILE | CEX | contratto-eseguibile | estende #72 (L27); data file 2026-11-03 |`
Decisioni: CEX-D1 TOML accanto ai confini letto con tomllib; CEX-D4 regole di giudizio solo come lista CRITICO J1-J12; CEX-D6/D8 fallisce chiuso, regole e file di politica letti dalla base.
Misura: RECURRING-FINDINGS 0 reperti di testo delle spec presi (i reperti là sono di codice e processo); base sulle spec dei rami: 11 file su 85, 32 righe con «sosta» nuda (R01), 0 per R02.
§11: CEX-Q1 dove vive il linter (A, p=0,75); CEX-Q2 R02 blocca (A, p=0,65); CEX-Q3 modo storico per le basi vecchie (A, p=0,70). Nessuna OD riaperta.
Fonti: OPA 1.0 (2024); Gu e al. LLM-as-a-Judge (2024); Li e al. LLMs-as-Judges (2024); Anthropic Demystifying evals (2026, data da verificare).
Conflitti: pezzo condiviso mancante, il file di regole ⇒ proposta L40 in §10; lint-spec.py fuori da rz («perché non nel bot» nei Rapporti); in uso nelle sorelle 11 file con forma nuda (decisione 1).
revisore-codice: Verdict: CHANGES (8 medium/low, nessun high), corretti in 7cd9e722; non riverificato da revisore-codice.
revisore-sicurezza: Verdict: CHANGES (6 medium/low) corretti in a368a7d1; ricontrollo Verdict: CHANGES (3 medium, 3 low, nessun high) corretti in f5faa0ec, non riverificati.
Aperti: nessun high; da riverificare i fix di f5faa0ec (sintassi regex CEX-S3, CEX-S7 base uguale a HEAD, unità di testo).
non verificato: date esatte OPA 1.0 e post Anthropic; documentazione Vale; conta contro i reperti del critico (rapporti non nel repo).
