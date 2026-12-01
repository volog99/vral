## ESITO: CON AVVISI
✅ 5  🟡 1  🔴 0
## SERVE DA TE
Confermare 422 (non 400): stesso contratto di «permesso sconosciuto»
## COSA È CAMBIATO
- base 8b069145 → head 65bb7611 (+ report), 3 file, +103/−1: PermissionCatalog (SelfImproveStable, NonDisableable), AssistantService.PatchConfig (guard), RegistryIntegrationTests (+5 casi)
## CRITERI
✅ 1-2 PATCH /permissions e /config off → 422 validation_error, GET invariato; ✅ 3 scope ristretto con On ammesso; ✅ 4 nessuna approvazione/versione (anche self_initiative: mutazione → 202); ✅ 5 PolicyEngine intatto
## VERIFICHE
✅ verify -Stage build exit 0 (0 warning); filtro Registry|Permission|PolicyEngine|PolicyVersion exit 0, 422 passati; -Stage fast exit 0, 8099 passati; rosso iniziale: Expected BadRequest/Actual OK
## REVISIONE
✅ revisore-codice: APPROVE; ✅ revisore-sicurezza: APPROVE (dopo fix: owner_command_only e entry null rifiutati)
🟡 Aperti (bassi, fuori scope): approvazioni off accodate prima del fix; off già salvato sopravvive a load/restore snapshot; rifiuto non auditato; entry null per altri permessi → 500
## SEGRETI
✅ gitleaks: nessuna fuga
