# ANNUNCI-A-TETTO-SPEC1 — FATTO (RESTA: nulla di bloccante)
Base 30400024 (task/LACUNE-BASE), head: ultimo commit di task/ANNUNCI-A-TETTO-SPEC1. Spec: docs/superpowers/specs/2026-11-03-annunci-a-tetto-design.md, 24051 byte (tetto 30720).
Comandi: lint-spec.py --owns "" --uses L4,L8,L9,L10,L20 → exit 0, «SPEC OK» (nessun WARN); verify.ps1 -Stage build → exit 0, «BUILD PASS: 0 errors, 0 warnings» (solo documenti; -Stage fast non eseguito, nessun src/tests toccato; classi Slow non eseguite).
File: git diff --stat 30400024 = 1 spec nuova + questo rapporto.
Codice citato (ref.ps1): McpGatewayClient.cs:37-318, McpServerRegistry.cs:14-948, BudgetService.EvaluateSpend 218-258, ActionOrigin 3-34; MandateStore/SpendGate/ActionGateway non esistono nel codice.
Riga d'indice proposta (DOCUMENTATION_INDEX non toccato): `docs/superpowers/specs/2026-11-03-annunci-a-tetto-design.md` — ADT, campagne a pagamento dentro il mandato MAN, in pausa, owner prima della partenza (bozza).
Decisioni: ADT-D1 campagna nuova sempre in pausa e all'owner; ADT-D2 fase 1 MCP annunci in sola lettura; ADT-D4/D5 impegno MAN prima della creazione, spesa oltre l'impegno ⇒ Halted + debito + TightenAsync.
§11: ADT-Q1..Q4 (tipo di budget, limite d'account, chi ferma in fase 1, prima piattaforma), A/B per esteso e p.
Fonti: Meta Ads MCP server (2026), Reg. UE 2022/2065 art. 26, MCP Security Best Practices (2025-11-25), Reg. UE 2024/1689 art. 50; Meta/DSA/AI Act da rileggere sul testo (§10). Secondarie: PPC Land 2026, Superscale/Syntermedia.
Revisori: revisore-codice APPROVE WITH FIXES (applicate); revisore-sicurezza APPROVE WITH FIXES, H1 (impegno dopo la partenza) e H2 (spesa oltre impegno non registrata) corrette, M3-M6 applicate. Nessuna ri-revisione dopo le correzioni.
Conflitti/aperti: L12 vs annuncio pubblico (frase intera TRZ) in §10.3; ETC (ramo ETICHETTE-CONTENUTI-SPEC1) non letta; modifiche a MAN (debito, rilascio impegno, PayeeMatchToken), SMC (HTTP con token), RPT (ads.create), OPX in §10.7.
Classi nuove per RECURRING-FINDINGS: «spesa osservata sopra la prenotazione non registrata contro il tetto»; «fase 1 dipende dalla fase 2 di una sorella».
Perché non nel bot: nessuno script proposto.
