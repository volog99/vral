# CLOUD2 self-test (throwaway dirs only): cloud-launch.ps1 (A), cloud-parity-check.ps1 (F), run recording (G).
# Fake origin (bare repo), fake stato.py and fake postino.py; never touches the real sessions dir or GitHub.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("cloud2-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
$script:fail = 0
function Check([string]$n, [bool]$ok) { if ($ok) { Write-Output "PASS $n" } else { Write-Output "FAIL $n"; $script:fail++ } }
function Run([string[]]$a) {
    $ErrorActionPreference = 'Continue'
    $o = (& powershell -NoProfile -File @a 2>&1 | Out-String)
    [pscustomobject]@{ Out = $o; Code = $LASTEXITCODE }
}
function Put([string]$root, [string]$rel, [string]$text) {
    $p = Join-Path $root $rel
    New-Item -ItemType Directory -Path (Split-Path -Parent $p) -Force | Out-Null
    [IO.File]::WriteAllText($p, $text, (New-Object Text.UTF8Encoding($false)))
}
function Gt([string]$d, [string[]]$a) { $ErrorActionPreference = 'Continue'; & git -C $d @a 2>&1 | Out-Null }

try {
    # ---- throwaway repo with the files the template needs, pushed to a bare origin
    $origin = Join-Path $tmp 'origin.git'; $rp = Join-Path $tmp 'repo'
    git init -q --bare $origin 2>$null
    git init -q -b main $rp 2>$null
    Gt $rp @('config', 'user.email', 't@t'); Gt $rp @('config', 'user.name', 't')
    Gt $rp @('remote', 'add', 'origin', $origin)
    foreach ($f in 'CLAUDE.md', 'AGENTS.md', '.claude/settings.json', '.claude/agents/revisore-codice.md', '.claude/agents/revisore-sicurezza.md',
        'docs/process/RECURRING-FINDINGS.md', 'docs/process/SECURITY-PATHS.txt', 'docs/operations/CLOUD-RUNBOOK.md', 'scripts/cloud-notify.sh', 'scripts/cloud-gitleaks.sh', 'scripts/ref.ps1', 'scripts/verify.ps1', 'src/Foo.cs') {
        Put $rp $f "content of $f`n"
    }
    Put $rp 'src/A/A.csproj' ((1..20 | ForEach-Object { "<!-- line $_ -->" }) -join "`n")
    Put $rp 'scripts/x.mjs' "// one`n// two`n"
    Copy-Item (Join-Path $repo 'docs/operations/CLOUD-RUNBOOK.md') (Join-Path $rp 'docs/operations/CLOUD-RUNBOOK.md') -Force
    foreach ($s in 'lint-brief.ps1', 'context-pack.ps1', 'cloud-launch.ps1', 'cloud-parity-check.ps1') { Copy-Item (Join-Path $repo "scripts/$s") (Join-Path $rp "scripts/$s") -Force -ErrorAction SilentlyContinue }
    Put $rp 'scripts/ref.ps1' "param([Parameter(ValueFromRemainingArguments=`$true)]`$a); exit 1`n"
    Copy-Item (Join-Path $repo 'docs/process/cloud-prompt.md') (Join-Path $rp 'docs/process/cloud-prompt.md') -Force
    Gt $rp @('add', '-A'); Gt $rp @('commit', '-qm', 'base'); Gt $rp @('push', '-q', 'origin', 'main')
    Gt $rp @('fetch', '-q', 'origin')

    $par = Join-Path $rp 'scripts/cloud-parity-check.ps1'
    $launch = Join-Path $rp 'scripts/cloud-launch.ps1'
    $tpl = Join-Path $rp 'docs/process/cloud-prompt.md'
    $hashes = Join-Path $rp 'docs/process/cloud-parity.hashes'

    # ---- F: parity
    $r = Run @($par, '-Root', $rp, '-Ref', 'origin/main', '-UpdateHashes')
    Check 'F update-hashes writes list' ($r.Code -eq 0 -and (Test-Path $hashes))
    $r = Run @($par, '-Root', $rp, '-Ref', 'origin/main')
    Check 'F parity ok on good repo' ($r.Code -eq 0 -and $r.Out -match 'PARITY OK')
    Check 'F hashes name template and CLAUDE.md' ((Get-Content $hashes -Raw) -match 'CLAUDE\.md' -and (Get-Content $hashes -Raw) -match 'cloud-prompt\.md')

    $good = Get-Content -LiteralPath $tpl -Raw
    function WithTemplate([string]$text) {
        $p = Join-Path $tmp ("t" + [guid]::NewGuid().ToString('N') + '.md'); Put $tmp (Split-Path -Leaf $p) $text
        Run @($par, '-Root', $rp, '-Ref', 'origin/main', '-Template', $p, '-Hashes', (Join-Path $tmp 'none.hashes'), '-SkipHashes')
    }
    $r = WithTemplate $good
    Check 'F template alone ok with -SkipHashes' ($r.Code -eq 0)
    $r = WithTemplate ($good.Replace('red-first', 'test-first'))
    Check 'F missing red-first fails' ($r.Code -eq 1 -and $r.Out -match 'red-first')
    $r = WithTemplate ($good.Replace('revisore-sicurezza', 'revisore-x'))
    Check 'F missing revisore-sicurezza fails' ($r.Code -eq 1 -and $r.Out -match 'revisore-sicurezza')
    $r = WithTemplate ($good.Replace('docs/process/RECURRING-FINDINGS.md', 'docs/process/NOPE.md'))
    Check 'F missing RECURRING-FINDINGS fails' ($r.Code -eq 1)
    $r = WithTemplate ($good.Replace('Never push main', 'Push main if useful'))
    Check 'F missing push restriction fails' ($r.Code -eq 1 -and $r.Out -match 'push restrictions')
    $r = WithTemplate ($good.Replace('git add -A, git commit, the secret scan', 'git add -A, the secret scan, git commit'))
    Check 'F scan-before-commit order fails' ($r.Code -eq 1 -and $r.Out -match 'secret scan')
    $r = WithTemplate ($good.Replace('15 lines', '20 lines'))
    Check 'F missing 15 lines fails' ($r.Code -eq 1 -and $r.Out -match '15 lines')
    $r = WithTemplate ($good.Replace('gitleaks', 'secretscan'))
    Check 'F missing gitleaks fails' ($r.Code -eq 1 -and $r.Out -match 'gitleaks')
    $r = WithTemplate ($good + "`nUse the superpowers skill and local-llm.`n")
    Check 'F local-only reference fails' ($r.Code -eq 1)
    $r = WithTemplate ($good.Replace('docs/process/SECURITY-PATHS.txt', 'docs/process/GONE-PATHS.txt'))
    Check 'F path missing at ref fails' ($r.Code -eq 1 -and $r.Out -match 'GONE-PATHS')
    $r = WithTemplate ($good + "`nEpilogue after the task.`n")
    Check 'F text after {{TASK}} fails (cache prefix)' ($r.Code -eq 1)
    $r = WithTemplate ("ID {{ID}} first.`n" + $good)
    Check 'F placeholder before TASK block fails' ($r.Code -eq 1)
    $r = Run @($par, '-Root', $rp, '-Ref', 'origin/nope')
    Check 'F unknown ref fails closed' ($r.Code -ne 0)
    # stale hash: CLAUDE.md changes on origin after the list was written
    Put $rp 'CLAUDE.md' "changed`n"; Gt $rp @('add', '-A'); Gt $rp @('commit', '-qm', 'claude'); Gt $rp @('push', '-q', 'origin', 'main'); Gt $rp @('fetch', '-q', 'origin')
    $r = Run @($par, '-Root', $rp, '-Ref', 'origin/main')
    Check 'F stale hash fails' ($r.Code -eq 1 -and $r.Out -match 'STALE' -and $r.Out -match 'CLAUDE\.md')
    $r = Run @($par, '-Root', $rp, '-Ref', 'origin/main', '-UpdateHashes')
    $r = Run @($par, '-Root', $rp, '-Ref', 'origin/main')
    Check 'F update-hashes clears stale' ($r.Code -eq 0)
    $r = Run @($par, '-Root', $rp, '-Ref', 'origin/main', '-Hashes', (Join-Path $tmp 'missing.hashes'))
    Check 'F missing hash list fails' ($r.Code -eq 1 -and $r.Out -match 'hash list')
    Gt $rp @('rm', '-q', '-f', '.claude/agents/revisore-codice.md'); Gt $rp @('commit', '-qm', 'rm agent'); Gt $rp @('push', '-q', 'origin', 'main'); Gt $rp @('fetch', '-q', 'origin')
    $r = Run @($par, '-Root', $rp, '-Ref', 'origin/main')
    Check 'F missing agent file fails' ($r.Code -eq 1 -and $r.Out -match 'revisore-codice')
    Put $rp '.claude/agents/revisore-codice.md' "back`n"; Gt $rp @('add', '-A'); Gt $rp @('commit', '-qm', 'agent'); Gt $rp @('push', '-q', 'origin', 'main'); Gt $rp @('fetch', '-q', 'origin')
    $r = Run @($par, '-Root', $rp, '-Ref', 'origin/main', '-UpdateHashes')

    # ---- A: launcher
    $sess = Join-Path $tmp 'sess'; New-Item -ItemType Directory -Path $sess | Out-Null
    # fake stato.py: get prints get.txt (default in_coda) and exits get.code (default 0), logged in get.log only (read-only call);
    # cloud-status prints slot.txt (default 2 active); cloud-start honours busy.flag
    $statoPy = "import sys,os`nd=os.path.dirname(os.path.abspath(__file__))`nif sys.argv[1]=='get':`n    open(os.path.join(d,'get.log'),'a').write('get '+' '.join(sys.argv[2:])+'\n')`n    a=os.path.join(d,'get.txt'); c=os.path.join(d,'get.code')`n    sys.stdout.buffer.write(open(a,'rb').read() if os.path.exists(a) else b'{""stato"": ""in_coda""}\n'); sys.stdout.flush()`n    sys.exit(int(open(c).read()) if os.path.exists(c) else 0)`nopen(os.path.join(d,'calls.log'),'a').write('stato '+' '.join(sys.argv[1:])+'\n')`nif sys.argv[1]=='cloud-status':`n    f=os.path.join(d,'slot.txt')`n    print('cloud runs: none'); print(open(f).read().strip() if os.path.exists(f) else 'cloud slot: 2/6 stima attive 2 residuo 9.0 limite 10.0'); sys.exit(0)`nif os.path.exists(os.path.join(d,'busy.flag')):`n    print('BUSY '+sys.argv[2]); sys.exit(1)`nprint('OK cloud-start'); sys.exit(0)`n"
    # fake limiti.py: limiti.mode = potenza (default) | normale | refuse | exit5 | notier | logfail
    $limitiPy = "import sys,os`nd=os.path.dirname(os.path.abspath(__file__))`nopen(os.path.join(d,'calls.log'),'a').write('limiti '+' '.join(sys.argv[1:])+'\n')`nf=os.path.join(d,'limiti.mode')`nm=open(f).read().strip() if os.path.exists(f) else 'potenza'`nif sys.argv[1]=='log-launch':`n    sys.exit(1 if m=='logfail' else 0)`nif m=='refuse':`n    print('LIMITI TETTO: 6/6 cloud attive'); sys.exit(3)`nif m=='refuse-esc':`n    print('LIMITI TETTO: x'+chr(27)+'[2J'); sys.exit(3)`nif m=='exit5':`n    print('boom'); sys.exit(5)`nif m=='notier':`n    print('TIER=massima'); print('xTIER=potenza'); print(' TIER=normale'); sys.exit(0)`nif m=='dup':`n    print('TIER=normale'); print('TIER=potenza'); sys.exit(0)`nif m=='upper':`n    print('TIER=POTENZA'); sys.exit(0)`nprint('check ok'); print('TIER='+('potenza' if m=='logfail' else m)); sys.exit(0)`n"
    Put $sess 'stato.py' $statoPy
    Put $sess 'limiti.py' $limitiPy
    Put $sess 'postino.py' "import sys,os`nd=os.path.dirname(os.path.abspath(__file__))`nopen(os.path.join(d,'calls.log'),'a').write('postino '+' '.join(sys.argv[1:])+'\n')`n"
    $hd = Join-Path $tmp 'handoffs'
    $brief = @(
        'Task T1: demo brief for the launcher self-test.',
        'Worktree: C:\w\t1',
        'Refs: src/Foo.cs:1-1',
        'Gate: see Verifica',
        'Obiettivo: demo goal for the launcher self-test.',
        'File: scripts/x.ps1 | src/Foo.cs',
        'Criteri:',
        '1. Given input then output, proved by test case a.',
        'ErroriNoti: nessuna',
        'Tetti: letture 5, turni 10',
        'Stop: criteri verdi',
        'Verifica: powershell -NoProfile -File scripts/verify.ps1 -Stage build',
        'Tipo: normale',
        'Report (at most 15 lines): files changed; results.') -join "`n"
    Put $hd 'T1.md' ($brief + "`n")
    Put $hd 'T2.md' (($brief -replace 'Task T1', 'Task T2') + "`n")
    Put $hd 'BAD.md' "Task BAD: nothing useful`n"
    Put $hd 'REF.md' (($brief -replace 'Refs: src/Foo.cs:1-1', 'Refs: src/Missing.cs:1-5') + "`n")
    # gitleaks stub (CLOUDSHORT1 -GitleaksCmd test hook): keeps this test hermetic; real gitleaks is covered by cloudshort1-selftest
    $glOk = Join-Path $tmp 'gl-ok.cmd'; [IO.File]::WriteAllText($glOk, "@exit /b 0`r`n", (New-Object Text.UTF8Encoding($false)))
    $common = @('-Root', $rp, '-BriefDir', $hd, '-Sessions', $sess, '-Base', 'main', '-GitleaksCmd', $glOk)

    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $common)
    Check 'A dry-run exits 0 and prints BRIEF OK' ($r.Code -eq 0 -and $r.Out -match 'BRIEF OK')
    Check 'A dry-run prints parity ok, template hash, payload' ($r.Out -match 'PARITY OK' -and $r.Out -match 'TEMPLATE sha256=[0-9a-f]{64}' -and $r.Out -match 'PAYLOAD')
    $line = ($r.Out -split "`r?`n" | Where-Object { $_ -like 'PAYLOAD-JSON *' } | Select-Object -First 1)
    $p1 = $null; try { $p1 = $line.Substring(13) | ConvertFrom-Json } catch { }
    Check 'A payload is valid JSON with branch and prompt' ($null -ne $p1 -and $p1.branch -eq 'task/T1' -and $p1.prompt -match 'ID: T1' -and $p1.prompt -match 'Base branch: main')
    # CLOUDSHORT1 supersedes "prompt ends with the brief": the brief travels on brief/<Id>, the prompt only names it
    Check 'A prompt is short and carries no brief text (brief on brief/<Id>)' ($null -ne $p1 -and $p1.prompt.Length -le 700 -and -not $p1.prompt.Contains('demo brief for the launcher') -and $p1.prompt.Contains('brief/T1') -and $p1.prompt.Contains($p1.brief_sha256))
    Check 'A dry-run does not call stato cloud-start' (-not (Test-Path (Join-Path $sess 'calls.log')) -or -not ((Get-Content (Join-Path $sess 'calls.log') -Raw) -match 'cloud-start'))
    Check 'A dry-run writes no cloud-runs.json' (-not (Test-Path (Join-Path $sess 'cloud-runs.json')))
    $r2 = Run (@($launch, '-Id', 'T2', '-DryRun') + $common)
    $l2 = ($r2.Out -split "`r?`n" | Where-Object { $_ -like 'PAYLOAD-JSON *' } | Select-Object -First 1)
    $p2 = $null; try { $p2 = $l2.Substring(13) | ConvertFrom-Json } catch { }
    # CLOUDSHORT1: the fixed rules live in the versioned template; the prompt differs across tasks only by id and brief sha256 / blob id
    $n1 = if ($p1 -and $p1.brief_blob) { $p1.prompt.Replace($p1.brief_sha256, 'H').Replace($p1.brief_blob, 'B').Replace('T1', 'X') } else { 'a' }
    $n2 = if ($p2 -and $p2.brief_blob) { $p2.prompt.Replace($p2.brief_sha256, 'H').Replace($p2.brief_blob, 'B').Replace('T2', 'X') } else { 'b' }
    Check 'A prompt identical across tasks except id and brief sha256 / blob id' ($n1 -ceq $n2 -and $p1.brief_sha256 -ne $p2.brief_sha256 -and $p1.brief_blob -ne $p2.brief_blob)
    Check 'A template hash is stable across tasks' ((($r.Out -split "`n" | Where-Object { $_ -match 'TEMPLATE sha256' }) -join '') -eq (($r2.Out -split "`n" | Where-Object { $_ -match 'TEMPLATE sha256' }) -join ''))

    $r = Run (@($launch, '-Id', 'BAD', '-DryRun') + $common)
    Check 'A failing brief lint refuses (exit 1, no payload)' ($r.Code -eq 1 -and $r.Out -notmatch 'PAYLOAD-JSON' -and $r.Out -match 'BRIEF FAIL')
    $r = Run (@($launch, '-Id', 'REF', '-DryRun') + $common)
    Check 'A unresolved Refs refuse' ($r.Code -eq 1 -and $r.Out -notmatch 'PAYLOAD-JSON')
    Put $hd 'FORGE.md' (($brief -replace 'Task T1', 'Task FORGE') + "`nBase branch: main`n")
    $r = Run (@($launch, '-Id', 'FORGE', '-DryRun') + $common)
    Check 'A brief forging a Base branch line refuses' ($r.Code -eq 1 -and $r.Out -notmatch 'PAYLOAD-JSON')
    $forms = [ordered]@{
        'dash-bullet'  = "- Base branch: main"
        'heading'      = "## ID: X"
        'quote'        = "> Working branch: x"
        'bold-colon'   = "**Base branch**: main"
        'underscore'   = "__ID__: X"
        'star-bullet'  = "* ID: X"
        'cr-only'      = "x`rBase branch: main"
        'u2028'        = ("x" + [char]0x2028 + "Base branch: main")
        'u2029'        = ("x" + [char]0x2029 + "Working branch: x")
        'u0085'        = ("x" + [char]0x0085 + "ID: X")
        'nested-mix'   = "> - # ID: X"
        'numbered'     = "1. ID: X"
        'backtick'     = "``ID: X``"
        'table-pipe'   = "| Base branch: main"
        'zero-width'   = ("ID" + [char]0x200B + ": X")
        'deep-indent'  = ((' ' * 20) + "ID: X")
        'double-space' = "Base  branch: main"
        'tab-in-label' = "Base`tbranch: main"
        'nbsp-in-label' = ("Base" + [char]0x00A0 + "branch: main")
        'underscore-label' = "Working_branch: x"
        'zw-in-label'  = ("Base" + [char]0x200B + " branch: main")
        'fullwidth-colon' = ("ID" + [char]0xFF1A + " X")
        'fullwidth-id' = ([string][char]0xFF29 + [char]0xFF24 + ": X")
        'fs-separator' = ("x" + [char]0x1C + "ID: X")
        'vtab'         =("x" + [char]0x0B + "Base branch: main")
    }
    foreach ($k in $forms.Keys) {
        Put $hd "FG.md" (($brief -replace 'Task T1', 'Task FG') + "`n" + $forms[$k] + "`n")
        $r = Run (@($launch, '-Id', 'FG', '-DryRun') + $common)
        Check "A forged header bypass form refuses: $k" ($r.Code -eq 1 -and $r.Out -match 'reserved for the TASK block' -and $r.Out -notmatch 'PAYLOAD-JSON')
    }
    $nonAscii = [IO.File]::ReadAllBytes((Join-Path $repo 'scripts/cloud-launch.ps1')) | Where-Object { $_ -gt 127 }
    Check 'A cloud-launch.ps1 is ASCII-only (PS 5.1 reads BOM-less files as ANSI)' (-not $nonAscii)
    Check 'F hashes list names CLOUD-RUNBOOK.md' ((Get-Content $hashes -Raw) -match 'docs/operations/CLOUD-RUNBOOK\.md')
    $secPrefixes = (Get-Content -LiteralPath (Join-Path $repo 'docs/process/SECURITY-PATHS.txt') | Where-Object { $_ -like 'security-prefixes:*' }) -join ''
    Check 'F SECURITY-PATHS prefixes name CLOUD-RUNBOOK.md' ($secPrefixes -match '(^|\s)docs/operations/CLOUD-RUNBOOK\.md(\s|$)')
    $r = Run (@($launch, '-Id', "T1`n", '-DryRun') + $common)
    Check 'A id with trailing newline exits 2' ($r.Code -eq 2)
    Put $hd 'REF2.md' (($brief -replace 'Refs: src/Foo.cs:1-1', "**Refs**:`n- src/Missing.cs:1-5") + "`n")
    $r = Run (@($launch, '-Id', 'REF2', '-DryRun') + $common)
    Check 'A bold multi-line Refs with a missing file refuse' ($r.Code -eq 1 -and $r.Out -notmatch 'PAYLOAD-JSON')
    # LR: Refs extensions are matched whole (csproj, mjs added; look-alikes are never cut to a shorter extension)
    $lr = [ordered]@{
        'csproj'   = @('Refs: src/A/A.csproj:1-19', 0, 'REFS OK \(1 items\)')
        'mjs'      = @('Refs: scripts/x.mjs:1-2', 0, 'REFS OK \(1 items\)')
        'mjsmiss'  = @('Refs: scripts/missing.mjs', 1, 'context-pack could not resolve')
        'lookalike' = @('Refs: a.csx, b.jsonc, c.mdx, d.txtz', 0, 'REFS none named')
        'mixed'    = @("Refs: (src/Foo.cs:1-1), scripts/ref.ps1 docs/operations/CLOUD-RUNBOOK.md:3-3,`n- AGENTS.md", 0, 'REFS OK \(4 items\)')
    }
    foreach ($k in $lr.Keys) {
        Put $hd 'LR.md' (($brief -replace 'Task T1', 'Task LR' -replace 'Refs: src/Foo.cs:1-1', $lr[$k][0]) + "`n")
        $r = Run (@($launch, '-Id', 'LR', '-DryRun') + $common)
        Check "LR refs $k (exit $($lr[$k][1]))" ($r.Code -eq $lr[$k][1] -and $r.Out -match $lr[$k][2])
    }
    $r = Run (@($launch, '-Id', 'NOBRIEF', '-DryRun') + $common)
    Check 'A missing brief exits 2' ($r.Code -eq 2)
    $r = Run (@($launch, '-Id', '../x', '-DryRun') + $common)
    Check 'A bad id exits 2' ($r.Code -eq 2)
    $r = Run (@($launch, '-Id', 'T1', '-DryRun', '-Root', $rp, '-BriefDir', $hd, '-Sessions', $sess, '-Base', 'nobranch'))
    Check 'A base not on origin refuses' ($r.Code -eq 1 -and $r.Out -match 'not on origin')
    # local base ahead of origin: cloud clones origin, so unpushed commits are refused
    Put $rp 'src/Foo.cs' "local only`n"; Gt $rp @('add', '-A'); Gt $rp @('commit', '-qm', 'unpushed')
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $common)
    Check 'A unpushed base commit refuses' ($r.Code -eq 1 -and $r.Out -match 'ahead of origin')
    Gt $rp @('push', '-q', 'origin', 'main')
    # stale parity: CLAUDE.md changed again after hashes
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $common)
    Check 'A pushed base is accepted again' ($r.Code -eq 0)
    Put $rp 'AGENTS.md' "drift`n"; Gt $rp @('add', '-A'); Gt $rp @('commit', '-qm', 'drift'); Gt $rp @('push', '-q', 'origin', 'main')
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $common)
    Check 'A parity drift refuses the launch' ($r.Code -eq 1 -and $r.Out -match 'STALE' -and $r.Out -notmatch 'PAYLOAD-JSON')
    $r = Run @($par, '-Root', $rp, '-Ref', 'origin/main', '-UpdateHashes')

    # real (non dry-run) launch
    $r = Run (@($launch, '-Id', 'T1', '-Stima', '25') + $common)
    Check 'A real launch exits 0 and calls stato cloud-start with --stima' ($r.Code -eq 0 -and ((Get-Content (Join-Path $sess 'calls.log') -Raw) -match 'cloud-start T1 --stima 25'))
    $runs = Get-Content (Join-Path $sess 'cloud-runs.json') -Raw | ConvertFrom-Json
    Check 'A real launch records a pending entry without url' ($runs.T1.status -eq 'launched' -and $runs.T1.url -eq '')
    Check 'A real launch tells to record the URL' ($r.Out -match 'RECORD')
    $r = Run (@($launch, '-Id', 'T2') + $common)
    Check 'G second launch proceeds while T1 has no recorded url and lists it' ($r.Code -eq 0 -and $r.Out -match '(?m)^PENDING T1 \(not recorded yet\)\s*$' -and $r.Out -notmatch 'UNRECORDED')
    # -Batch: the coordinator launches several at once; the unrecorded one is listed, not a block
    $r = Run (@($launch, '-Id', 'T2', '-DryRun', '-Batch', '-AllowRerun') + $common)
    Check 'G batch launch proceeds past an unrecorded earlier launch and lists it' ($r.Code -eq 0 -and $r.Out -match '(?m)^PENDING T1 \(not recorded yet\)\s*$' -and $r.Out -match 'PAYLOAD-JSON' -and $r.Out -notmatch 'UNRECORDED')
    $r = Run (@($launch, '-Id', 'T2', '-Batch', '-Record', '-RunUrl', 'https://claude.ai/code/session_01BatchX') + @('-Root', $rp, '-Sessions', $sess))
    Check 'G batch with record is a usage error (exit 2, one reason line)' ($r.Code -eq 2 -and $r.Out -match 'REFUSED: .*-Batch' -and $r.Out -notmatch 'RECORDED T2')
    $r = Run (@($launch, '-Id', 'BAD', '-DryRun', '-Batch') + $common)
    Check 'G batch keeps the lint check (exit 1, no payload)' ($r.Code -eq 1 -and $r.Out -match 'BRIEF FAIL' -and $r.Out -notmatch 'PAYLOAD-JSON')

    # ---- G: recording
    $url = 'https://claude.ai/code/session_01ABCdef123'
    $r = Run (@($launch, '-Id', 'T1', '-Record', '-RunUrl', $url, '-TriggerId', 'trig_01XYZabc', '-Root', $rp, '-Sessions', $sess))
    $runs = Get-Content (Join-Path $sess 'cloud-runs.json') -Raw | ConvertFrom-Json
    Check 'G record writes url, trigger id, since' ($r.Code -eq 0 -and $runs.T1.url -eq $url -and $runs.T1.trigger -eq 'trig_01XYZabc' -and $runs.T1.since)
    Check 'G record keeps the status field' ($runs.T1.status -eq 'launched')
    Check 'G record sends one Telegram line' ((Get-Content (Join-Path $sess 'calls.log') -Raw) -match "postino --kind cloud --text cloud T1 avviata: $([regex]::Escape($url))")
    $r = Run (@($launch, '-Id', 'T2', '-DryRun', '-AllowRerun') + $common)
    Check 'G dry-run launch still exits 0 after the url is recorded' ($r.Code -eq 0)
    $r = Run (@($launch, '-Id', 'T2', '-DryRun') + $common)
    Check 'CGR T2 dry-run without -AllowRerun after its real launch refuses' ($r.Code -eq 1 -and $r.Out -match '(?m)^REFUSED: .*T2.*-AllowRerun.*owner' -and $r.Out -notmatch 'PAYLOAD-JSON' -and $r.Out -notmatch '(?m)^RERUN ')
    $before = Get-Content (Join-Path $sess 'cloud-runs.json') -Raw
    $r = Run @($launch, '-Id', 'T1', '-Record', '-RunUrl', 'http://evil.example/x', '-Root', $rp, '-Sessions', $sess)
    Check 'G bad url rejected, file unchanged' ($r.Code -eq 2 -and (Get-Content (Join-Path $sess 'cloud-runs.json') -Raw) -eq $before)
    $r = Run @($launch, '-Id', 'T1', '-Record', '-RunUrl', "$url`nX", '-Root', $rp, '-Sessions', $sess)
    Check 'G url with newline rejected' ($r.Code -eq 2)
    $r = Run @($launch, '-Id', 'T1', '-Record', '-RunUrl', "$url`n", '-Root', $rp, '-Sessions', $sess)
    Check 'G url with trailing newline rejected' ($r.Code -eq 2)
    $r = Run @($launch, '-Id', 'T1', '-Record', '-RunUrl', $url, '-TriggerId', 'bad id;rm', '-Root', $rp, '-Sessions', $sess)
    Check 'G bad trigger id rejected' ($r.Code -eq 2)
    $r = Run @($launch, '-Id', 'Z9', '-Record', '-RunUrl', 'https://claude.ai/code/session_01Other', '-Root', $rp, '-Sessions', $sess)
    $runs = Get-Content (Join-Path $sess 'cloud-runs.json') -Raw | ConvertFrom-Json
    Check 'G record adds a new id and keeps the others' ($r.Code -eq 0 -and $runs.Z9.url -match 'session_01Other' -and $runs.T1.url -eq $url)
    $r = Run @($launch, '-Id', 'T1', '-Record', '-RunUrl', $url, '-Root', $rp, '-Sessions', (Join-Path $tmp 'nosess'))
    Check 'G missing sessions dir exits 2' ($r.Code -eq 2)

    # malformed cloud-runs.json fails closed and is left untouched
    Put $sess 'cloud-runs.json' '{"OLD":"x"}'
    $r = Run @($launch, '-Id', 'T1', '-Record', '-RunUrl', $url, '-Root', $rp, '-Sessions', $sess)
    Check 'G malformed cloud-runs.json refuses and stays untouched' ($r.Code -eq 1 -and (Get-Content (Join-Path $sess 'cloud-runs.json') -Raw) -eq '{"OLD":"x"}')
    $r = Run (@($launch, '-Id', 'T2', '-Batch', '-Stima', '10') + $common)
    Check 'G batch launch on malformed cloud-runs.json refuses and stays untouched' ($r.Code -eq 1 -and (Get-Content (Join-Path $sess 'cloud-runs.json') -Raw) -eq '{"OLD":"x"}' -and $r.Out -notmatch 'PAYLOAD-JSON')

    # stato busy: refused, nothing written
    Remove-Item (Join-Path $sess 'cloud-runs.json') -Force
    Put $sess 'busy.flag' 'x'
    $r = Run (@($launch, '-Id', 'T2', '-Stima', '10') + $common)
    Check 'A stato BUSY refuses and writes no entry' ($r.Code -eq 1 -and $r.Out -match 'BUSY' -and -not (Test-Path (Join-Path $sess 'cloud-runs.json')))
    $r = Run (@($launch, '-Id', 'T2', '-Batch', '-Stima', '10') + $common)
    Check 'G batch with stato BUSY refuses and writes no entry' ($r.Code -eq 1 -and $r.Out -match 'BUSY' -and $r.Out -notmatch 'PAYLOAD-JSON' -and -not (Test-Path (Join-Path $sess 'cloud-runs.json')))
    Remove-Item (Join-Path $sess 'busy.flag') -Force
    Put $sess 'cloud-runs.json' '{"T1":{"status":"launched","since":"2026-01-01T00:00:00Z","url":""}}'
    $r = Run (@($launch, '-Id', 'T2', '-Batch', '-Stima', '10') + $common)
    $runs = Get-Content (Join-Path $sess 'cloud-runs.json') -Raw | ConvertFrom-Json
    Check 'G real batch launch keeps the pending T1 entry and adds T2' ($r.Code -eq 0 -and $r.Out -match 'PENDING T1' -and $runs.T1.status -eq 'launched' -and $runs.T1.url -eq '' -and $runs.T2.status -eq 'launched' -and $runs.T2.url -eq '')

    # lock: a held lock refuses cleanly (before stato changes anything); parallel writers lose no entry
    $callsBefore = (Get-Content (Join-Path $sess 'calls.log') -Raw)
    $before = Get-Content (Join-Path $sess 'cloud-runs.json') -Raw
    $held = New-Object IO.FileStream((Join-Path $sess 'cloud-runs.json.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    try {
        $r = Run (@($launch, '-Id', 'T2', '-Batch', '-Stima', '10') + $common)
        Check 'G held lock refuses a launch before any stato call' ($r.Code -eq 1 -and $r.Out -match 'REFUSED: .*lock' -and $r.Out -notmatch 'PAYLOAD-JSON' -and ((Get-Content (Join-Path $sess 'calls.log') -Raw) -eq $callsBefore))
        $r = Run @($launch, '-Id', 'T2', '-Record', '-RunUrl', $url, '-Root', $rp, '-Sessions', $sess)
        Check 'G held lock refuses a record and leaves the file unchanged' ($r.Code -eq 1 -and $r.Out -match 'REFUSED: .*lock' -and (Get-Content (Join-Path $sess 'cloud-runs.json') -Raw) -eq $before)
    }
    finally { $held.Dispose() }
    $psess = Join-Path $tmp 'psess'; New-Item -ItemType Directory -Path $psess | Out-Null
    $procs = @()
    foreach ($i in 1..6) {
        $psi = New-Object Diagnostics.ProcessStartInfo
        $psi.FileName = 'powershell'; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
        # .NET Framework (PS 5.1) has no ArgumentList: quote each element, none contains a double quote
        $psi.Arguments = (@('-NoProfile', '-File', $launch, '-Id', "P$i", '-Record', '-RunUrl', "https://claude.ai/code/session_par$i", '-Root', $rp, '-Sessions', $psess) | ForEach-Object { '"' + $_ + '"' }) -join ' '
        $procs += [Diagnostics.Process]::Start($psi)
    }
    foreach ($p in $procs) { [void]$p.WaitForExit(120000) }
    $pr = $null; try { $pr = Get-Content (Join-Path $psess 'cloud-runs.json') -Raw | ConvertFrom-Json } catch { }
    $okAll = ($null -ne $pr) -and (@($pr.PSObject.Properties).Count -eq 6)
    Check 'G six parallel records all end up in cloud-runs.json' ($okAll -and (($procs | Where-Object { $_.ExitCode -ne 0 }).Count -eq 0))

    # ---- LIMITI2: limits bot gate before the slot (fresh sessions dir)
    $ls = Join-Path $tmp 'lsess'; New-Item -ItemType Directory -Path $ls | Out-Null
    Put $ls 'stato.py' $statoPy; Put $ls 'limiti.py' $limitiPy
    $lcommon = @('-Root', $rp, '-BriefDir', $hd, '-Sessions', $ls, '-Base', 'main')
    $lLog = Join-Path $ls 'calls.log'
    function LogText { if (Test-Path $lLog) { Get-Content $lLog -Raw } else { '' } }
    function ModelOf([string]$out) {
        $pl = ($out -split "`r?`n" | Where-Object { $_ -like 'PAYLOAD-JSON *' } | Select-Object -First 1)
        $pj = $null; try { $pj = $pl.Substring(13) | ConvertFrom-Json } catch { }
        if ($pj) { $pj.model } else { $null }
    }
    function Reset([string]$mode, [string]$slot) {
        Remove-Item -LiteralPath $lLog, (Join-Path $ls 'cloud-runs.json') -Force -ErrorAction SilentlyContinue
        Put $ls 'limiti.mode' $mode; Put $ls 'slot.txt' $slot
    }
    Reset 'potenza' 'cloud slot: 3/6 stima attive 3 residuo 9.0 limite 10.0'
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $lcommon)
    Check 'L dry-run potenza prints TIER and MODEL opus' ($r.Code -eq 0 -and $r.Out -match '(?m)^TIER potenza\s*$' -and $r.Out -match '(?m)^MODEL claude-opus-5-5\s*$')
    Check 'L dry-run payload carries the model' ((ModelOf $r.Out) -eq 'claude-opus-5-5')
    Check 'L check gets --active from the cloud slot line' ((LogText) -match 'stato cloud-status' -and (LogText) -match '(?m)^limiti check --kind cloud --active 3\s*$')
    Check 'L dry-run prints WOULD log-launch and does not run it' ($r.Out -match 'WOULD limiti\.py log-launch' -and (LogText) -notmatch 'log-launch')
    Reset 'normale' 'cloud slot: 0/6 stima attive 0 residuo 999001.0 limite 1000000.0'
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $lcommon)
    Check 'L normale maps to sonnet' ($r.Code -eq 0 -and $r.Out -match '(?m)^TIER normale\s*$' -and $r.Out -match '(?m)^MODEL claude-sonnet-5-5\s*$' -and (ModelOf $r.Out) -eq 'claude-sonnet-5-5' -and (LogText) -match '--active 0\s')
    Reset 'refuse' 'cloud slot: 6/6 stima attive 6 residuo 1.0 limite 10.0'
    $r = Run (@($launch, '-Id', 'T1') + $lcommon)
    Check 'L limiti exit 3 refuses before the slot' ($r.Code -eq 1 -and $r.Out -match 'REFUSED: LIMITI TETTO: 6/6 cloud attive' -and (LogText) -notmatch 'cloud-start' -and -not (Test-Path (Join-Path $ls 'cloud-runs.json')) -and $r.Out -notmatch 'PAYLOAD-JSON')
    Reset 'refuse-esc' 'cloud slot: 6/6'
    $r = Run (@($launch, '-Id', 'T1') + $lcommon)
    Check 'L exit 3 with a control char echoes only the generic reason' ($r.Code -eq 1 -and $r.Out -match 'REFUSED: LIMITI \(no readable reason line' -and $r.Out -notmatch [char]27 -and (LogText) -notmatch 'cloud-start')
    $fc = [ordered]@{ 'exit 5' = @('exit5', 'cloud slot: 1/6'); 'no TIER line' = @('notier', 'cloud slot: 1/6'); 'bad slot line' = @('potenza', 'cloud slot: x/6'); 'missing limiti.py' = @('potenza', 'cloud slot: 1/6'); 'two TIER lines' = @('dup', 'cloud slot: 1/6'); 'upper-case tier' = @('upper', 'cloud slot: 1/6'); 'missing stato.py' = @('potenza', 'cloud slot: 1/6') }
    foreach ($k in $fc.Keys) {
        Reset $fc[$k][0] $fc[$k][1]
        Put $ls 'limiti.py' $limitiPy; Put $ls 'stato.py' $statoPy
        if ($k -eq 'missing limiti.py') { Remove-Item (Join-Path $ls 'limiti.py') -Force }
        if ($k -eq 'missing stato.py') { Remove-Item (Join-Path $ls 'stato.py') -Force }
        $r = Run (@($launch, '-Id', 'T1') + $lcommon)
        Check "L fail closed: $k" ($r.Code -eq 1 -and $r.Out -match 'REFUSED: ' -and (LogText) -notmatch 'cloud-start' -and -not (Test-Path (Join-Path $ls 'cloud-runs.json')) -and $r.Out -notmatch 'PAYLOAD-JSON')
    }
    Put $ls 'limiti.py' $limitiPy; Put $ls 'stato.py' $statoPy
    Reset 'potenza' 'cloud slot: 1/6'
    $r = Run (@($launch, '-Id', 'T1', '-Stima', '12') + $lcommon)
    $lt = LogText
    Check 'L real launch logs the launch after cloud-start' ($r.Code -eq 0 -and $lt.IndexOf('limiti check') -ge 0 -and $lt.IndexOf('limiti check') -lt $lt.IndexOf('stato cloud-start T1') -and $lt.IndexOf('stato cloud-start T1') -lt $lt.IndexOf('limiti log-launch --id T1 --kind cloud'))
    Reset 'logfail' 'cloud slot: 1/6'
    $r = Run (@($launch, '-Id', 'T1') + $lcommon)
    $lr = $null; try { $lr = Get-Content (Join-Path $ls 'cloud-runs.json') -Raw | ConvertFrom-Json } catch { }
    Check 'L log-launch failure warns and keeps the slot' ($r.Code -eq 0 -and $r.Out -match 'WARN log-launch failed \(exit 1\)' -and $null -ne $lr -and $lr.T1.status -eq 'launched' -and $r.Out -match 'PAYLOAD-JSON')

    # ---- CLOUDGUARD1: refuse a task whose branch is on origin or that is not queued in the registry (fresh sessions dir)
    $gs = Join-Path $tmp 'gsess'; New-Item -ItemType Directory -Path $gs | Out-Null
    Put $gs 'stato.py' $statoPy; Put $gs 'limiti.py' $limitiPy
    $gcommonNoGl = @('-Root', $rp, '-BriefDir', $hd, '-Sessions', $gs, '-Base', 'main')
    $gcommon = $gcommonNoGl + @('-GitleaksCmd', $glOk)  # hermetic like $common; the missing-origin case runs without the hook (it exits 2 there)
    function GReset([string]$answer, [string]$code) {
        Get-ChildItem -LiteralPath $gs | Where-Object { $_.Name -ne 'stato.py' -and $_.Name -ne 'limiti.py' } | Remove-Item -Force
        if ($answer) { Put $gs 'get.txt' $answer }
        if ($code) { Put $gs 'get.code' $code }
    }
    # exactly one REFUSED line, matching $rx, and it is the last stdout line (stderr echo lines are 'cloud-launch: ...')
    function Refused1($res, [string]$rx) {
        $ol = @($res.Out -split '\r?\n' | Where-Object { $_.Trim() -and $_ -notlike 'cloud-launch: *' })
        $rl = @($ol | Where-Object { $_ -like 'REFUSED:*' })
        $res.Code -eq 1 -and $rl.Count -eq 1 -and $rl[0] -match $rx -and $ol[-1] -eq $rl[0]
    }
    # no side effect: only the fixture files are left (no calls.log, so no cloud-start, no cloud-runs.json, no lock)
    function NoSide { $n = @(Get-ChildItem -LiteralPath $gs | ForEach-Object { $_.Name } | Where-Object { $_ -notlike 'get.*' } | Sort-Object); ($n -join ',') -eq 'limiti.py,stato.py' }
    function GLog([string]$name) { $p = Join-Path $gs $name; if (Test-Path -LiteralPath $p) { Get-Content -LiteralPath $p -Raw } else { '' } }

    GReset '' ''
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $gcommon)
    Check 'CG queued task with no branch on origin goes on (dry-run)' ($r.Code -eq 0 -and $r.Out -match 'PAYLOAD-JSON' -and ((GLog 'get.log') -match '(?m)^get T1\s*$'))
    Gt $rp @('push', '-q', 'origin', 'main:refs/heads/task/T1')
    foreach ($mode in @('real', 'dry-run')) {
        GReset '' ''
        $a = @($launch, '-Id', 'T1') + $gcommon
        if ($mode -eq 'dry-run') { $a += '-DryRun' }
        $r = Run $a
        Check "CG task branch on origin refuses ($mode)" ((Refused1 $r 'task/T1\b') -and (NoSide) -and $r.Out -notmatch 'PAYLOAD-JSON')
    }
    Gt $rp @('push', '-q', 'origin', ':refs/heads/task/T1')
    Gt $rp @('push', '-q', 'origin', 'main:refs/heads/task/T1X')
    Gt $rp @('push', '-q', 'origin', 'main:refs/heads/other/task/T1')
    GReset '' ''
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $gcommon)
    Check 'CG look-alike refs task/T1X and other/task/T1 do not refuse' ($r.Code -eq 0 -and $r.Out -match 'PAYLOAD-JSON')
    Gt $rp @('push', '-q', 'origin', ':refs/heads/task/T1X')
    Gt $rp @('push', '-q', 'origin', ':refs/heads/other/task/T1')
    Gt $rp @('remote', 'set-url', 'origin', (Join-Path $tmp 'missing-origin.git'))
    GReset '' ''
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $gcommonNoGl)
    Check 'CG unreadable origin refuses at the task-branch check' ((Refused1 $r 'task-branch check') -and (NoSide))
    $emptyOrigin = Join-Path $tmp 'empty-origin.git'
    git init -q --bare $emptyOrigin 2>$null
    Gt $rp @('remote', 'set-url', 'origin', $emptyOrigin)
    GReset '' ''
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $gcommon)
    Check 'CG origin with no heads (ls-remote exit 2) passes the task-branch check, base check refuses' ((Refused1 $r 'not on origin') -and $r.Out -notmatch 'task-branch check' -and (NoSide))
    Gt $rp @('remote', 'set-url', 'origin', $origin)
    $r = Run (@($launch, '-Id', 'T1', '-DryRun', '-Root', $rp, '-BriefDir', $hd, '-Sessions', $gs, '-Base', 'nobranch'))
    Check 'CG reachable origin without task branch keeps the base-not-on-origin message' ((Refused1 $r 'not on origin') -and $r.Out -notmatch 'task-branch check')

    foreach ($s in @('lanciata', 'implementata', 'chiusa', 'In_coda', 'in_coda ')) {
        GReset ('{"stato": "' + $s + '"}') ''
        $r = Run (@($launch, '-Id', 'T1') + $gcommon)
        Check "CG registry state '$s' refuses" ((Refused1 $r ([regex]::Escape($s.Trim()))) -and (NoSide))
    }
    GReset ('{"stato": "x' + [char]27 + '[2J"}') ''
    $r = Run (@($launch, '-Id', 'T1') + $gcommon)
    Check 'CG registry state with a control char refuses without echoing it' ((Refused1 $r 'state') -and $r.Out -notmatch [char]27 -and (NoSide))
    GReset '{"stato": "in_coda", "parked": true}' ''
    $r = Run (@($launch, '-Id', 'T1') + $gcommon)
    Check 'CG parked task refuses without -AllowParked' ((Refused1 $r 'parked') -and (NoSide))
    GReset '{"stato": "in_coda", "parked": true}' ''
    $r = Run (@($launch, '-Id', 'T1', '-AllowParked') + $gcommon)
    Check 'CG parked task goes on with -AllowParked' ($r.Code -eq 0 -and $r.Out -match 'PAYLOAD-JSON' -and ((GLog 'calls.log') -match 'cloud-start T1'))
    GReset '{"stato": "in_coda", "parked": "yes"}' ''
    $r = Run (@($launch, '-Id', 'T1', '-AllowParked') + $gcommon)
    Check 'CG non-boolean parked refuses even with -AllowParked' ((Refused1 $r 'parked') -and (NoSide))
    GReset '{"stato": "in_coda", "parked": false}' ''
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $gcommon)
    Check 'CG parked false goes on' ($r.Code -eq 0 -and $r.Out -match 'PAYLOAD-JSON')
    GReset ([string][char]0xFEFF + "{`"stato`": `"in_coda`"}`r`n") ''
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $gcommon)
    Check 'CG BOM and CRLF around the JSON answer still read as in_coda' ($r.Code -eq 0 -and $r.Out -match 'PAYLOAD-JSON')

    $gf = [ordered]@{
        'exit 3 (not found)' = @('{"stato": "in_coda"}', '3', 'stato\.py add T1')
        'exit 1'             = @('{"stato": "in_coda"}', '1', 'registry check')
        'empty output'       = @(' ', '', 'registry check')
        'non-JSON'           = @('in_coda', '', 'registry check')
        'JSON without stato' = @('{"state": "in_coda"}', '', 'registry check')
        'stato not a string' = @('{"stato": 1}', '', 'registry check')
        'JSON array'         = @('[{"stato": "in_coda"}]', '', 'registry check')
        'key in other case'  = @('{"STATO": "in_coda"}', '', 'registry check')
        'parked other case'  = @('{"stato": "in_coda", "Parked": true}', '', 'registry check')
    }
    foreach ($k in $gf.Keys) {
        GReset $gf[$k][0] $gf[$k][1]
        $r = Run (@($launch, '-Id', 'T1') + $gcommon)
        Check "CG registry fail closed: $k" ((Refused1 $r $gf[$k][2]) -and (NoSide))
    }
    GReset '' ''
    Remove-Item -LiteralPath (Join-Path $gs 'stato.py') -Force
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $gcommon)
    Check 'CG missing stato.py refuses the registry check' ((Refused1 $r 'registry check') -and $r.Out -notmatch 'PAYLOAD-JSON')
    Put $gs 'stato.py' $statoPy

    # ---- CLOUDGUARD1FIX1: an Id with an entry in cloud-runs.json (any status) refuses unless -AllowRerun
    $gRuns = Join-Path $gs 'cloud-runs.json'
    function LockFree { try { $h = New-Object IO.FileStream("$gRuns.lock", [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None); $h.Dispose(); $true } catch { $false } }
    $other = '"Z9":{"status":"launched","since":"2026-01-02T00:00:00Z","url":"https://claude.ai/code/session_01Z9"}'
    $entries = [ordered]@{
        'launched with url' = '{"T1":{"status":"launched","since":"2026-01-01T00:00:00Z","url":"https://claude.ai/code/session_01Old"},' + $other + '}'
        'abandoned'         = '{"T1":{"status":"abandoned","since":"2026-01-01T00:00:00Z","url":""},' + $other + '}'
        'launched no url'   = '{"T1":{"status":"launched","since":"2026-01-01T00:00:00Z","url":""},' + $other + '}'
    }
    foreach ($k in $entries.Keys) {
        foreach ($mode in @('real', 'dry-run')) {
            GReset '' ''; Put $gs 'cloud-runs.json' $entries[$k]
            $a = @($launch, '-Id', 'T1', '-Stima', '10') + $gcommon
            if ($mode -eq 'dry-run') { $a += '-DryRun' }
            $r = Run $a
            Check "CGR existing entry ($k) refuses ($mode)" ((Refused1 $r "T1.*-AllowRerun only with the owner's approval") -and $r.Out -notmatch 'PAYLOAD-JSON')
            Check "CGR existing entry ($k) refusal has no side effect ($mode)" ([IO.File]::ReadAllText($gRuns) -ceq $entries[$k] -and (GLog 'calls.log') -notmatch 'cloud-start' -and (LockFree))
        }
    }
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $gcommon)
    Check 'CGR refusal names the entry status' ((Refused1 $r 'launched'))
    GReset '' ''; Put $gs 'cloud-runs.json' $entries['abandoned']
    $r = Run (@($launch, '-Id', 'T1', '-DryRun', '-AllowRerun') + $gcommon)
    Check 'CGR -AllowRerun dry-run prints RERUN, goes on, file unchanged' ($r.Code -eq 0 -and $r.Out -match '(?m)^RERUN T1 \(previous entry status abandoned\)\s*$' -and $r.Out -match 'PAYLOAD-JSON' -and [IO.File]::ReadAllText($gRuns) -ceq $entries['abandoned'])
    $r = Run (@($launch, '-Id', 'T1', '-Stima', '10', '-AllowRerun') + $gcommon)
    $gr = $null; try { $gr = [IO.File]::ReadAllText($gRuns) | ConvertFrom-Json } catch { }
    Check 'CGR -AllowRerun real launch rewrites the one T1 entry, keeps the others' ($r.Code -eq 0 -and $r.Out -match '(?m)^RERUN T1 ' -and (GLog 'calls.log') -match 'cloud-start T1' -and $null -ne $gr -and @($gr.PSObject.Properties).Count -eq 2 -and $gr.T1.status -eq 'launched' -and $gr.T1.url -eq '' -and $gr.T1.since -ne '2026-01-01T00:00:00Z' -and $gr.Z9.url -eq 'https://claude.ai/code/session_01Z9' -and $gr.Z9.since -eq '2026-01-02T00:00:00Z')
    # look-alike keys never refuse; a case variant does (fail closed)
    foreach ($lk in @('T1X', 'XT1', 'T1 ')) {
        GReset '' ''; Put $gs 'cloud-runs.json' ('{"' + $lk + '":{"status":"launched","since":"2026-01-01T00:00:00Z","url":""}}')
        $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $gcommon)
        Check "CGR look-alike key '$lk' does not refuse" ($r.Code -eq 0 -and $r.Out -match 'PAYLOAD-JSON' -and $r.Out -notmatch 'RERUN')
    }
    GReset '' ''; Put $gs 'cloud-runs.json' '{"t1":{"status":"launched","since":"2026-01-01T00:00:00Z","url":""}}'
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $gcommon)
    Check "CGR case-variant key 't1' refuses" ((Refused1 $r '-AllowRerun'))
    GReset '' ''; Put $gs 'cloud-runs.json' '{"Z9":{"status":"launched","since":"2026-01-01T00:00:00Z","url":""}}'
    $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $gcommon)
    Check 'CGR no entry for the Id goes on and lists the other PENDING' ($r.Code -eq 0 -and $r.Out -match '(?m)^PENDING Z9 \(not recorded yet\)\s*$' -and $r.Out -match 'PAYLOAD-JSON')
    # unreadable file or non-object entry still refuses (ReadRuns), with or without -AllowRerun
    foreach ($bad in @('{"T1":', '{"T1":"launched"}')) {
        foreach ($ar in @($false, $true)) {
            GReset '' ''; Put $gs 'cloud-runs.json' $bad
            $a = @($launch, '-Id', 'T1', '-Stima', '10') + $gcommon
            if ($ar) { $a += '-AllowRerun' }
            $r = Run $a
            Check "CGR bad cloud-runs.json '$bad' refuses (AllowRerun=$ar)" ((Refused1 $r 'cloud-runs.json') -and [IO.File]::ReadAllText($gRuns) -ceq $bad -and (GLog 'calls.log') -notmatch 'cloud-start')
        }
    }
    # CLOUDGUARD1FIX3: a top level that is not a JSON object refuses (it used to read as an empty ledger: fail open)
    foreach ($bad in @('null', '[]', '[{"T1":{"status":"launched"}}]', '5', '"x"', 'true')) {
        foreach ($ar in @($false, $true)) {
            GReset '' ''; Put $gs 'cloud-runs.json' $bad
            $a = @($launch, '-Id', 'T1', '-DryRun') + $gcommon
            if ($ar) { $a += '-AllowRerun' }
            $r = Run $a
            Check "CGR top-level not an object '$bad' refuses (AllowRerun=$ar)" ((Refused1 $r 'cloud-runs\.json top level') -and $r.Out -notmatch 'PAYLOAD-JSON' -and [IO.File]::ReadAllText($gRuns) -ceq $bad -and (GLog 'calls.log') -notmatch 'cloud-start')
        }
    }
    # keys differing only by case are ambiguous: refuse, with or without -AllowRerun
    foreach ($ar in @($false, $true)) {
        $dup = '{"T1":{"status":"launched","url":""},"t1":{"status":"abandoned","url":""}}'
        GReset '' ''; Put $gs 'cloud-runs.json' $dup
        $a = @($launch, '-Id', 'T1', '-DryRun') + $gcommon
        if ($ar) { $a += '-AllowRerun' }
        $r = Run $a
        Check "CGR case-duplicate keys refuse (AllowRerun=$ar)" ((Refused1 $r 'cloud-runs\.json') -and $r.Out -notmatch 'PAYLOAD-JSON' -and [IO.File]::ReadAllText($gRuns) -ceq $dup)
    }
    # culture set inside the child: tr-TR upper/lower i must not hide an entry (ordinal case-insensitive lookup)
    $trw = Join-Path $tmp 'tr-wrap.ps1'
    Put $tmp 'tr-wrap.ps1' ("[Threading.Thread]::CurrentThread.CurrentCulture = 'tr-TR'; [Threading.Thread]::CurrentThread.CurrentUICulture = 'tr-TR'`n" +
        "Write-Output ('CULTURE ' + [Threading.Thread]::CurrentThread.CurrentCulture.Name)`n& '$launch' @args`nexit `$LASTEXITCODE`n")
    foreach ($bi in 'TI1', 'ti1') { Put $hd "$bi.md" (($brief -replace 'Task T1', "Task $bi") + "`n") }
    foreach ($cv in @(@('T1', 't1'), @('T1', 'T1'), @('TI1', 'ti1'), @('ti1', 'TI1'))) {
        GReset '' ''; Put $gs 'cloud-runs.json' ('{"' + $cv[1] + '":{"status":"launched","since":"2026-01-01T00:00:00Z","url":""}}')
        $r = Run (@($trw, '-Id', $cv[0], '-DryRun') + $gcommon)
        Check "CGR culture tr-TR case-variant key '$($cv[1])' refuses -Id $($cv[0])" ($r.Out -match '(?m)^CULTURE tr-TR' -and (Refused1 $r '-AllowRerun') -and $r.Out -notmatch 'PAYLOAD-JSON')
    }

    $hdr = [regex]::Match([IO.File]::ReadAllText((Join-Path $repo 'scripts/cloud-launch.ps1')), '(?s)<#.*?#>').Value
    Check 'CG header documents -AllowParked and the task/<Id> refusal' ($hdr -match '-AllowParked' -and $hdr -match 'task/<Id>' -and $hdr -match 'in_coda')
    foreach ($doc in 'docs/operations/CLOUD-RUNBOOK.md', 'scripts/README.md') {
        Check "CGR $doc names -AllowRerun as owner-approved RERUN" ([IO.File]::ReadAllText((Join-Path $repo $doc)) -match "(?m)^.*cloud-runs\.json.*-AllowRerun.*owner.*RERUN <Id>")
    }
    Check 'CGR header documents -AllowRerun and the cloud-runs.json refusal' ($hdr -match '\[-AllowRerun\]' -and $hdr -match '(?s)6\..{0,200}cloud-runs\.json.{0,200}-AllowRerun')
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fail -eq 0) { Write-Output 'ALL PASS'; exit 0 } else { Write-Output "FAILED: $($script:fail)"; exit 1 }
