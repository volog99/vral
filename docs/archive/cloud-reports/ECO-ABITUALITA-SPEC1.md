# ECO-ABITUALITA-SPEC1 — rapporto
FATTO: spec `docs/superpowers/specs/2026-11-03-eco-abitualita-design.md` (17,8 KB), solo documenti. RESTA: niente di bloccante; punti in §10 (8 e 9 aggiunti dopo la revisione).
Base 30400024; head = ultimo commit del ramo `task/ECO-ABITUALITA-SPEC1`. `git diff --stat 30400024`: 1 spec + questo rapporto; DOCUMENTATION_INDEX non toccato.
Verifica: `python -I scripts/lint-spec.py … --base 30400024 --owns "" --uses "L3,L4,L23,L27"` → SPEC OK (0 WARN dopo correzione); `verify.ps1 -Stage build` → exit 0. Fast e Slow non eseguiti (nessun codice).
Riga d'indice proposta: `| docs/superpowers/specs/2026-11-03-eco-abitualita-design.md | ECO-ABITUALITA: campo personale/per rivendita, contatori DAC7 e avvisi 50%/80% (delta ECO, bozza) |`
Decisioni: ABT-D1 campo obbligatorio (senza campo = non registrata); ABT-D3 soglie da DOM, «e/o» da verificare ⇒ avviso su ciascuna; ABT-D6 pubblicazione mista (decisione del capo). Perdita massima 300 € solo nel mandato MAN.
§11: ABT-Q1..Q4 con A/B per esteso e p; OD1-OD13 non riaperte.
Fonti: Reg. UE 2024/1689 (2024); Dir. UE 2021/514 DAC7 + D.Lgs. 32/2023; AdE FAQ gestori di piattaforme; C-105/17 Kamenova (2018); Cass. 7552/2025 (testo non letto); TUIR art. 55/67 (non letto). Solo una fonte primaria è nel 2024-2026 (criterio 3 non pieno: restano da leggere i testi, §10).
Revisori: REVISORE-CODICE: FINDINGS (3, corretti: norme/applicabilità, Kind/Access, giurisdizione DOM). REVISORE-SICUREZZA: FINDINGS (1 alto, corretto: dati fiscali `Confidential`, non `Personal`, PR-18). Nessuna ri-revisione.
Conflitti: pezzo condiviso mancante RPT #119 (`IPlatformRules`) proposto in §10.4; `Report` ha come produttore EXP (L24). Nuova classe ricorrente: «Access dichiarato `personal` come se fosse locale».
Perché non nel bot: nessuno script nuovo.
