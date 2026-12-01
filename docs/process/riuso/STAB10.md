# Riuso — STAB10 (PolicySimulate_NoSideEffects instabile sotto carico)

- **Data:** 2026-11-28 · **Autore:** coordinatore (sessione figlia BATCH1127) · **Ambito:** follow-up di APPROVECLAIM1 (`docs/cloud-reports/APPROVECLAIM1.md`, gate completo: `Expected: 4 Actual: 5` a `PolicySimulateTests.cs:205`)
- **Cosa la task costruisce:** la causa provata del record di audit in più e un test che misura solo cio' che la simulazione puo' scrivere, senza attese fisse né asserzioni piu' deboli.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Test del progetto | `PolicySimulateTests.PolicySimulate_NoSideEffects` | conta grezza dell'audit (tranne `permission_sync`) prima/dopo 20 GET su un host reale appena avviato |
| Regole | `.claude/rules/tests.md` ("never assert raw audit counts", attese su segnali espliciti) | la conta grezza viola la regola: un servizio in background che scrive audit dopo l'avvio entra nella finestra misurata |
| Lavoro gia' fatto | STAB2 (`docs/cloud-reports/STAB2.md`): host di test senza un supervisore di sfondo (`OwnerApiHost.WithoutExperimentSupervisor`), contatori interni letti dai test | schema riusabile se la causa e' un hosted service |
| Online | non necessario: problema interno di ordinamento dei test | — |

## Decisione
- **Si riusa:** lo schema STAB2 (segnale deterministico o esclusione mirata del servizio di sfondo, con prova del rosso) e i filtri per azione gia' presenti nel test.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `PolicySimulateTests.cs:180-207`, gli hosted service che scrivono audit dopo l'avvio (da trovare con grep `_audit.Write`/`AuditLedger` negli hosted service registrati da `AssistantApiHost.Build`).
