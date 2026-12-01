# Matrice preliminare spec → implementazione → verifica (2026-11-06)

**Scopo:** evitare spec duplicate e distinguere progettazione, codice e prova di funzionamento. Base letta: `main` 1434af612849e9df99f045ba55db949c3f0f65f4. Questa è una ricognizione documentale, non un test runtime.

## Evidenze
- `docs/research/reports/Lacune di Carlo spec mancanti.md`: 68 righe candidate (39 spec nuove, 25 estensioni, 4 allineamenti secondo il rapporto del 2 novembre); il numero non è stato rivalidato contro ogni spec del 3 novembre.
- `docs/audits/SPEC-CODE-AUDIT-2026-10-30.md`: audit su una versione precedente, con GAP-S1..S11, GAP-C1..C6 e contraddizioni; non è prova che i gap persistano oggi.
- `docs/superpowers/specs/2026-11-03-effetto-verificato-design.md`: spec **approvata** con postcondizioni indipendenti; quindi la verifica dell'effetto NON è una spec assente. Il documento identifica `ActionPlanRunner`, `CompletionVerifier` e `AuditLedger` come punti di integrazione, non come implementazione completa di EFV.
- Spec esistenti trovate su main: coordinatore, memoria, porta-cervello, oblio/salienza, stop remoto/revoca, stati interni, piano B, threat model, stime calibrate, effetto verificato.

## Matrice di priorità (stato prudente)
| Area | Spec trovata | Stato codice/test | Prossimo controllo |
|---|---|---|---|
| Autonomia / coordinamento | `2026-10-31-coordinatore-design.md` | Non verificato oggi | Goal → plan → run → checkpoint → resume |
| Recupero guasti | coordinatore + `2026-11-03-piano-b-design.md` | Non verificato oggi | Crash/restart, deduplica e compensazione |
| Prova effetto reale | `2026-11-03-effetto-verificato-design.md` | Non verificato oggi | Postcondizioni indipendenti, non solo executor OK |
| Permessi e revoca | `2026-11-02-stop-remoto-revoca-design.md` | Non verificato oggi | Revoca su operazioni già delegate e test negativi |
| Memoria | `2026-10-31-memoria-design.md` + oblio | Non verificato oggi | Provenienza, contraddizioni, dimenticanza |
| Modelli / routing | `2026-11-01-porta-cervello-design.md` | Non verificato oggi | Data classification e fallback fail-closed |
| Benchmark | `docs/architecture/SELF-ASSESSMENT-BENCHMARKS.md` | Non verificato oggi | Baseline e regressione misurata |
| Identità / stati | `2026-11-02-stati-interni-design.md` | Non verificato oggi | Separazione personalità/permessi |
| Spese / commerciale | Rapporto lacune: MANDATO-SPESA; ECO e altre spec citate | Non verificato oggi | Mandati, limiti, ricevute e prove incasso |
| Accettazione E2E | Issue #121 | Non eseguito | Missione fittizia in ambiente isolato |

## Raccomandazioni operative
1. **Non aprire 12 spec nuove**: prima classificare le 68 candidate come già coperta, estensione, nuova, solo decisione owner o lavoro di allineamento.
2. Chiudere prima i gap di sicurezza e correttezza documentati dall'audit del 30 ottobre, **solo dopo riconferma sul main attuale**.
3. Rendere verificabili EFV, revoca, recovery e routing: test di diniego, crash/restart, non duplicazione, dati privati e prova indipendente dell'effetto.
4. Registrare spec, piano, codice, test e risultato nello stesso indice; non segnare “done” solo perché una spec è approvata.
5. Nessuna modifica a main, nessuna spesa o workflow CI avviato per questo audit.

## Second-pass checks: concrete status and inconsistencies

| Source | Actual document status | Consequence |
|---|---|---|
| `2026-10-31-coordinatore-design.md` | **Written spec, awaiting owner review; explicitly says no code yet** (document header, 2026-10-31) | Do not classify coordinator in-product cycle as implemented. Require owner review and a task plan. |
| `2026-11-02-stop-remoto-revoca-design.md` | **Draft awaiting owner approval** (header, 2026-11-02) | No automatic adoption of proposed external revocation contract; owner decision first. |
| `2026-11-03-piano-b-design.md` | **Approved** (header, 2026-11-03) | Implementation and tests still require separate evidence. |
| `2026-11-03-effetto-verificato-design.md` | **Approved** (header, 2026-11-03) | Avoid duplicate spec; implement independent postcondition probes with tests. |
| `docs/architecture/SELF-ASSESSMENT-BENCHMARKS.md` | **Accepted product requirement, design-only until tests**; superseded as source of current status by ROADMAP | Do not claim benchmark system operational from this document. |
| `docs/ROADMAP.json` | `updated_at` **2026-10-31T13:12:00+01:00** | Status predates Nov 2-3 spec merges; reconciliation required. |
| `2026-11-02-obiettivi-autonomia-design.md` | **404 on main** in this audit | Mentioned as mother spec by PIANO-B, but not available at that path on current main. Check branches/index before treating as missing. |

### Confirmed design work (not 12 new specs)
- **Needs owner decision:** coordinator product-cycle spec and remote stop/revocation draft.
- **Needs implementation evidence:** approved PIANO-B and EFFETTO-VERIFICATO.
- **Needs documentation reconciliation:** ROADMAP date, branch-only mother specs, and 68-candidate research list.
- **Needs executable verification:** Windows gate, permission/routing failure cases, crash recovery, idempotency and independent outcome check.

### Definition of done for the spec-audit task
- [x] Find pre-existing specs for the core candidate areas.
- [x] Read the 68-candidate source and distinguish new/extension/alignment at report level.
- [x] Cross-check high-risk design statuses against document headers.
- [x] Create a source-backed matrix and prioritize next verification.
- [ ] Exhaustive per-row review of all 68 candidates against current branches and source code.
- [ ] Execute runtime and Windows tests (not possible through GitHub file-reading alone).

The first four checks complete **the preliminary spec triage**. The final two are explicitly separate implementation/release tasks, not grounds to invent pass results.
