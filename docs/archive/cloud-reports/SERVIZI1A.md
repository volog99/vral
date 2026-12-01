## ESITO: CON AVVISI
✅ 6  🟡 2  🔴 0
## SERVE DA TE
Niente da decidere (avvisi sotto: diff oltre tetto; chiave lunga accettata da AgentPriceList)
## COSA È CAMBIATO
adad974 → ba9fce8 (prima del commit del rapporto), 7 file, +522 −1: GET /v1/assistant/services, ServiceCatalog (Core), DTO (Contracts), 2 classi di test; ChatSettings.IsLoopbackHost da private a internal
## CRITERI
✅ 1 Services_lists_local_free_and_external_priced (rosso: 404) · ✅ 2 External_model_without_price_is_cost_unknown (mutazione `?? 0m`: «Assert.Null() Failure … Actual: 0», ripristinata) · ✅ 3 Invalid_price_file_falls_back_with_generic_error (rosso: Expected "2026-10-13") · ✅ 4 Production_defaults_mark_unlisted_external_unknown (rosso: collezione vuota) · ✅ 5 i 5 test ostili, tutti rossi prima (404) · ✅ 6 Services_requires_bearer + Services_never_returns_api_key
🟡 Una chiave da 10 000 caratteri o con \u0000 escapato NON viene rifiutata da AgentPriceList (fuori scope): resta un dato, non corrisponde mai al modello, quindi costo ignoto, nessun 500 (testato)
## VERIFICHE
-Stage build: BUILD PASS 0 errori 0 avvisi · -Stage test filtrato (ServiceCatalogTests|ServicesEndpointsTests|AgentPriceList|ChatSettings): 57/57 · -Stage fast: TEST PASS, 7493 passati 0 falliti. Classe Slow ServicesEndpointsTests eseguita qui (Kestrel su Linux) ed è verde
🟡 Diff 522 righe con i test, tetto 280: i test ostili sono la parte più grande, lo src è circa 140 righe
## REVISIONE
revisore-codice: VERDICT: APPROVE (2 note basse, non bloccanti). revisore-sicurezza: CHANGES (medio: un provider locale su un BaseUrl remoto risultava gratis) → corretto in ba9fce8 (locale solo con host loopback, test rosso prima) → VERDICT: APPROVE
## SEGRETI
gitleaks scan origin/main: nessuna fuga (prima di ogni push). Esempio di voce esterna: {"model_id":"deepseek-chat","provider":"deepseek_api","locality":"external","price_input_usd_per_mtok":0.27,"price_output_usd_per_mtok":1.10,"cost_known":true,"has_key":true}
## NOTA
RECURRING spuntati: opzioni di produzione ✅, chiavi assenti ✅, fallback fail closed testato ✅, input strano (NUL, controllo, lungo) ✅, nessun conteggio audit ✅, rosso prima ✅, prezzo ignoto mai gratis ✅, 401 senza token e con token errato ✅. Nuova classe proposta dal revisore: etichetta di costo o fiducia presa dal tipo invece che dall'endpoint
