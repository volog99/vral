# Riuso — STAB1 (registro FLAKY con scadenza, tre test a tempo)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`.

- **Data:** 2026-11-27 · **Autore:** coordinatore STAB1 · **Ambito:** STAB1 (audit di stabilità 2026-11-27, `docs/` audit STAB1-STAB6)
- **Cosa la task costruisce:** scadenza obbligatoria delle voci di `docs/process/FLAKY.txt` letta da `scripts/verify.ps1` con un self-test; correzione dei test a tempo `TrayControllerTimeoutTests.CallerCancellation…`, `HealthDoctorTests.PortProbe_…`, `TracingTests.A_fake_mission…`.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `scripts/verify.ps1` `Read-FlakyRegistry`, `$flakyNeverRetry` (~:652) | lettore e regex da estendere, non da riscrivere |
| Self-test esistenti | `scripts/tests/gate-selftest.ps1`, `scripts/tests/auto1-selftest.ps1` (citano FLAKY.txt) | stile e harness da copiare per il nuovo self-test |
| Test esistenti | `TrayControllerTests.cs` (`Stalled`, `StalledBodyStream`, `TestGuard`), `HealthDoctorTests.cs` (`ProbeAsync`/`Serve`), `TracingTests.cs` | helper già pronti: si cambia solo il punto di sincronizzazione |
| Codice prodotto | `HealthProbes.IdentifyHolderAsync`, `SpanRecorder.Record`, `SpanStore.Open`/`SqliteConnectionFactory` | overload interno e contatore, nessuna nuova classe |
| Librerie già nel progetto | `Directory.Packages.props` (xUnit, Microsoft.Data.Sqlite) | `busy_timeout` è un PRAGMA SQLite standard, nessuna dipendenza |
| Online (conoscenza generale) | "flaky test quarantine expiry", "xunit TaskCompletionSource deterministic cancellation" | pratica nota: quarantena con scadenza; sincronizzare su un segnale, non sull'orologio |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | lettore FLAKY esistente | `scripts/verify.ps1` | progetto | estendere (campo `# expires:`) | ~1 h | rompere il fail-closed: test del self-test |
| R2 | harness self-test PowerShell | `scripts/tests/gate-selftest.ps1` | progetto | copia della struttura | ~30 min | nessuno |
| R3 | fake server e stream bloccato | `TrayControllerTests.cs`, `HealthDoctorTests.cs` | progetto | riuso diretto | ~30 min | nessuno |

## Decisione
- **Si riusa:** R1, R2, R3 (codice del progetto). Nulla da copiare dall'esterno.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** le righe di verify.ps1 637-690 e 760-790; i test e le righe citate sopra.
