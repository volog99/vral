# Riuso — SSELOAD1 (401 sullo stream SSE lento sotto carico)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`.

- **Data:** 2026-11-27 · **Autore:** coordinatore SSELOAD1 · **Ambito:** blocca il merge della PR #141
- **Cosa la task costruisce:** causa e correzione di `EventsSseHeadersTests.Events_stream_rejects_missing_or_invalid_bearer_with_401` che fallisce sotto carico (~12 s) nei gate completi Linux.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Test | `tests/Ryzhuk.Assistant.Tests/EventsSseHeadersTests.cs` | gli altri test della classe usano già `StepTimeout` (60 s, commento: prima richiesta a host nuovo paga JIT e ramp-up del thread pool); il test 401 ha ancora un `CancellationTokenSource(10 s)` fisso |
| Prodotto | `Middleware/OwnerBearerAuthMiddleware.cs:45-50`, `AssistantApiHost.cs:245-248` | il 401 è scritto dal middleware PRIMA di ogni endpoint: lo stream `/events` (limiter, `StreamEventsAsync`) non parte mai senza token valido |
| Report precedenti | `docs/cloud-reports/STAB3.md:15`, `GATESTALE1.md:14` | stesso test rosso (token null e wrong-token) in gate carichi, verde al rerun |
| Pattern di stress | regola della task: burner CPU su thread dedicati (`new Thread`), mai `Task.Run` | test temporaneo non committato |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | `StepTimeout` e `StartAsync` già nella classe | stesso file | progetto | riuso diretto | ~30 min | nessuno |
| R2 | asserzioni "nessun token nella risposta" | `.claude/rules/security.md` | progetto | estendere il test (401, niente text/event-stream, nessun eco del token) | ~15 min | nessuno |

## Decisione
- **Si riusa:** R1, R2. Nessuna dipendenza esterna.
- **Cosa entra nel brief:** il file di test e le righe del middleware citate sopra.
