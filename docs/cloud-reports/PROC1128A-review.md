# Review PROC1128A (revisore-sicurezza, independent, read-only)

Verdict: APPROVE
Head: 84a32ecdb9a2ec0fa7f69510619c3ddff356be64

## Round 2 (5e195b6..84a32ec, scripts/load-repro.ps1; c7bbab2 is only the reuse note)

Round-1 finding 1 (Linux burner check could not fail): RESOLVED. scripts/load-repro.ps1:45-50 gives each burner its own
stdout/stderr temp files off Windows; scripts/load-repro.ps1:80 deletes them in finally.
- Regression proof on a scratch copy of the new head with Kill() put back (scratchpad exp/newoldkill.out): Run returned
  after 2 s and the survivor check saw left=1 (the dotnet child of the shim), so the check now fails at once instead of
  hanging. The surviving dotnet held pipes to load-repro on fd 1 and 2 (PS 7 copies them into the files), never the pipe
  of the caller.
- Self-test at 84a32ec: ALL PASS in 16 s, pgrep -fc for AddMinutes(60) prints 0, no GetTempFileName file left in the
  temp dir (selftest2.out). The only new temp entries are .NET clr-debug-pipe and dotnet-diagnostic leftovers of the
  SIGKILLed burner processes (normal runtime behaviour for a killed process, nothing sensitive): an observation, not a
  finding.
- Windows: the redirect code path never runs (onWindows true), the burnOut list stays empty, so no file is created or
  left behind; the Windows path (WindowStyle Hidden, Kill fallback) is the round-1 code unchanged.
- Linux console: no window concept off Windows; the burner gets no terminal on stdout/stderr (pipes to load-repro, which
  writes the files), stdin is inherited exactly as before the change. It still runs in the same process group, so an
  interrupt from the terminal still reaches it.
- Temp files come from GetTempFileName (unique, created exclusively, owner-only on Unix); burner output carries no
  secret. If load-repro dies before finally, at most two empty files per burner stay in the temp dir.

Round-1 finding 2 (Windows detection through OS env var): RESOLVED. scripts/load-repro.ps1:35 now uses
[Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT: Win32NT on 5.1 and on PS 7 Windows, Unix on Linux
(checked here), independent of the environment.

Still not executed here: the Windows PowerShell 5.1 Kill() fallback. By analysis it fires: a call with no matching
overload count throws System.Management.Automation.MethodException (FullyQualifiedErrorId MethodCountCouldNotFindBest,
the standard 5.1 error record; same type confirmed by execution on PS 7.6.7). One Windows run of
scripts/tests/proc6-selftest.ps1 remains advisable; there the burner check is effective (new console, no inherited pipe).

No new findings in round 2.

## Round 1 history (head 5e195b6, outcome CHANGES)
1. [medium, blocking] proc6-selftest.ps1:58-64 with load-repro.ps1:42-45: on Linux burners inherited the stdout pipe
   that Run reads to EOF, so a surviving burner made Run block until it ended by itself and the check then passed
   (scratch proof with Kill() restored and -MaxMinutes 1: Run returned after 62 s, left=0 PASS).
2. [low, optional] load-repro.ps1:35: Windows detection on PS 7 depended on the OS environment variable.
Round-1 checks found sound: Kill(true) reaches only descendants of the held burner handles (parent pid plus start-time
check; 15 shim launches, child 3-4 ticks after the shim, 0 survivors); the PS 7 self-test code finds the orphaned
dotnet child; no new input reaches the burner command line.

Scratch evidence dir: /tmp/claude-0/-home-user-RyzhukAssistant/2b2d14d1-27c0-525b-98d2-eba4569ff929/scratchpad
(selftest.out, selftest2.out, exp/oldkill.out, exp/newoldkill.out, exp/tree.out, exp/detect.out).

New finding class for RECURRING-FINDINGS: inherited-pipe survivor masks a process-leak check. A leaked child that
inherits the captured stdout pipe makes the caller block until the leak ends by itself, so a no-survivors check runs
too late and passes; redirect the stdio of the child or bound the wait.
