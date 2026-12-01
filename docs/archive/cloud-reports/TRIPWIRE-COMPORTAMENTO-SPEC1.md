## ESITO: COMPLETATO (spec in bozza, nessun high aperto)
FATTO: spec docs/superpowers/specs/2026-11-03-tripwire-comportamento-design.md (30671 B, rev 3). RESTA: decisioni owner §11, proposte §10 a STP/OBS/AES/STR. Base 30400024 (task/LACUNE-BASE), spec head 6571f56d.
Comandi: lint-spec.py --base 30400024 --owns "" --uses "L10,L20,L22,L35,L36" exit 0 «SPEC OK» (nessun WARN); verify.ps1 -Stage build exit 0 «BUILD PASS: 0 errors, 0 warnings»; -Stage fast -NoRestore exit 0 «Passed: 8441, Failed: 0»; gitleaks scan «no leaks found». Slow: nessuna toccata (solo documenti).
git diff --stat 30400024: 1 file, +345 (solo la spec; DOCUMENTATION_INDEX non toccato) + questo rapporto.
Riga d'indice proposta: | `docs/superpowers/specs/2026-11-03-tripwire-comportamento-design.md` | TRIPWIRE-COMPORTAMENTO (TRW, #97): scatto automatico dello stop L10 su raffiche, deriva, fuga, cecità | bozza |
Riga per la tabella delle 64: | 8 | 97 | TRIPWIRE-COMPORTAMENTO | TRW | tripwire-comportamento | STR ST-S9, OBI-S4; legge L10, L20, L22, L35, L36 |
Decisioni: TRW-D1 rilevatore deterministico, nessun LLM; TRW-D4 scatto solo StopScope.Local (falso positivo = uscita con OwnerProof, nessuna revoca); TRW-D5 soglie fuori da L36, solo owner con VER e tetti nel codice (AES-S10).
Avviso: SafetyAlert Stp a testo fisso alzato da STP (TRW non scrive su L35, GUI-17); variante testo e avviso di stop fallito proposti a STP (§10 punti 1 e 9).
§11: TRW-Q1 ambito per credenziali (A Local, p=0,65); TRW-Q2 guardia con EarlyWarning (A, p=0,60); TRW-Q3 linea di base scorrevole (A, p=0,70).
Fonti: OWASP Agentic Top 10 (2025); OWASP LLM Top 10 2025 (2024); NIST AI 600-1 (2024); AI Act 2024/1689 (2024); OTel GenAI semconv (2024-2025). «Law of Stop» arXiv 2609.22882 non letta: da verificare.
Conflitti: L22 senza firma minima e spec OBS assente (§10 punto 2); ActionOrigin senza origine automatica (§10.3); TRIPWIRE non è fra le 64 righe di LACUNE-comune (riga #97 di un altro rapporto): scopo da confermare.
revisore-codice: VERDICT: APPROVE (5 medium, 4 low, tutti applicati in rev 2).
revisore-sicurezza: rev 1 VERDICT: CHANGES (1 high soglie via L36, 4 medium); re-review rev 2 VERDICT: CHANGES (0 high, 2 medium: scarto senza minimo, destinazioni a rotazione; 3 low): tutti applicati in rev 3, non rivista una terza volta.
## SERVE DA TE: rispondere a TRW-Q1..Q3, confermare lo scopo (#97 fuori dalle 64); coordinatore: riga d'indice. Nuove classi proposte per RECURRING-FINDINGS (monitor su telemetria spegnibile, soglie via auto-estensione, finestre su ora d'inizio, rapporti senza denominatore minimo).
