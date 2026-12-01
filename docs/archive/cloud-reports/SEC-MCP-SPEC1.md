# SEC-MCP-SPEC1 — rapporto
FATTO: spec `docs/superpowers/specs/2026-11-02-sec-mcp-design.md` (20648 B, prefisso SMC). RESTA: approvazione owner; nessun codice.
Base 2e1c14b2, head spec d25dc480 (il commit del rapporto segue). Solo documenti; DOCUMENTATION_INDEX non toccato (`git diff --stat 2e1c14b2`: 1 file spec, +202).
Comandi: lint-spec.py (--owns "" --uses "L9,L20") exit 0 «SPEC OK», nessun WARN; verify.ps1 -Stage build exit 0 «BUILD PASS: 0 errors, 0 warnings»; fast/Slow non eseguiti (solo doc).
Riga indice proposta: `| docs/superpowers/specs/2026-11-02-sec-mcp-design.md | SEC-MCP: consenso per server MCP, niente token passthrough, mappa OWASP MCP | bozza |`.
Criteri: 2 codice con ref.ps1 (McpGatewayClient.cs:37-318, McpToolPin.cs:14, McpServerRegistry.cs:837-847); 3 fonti: MCP Security Best Practices 2025-11-25, MCP Authorization 2025-06-18, OWASP MCP Top 10 2025, Invariant Labs tool poisoning 2025 (titoli «da verificare»); 4 L9, L20, L27, L28 citate, non ridefinite; 5 STR S7 esteso, SMC-D1/05, test «server nuovo senza consenso ⇒ non caricato» e «descrizione cambiata ⇒ riconsenso» in §7; 6 §11 SMC-Q1..Q7 con A/B e p, nessuna OD riaperta.
Revisori: revisore-codice FINDINGS (HTTP già presente, McpServerPin da riusare) corretti; revisore-sicurezza FINDINGS (3 high: HTTP senza gate, segreti vs stdio ostile, dipendenze npx) recepiti in SMC-13..19, Q6, Q7; nessun re-review dopo le correzioni.
Aperti: Q7 (isolamento stdio) è rischio residuo accettabile solo dall'owner; STR §6.6/§7.2 non verificati.
Fatto notato: premessa «solo stdio» smentita dal codice (HTTP già live senza token). Violata la regola 1: una modifica fatta con heredoc python (poi solo Edit).
Confini: nessun conflitto con L9/L20; modifiche alla madre STR in §10.4. Perché non nel bot: n/a (solo documento).
