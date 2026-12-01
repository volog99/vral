# CLOUDV1b - Linux verification of main bca49e6 (read-only evidence)
- Branch task/CLOUDV1b from bca49e6 (origin/main had advanced to 0a7a50f; the task named bca49e6, so that commit was used).
- Deviation: direct SDK build/test calls are blocked by the repo hook guard-dotnet.ps1, so the gate script was used: `verify.ps1 -Stage build` and `-Stage fast -NoRestore` (same Release, warnings=errors, Category!=Slow). `-Stage test` refuses to start here ("RAM UNREADABLE", fail closed), so reruns used `-Stage fast -Filter`.
- A1: restore 6s + build Release warnings-as-errors PASS (64s): 0 errors, 0 warnings.
- A2: fast tests: Passed 5426, Failed 1, Skipped 34, Total 5461, 1m15s test duration (83s wall incl. lint).
- A2 failure: Tray.TrayControllerTimeoutTests.CallerCancellation_StillPropagatesInsteadOfBeingReportedAsTimeout ("No exception was thrown", 539 ms).
- A3: rerun of class TrayControllerTimeoutTests alone 3 times: 5/5 passed each time. Classification: FLAKY (timing; same as Windows). Failed once only under full-suite load.
- A4: Linux-only failures: none (the Windows-only pin test is skipped on Linux). Wall clock: build ~71s, tests ~85s, reruns ~4s each; total about 6 min including setup.
- Estimated tokens used: ~60k (stima).
- No production code changed.
