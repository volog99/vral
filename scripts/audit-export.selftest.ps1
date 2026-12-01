# Throwaway-dir self-test for audit-export.ps1: planted secrets must not reach the output; failures are fail-closed.
$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ("audit-export-test-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root | Out-Null
$script = Join-Path $PSScriptRoot 'audit-export.ps1'
$fail = 0
function Check($name, $ok) { if ($ok) { "PASS $name" } else { "FAIL $name"; $script:fail++ } }
function Run($dir, $out) { $o = & powershell -NoProfile -File $script -SessionsDir $dir -OutFile $out; [pscustomobject]@{ Code = $LASTEXITCODE; Text = "$o" } }
function Seed($dir, $note, $evNote) {
  New-Item -ItemType Directory -Path $dir -Force | Out-Null
  @{ versione = 1; coordinatore = @{ pid = 1 }; risorse = @{ max_task = 2 }; costi = @{ cloud_usd_stima = 12.5 }; cloud = @{ attiva = $null }
     task = @{ T1 = @{ stato = 'unita'; pid = 4242; finestra = 'task-T1'; worktree = 'C:\Users\someone\secret\wt'; merge = 'abcdef1234567'; gate_log = 'C:\x\log.txt'; tentativi = 0; note = $note } } } |
    ConvertTo-Json -Depth 5 | Set-Content (Join-Path $dir 'STATO.json') -Encoding UTF8
  (@{ ts = '2026-10-19T10:00:00+02:00'; task = 'T1'; da = 'a'; a = 'b'; note = $evNote } | ConvertTo-Json -Compress) | Set-Content (Join-Path $dir 'eventi.jsonl') -Encoding UTF8
  "## 2026-10-19 T1 merged - title`n- commits: abc / merge def`n- gate: Passed 5 (C:\Users\someone\log.txt)`n- tokens: 100" | Set-Content (Join-Path $dir 'ledger.md') -Encoding UTF8
}
try {
  $fakeTok = 'ghp_' + ('A1b2C3d4' * 5)
  $d1 = Join-Path $root 's1'; $o1 = Join-Path $root 'out/export.json'
  Seed $d1 "token=$fakeTok in C:\Users\John Smith\x pid 4242 window task-T1" 'mail me@example.com C:\Users\someone\f /var/lib/ryzhuk/secret.txt /root/.ssh/id_rsa'
  $r = Run $d1 $o1
  Check 'exit 0' ($r.Code -eq 0)
  $txt = [IO.File]::ReadAllText($o1)
  Check 'no BOM' ($txt[0] -eq '{')
  Check 'no token' ($txt -notmatch 'ghp_')
  Check 'no path/user/surname' ($txt -notmatch 'someone|Smith|C:\\\\')
  Check 'no email' ($txt -notmatch 'example\.com')
  Check 'no unix paths' ($txt -notmatch 'ryzhuk/secret|\.ssh|/var/lib')
  Check 'no pid/window' ($txt -notmatch '4242|task-T1|finestra|worktree|pid')
  Check 'keeps merge short hash' ($txt -match 'abcdef1' -and $txt -notmatch 'abcdef1234')
  Check 'keeps cost' ($txt -match '12\.5')
  $j = $txt | ConvertFrom-Json
  Check 'ledger parsed' ($j.ledger[0].task -eq 'T1' -and $j.ledger[0].gate -match 'Passed 5')

  # hostile: spaced repo path, relative worktree, bearer/password with whitespace, short JWT, 29-char base64
  $d2 = Join-Path $root 's2'; $o2 = Join-Path $root 'out2/export.json'
  Seed $d2 'cwd C:/Users/volob/Desktop/Ryzhuk Assistant/.claude/worktrees/proc5 done; rel .claude/worktrees/x; Authorization: Bearer abc.def; password hunter2; eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.abcDEF123; Zm9vYmFyYmF6cXV4MTIzNDU2Nzg5' 'ok'
  $r = Run $d2 $o2
  Check 'hostile exit 0' ($r.Code -eq 0)
  $t2 = [IO.File]::ReadAllText($o2)
  Check 'hostile: no spaced path/worktree' ($t2 -notmatch 'Ryzhuk Assistant|Assistant/|worktrees|proc5|volob')
  Check 'hostile: no credentials' ($t2 -notmatch 'hunter2|abc\.def|eyJ|Zm9vYmFy')

  # fail-closed: missing STATO -> 2, malformed -> 2, nothing written
  $r = Run (Join-Path $root 'nope') (Join-Path $root 'o3.json'); Check 'missing STATO exit 2' ($r.Code -eq 2 -and -not (Test-Path (Join-Path $root 'o3.json')))
  $d4 = Join-Path $root 's4'; New-Item -ItemType Directory $d4 | Out-Null; '{not json' | Set-Content (Join-Path $d4 'STATO.json')
  $r = Run $d4 (Join-Path $root 'o4.json'); Check 'malformed STATO exit 2' ($r.Code -eq 2 -and -not (Test-Path (Join-Path $root 'o4.json')))

  # guard trip (exit 1) removes a stale OutFile: a leaking unwhitelisted-but-serialized field cannot be forced here,
  # so plant a secret in ts (copied verbatim, never redacted) to exercise the guard.
  $d5 = Join-Path $root 's5'; $o5 = Join-Path $root 'o5.json'; Seed $d5 'ok' 'ok'
  (@{ ts = 'C:\Users\leak\ts'; task = 'T1'; da = 'a'; a = 'b'; note = 'x' } | ConvertTo-Json -Compress) | Set-Content (Join-Path $d5 'eventi.jsonl') -Encoding UTF8
  'stale' | Set-Content $o5
  $r = Run $d5 $o5; Check 'guard trip exit 1, stale output removed' ($r.Code -eq 1 -and -not (Test-Path $o5))
} finally { Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue }
if ($fail) { "SELFTEST FAIL $fail"; exit 1 } else { 'SELFTEST OK'; exit 0 }
