# DISSENSO-REGISTRATO-SPEC1 — rapporto

- FATTO: spec `docs/superpowers/specs/2026-11-03-dissenso-registrato-design.md` (30711 B, limite 30720). RESTA: niente. Base 30400024 (task/LACUNE-BASE); head: ultimo commit di task/DISSENSO-REGISTRATO-SPEC1.
- Comandi: `python -I scripts/lint-spec.py … --base 30400024 --owns "" --uses "L13,L23,L24,L27"` exit 0, `SPEC OK` (3 WARN «D6» = P11 D6 / SPECCHIO D6, decisioni delle madri, controllati); `verify.ps1 -Stage build` exit 0, `BUILD PASS: 0 errors, 0 warnings`; `-Stage fast -NoRestore` exit 0, `TEST PASS fast`, 8441 passed, 0 failed (le classi Slow non girano nel cloud); gitleaks prima di ogni push: `no leaks found`.
- File: `git diff --stat 30400024`: un solo file di spec più questo rapporto; DOCUMENTATION_INDEX non toccato.
- Riga d'indice proposta: `| docs/superpowers/specs/2026-11-03-dissenso-registrato-design.md | DIS: dissenso di Carlo scritto prima (perché, previsione, esito che lo decide), misurato all'esito per entrambe le parti; estende SPECCHIO D2 | bozza |`
- Riga per la tabella delle 64 spec: `| 7 | 151 | DISSENSO-REGISTRATO | DIS | dissenso-registrato | SPECCHIO D2; legge L13, L23, L24, L27 |`
- 3 decisioni: DIS-D1, record sigillato prima della scelta e baseline controllata a `Open`; DIS-D2, vince solo la regola chiusa di `DeciderSpec`, l'esito lo osserva il codice; DIS-D5, il punteggio sceglie la forma della frase (`Note`/`State`/`StateWithForecast`), mai ripetizioni né pressione, e resta fuori dall'autonomia.
- Punti §11: DIS-Q1 probabilità dell'owner (A, p=0.7); DIS-Q2 solo esiti osservabili entro 90 giorni (A, 0.75); DIS-Q3 esito con `FollowUp` a modello fisso (A, 0.65); DIS-Q4 «ho un dubbio» invece del silenzio (A, 0.8). Nessuna OD riaperta.
- Fonti: ForecastBench (ICLR 2025); Halawi e altri, Approaching Human-Level Forecasting (2024); SycEval (2025); Khan e altri, Debating with More Persuasive LLMs (ICML 2024); Reg. (UE) 2024/1689, art. 5(1)(a).
- Codice citato con ref.ps1: AuditLedger.cs:16-894, MemoryStore.cs:30-36, MemoryModels.cs:46-64, AgentMessage.cs:5-30, ChatService.cs:34-37, OwnerRuleService.cs:30-41.
- Conflitti: modifiche alle madri in §10 (`Objection` di SPECCHIO senza Id, prove per `SelfTrust`/FID con l'etichetta «esito di dissenso» escluse dall'autonomia, colonna `Access` e `kind` `dissent` in P11 per L23, ora della scelta EQU, voce di lessico AMA per L13). Nessuna riga Lnn posseduta.
- revisore-codice: VERDETTO: APPROVATO (re-review; i 3 punti bassi rimasti sono stati corretti).
- revisore-sicurezza: VERDETTO: APPROVATO (re-review; 2 alti e 3 medi del primo giro corretti; punto basso sul `ClaimKey` corretto).
- Rilievi aperti: nessuno alto né medio. Basso: la cancellazione vera dei dati di terzi nei record solo aggiunte è in §10.9.
- Nota di processo: una modifica alla spec è stata fatta con un heredoc Python, contro la regola 1 del prompt cloud; non si è bloccato nulla, ma da qui in avanti solo Edit/Write.
