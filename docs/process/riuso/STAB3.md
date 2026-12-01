# Riuso — STAB3 (scadenze sull'orologio monotono e iniettabile)

- **Data:** 2026-11-27 · **Autore:** coordinatore · **Ambito:** task STAB3 (audit di stabilità 2026-11-27)
- **Cosa la task costruisce:** i limiti di tempo della scansione del clone, l'attesa di chiusura del Job Windows e la scadenza delle approvazioni passano da `Stopwatch`/`DateTime*.UtcNow` a un `TimeProvider` iniettabile (default `TimeProvider.System`), con parsing `InvariantCulture` ovunque e test deterministici con orologio finto.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `CloneTreeScanner.cs:52,90,149,183` (`Stopwatch`), `WindowsProcessJob.cs:220-230` (`DateTime.UtcNow` + `Thread.Sleep(20)`), `ApprovalsService.cs:159,223,408,456` | confermato da grep; `:223` usa `TryParse` senza cultura e un valore illeggibile NON conta come scaduto (non fail-closed) |
| Codice del progetto | `grep TimeProvider src/` | `TrustServiceCollectionExtensions.cs:17` `TryAddSingleton(TimeProvider.System)`; schema "`TimeProvider? time = null` → `?? TimeProvider.System`" già in `PanelSessionStore`, `HardwareProfileService`, `DuressPhraseMatcher` |
| Test del progetto | `MutableClock` (`tests/.../Security/Trust/TrustTestSupport.cs:9`) | sovrascrive solo `GetUtcNow`: per `GetElapsedTime` serve anche `GetTimestamp` (orologio di test nuovo, piccolo) |
| Precedente della giornata | `docs/process/riuso/LOADFIX1.md` (DockerSandbox: `time.GetTimestamp()` + `GetElapsedTime`) | stesso schema, si riusa |
| Librerie già nel progetto | `Directory.Packages.props`: nessun `Microsoft.Extensions.TimeProvider.Testing` | `FakeTimeProvider` non disponibile, non si aggiunge |
| Online | `TimeProvider.GetElapsedTime`, `Stopwatch.GetTimestamp` monotono, `DateTimeOffset.TryParse` con cultura | vedi candidati |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | `TimeProvider.GetTimestamp()` / `GetElapsedTime(start)`: tempo monotono astratto; `TimeProvider.System` usa `Stopwatch` | https://learn.microsoft.com/dotnet/api/system.timeprovider | MIT | scanner e attesa Job | nessuna dipendenza | l'orologio di test deve sovrascrivere `GetTimestamp` e `TimestampFrequency` |
| R2 | `DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, …)` per stringhe "O" | https://learn.microsoft.com/dotnet/standard/base-types/standard-date-and-time-format-strings#the-round-trip-o-o-format-specifier | MIT | un solo helper `IsExpiredOrUnparsable(expiresAt, now)` | design | nessuno: i record si scrivono sempre con "O" |
| R3 | Schema LOADFIX1 / `PanelSessionStore` (parametro opzionale, default System, solo da codice) | progetto | progetto | costruttori e firme statiche | ~1 h | nessuno |

## Decisione
- **Si riusa:** R1-R3; nessun codice esterno copiato.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** i tre file sorgente con le righe sopra, `CloneTreeScannerTests.cs` (Slow), `tests/.../Approvals/ApprovalsService*Tests.cs`, `MutableClock` come riferimento.
