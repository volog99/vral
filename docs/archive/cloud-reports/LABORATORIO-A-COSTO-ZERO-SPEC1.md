# LABORATORIO-A-COSTO-ZERO-SPEC1 — rapporto
ESITO ✅ FATTO: spec LAB `docs/superpowers/specs/2026-11-03-laboratorio-costo-zero-design.md` (29266 B), base 30400024, spec a 7977df10. RESTA: niente.
SERVE DA TE: approvare la spec e i punti LAB-Q1-Q3 (falsi negativi solo da invii dell'owner A p=0.7; `Inconclusive` resta parcheggiata A p=0.75; lotti solo a PC inattivo A p=0.65).
Comandi: lint-spec `--owns "" --uses L18,L22,L33,L34,L36` exit 0 «SPEC OK» (nessun WARN); verify -Stage build exit 0 «BUILD PASS 0 errors, 0 warnings»; gitleaks scan exit 0 «no leaks found». Classi Slow: nessuna (solo documenti).
File: 1 file changed, 333 insertions(+) (solo la spec; DOCUMENTATION_INDEX non toccato).
Riga d'indice proposta: | `docs/superpowers/specs/2026-11-03-laboratorio-costo-zero-design.md` | LAB: idee grezze provate sui modelli locali prima del cloud; filtro, non cancello; budget scritto; risparmio e falsi positivi misurati | bozza |
Riga tabella 64 spec: | 7 | 152 | LABORATORIO-A-COSTO-ZERO | LAB | laboratorio-costo-zero | nuova; legge L18, L22, L33, L34, L36 |
Decisioni: LAB-D1 filtro senza promozione (SCN/EVA/AES decidono); LAB-D2 passaggio locale = prova debole `lab:<id>` in `EvidenceRefs`; LAB-D5 modello locale solo dalla porta CER con vincolo «solo locale» prima della chiamata.
Fonti: RouteLLM (2024/ICLR 2025); A Unified Approach to Routing and Cascading for LLMs (2024/ICML 2025); Adding Error Bars to Evals (2024); Does Prompt Formatting Have Any Impact on LLM Performance? (2024); τ-bench (2024); Ollama FAQ.
Codice (ref.ps1): EvalRunner.cs:19-109, EvalModels.cs:5-6, ExperimentVerdict.cs:32-245, ExperimentMeasurer.cs:44-53, UsageGuard.cs:40-474, ModelProviderLocality.cs:7-44, ModelRouter.cs:14-126, ExperimentHarness.cs:5-98, EvalSecurity.cs:29.
revisore-codice: VERDICT: CHANGES REQUESTED (0 high, 3 medium) → tutti corretti in b3a9dcd1 (regola LocalFail, tipi del registro, test mancanti, riga #152 del catalogo).
revisore-sicurezza: VERDICT: CHANGES REQUESTED (0 high, 5 medium) → tutti corretti in 7977df10 (manifesto approvato dall'owner, vincolo locale prima della chiamata, cassette usa e getta, provenienza intatta, suite fuori dal clone, audit). Nessuna nuova revisione dopo le correzioni.
Conflitti/§10: mancano in CER (L34) il vincolo «solo locale» del router e la RAM nella `ModelCard`; EVA/SCN/OBS (L18, L33, L22) senza spec; AES (L36) deve dire che `lab:` non conta per AES-05. Ricorrenti proposti: harness in modalità registrazione che scrive nella suite condivisa; inoltro dell'owner che rietichetta la provenienza.
Perché non nel bot: nessuno script nuovo proposto.
