## ESITO: CON AVVISI
✅ 6  🟡 2  🔴 0 — base adad974 → head f379c39 (+374 −2, 5 file; tetto 200 superato: 262 righe di test)
## SERVE DA TE
Confermare la regola nomi allowlist [A-Za-z0-9_.-]{1,128}, max 128 (vale anche per la creazione: prima nessuna regola). Un tool MCP con altri caratteri nel nome non si potrà mai mettere in allowlist.
## CRITERI
✅ 1-6: PUT /mcp/servers/{id}/allowlist passa dal gate (McpAllowlistEndpointTests: rosso 18/21 404, ora 25/25); 404, 400 ostili, 401, 202 non owner, 409 hash cambiato (mutazione ResourceHash: atteso Conflict, ottenuto OK)
## VERIFICHE
✅ build 0 avvisi; filtro Mcp|RegistryIntegrationTests 765/765; -Stage fast 7483 ok, 34 saltati (classi Slow incluse nel filtro, girate qui)
## REVISIONE
✅ revisore-codice APPROVE (MEDIUM: regola nomi, vedi sopra). 🟡 revisore-sicurezza CHANGES REQUESTED, nessun HIGH: corretti l'hash vuoto (ora 404) e aggiunto il test 413
🟡 Aperti (LOW, fuori brief): perdita di aggiornamenti tra set_enabled e set_allowlist (upsert di riga intera); 400/404 non registrati nell'audit; `?? ""` anche in DELETE; correzione dell'hash dopo il corpo senza test (corsa)
## SEGRETI
✅ gitleaks pulito
