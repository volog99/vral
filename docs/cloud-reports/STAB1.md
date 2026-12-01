In breve: l'elenco dei test "instabili" (quelli che il controllo riprova una volta) aveva voci inutili e senza data di scadenza.
Ora ogni voce ha una scadenza: quando scade, il test non viene più riprovato e il controllo lo scrive chiaramente.
Un nuovo controllo automatico blocca le voci che non potrebbero mai essere riprovate o che non hanno scadenza.
Due test che fallivano a caso su macchine cariche (icona di sistema, controllo della porta) ora aspettano un segnale invece dell'orologio, e sono usciti dall'elenco; resta una sola voce.
Il controllo completo è verde tranne un test sul file della roadmap, già rotto prima di questo lavoro (va sistemato dal coordinatore).

STAB1 base 44b3589 (origin/task/BATCH1127) head 2f3a338 (+ this report)
files: scripts/verify.ps1 (ConvertFrom-FlakyLine, Read-FlakyRegistry: expiry mandatory, expired = not retried + `FLAKY EXPIRED <name>`), scripts/tests/flaky-registry-selftest.ps1 (new), scripts/tests/auto1-selftest.ps1 (fixtures with expiry), docs/process/FLAKY.txt (6 -> 1 entry, `# expires: 2026-12-27`), docs/process/PROCESSO.md (§5 format line), docs/process/riuso/STAB1.md
files: src/Ryzhuk.Assistant.Core/Health/HealthProbes.cs (internal ProbePortAsync(port, identifyTimeout, ct); public keeps 2 s), src/Ryzhuk.Assistant.Core/Observability/SpanRecorder.cs (internal DroppedSpans), tests Tray/TrayControllerTests.cs, HealthDoctorTests.cs, Observability/TracingTests.cs
criterio a: MET flaky-registry-selftest cases format, missing-expiry, invalid-date, expired, real-registry (red: "FAIL format: entries= log=FLAKY-INFO registry has an invalid line"; mutation: never-retry name / far date / no suffix -> FAIL lines)
criterio b: MET CallerCancellation_StillPropagatesInsteadOfBeingReportedAsTimeout (TCS in flight + 30 s request timeout; no red line: race never reproduced), PortProbe_RecognisesTheMetaMarker_WithACustomDisplayName (red: CS1501 3-arg overload), production default PortProbe_AStalledHolder_IsInUseByOther_WithinTheDefaultIdentifyGuard
criterio c: MET partial: A_fake_mission_exports_one_trace_with_a_span_tree_and_totals asserts DroppedSpans == 0, A_store_failure_is_counted_as_a_dropped_span (red: CS1061 DroppedSpans); busy_timeout already 5000 in SqliteConnectionFactory (no change)
stress: TrayControllerTimeoutTests|PortProbe_|TracingTests, 8 CPU burners on 4 cores: before (38cf512) 50/50 pass, after 20/20 pass; the races did NOT reproduce, fixes rest on code-path analysis
cmd: scripts/tests/flaky-registry-selftest.ps1 exit 0 "SELFTEST PASS" (13 cases)
cmd: scripts/verify.ps1 (full) exit 1: "LINT PASS", "BUILD PASS (112s): 0 errors, 0 warnings", "TEST FAIL (2769.9s)" Failed 1, Passed 13519, Skipped 122 — the only failure is RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings
pre-existing: RepositoryRoadmap_ParsesWithoutWarnings fails on the batch base (ae53b48 "fase-13 BATCH1127 rows": missing_field phases[13].tasks[*].issues[0]); STAB1 must not touch docs/ROADMAP.json -> coordinator
pre-existing: gate-selftest.ps1 E5/F6 FAIL lines (summarize-failure.ps1 ParserError, task-retro.ps1 null USERPROFILE) identical on base 38cf512 under Linux pwsh
review: revisore-sicurezza Verdict APPROVE (head 3dc1ffa), 1 low L1 (self-test judged the reader by log reasons; NUL / reparse point slipped) fixed in 2f3a338, focused re-review by coordinator: closed
fix-needed (removed from FLAKY.txt, never retried anyway because `$flakyNeverRetry` matches their names): OpportunityExperimentsEndpointsTests.A_run_with_a_manual_step_tells_the_owner_and_finishes_when_the_owner_resolves_it (wait on run state must become event-driven), Mcp.McpServerHardeningTests.Stores_open_and_migrate_a_database_created_by_the_previous_schema_without_data_loss (cause unknown); TracingTests entry removed, now has the DroppedSpans signal
non verificato: auto1-selftest.ps1 (Windows-only); Windows PowerShell 5.1 run of flaky-registry-selftest
recurring finding (proposed): a self-test that accepts by a list of known log messages instead of the function's return value
ERRORE: pick-reviewer ran first against a stale local task/BATCH1127 (46768ef; `git branch` silently refused an existing ref) -> use `git branch -f <batch> origin/<batch>` before pick-reviewer/prepr
ERRORE: dotnet implementer stopped on the 5-hour usage limit mid-task -> resumed with SendMessage from its WIP (red commit + running report), no work lost
