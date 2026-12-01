## ESITO: CON AVVISI
✅ 4  🟡 2  🔴 0
## SERVE DA TE
Installazione reale (criterio 1) NON ESEGUITA: node qui 22.22.0 < engines, npm reale negato dal classificatore; lanciala tu su Windows. Diff 320 righe > tetto 250.
## COSA È CAMBIATO
base 65a3abe → head 3aae98b: scripts/mcp/install-rea.ps1 (+109), scripts/tests/rea-assist1-selftest.ps1 (+180), docs/operations/MCP-REA.md (+29), DOCUMENTATION_INDEX (+1), RECURRING-FINDINGS (+1)
## CRITERI
🟡 1 solo stub (exit 0, lock, JSON) · ✅ 2 latest/^6/6.8.0;calc exit 2, niente scritto · ✅ 3 OwnerRoot assente/vuoto exit 2 · ✅ 4 versione errata/rea.mjs mancante exit 1, niente stdout
✅ 5 policy: node FileAt McpServerPin.cs:775, script sotto owner root :516-531, "mcp" :536-573, exe nativo :802
## VERIFICHE
self-test `powershell -NoProfile -File scripts/tests/rea-assist1-selftest.ps1 -SkipLive` exit 0 "all PASS"; verify -Stage build exit 0 "0 errors, 0 warnings"; -Stage fast exit 0 "Failed: 0, Passed: 7225". Slow: nessuna toccata
## REVISIONE
revisore-codice CHANGES (5.1 argomenti vuoti, JSON non-ASCII) → corretti; revisore-sicurezza CHANGES → APPROVE dopo --ignore-scripts, controllo link prima della creazione, scope del pin nel doc
Aperti: lockfile rivisto + npm ci (fuori scope); il pin copre solo node e rea.mjs (scritto nel doc e in RECURRING-FINDINGS). Gitleaks: nessuna perdita
