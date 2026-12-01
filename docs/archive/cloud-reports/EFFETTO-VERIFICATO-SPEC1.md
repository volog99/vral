# EFFETTO-VERIFICATO-SPEC1 — rapporto
FATTO: spec EFV `docs/superpowers/specs/2026-11-03-effetto-verificato-design.md` (27214 byte). RESTA: niente; l'owner approva (§12).
Base 304000243d (task/LACUNE-BASE), head 90297b97ca + questo rapporto. Diff: 1 file, +374 (`git diff --stat 30400024`), DOCUMENTATION_INDEX non toccato.
Comandi: lint-spec `--uses L22,L23,L27` exit 0 «SPEC OK», nessun WARN; verify `-Stage build` exit 0 «BUILD PASS 0 errors, 0 warnings»; `-Stage fast -NoRestore` exit 0; gitleaks scan exit 0 «no leaks found». Classi Slow: nessuna toccata, non eseguite.
Riga d'indice proposta: `| docs/superpowers/specs/2026-11-03-effetto-verificato-design.md | EFFETTO-VERIFICATO (EFV, #88): postcondizioni ed esito su due assi «eseguita»/«avvenuta», estende STR e REG | bozza |`
Decisioni: EFV-D1 decide il mondo (sonda indipendente), non l'esecutore; EFV-D2 due assi `Execution` (ST-S8) + `EffectStatus` (`Unknown = 0`); EFV-D5 un effetto incerto non si ripete mai, nessun nuovo tentativo su spesa, azioni annullate, frenate o compensate.
Criterio 5: EFV-07 + test `Judge_ExecutorOkButEffectAbsent_AfterWindow_ReturnsNotOccurred`; i fatti `Untrusted` (QuarantineReader) danno sempre `Unknown`.
§11: EFV-Q1 finestra email A 15 min (p=0.7); EFV-Q2 riprova idempotente A da solo (p=0.65); EFV-Q3 «non avvenuta» = errore pieno A (p=0.6). Nessuna OD riaperta.
Fonti: τ-bench (2024); τ²-Bench (2025); MCP spec 2025-11-25 Tasks; MCP 2025-06-18 output strutturato; AgentDojo (2024); OTel GenAI semconv (2024-2025); AI Act 2024/1689 artt. 12 e 14; GDPR artt. 2(2)(c), 5(1)(c), 25.
Codice (ref.ps1): ActionPlanRunner.cs:8-152, IStepExecutor.cs:28-45 (VerifyAsync :23), ToolDescriptor.cs:201-211, CompletionVerifier.cs:11-95, AuditLedger.cs:16-894.
Conflitti: nessuno con L1-L39; manca una riga Lnn per il proprietario di «postcondizione/esito effetto» (§10 punto 9); COORD cita Orchestrator.cs:56, oggi :161/:320 (§10 punto 8).
revisore-codice: VERDICT: APPROVE (2 medium corretti: Diverged solo a finestra scaduta, EFV-10 legato a EFV-Q2).
revisore-sicurezza: VERDICT: CHANGES → corretti i 2 high (retry dopo freno o spesa, fatti da modello) e i 3 medium → ri-revisione VERDICT: APPROVE; i residui del secondo giro (Untrusted ⇒ Unknown, precondizioni di Judge, test di annullamento) corretti dopo.
Finding aperti: nessuno high. Classi nuove per RECURRING-FINDINGS proposte dal revisore: retry senza controllare come è finita l'azione; fatti estratti da un modello usati come prova; hash senza chiave di dati personali a bassa entropia.
