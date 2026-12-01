# Riuso — STAB4 (orologio iniettabile nel registro di audit)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only; nessuna istruzione copiata da fonti esterne.

- **Data:** 2026-11-27 · **Autore:** coordinatore STAB4 (sessione cloud figlia) · **Ambito:** task STAB4 (audit di stabilità, voce 5)
- **Cosa la task costruisce:** `AuditLedger` timbra `At` con `DateTimeOffset.UtcNow`; i test che contano record per finestra temporale devono dormire davvero. Si inietta un `TimeProvider` (parametro opzionale, default `TimeProvider.System`) e i test guidano l'orologio.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `AuditLedger` costruttore (:62) e `At = DateTimeOffset.UtcNow` (:133) | unico punto di timbratura |
| Codice del progetto | `services.TryAddSingleton(TimeProvider.System)` in `Core/DependencyInjection.cs:140`; `AddSingleton<AuditLedger>()` (:85) | il container risolve già un `TimeProvider`; l'attivazione sceglie il costruttore e risolve i parametri opzionali registrati |
| Codice del progetto | `ActionGrantService(AuditLedger, TimeProvider)`, `MorningSummaryService(..., TimeProvider)` | stesso schema già in uso: parametro `TimeProvider` iniettato |
| Test del progetto | `FixedTimeProvider` (`tests/.../Chat/ChatTestSupport.cs:216`), `ManualTimeProvider` (`tests/.../Tray/TrayTestSupport.cs:110`) | orologi di test già pronti: niente pacchetto nuovo |
| Librerie | `System.TimeProvider` (BCL .NET 8+); pacchetto `Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`) | il BCL basta; il pacchetto di test non serve perché il progetto ha già i suoi orologi |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | `TimeProvider` astratto del BCL, `GetUtcNow()` | .NET BCL (System.Runtime) | MIT | riuso diretto | nessuna astrazione nuova | nessuno |
| R2 | `ManualTimeProvider` / `FixedTimeProvider` dei test | repo, file sopra | progetto | riuso diretto nei test di riepilogo | ~40 righe | `FixedTimeProvider` è fermo: per avanzare serve `ManualTimeProvider` (internal, stesso assembly di test) |
| R3 | `FakeTimeProvider` | Microsoft.Extensions.TimeProvider.Testing | MIT | scartato | — | dipendenza nuova senza bisogno |

## Decisione
- **Si riusa:** R1 nel prodotto, R2 nei test. Catena/MAC/checkpoint/ancora invariati: cambia solo la sorgente di `At`.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs` (:60-80, :125-140), `src/Ryzhuk.Assistant.Core/DependencyInjection.cs` (:85, :140), `tests/Ryzhuk.Assistant.Tests/Summary/MorningSummaryServiceTests.cs`, `tests/Ryzhuk.Assistant.Tests/Tray/TrayTestSupport.cs:110`, `tests/Ryzhuk.Assistant.Tests/CoreCompositionTests.cs`.
